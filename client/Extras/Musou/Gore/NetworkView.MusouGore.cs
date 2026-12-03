using System;
using System.Collections.Generic;
using Godot;
using SmNet;
using SmNet.Extras.Gore;
using SmNet.Extras.Musou;
using SmSim;
using SmSim.Extras.Musou;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// Musou Mode's gore in the networked view (Musou pass 2 M10, owner items 8, 22 and 23; design section D). Only under <see cref="ContentExtras.Musou"/>, on a client that draws,
/// and not with <c>--no-musou-gore</c>. No blood on the screen: everything is in the world (<see cref="GoreView"/>).
/// <list type="bullet">
/// <item>Who makes gore: the death event's killer is a player or a retainer (id above 0; Guardsmen's kills carry 0, the Guard events of tag 10 never reach here), or a Thunderhawk
/// strafe. Melee and charges weigh heaviest, shots least (<see cref="MusouGoreRules.Plan"/>).</item>
/// <item>Item 23: an enemy killed by a blast (a frag grenade, a launcher), by artillery (the Barrage kind, overriding the design's "no gore") or by a lascannon shot (the killer's
/// weapon in hand, read from its state) bursts in a bloody explosion, whoever the killer; the lascannon's victim leaves no corpse, a blast's or artillery's is thrown (<see cref="MusouRagdolls"/>).</item>
/// <item>Item 22: each melee hit (marker 3) by a player or retainer draws a slash across the enemy hit (<see cref="MusouCleaveSlash"/>, the call a cleave's developer can use
/// for any other source; the hit events that exist drive it already: a swing that hits 20 draws 20 within <see cref="GoreRules.SlashesPerFrame"/> a frame). A charge's
/// contact is a marker 3 too and draws the same slash.</item>
/// <item>Budget: 12 deaths a frame (the rest wait, at most 512), full detail under 15 m, half to 35 m, one spray to 60 m, nothing beyond; the counts thin while the pools fill.</item>
/// </list>
/// Test aids: <c>--no-musou-gore</c>, <c>--musou-gore-demo [N]</c> (<see cref="MusouGoreDemoFeed"/>, at <c>--musou-gore-at x,y,z</c> with z the floor, else the own place).
/// A line every 10 s: <c>musou gore:</c> with the cost of the frame (mean and worst ms), the particles drawn, the spawned and recycled ones and the queue.
/// </summary>
public partial class NetworkView
{
    readonly record struct GoreWork(MusouDeathShown Death, bool Lascannon, float Metres);

    static readonly bool GoreOff = CmdFlag("no-musou-gore");
    GoreView? _gore;
    readonly GoreQueue<GoreWork> _goreQueue = new();
    readonly List<GoreWork> _goreBatch = new();
    MusouGoreDemoFeed? _goreDemo;
    bool _goreDemoChecked;
    double _goreLogAt;
    int _goreDeaths, _goreExplosions, _goreSlashes, _goreSprays, _goreGibbed, _goreFrameSlashes, _goreFrameSprays;
    long _goreSpawnedLogged;

    /// <summary>The sections the Musou frame applies: the server's, or with <c>--musou-gore-demo</c> only the scripted feed's (its ticks are its own).</summary>
    IEnumerable<ExtrasSection> MusouGoreFeed(PlayerState me, IReadOnlyList<ExtrasSection> real, double delta)
    {
        if (MusouDeathSpikeTest && !_goreDemoChecked && (_camera is null || _connectedFor < 6.0)) return real;   // the death-spike test starts in front of the settled camera
        if (!_goreDemoChecked)
        {
            _goreDemoChecked = true;
            if ((CmdFlag("musou-gore-demo") || MusouDeathSpikeTest) && !GoreOff)
            {
                var at = MusouDeathSpikeTest ? MusouDeathSpikeCentre(me.Position) : me.Position;
                var args = OS.GetCmdlineUserArgs();
                int i = Array.IndexOf(args, "--musou-gore-at");
                if (i >= 0 && i + 1 < args.Length)
                {
                    var p = args[i + 1].Split(',');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (p.Length == 3 && float.TryParse(p[0], inv, out float x) && float.TryParse(p[1], inv, out float y) && float.TryParse(p[2], inv, out float z)) at = new Num.Vector3(x, y, z);
                }
                _goreDemo = MusouDeathSpikeTest   // night batch 2026-11-06: the whole crowd dies by a blast in one tick, every 4 s (NetworkView.MusouDeathSpike.cs)
                    ? new MusouGoreDemoFeed(MusouArg("musou-death-spike-test") ?? 60, at, "burst", 4)
                    : new MusouGoreDemoFeed(MusouArg("musou-gore-demo") ?? 60, at, CmdArg("musou-gore-case"), MusouArg("musou-gore-window") ?? 8,
                        CmdArg("musou-gore-enemy") is "chaos" ? MusouEnemyType.ChaosMarine : null);   // stalker-impact capture aid: --musou-gore-enemy chaos
                GD.Print($"musou gore: scripted feed of {_goreDemo.Box.Max.X - _goreDemo.Box.Min.X:F0} m box at ({at.X:F1} {at.Y:F1} {at.Z:F1}) (--musou-gore-demo)");
            }
        }
        if (_goreDemo is not null) BoltFxStillsFrame();   // stalker-impact capture aid: the frames after a scripted hit (--bolt-fx-stills)
        return _goreDemo is { } demo ? demo.Step(delta) : real;
    }

    /// <summary>The render tick of the scripted feed, else the given one.</summary>
    double MusouGoreRenderTick(double renderTick) => _goreDemo?.RenderTick ?? renderTick;

    /// <summary>Whether the killer's weapon in hand is the lascannon (item 23: its shot bursts the enemy). The scripted feed's <see cref="MusouGoreDemoFeed.LascannonKiller"/> is one.</summary>
    bool MusouKillerHasLascannon(ushort killer)
    {
        if (killer == 0 || _config is null || _client is null) return false;
        if (_goreDemo is not null && killer == MusouGoreDemoFeed.LascannonKiller) return true;
        PlayerState? state = null;
        if (killer == _client.PlayerId) state = _client.Predicted;
        else foreach (var o in _lastOthers) if (o.PlayerId == killer) { state = o; break; }
        if (state is not { } s || Loadouts.InHand(_config, s)?.Name is not { } name) return false;
        return name.Contains("lascannon", StringComparison.OrdinalIgnoreCase) || name.Contains("las_cannon", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Hotfix 2026-11-01: the real ground under a gore particle (a ray down through the collision world, 6 m of reach), or null: flying blood lands only on solid surfaces (<see cref="GoreField.GroundAt"/>).</summary>
    Func<Num.Vector3, float?> GoreGround => p =>
        _client?.Collision is { } world && world.Weapons.Raycast(p + new Num.Vector3(0f, 0f, 0.4f), new Num.Vector3(0f, 0f, -1f), 6f) is { } hit ? p.Z + 0.4f - hit.Distance : null;

    GoreView? GoreView()
    {
        if (GoreOff || OrkBloodOn || _gameSpace is null) return null;   // gore-original: the dark gore only with --old-musou-gore
        if (_gore is null)
        {
            _gore = new GoreView { CloudAlpha = MusouGoreRules.CloudAlpha };
            _gore.Field.GroundAt = GoreGround;
            _gameSpace.AddChild(_gore);
            GD.Print("musou gore: view added");
        }
        return _gore;
    }

    /// <summary>
    /// A death the crowd is about to draw as a body: queues its burst and says whether the body is gibbed (an explosion, or a gore death rolled to leave nothing): then no
    /// corpse is drawn. False when this death makes no gore (nothing queued, the body stays).
    /// </summary>
    bool MusouGoreRegister(in MusouDeathShown d, Vector3 camera) => MusouGoreRegister(d, camera, out _);

    /// <summary>As above; <paramref name="burstDrawn"/>: whether its burst (or the original's point) will be drawn (the corpse floor, 2026-11-09: a gibbed death with nothing drawn keeps its body).</summary>
    bool MusouGoreRegister(in MusouDeathShown d, Vector3 camera, out bool burstDrawn)
    {
        burstDrawn = false;
        if (GoreOff || _gameSpace is null) return false;
        bool lascannon = MusouKillerHasLascannon(d.Killer);
        float metres = Num.Vector3.Distance(d.Position, new Num.Vector3(camera.X, camera.Y, camera.Z));
        var plan = MusouGorePlan(d, lascannon, metres, 1f, out bool vetoed);   // the rules' plan, then Warfront's table, before anything is decided (C0 review finding 2)
        if (vetoed) return false;   // Warfront's table says this death makes no gore (nothing queued, the body stays), on either path
        if (OrkBloodOn) return OrkBloodDeath(d, camera, out burstDrawn);   // gore-original: the original's own Ork blood (NetworkView.OrkBlood.cs)
        if (plan.Class == GoreClass.None) return false;
        GoreView();
        if (plan.Lod != GoreLod.None) { _goreQueue.Add(new GoreWork(d, lascannon, metres)); burstDrawn = true; }
        if (plan.Gibbed) _goreGibbed++;
        return plan.Gibbed;
    }

    /// <summary>
    /// A death's burst: <see cref="MusouGoreRules.Plan"/>, then Warfront's table (<see cref="WarfrontGorePlan"/>; the Chaos faction's rows). <paramref name="vetoed"/>: the table turned a burst the rules
    /// gave into none (without Warfront, or for an Ork, never). One place for the register (which decides gib and queue) and the frame (which spawns), so both read the same plan.
    /// </summary>
    static GoreBurst MusouGorePlan(in MusouDeathShown d, bool lascannon, float metres, float load, out bool vetoed)
    {
        var plan = MusouGoreRules.Plan(d.Cause, d.Type, d.Killer, lascannon, metres, load, d.Id, d.Tick);
        var rules = plan.Class;
        WarfrontGorePlan(d, ref plan);   // WARFRONT-HOOK
        vetoed = rules != GoreClass.None && plan.Class == GoreClass.None;
        return plan;
    }

    static bool MusouWorldDeath(IReadOnlyList<MusouEvent> events, ushort enemy)
    {
        for (int i = 0; i < events.Count; i++) if (events[i].Kind == MusouEventKind.Death && events[i].Enemy == enemy && (MusouDeathKind)events[i].Value == MusouDeathKind.World) return true;
        return false;
    }

    static float GoreChestHeight(MusouEnemyType type) { float h = OrkGoreChestHeight(type); WarfrontGoreChest(type, ref h); return h; }   // WARFRONT-HOOK

    /// <summary>Warfront's Chaos faction (C0 seam, 2026-11-25): the gore table's rows for a kind drawn as Chaos: its chest height, whether it bleeds as an Ork (the Ork blood and the dark gore), and its death's burst. No-op without Warfront and the Chaos faction.</summary>
    static partial void WarfrontGoreChest(MusouEnemyType type, ref float height);
    static partial void WarfrontGoreOrk(MusouEnemyType type, ref bool ork);
    static partial void WarfrontGorePlan(in MusouDeathShown death, ref GoreBurst plan);
    static bool GoreOrk(MusouEnemyType type) { bool ork = type != MusouEnemyType.ChaosMarine; WarfrontGoreOrk(type, ref ork); return ork; }   // WARFRONT-HOOK

    static float OrkGoreChestHeight(MusouEnemyType type) => MusouBossOrks.Is(type) ? OrkGoreChestHeight(MusouBossOrks.BaseOf(type)) * MusouBossOrks.BodyScale : type switch   // a Boss Ork: its base's, 3x
    {
        MusouEnemyType.Gretchin => 0.7f,
        MusouEnemyType.Nob => 1.4f,
        MusouEnemyType.Warboss => 1.9f,
        MusouEnemyType.ChaosMarine => 1.3f,
        _ => 1.1f,
    };

    /// <summary>Item 22: a slash across the enemy at <paramref name="chest"/> (game space) struck from <paramref name="from"/>; the budget and the distance apply. False when none was drawn.</summary>
    internal bool MusouCleaveSlash(Num.Vector3 chest, Num.Vector3 from)
    {
        if (GoreView() is not { } view || _goreFrameSlashes >= GoreRules.SlashesPerFrame) return false;
        var cam = _camera is null ? Num.Vector3.Zero : new Num.Vector3(_camera.GlobalPosition.X, -_camera.GlobalPosition.Z, _camera.GlobalPosition.Y);
        if (!MusouGoreRules.SlashDrawn(1, Num.Vector3.Distance(chest, cam))) return false;
        _goreFrameSlashes++; _goreSlashes++;
        view.Field.Cleave(chest, from, cam);
        return true;
    }

    /// <summary>This frame's gore (the client draws): the cleave slashes and shot sprays from the hit events, the queued bursts, the field's step. Before the crowd state's events are taken.</summary>
    void MusouGoreFrame(PlayerState me, IReadOnlyList<MusouShown> shown, float delta)
    {
        if (OrkBloodOn) { OrkBloodData(); OrkBloodLog(); return; }   // gore-original: starts the data's load early; the blood plays from the deaths and hits
        if (GoreView() is not { } view) return;
        if (_goreDemo?.TakeReset() == true) { view.Field.Clear(); _goreQueue.Clear(); }
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var cam = _camera is null ? Num.Vector3.Zero : new Num.Vector3(_camera.GlobalPosition.X, -_camera.GlobalPosition.Z, _camera.GlobalPosition.Y);
        _goreFrameSlashes = 0; _goreFrameSprays = 0;
        int ownId = _client?.PlayerId ?? 0;
        var events = _musouState.NewEvents;
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.Kind != MusouEventKind.Hit || e.Value == MusouWeirdboy.ShieldMarker) continue;   // a hit the Weirdboy's shield took draws no blood
            // Who makes gore: the player's, a retainer's or a Marine's attack (player above 0), and fire support, which counts as the player's (player 0, marker 0: the orbital
            // strike and the Thunderhawk's rounds; a failsafe removal is the same pair but dies of cause World in the same batch).
            bool fire = e.Player == 0 && e.Value == 0;
            if (e.Player == 0 && !fire) continue;
            if (fire && MusouWorldDeath(events, e.Enemy)) continue;
            int at = MusouFind(shown, e.Enemy);
            var type = at >= 0 ? shown[at].Type : MusouEnemyType.Boy;
            var feet = at >= 0 ? shown[at].Position : e.Vector;
            var chest = new Num.Vector3(feet.X, feet.Y, feet.Z + GoreChestHeight(type));
            float metres = Num.Vector3.Distance(chest, cam);
            if (metres > GoreRules.HitMetres) continue;
            // The attacker's place: the own player's, another's from the last snapshot, else the camera.
            var from = cam;
            if (e.Player == ownId) from = me.Position;
            else if (e.Player > 0) foreach (var o in _lastOthers) if (o.PlayerId == e.Player) { from = o.Position; break; }
            // The slash itself is NetworkView.MusouSlash.cs now (red / blue, whatever the gore); the dark gore keeps its ink drops below.
            if (_goreFrameSprays >= GoreRules.HitsPerFrame) continue;
            _goreFrameSprays++; _goreSprays++;
            view.Field.HitCloud(chest, fire ? Num.Vector3.Zero : chest - from, e.Value == 3 ? GoreField.HitKind.Melee : fire ? GoreField.HitKind.Fire : e.Value == 2 ? GoreField.HitKind.Head : GoreField.HitKind.Shot, view.Field.LoadScale());
        }
        _goreBatch.Clear();
        _goreQueue.Take(_goreBatch);
        float load = view.Field.LoadScale();
        foreach (var w in _goreBatch)
        {
            var d = w.Death;
            var plan = MusouGorePlan(d, w.Lascannon, w.Metres, load, out _);   // the same plan the register read (Warfront's table included)
            if (plan.Class == GoreClass.None) continue;
            _goreDeaths++;
            if (plan.Class == GoreClass.Explosion) _goreExplosions++;
            view.Field.Spawn(plan, new Num.Vector3(d.Position.X, d.Position.Y, d.Position.Z + GoreChestHeight(d.Type)), d.Push, d.Position.Z, GoreOrk(d.Type));
        }
        watch.Stop();
        view.Frame(delta);
        view.PreMs += watch.Elapsed.TotalMilliseconds;
        GoreLog(view);
    }

    void GoreLog(GoreView view)
    {
        if (_connectedFor < _goreLogAt || view.Frames == 0) return;
        _goreLogAt = _connectedFor + 10.0;
        var f = view.Field;
        GD.Print($"musou gore: t {_connectedFor:F0} s: frame {(view.TotalMs + view.PreMs) / view.Frames:F3} ms mean (events and bursts {view.PreMs / view.Frames:F3}, step and upload {view.TotalMs / view.Frames:F3}), {view.MaxMs:F2} ms worst of the step and upload, over {view.Frames} frames; drawn {view.Describe()}; " +
                 $"{_goreDeaths} bursts ({_goreExplosions} explosions, {_goreGibbed} bodies gibbed), {_goreSlashes} slashes, {_goreSprays} sprays; spawned {f.Spawned}, recycled {f.Recycled}; " +
                 $"queue {_goreQueue.Count} ({_goreQueue.Dropped} dropped)");
        view.TotalMs = 0; view.PreMs = 0; view.MaxMs = 0; view.Frames = 0;
    }
}
