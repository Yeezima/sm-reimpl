using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmNet;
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
/// <item>The stealthed player sees a half-opacity model with a soft rim and a cool screen tint. Allies see a faint cyan rim over the body, weapons and pack, and keep his name tag.</item>
/// <item>Enemies: a remote missing from the snapshot within <see cref="AddedEquipmentRules.StealthSeconds"/> + 1 s of his activation is hidden, not freed (<c>ExtrasKeepAbsent</c>), so his return
/// needs no rebuild.</item>
/// </list>
/// </summary>
public partial class NetworkView
{
    /// <summary>The own view's tint and vignette (ours).</summary>
    static readonly Color StealthTint = new(0.55f, 0.75f, 1f);
    /// <summary>The activation shimmer's blue (ours).</summary>
    static readonly Color StealthShimmer = new(0.6f, 0.85f, 1f);

    readonly Dictionary<int, uint> _stealthKnown = new();
    readonly Dictionary<int, StealthGhost> _stealthGhosted = new();
    readonly HashSet<int> _stealthKeptLogged = new();
    readonly List<(MeshInstance3D Node, ShaderMaterial Material, StealthFlash Flash)> _shimmers = new();
    CanvasLayer? _stealthTintLayer;
    Shader? _shimmerShader;
    AudioStreamWav? _stealthSound;

    /// <summary>Kind 1 lists and kind 4 flashes taken, absent enemies kept (counters for the log).</summary>
    public int StealthListsHeard { get; private set; }
    public int StealthFlashesHeard { get; private set; }
    public int StealthKeptAbsent { get; private set; }

    float OwnStealthLeft(PlayerState me)
    {
        if (_config is not { } config || !AddedEquipmentRules.IsStealth(Loadouts.Equipment(config, me)) ||
            !_stealthKnown.TryGetValue(me.PlayerId, out uint end)) return 0f;
        float left = (float)((end - _equipmentTimeline.ServerTick) / config.TickRate);
        return AddedEquipmentTimeline.OwnStealthSeconds(_equipmentTimeline.StealthActive(me.PlayerId, end), left, me);
    }

    partial void StealthSection(ExtrasSection section)
    {
        if (!AddedEquipmentWire.TryDecode(section.Payload, out StealthEntry[] entries)) { AddedEquipmentUnknownKinds++; return; }
        if (!_equipmentTimeline.AcceptList(AddedEquipmentWire.StealthKind, section.ServerTick)) return;
        StealthListsHeard++;
        bool changed = entries.Length != _stealthKnown.Count || entries.Any(e => !_stealthKnown.TryGetValue(e.Player, out var end) || end != e.EndTick);
        _stealthKnown.Clear();
        foreach (var e in entries) _stealthKnown[e.Player] = e.EndTick;
        if (changed && _bot)
            GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} stealth: {(entries.Length == 0 ? "nobody" : string.Join(", ", entries.Select(e => $"P{e.Player} until tick {e.EndTick}")))} (own or ally; lists heard {StealthListsHeard})");
    }

    partial void StealthFlashSection(byte[] payload)
    {
        if (!AddedEquipmentWire.TryDecode(payload, out StealthFlash flash) || !_equipmentTimeline.AcceptFlash(flash)) return;
        StealthFlashesHeard++;
        if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} stealth: P{flash.Player} activated a stealth field at {flash.Position.X:0.0},{flash.Position.Y:0.0},{flash.Position.Z:0.0} (tick {flash.Tick})");
        if (Lean || _gameSpace is null || _equipmentTimeline.FlashAge(flash) >= AddedEquipmentTimeline.FlashSeconds) return;
        Shimmer(flash);
    }

    partial void StealthKeepAbsent(int id, ref bool keep)
    {
        if (keep || !_equipmentTimeline.KeepAbsent(id)) return;
        keep = true;
        if (_stealthKeptLogged.Add(id))
        {
            StealthKeptAbsent++;
            if (_bot) GD.Print($"t {_connectedFor:F1} s: id {_client?.PlayerId} stealth: P{id} absent from the snapshot after his activation: hidden, not freed (kept {StealthKeptAbsent})");
        }
    }

    partial void StealthFrame(PlayerState? me, IReadOnlyList<PlayerState> others)
    {
        _stealthKeptLogged.RemoveWhere(id => !_equipmentTimeline.KeepAbsent(id));
        if (Lean || _gameSpace is null) return;

        bool ownActive = me is { } own && OwnStealthLeft(own) > 0f;
        if (ownActive && me is { } local && _local is not null) ShowGhost(local.PlayerId, _local, own: true);
        foreach (var other in others)
            if (AllyGhostActive(other) && _remotes.TryGetValue(other.PlayerId, out var character))
                ShowGhost(other.PlayerId, character, own: false);

        foreach (var id in _stealthGhosted.Keys.ToArray())
        {
            bool keep = me is { } current && id == current.PlayerId
                ? ownActive : others.Any(other => other.PlayerId == id && AllyGhostActive(other));
            if (keep) continue;
            _stealthGhosted[id].Restore();
            _stealthGhosted.Remove(id);
        }
        StealthTintFrame(ownActive);

        for (int i = _shimmers.Count - 1; i >= 0; i--)
        {
            var (node, material, flash) = _shimmers[i];
            float t = (float)(_equipmentTimeline.FlashAge(flash) / AddedEquipmentTimeline.FlashSeconds);
            if (t >= 1f || !GodotObject.IsInstanceValid(node)) { if (GodotObject.IsInstanceValid(node)) node.QueueFree(); _shimmers.RemoveAt(i); continue; }
            node.Scale = Vector3.One * (0.8f + 1.4f * (1f - (1f - t) * (1f - t)));
            material.SetShaderParameter("strength", 1f - t);
        }
    }

    bool AllyGhostActive(PlayerState player) => player.Alive && _stealthKnown.TryGetValue(player.PlayerId, out uint end) &&
        _equipmentTimeline.StealthActive(player.PlayerId, end);

    void ShowGhost(int id, CharacterViewer character, bool own)
    {
        if (!_stealthGhosted.TryGetValue(id, out var ghost)) _stealthGhosted[id] = ghost = new StealthGhost(own);
        ghost.Show(character);
    }

    partial void ResetStealth()
    {
        _stealthKnown.Clear();
        _stealthKeptLogged.Clear();
        foreach (var ghost in _stealthGhosted.Values) ghost.Restore();
        _stealthGhosted.Clear();
        foreach (var (node, _, _) in _shimmers)
            if (GodotObject.IsInstanceValid(node)) node.QueueFree();
        _shimmers.Clear();
        StealthTintFrame(false);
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
    void Shimmer(StealthFlash flash)
    {
        var at = flash.Position;
        _shimmerShader ??= new Shader { Code = ShimmerCode };
        var material = new ShaderMaterial { Shader = _shimmerShader };
        material.SetShaderParameter("tint", StealthShimmer);
        var node = new MeshInstance3D
        {
            Name = "StealthShimmer", Mesh = new SphereMesh { Radius = 1f, Height = 2f, RadialSegments = 24, Rings = 12 }, MaterialOverride = material,
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Position = new Vector3(at.X, at.Y, at.Z + 1.1f),   // game space: the parent turns it
        };
        _gameSpace!.AddChild(node);
        _shimmers.Add((node, material, flash));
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
