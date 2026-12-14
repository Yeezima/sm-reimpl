using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmNet.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// The stealth field in the networked view (stims-1213 T4; docs/added-content.md section 21; Classic Extended only, reached from the added equipment's frame and hooks). The server hides a
/// stealthed player from his enemies by leaving his record out of their snapshots, so an enemy client has nothing of him to draw, hear or aim at; this file adds the looks (all **ours**, generated,
/// no install file: a *placeholder demonstration*):
/// <list type="bullet">
/// <item>Activation (kind 4, every client): a pale blue shimmer (a fresnel sphere growing from 0.8 to 2.2 m over 0.6 s while it fades) and a generated shimmer sound at the release point.</item>
/// <item>The stealthed player himself and his allies (kind 1, only theirs): his model drawn faint (<see cref="GhostTransparency"/>, every mesh: armour, weapons, packs); allies keep his name tag.
/// The own view also gets a cool tint with a soft vignette while his field lasts. The equipment box's timer is the UI task's (T6).</item>
/// <item>Enemies: a remote missing from the snapshot within <see cref="AddedEquipmentRules.StealthSeconds"/> + 1 s of his activation is hidden, not freed (<c>ExtrasKeepAbsent</c>), so his return
/// needs no rebuild.</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    /// <summary>A stealthed player's meshes as his allies and he himself see them: this much transparency (0 opaque, 1 gone; ours).</summary>
    const float GhostTransparency = 0.82f;
    /// <summary>The own view's tint and vignette (ours).</summary>
    static readonly Color StealthTint = new(0.55f, 0.75f, 1f);
    /// <summary>The activation shimmer's blue (ours).</summary>
    static readonly Color StealthShimmer = new(0.6f, 0.85f, 1f);
    const float ShimmerSeconds = 0.6f;

    readonly Dictionary<int, uint> _stealthKnown = new();
    readonly Dictionary<int, double> _stealthFlashAt = new();
    readonly HashSet<(int Player, uint Tick)> _stealthFlashesSeen = new();
    readonly HashSet<int> _stealthGhosted = new();
    readonly HashSet<int> _stealthKeptLogged = new();
    readonly List<(MeshInstance3D Node, ShaderMaterial Material, double Born)> _shimmers = new();
    CanvasLayer? _stealthTintLayer;
    Shader? _shimmerShader;
    AudioStreamWav? _stealthSound;

    /// <summary>Kind 1 lists and kind 4 flashes taken, absent enemies kept (counters for the log).</summary>
    public int StealthListsHeard { get; private set; }
    public int StealthFlashesHeard { get; private set; }
    public int StealthKeptAbsent { get; private set; }

    /// <summary>Whether the own player's field lasts now (the server's list says so and its end tick is ahead).</summary>
    bool OwnStealthed => _client is { } c && _stealthKnown.TryGetValue(c.PlayerId, out var end) && c.LatestSnapshotTick < end;

    partial void StealthSection(byte[] payload)
    {
        if (!AddedEquipmentWire.TryDecode(payload, out StealthEntry[] entries)) { AddedEquipmentUnknownKinds++; return; }
        StealthListsHeard++;
        bool changed = entries.Length != _stealthKnown.Count || entries.Any(e => !_stealthKnown.TryGetValue(e.Player, out var end) || end != e.EndTick);
        _stealthKnown.Clear();
        foreach (var e in entries) _stealthKnown[e.Player] = e.EndTick;
        if (changed && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} stealth: {(entries.Length == 0 ? "nobody" : string.Join(", ", entries.Select(e => $"P{e.Player} until tick {e.EndTick}")))} (own or ally; lists heard {StealthListsHeard})");
    }

    partial void StealthFlashSection(byte[] payload)
    {
        if (!AddedEquipmentWire.TryDecode(payload, out StealthFlash flash) || !_stealthFlashesSeen.Add((flash.Player, flash.Tick))) return;   // each (player, tick) once: the server repeats it
        if (_stealthFlashesSeen.Count > 256) _stealthFlashesSeen.Clear();
        StealthFlashesHeard++;
        _stealthFlashAt[flash.Player] = _connectedFor;
        if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} stealth: P{flash.Player} activated a stealth field at {flash.Position.X:0.0},{flash.Position.Y:0.0},{flash.Position.Z:0.0} (tick {flash.Tick})");
        if (Lean || _gameSpace is null) return;
        Shimmer(flash.Position);
    }

    partial void StealthKeepAbsent(int id, ref bool keep)
    {
        if (keep || !_stealthFlashAt.TryGetValue(id, out var at) || _connectedFor - at > AddedEquipmentRules.StealthSeconds + 1.0) return;
        keep = true;
        if (_stealthKeptLogged.Add(id))
        {
            StealthKeptAbsent++;
            if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} stealth: P{id} absent from the snapshot after his activation: hidden, not freed (kept {StealthKeptAbsent})");
        }
    }

    partial void StealthFrame(PlayerState me, IReadOnlyList<PlayerState> others, double delta)
    {
        if (_client is null) return;
        uint tick = _client.LatestSnapshotTick;
        foreach (var id in _stealthKnown.Where(k => tick >= k.Value).Select(k => k.Key).ToList()) _stealthKnown.Remove(id);   // ended by time before the server's next list
        foreach (var id in _stealthKeptLogged.Where(id => !_stealthFlashAt.TryGetValue(id, out var at) || _connectedFor - at > AddedEquipmentRules.StealthSeconds + 1.0).ToList()) _stealthKeptLogged.Remove(id);
        if (Lean || _gameSpace is null) return;
        // The faint model of the stealthed players this client may know of (himself, allies).
        foreach (var id in _stealthGhosted.ToList())
            if (!_stealthKnown.ContainsKey(id)) { Ghost(CharacterOf(id), 0f); _stealthGhosted.Remove(id); }
        foreach (var id in _stealthKnown.Keys)
            if (CharacterOf(id) is { } character) { Ghost(character, GhostTransparency); _stealthGhosted.Add(id); }
        StealthTintFrame(OwnStealthed && me.Alive);
        // Shimmers.
        for (int i = _shimmers.Count - 1; i >= 0; i--)
        {
            var (node, material, born) = _shimmers[i];
            float t = (float)((_connectedFor - born) / ShimmerSeconds);
            if (t >= 1f || !GodotObject.IsInstanceValid(node)) { if (GodotObject.IsInstanceValid(node)) node.QueueFree(); _shimmers.RemoveAt(i); continue; }
            node.Scale = Vector3.One * (0.8f + 1.4f * (1f - (1f - t) * (1f - t)));
            material.SetShaderParameter("strength", 1f - t);
        }
    }

    CharacterViewer? CharacterOf(int id) => _client is { } c && id == c.PlayerId ? _local : _remotes.GetValueOrDefault(id);

    /// <summary>Every mesh of <paramref name="character"/> (armour, weapons, packs) at <paramref name="transparency"/> (0 restores the opaque model).</summary>
    static void Ghost(CharacterViewer? character, float transparency)
    {
        if (character is null || !GodotObject.IsInstanceValid(character)) return;
        var stack = new Stack<Node>();
        stack.Push(character);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (node is GeometryInstance3D g && g.Transparency != transparency) g.Transparency = transparency;
            foreach (var child in node.GetChildren()) stack.Push(child);
        }
    }

    void StealthTintFrame(bool on)
    {
        if (!on) { if (_stealthTintLayer is not null) _stealthTintLayer.Visible = false; return; }
        if (_stealthTintLayer is null)
        {
            _stealthTintLayer = new CanvasLayer { Name = "StealthTint", Layer = 0 };   // over the 3D view, under the HUD (layer 1)
            var rect = new ColorRect { Name = "StealthTintRect", MouseFilter = Control.MouseFilterEnum.Ignore, Material = new ShaderMaterial { Shader = new Shader { Code = StealthTintCode } } };
            ((ShaderMaterial)rect.Material).SetShaderParameter("tint", StealthTint);
            rect.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            _stealthTintLayer.AddChild(rect);
            AddChild(_stealthTintLayer);
        }
        _stealthTintLayer.Visible = true;
    }

    /// <summary>The own view's tint (ours): a faint cool wash, stronger toward the corners.</summary>
    const string StealthTintCode = @"shader_type canvas_item;
uniform vec3 tint : source_color = vec3(0.55, 0.75, 1.0);
void fragment() {
    float r = length((UV - vec2(0.5)) * vec2(1.6, 1.2));
    COLOR = vec4(tint, 0.08 + 0.32 * smoothstep(0.45, 1.0, r));
}";

    /// <summary>The activation shimmer at <paramref name="at"/> (game space) and its sound.</summary>
    void Shimmer(Num.Vector3 at)
    {
        _shimmerShader ??= new Shader { Code = ShimmerCode };
        var material = new ShaderMaterial { Shader = _shimmerShader };
        material.SetShaderParameter("tint", StealthShimmer);
        var node = new MeshInstance3D
        {
            Name = "StealthShimmer", Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 24, Rings = 12 }, MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(at.X, at.Y, at.Z + 1.1f),   // game space: the parent turns it
        };
        _gameSpace!.AddChild(node);
        _shimmers.Add((node, material, _connectedFor));
        _stealthSound ??= MakeStealthSound();
        var player = new AudioStreamPlayer3D
        {
            Name = "StealthSound", Stream = _stealthSound, Bus = SoundSystem.BusName, UnitSize = 6f, MaxDistance = 50f, VolumeDb = -4f + (_sound?.GlobalGainDb ?? 0f),
            DopplerTracking = AudioStreamPlayer3D.DopplerTrackingEnum.Disabled,
        };
        AddChild(player);
        player.GlobalPosition = ToGodot(at + new Num.Vector3(0f, 0f, 1.1f));
        player.Finished += player.QueueFree;
        player.Play();
    }

    /// <summary>The shimmer's shader (ours): an additive fresnel rim with a faint ripple, both faces.</summary>
    const string ShimmerCode = @"shader_type spatial;
render_mode blend_add, depth_draw_never, cull_disabled, unshaded, shadows_disabled;
uniform vec3 tint : source_color = vec3(0.6, 0.85, 1.0);
uniform float strength = 1.0;
varying vec3 local_pos;
void vertex() { local_pos = VERTEX; }
void fragment() {
    float facing = abs(dot(normalize(NORMAL), normalize(VIEW)));
    float rim = pow(1.0 - facing, 2.5);
    float ripple = 0.75 + 0.25 * sin(local_pos.y * 18.0 + TIME * 12.0);
    ALBEDO = tint;
    ALPHA = clamp(rim * ripple * strength * 0.9, 0.0, 1.0);
}";

    /// <summary>The activation sound (ours, generated): a soft band of noise sweeping down with a falling tone under it, 0.7 s; 22.05 kHz mono.</summary>
    static AudioStreamWav MakeStealthSound()
    {
        const int rate = 22050;
        int samples = (int)(rate * 0.7);
        var raw = new float[samples];
        var rng = new Random(814);
        float lp1 = 0f, lp2 = 0f, phase = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / rate, u = t / 0.7f;
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            float cut = 0.35f * (1f - u) + 0.03f;   // the band slides down
            lp1 += cut * (white - lp1); lp2 += cut * (lp1 - lp2);
            float band = (lp1 - lp2) * 2.2f;
            phase += MathF.Tau * (700f - 480f * u) / rate;
            float tone = MathF.Sin(phase) * 0.35f;
            float env = MathF.Min(1f, t / 0.04f) * MathF.Pow(1f - u, 1.6f);
            raw[i] = (band + tone) * env;
        }
        float peak = raw.Max(MathF.Abs);
        float gain = peak > 0f ? 0.7f / peak : 1f;
        var data = new byte[samples * 2];
        for (int i = 0; i < samples; i++)
        {
            short s = (short)Math.Clamp(raw[i] * gain * 32767f, -32768f, 32767f);
            data[2 * i] = (byte)s; data[2 * i + 1] = (byte)(s >> 8);
        }
        return new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Stereo = false, Data = data };
    }
}
