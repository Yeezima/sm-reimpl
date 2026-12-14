using System.Collections.Generic;
using Godot;
using SmContent;
using SmNet;

namespace SmClient;

/// <summary>
/// grenade-reliability-1214 (owner 2026-12-14: "make grenade visuals and sounds more reliable ... the colored glow always needs to show. red for loyalist, purple for chaos grenades. i should also be
/// able to see and hear the explosion as the grenade goes off always, even if the blast killed me or i died recently"; answers: "Only fix the loop", "Same everywhere"). The client's part, every mode
/// and profile:
/// <list type="bullet">
/// <item>the loop: a grenade's own lifetime sounds play on every grenade (also their "only if on player" bindings) and are kept: never stolen at the voice cap, never cut by instance limits
/// (<see cref="SoundEmitter.KeepLoop"/>); past their attenuation they wait virtual as every loop does;</item>
/// <item>the glow: a coloured additive dot and a small light of their own on every grenade by its item's side (<see cref="GrenadeReliability"/>: loyalist red, Chaos purple, Ork green), outside the
/// effect player's cap and light pool, so nothing can refuse them; the data trail stays and is tried again every <see cref="GrenadeReliability.TrailRetrySeconds"/> when the cap refused it;</item>
/// <item>the blast: drawn and sounded whatever the own player's life state (nothing gates it); the own player counts for the blast's victim sounds also within
/// <see cref="RecentDeathSeconds"/> of the death; the server keeps the detonation longer on the wire (GameServer.GrenadeWire.cs).</item>
/// </list>
/// <c>--old-grenade-reliability</c> restores all of it (client and server take it separately). The icon (brief item 3) waits for the owner's approved mockup.
/// </summary>
public partial class NetworkView
{
    /// <summary><c>--old-grenade-reliability</c>: the grenades' loop, glow and victim sounds as before grenade-reliability-1214.</summary>
    static readonly bool OldGrenadeReliability = CmdFlag("old-grenade-reliability");

    /// <summary>Seconds after the own player's death during which a blast still counts him for its victim sounds (ours: a blast that killed him arrives a snapshot or two after the death).</summary>
    const double RecentDeathSeconds = 1.5;

    /// <summary>Test aid counters (the live run's per-client counts): grenade loops started and stopped, glows shown, data trails refused and retried, thrown blasts seen alive and dead.</summary>
    internal int GrenadeLoopStarts, GrenadeLoopStops, GrenadeGlowsShown, GrenadeTrailRefusals, GrenadeTrailRetries, GrenadeBlastsAlive, GrenadeBlastsDead;

    double _ownAliveAt = double.NegativeInfinity;
    readonly Dictionary<int, (MeshInstance3D Sprite, OmniLight3D Light)> _grenadeGlows = new();
    readonly Stack<(MeshInstance3D Sprite, OmniLight3D Light)> _grenadeGlowPool = new();
    readonly StandardMaterial3D?[] _grenadeGlowMaterials = new StandardMaterial3D?[3];
    QuadMesh? _grenadeGlowMesh;
    readonly Dictionary<int, double> _grenadeTrailRetryAt = new();
    readonly Dictionary<int, double> _grenadeLoops = new();

    bool GrenadeLog => _bot || LogSound("grenade");

    /// <summary>The thrown item's wargear name of a record ("" when it is not a thrown item).</summary>
    string ThrownWargear(ProjectileView q) =>
        q.Thrown && _config is not null && q.Weapon >= 0 && q.Weapon < _config.Thrown.Count ? _config.Thrown[q.Weapon].Name : "";

    /// <summary>Whether a record is a grenade that gets the reliable loop and glow (not with the restore switch).</summary>
    bool ReliableGrenade(ProjectileView q) => !OldGrenadeReliability && q.Thrown && GrenadeReliability.IsGrenade(ThrownWargear(q));

    /// <summary>Once a frame (from <see cref="UpdateProjectiles"/>): when the own player was last alive.</summary>
    void GrenadeReliabilityFrame()
    {
        if (_client is { } c && c.Predicted.Alive) _ownAliveAt = _connectedFor;
        if (GrenadeLog && _connectedFor >= _grenadeCountsAt && GrenadeLoopStarts + GrenadeGlowsShown + GrenadeBlastsAlive + GrenadeBlastsDead > 0)
        {
            _grenadeCountsAt = _connectedFor + 10.0;
            GD.Print($"t {_connectedFor:F1} s: {GrenadeReliabilityLine()}");
        }
    }

    double _grenadeCountsAt;

    /// <summary>Whether the own player counts for a blast's victim sounds: alive, or (not with the restore switch) dead for at most <see cref="RecentDeathSeconds"/>.</summary>
    bool OwnCountsForBlast(bool alive) => alive || (!OldGrenadeReliability && _connectedFor - _ownAliveAt <= RecentDeathSeconds);

    // ---- the glow ----

    /// <summary>Per frame for every projectile record drawn: a grenade's glow sits at its drawn place (made on its first frame).</summary>
    void GrenadeGlowFrame(ProjectileView q, Vector3 position)
    {
        if (_projectileRoot is null || !ReliableGrenade(q)) return;
        if (!_grenadeGlows.TryGetValue(q.Id, out var glow))
        {
            var side = GrenadeReliability.SideOf(ThrownWargear(q));
            var (r, g, b) = GrenadeReliability.GlowColour(side);
            var colour = new Color(r, g, b);
            glow = _grenadeGlowPool.Count > 0 ? _grenadeGlowPool.Pop() : NewGrenadeGlow();
            glow.Sprite.Mesh = _grenadeGlowMesh;
            glow.Sprite.MaterialOverride = GrenadeGlowMaterial(side, colour);
            glow.Light.LightColor = colour;
            glow.Sprite.Visible = glow.Light.Visible = true;
            _grenadeGlows[q.Id] = glow;
            GrenadeGlowsShown++;
            if (GrenadeLog) GD.Print($"GRENADE GLOW t {_connectedFor:F2} #{q.Id} {ThrownWargear(q)} side {side} colour {r:F2},{g:F2},{b:F2} (glows {GrenadeGlowsShown})");
        }
        glow.Sprite.Position = position;
        glow.Light.Position = position;
    }

    /// <summary>A grenade's record is gone: its glow goes back to the pool, its loop bookkeeping and trail retry are forgotten.</summary>
    void GrenadeGlowForget(int id)
    {
        _grenadeTrailRetryAt.Remove(id);
        if (!_grenadeGlows.Remove(id, out var glow)) return;
        glow.Sprite.Visible = glow.Light.Visible = false;
        _grenadeGlowPool.Push(glow);
    }

    (MeshInstance3D Sprite, OmniLight3D Light) NewGrenadeGlow()
    {
        _grenadeGlowMesh ??= new QuadMesh { Size = new Vector2(GrenadeReliability.GlowSize, GrenadeReliability.GlowSize) };
        var sprite = new MeshInstance3D { Name = "GrenadeGlow", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        var light = new OmniLight3D { Name = "GrenadeLight", OmniRange = GrenadeReliability.GlowLightRange, LightEnergy = GrenadeReliability.GlowLightEnergy, ShadowEnabled = false };
        _projectileRoot!.AddChild(sprite);
        _projectileRoot.AddChild(light);
        return (sprite, light);
    }

    StandardMaterial3D GrenadeGlowMaterial(GrenadeSide side, Color colour)
    {
        int k = (int)side;
        if (_grenadeGlowMaterials[k] is { } known) return known;
        var gradient = new Gradient { Offsets = [0f, 0.35f, 1f], Colors = [new Color(1f, 1f, 1f, 1f), new Color(1f, 1f, 1f, 0.55f), new Color(1f, 1f, 1f, 0f)] };
        var dot = new GradientTexture2D { Gradient = gradient, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(0.5f, 1f), Width = 64, Height = 64 };
        return _grenadeGlowMaterials[k] = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            BillboardMode = BaseMaterial3D.BillboardModeEnum.Enabled,
            CullMode = BaseMaterial3D.CullModeEnum.Disabled,
            AlbedoTexture = dot,
            AlbedoColor = colour,
        };
    }

    // ---- the data trail, tried again when refused ----

    /// <summary>Whether a grenade's data trail waits for its next try (one was refused less than <see cref="GrenadeReliability.TrailRetrySeconds"/> ago).</summary>
    bool GrenadeTrailWaits(ProjectileView q) =>
        _grenadeTrailRetryAt.TryGetValue(q.Id, out double at) && _connectedFor < at;

    /// <summary>After a grenade's trail start: <paramref name="started"/> of its effects were taken by the effect player. None: it is tried again later (not with the restore switch).</summary>
    void GrenadeTrailResult(ProjectileView q, int started, HashSet<int> trailed)
    {
        if (!ReliableGrenade(q)) return;
        bool retry = _grenadeTrailRetryAt.ContainsKey(q.Id);
        if (started > 0)
        {
            if (retry) { GrenadeTrailRetries++; _grenadeTrailRetryAt.Remove(q.Id); if (GrenadeLog) GD.Print($"GRENADE TRAIL t {_connectedFor:F2} #{q.Id} started on a retry (retries {GrenadeTrailRetries})"); }
            return;
        }
        GrenadeTrailRefusals++;
        trailed.Remove(q.Id);
        _grenadeTrailRetryAt[q.Id] = _connectedFor + GrenadeReliability.TrailRetrySeconds;
        if (GrenadeLog && !retry) GD.Print($"GRENADE TRAIL t {_connectedFor:F2} #{q.Id} refused by the effect cap: tried again every {GrenadeReliability.TrailRetrySeconds:F2} s (refusals {GrenadeTrailRefusals})");
    }

    // ---- the loop's log ----

    /// <summary>A grenade's lifetime sounds were posted (<paramref name="voices"/> voices scheduled).</summary>
    void GrenadeLoopStarted(ProjectileView q, int bindings, int voices)
    {
        _grenadeLoops[q.Id] = _connectedFor;
        GrenadeLoopStarts++;
        if (GrenadeLog) GD.Print($"GRENADE LOOP t {_connectedFor:F2} start #{q.Id} {ThrownWargear(q)}: {bindings} lifetime bindings, {voices} voices (starts {GrenadeLoopStarts})");
    }

    /// <summary>A grenade's record is gone: its loop stops.</summary>
    void GrenadeLoopStopped(int id)
    {
        if (!_grenadeLoops.Remove(id, out double since)) return;
        GrenadeLoopStops++;
        if (GrenadeLog) GD.Print($"GRENADE LOOP t {_connectedFor:F2} stop #{id} after {_connectedFor - since:F2} s (stops {GrenadeLoopStops})");
    }

    // ---- the blast's log ----

    /// <summary>A thrown item's detonation is drawn now (from <see cref="UpdateProjectiles"/>): counted by the own player's life state.</summary>
    void GrenadeBlastSeen(ProjectileView d)
    {
        if (!d.Thrown || _client is null) return;
        bool alive = _client.Predicted.Alive;
        if (alive) GrenadeBlastsAlive++; else GrenadeBlastsDead++;
        if (GrenadeLog)
            GD.Print($"GRENADE BLAST t {_connectedFor:F2} #{d.Id} {ThrownWargear(d)} at {d.Position.X:F1},{d.Position.Y:F1},{d.Position.Z:F1}, {System.Numerics.Vector3.Distance(d.Position, _client.Predicted.Position):F1} m, own player {(alive ? "alive" : $"dead {_connectedFor - _ownAliveAt:F2} s")} (alive {GrenadeBlastsAlive}, dead {GrenadeBlastsDead})");
    }

    /// <summary>The counts' line (every 10 s with the bot's sound line and at the end).</summary>
    string GrenadeReliabilityLine() =>
        $"GRENADE COUNTS loops {GrenadeLoopStarts} started / {GrenadeLoopStops} stopped, glows {GrenadeGlowsShown}, trail refusals {GrenadeTrailRefusals} / retries {GrenadeTrailRetries}, blasts {GrenadeBlastsAlive} alive / {GrenadeBlastsDead} dead{(OldGrenadeReliability ? " (old grenade reliability)" : "")}";
}
