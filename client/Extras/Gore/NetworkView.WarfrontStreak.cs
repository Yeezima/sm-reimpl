using System;
using System.Collections.Generic;
using Godot;
using SmClient.ImpactRules;
using SmNet.Extras.Musou;
using SmSim;
using SmSim.Extras.Musou;
using Num = System.Numerics;
using static SmClient.ImpactRules.GoreStreakRules;

namespace SmClient;

/// <summary>
/// gore-streak in Warfront (owner 2026-11-25: "warfront and extended, off for faithful"): one call from <c>MusouFx.MusouHitFx</c> per enemy hit event, client only (no sim, wire or
/// protocol change). The streak's source from the hit marker: 3 melee (along attacker to enemy, the plane rolled by the seed; the attacker's melee weapon sizes it), 0 with no player
/// fire support (an explosion, a seeded outward direction), 1 or 2 a shot: a detonation drawn within <see cref="WarfrontBlastSeconds"/> and <see cref="WarfrontBlastMetres"/> of the
/// hit is an explosion (radial from it; a plasma blast none), else the shooter's last weapon decides (plasma, melta or any cone weapon: none) and it runs along shooter to enemy.
/// A Death event for the same enemy in the same batch makes it lethal (bigger, a fourth band). The body height is the enemy type's chest height / 0.6 (the unit capped at
/// <see cref="GoreStreakRules.WarfrontUnitMetres"/>). Budget (lead decisions; <see cref="GoreStreakRules.AdmitStreaks"/>): one streak per enemy every 0.15 s, a killing hit always (it
/// replaces that enemy's streak, finding M1); the frame's hits wait for the view's frame and are admitted own first, killing first, nearest first: a killing hit always (repair round 3), the
/// other own ones at most 7 per 0.15 s and 48 showing, the others through a per-second token bucket taken last (finding L2), all under 64 showing (finding M2); within 45 m and none for a body under 12 px on screen.
/// gore-cues (owner 2026-11-30; NetworkView.WarfrontCuePriority.cs): the others at most 48 showing (guaranteed shares), the own hits ordered kills, the nearest to the own player,
/// the one under the reticle, the rest nearest first, and an own melee hit refused by the own window (fix 3: or a cap) waits up to one further window (0.15 s; 0.3 s: two) for its streak.
/// Musou Mode alone never draws it (<see cref="NetworkView.StreakDraws"/>); the Ork blood keeps playing beside it.
/// </summary>
public partial class NetworkView
{
    const double WarfrontBlastSeconds = 0.25;
    const float WarfrontBlastMetres = 6f;
    readonly (double T, Vector3 At, string Wargear)[] _wfBlasts = new (double, Vector3, string)[16];
    int _wfBlastNext;
    readonly Bucket _wfBucket = new(WarfrontPerSecond * (StreakLimitsX2 ? 2f : 1f), WarfrontBurst * (StreakLimitsX2 ? 2f : 1f));   // gore-cues: doubled only by the measurement aid
    readonly Dictionary<ushort, double> _wfEnemyLast = new();
    readonly HashSet<ushort> _wfDead = new();
    IReadOnlyList<MusouEvent>? _wfDeadFrom;
    ulong _wfDeadFrame = ulong.MaxValue;
    /// <summary>A Warfront streak waiting for the frame's admission (gore-cues: <c>OwnDistance</c> from the own player's chest, the own-hit order; <c>ShownAtHit</c> / <c>WasShown</c> the enemy's shown place at the hit, the stagger's re-anchor; <c>HitAt</c> the hit's time).</summary>
    readonly record struct WfPending(ushort Enemy, bool Own, bool Lethal, float Distance, Vector3 Chest, Vector3 Axis, Vector3 Normal, float H, float Scale, bool Heavy, int Seed, Source Src,
        float OwnDistance = 0f, Num.Vector3 ShownAtHit = default, bool WasShown = false, double HitAt = 0.0);
    readonly List<WfPending> _wfPending = new();
    readonly List<StreakAsk> _wfAsks = new();
    readonly List<int> _wfAdmitted = new();
    readonly List<ushort> _wfStale = new();
    readonly HashSet<ushort> _wfFlushEnemies = new();
    double _wfOwnWindowAt = double.NegativeInfinity;
    int _wfOwnInWindow;
    bool _wfPrewarmed;
    /// <summary>A detonation in Warfront (from <see cref="ExtrasClassicBlast"/>'s call site: the same hook feeds both).</summary>
    void StreakWarfrontBlast(Vector3 at, string wargear)
    {
        _wfBlasts[_wfBlastNext] = (_connectedFor, at, wargear);
        _wfBlastNext = (_wfBlastNext + 1) % _wfBlasts.Length;
    }

    /// <summary>The enemies killed in this batch (finding L5: built once a batch, not scanned per hit).</summary>
    HashSet<ushort> StreakDeadThisBatch()
    {
        var events = _musouState.NewEvents;
        ulong frame = Engine.GetProcessFrames();
        if (frame == _wfDeadFrame && ReferenceEquals(events, _wfDeadFrom)) return _wfDead;
        _wfDeadFrame = frame; _wfDeadFrom = events;
        _wfDead.Clear();
        if (_wfDeathTick.Count > 4096) _wfDeathTick.Clear();   // gore-cues fix 2: ids are reused; a stale tick never matches a new enemy's hit
        for (int i = 0; i < events.Count; i++)
            if (events[i].Kind == MusouEventKind.Death) { _wfDead.Add(events[i].Enemy); _wfDeathTick[events[i].Enemy] = events[i].Tick; }
        return _wfDead;
    }

    /// <summary>gore-cues fix 2: each enemy's last death tick seen in a batch (the send window sends deaths first, so a killing hit can arrive a batch or more after its death).</summary>
    readonly Dictionary<ushort, uint> _wfDeathTick = new();

    /// <summary>
    /// Whether hit <paramref name="e"/> killed its enemy: its death is in this batch, or (gore-cues fix 2, an own hit, with the own-hit order) a death of the hit's own tick came in an
    /// earlier batch. The server records a kill's hit and death in one tick and never hits a dying enemy, so that hit is the killing one. Before the fix such a killing own hit was taken
    /// as a plain one and the own window refused it (QA n3-s15: 160 own knock-down kills, marker 0, logged as shots without a cue). <c>--old-own-hit-order</c> restores the batch test.
    /// </summary>
    bool StreakWarfrontLethal(in MusouEvent e, bool own)
    {
        if (StreakDeadThisBatch().Contains(e.Enemy)) return true;
        if (!LateKill(own, OldOwnHitOrder, _wfDeathTick.TryGetValue(e.Enemy, out uint tick) ? tick : null, e.Tick)) return false;
        _wfCounters.OwnLateKills++;
        return true;
    }

    /// <summary>A Musou enemy hit event (MusouFx.MusouHitFx), <paramref name="at"/> the hit point raised to the chest (game space): checked here, admitted at the view's frame (<see cref="StreakWarfrontFlush"/>).</summary>
    void StreakWarfrontHit(in MusouEvent e, Num.Vector3 at, bool own, PlayerState me, IReadOnlyList<MusouShown> shown, Num.Vector3 camera)
    {
        if (!MatchExtras.HasFlag(ContentExtras.Warfront) || !StreakDraws || _config is null || _client is null) { if (own) _cueStreak = CueStreak.Off; return; }
        var view = GoreStreaks();
        StreakDeadThisBatch();   // gore-cues fix 2: the batch's deaths are remembered even when every hit of it is out of reach
        float dist = Num.Vector3.Distance(at, camera);
        if (dist > WarfrontMetres) { view.NoteDropped(); if (own) _cueStreak = CueStreak.Far; return; }
        bool lethal = StreakWarfrontLethal(e, own);
        // one streak per enemy every 0.15 s; a killing hit always (finding M1: it replaces that enemy's streak, bigger)
        if (!lethal && _wfEnemyLast.TryGetValue(e.Enemy, out double last) && !EnemyReady(last, _connectedFor)) { view.NoteDropped(); if (own) _cueStreak = CueStreak.EnemyRate; return; }
        var type = _musouTypeOf.TryGetValue(e.Enemy, out var t) ? t : MusouEnemyType.Boy;
        float h = GoreChestHeight(type) / 0.6f;
        if (_camera is { } cam && GodotObject.IsInstanceValid(cam))
        {
            float px = ProjectedPixels(h, dist, cam.Fov, GetViewport()?.GetVisibleRect().Size.Y ?? 1080f);
            if (px < MinBodyPixels) { view.NoteDropped(); if (own) _cueStreak = CueStreak.Pixels; return; }
        }
        PlayerState? attacker = e.Player == 0 ? null : own ? me : MusouPlayerState(e.Player);
        var chest = ToGodot(at);
        int seed = NextStreakSeed();
        Source src;
        Weight weight;
        Vector3 axis;
        Vector3? blast = null;
        if (e.Value == 3)
        {
            src = Source.Sweep;
            weight = WeightOf(src, attacker is { } a0 ? MeleeWargear(a0) : null, attacker?.MeleeHeavy ?? false, attacker?.MeleeStep ?? 0);
            axis = attacker is { } a1 ? chest - ToGodot(a1.Position + new Num.Vector3(0f, 0f, 1.2f)) : Vector3.Zero;
        }
        else if (e.Value == 0 && e.Player == 0) { src = Source.Explosion; weight = Weight.Heavy; axis = Vector3.Zero; blast = chest - Vector3.Up * 1.2f; }
        else
        {
            // the shooter's weapon (finding L6: a shot whose weapon this view never drew cannot be shown not to be plasma or melta, so it plays none)
            string? wargear = null; DeliveryKind? delivery = null;
            if (e.Player != 0 && _fxLastShot.TryGetValue(e.Player, out var lastShot) && lastShot.Weapon >= 0 && lastShot.Weapon < _config.Weapons.Count)
            { wargear = _config.Weapons[lastShot.Weapon].Name; delivery = _config.Weapons[lastShot.Weapon].Delivery; }
            int b = StreakNearestWarfrontBlast(chest, wargear);
            if (b >= 0)
            {
                if (Excluded(_wfBlasts[b].Wargear)) { if (own) _cueStreak = CueStreak.Excluded; return; }
                src = Source.Explosion; weight = Weight.Heavy; axis = Vector3.Zero; blast = _wfBlasts[b].At;
            }
            else
            {
                if (wargear is null || Excluded(wargear, delivery)) { view.NoteDropped(); if (own) _cueStreak = wargear is null ? CueStreak.NoWargear : CueStreak.Excluded; return; }
                src = Source.Gunfire; weight = WeightOf(src, wargear);
                axis = attacker is { } a2 ? chest - ToGodot(a2.Position + new Num.Vector3(0f, 0f, 1.5f)) : Vector3.Zero;
            }
        }
        if (src == Source.Explosion) axis = GsG(ExplosionAxis(GsN(chest), GsN(blast ?? chest), Num.Vector3.UnitY, seed));
        if (axis.LengthSquared() < 1e-6f)
        {
            // no attacker drawn: away from the camera, level
            var away = chest - (_camera?.GlobalPosition ?? chest + Vector3.Back); away.Y = 0f;
            axis = away.LengthSquared() > 1e-6f ? away : Vector3.Forward;
        }
        axis = axis.Normalized();
        var normal = StreakPlane(src == Source.Sweep ? Source.Thrust : src, axis, seed);   // no weapon path in Warfront: the swing's plane is rolled like a thrust's
        float ownDist = own ? Num.Vector3.Distance(at, me.Position + new Num.Vector3(0f, 0f, 1.2f)) : dist;   // gore-cues: the own-hit order's "nearest", from the own player's chest
        int shownAt = own && src == Source.Sweep ? MusouFind(shown, e.Enemy) : -1;   // gore-cues: where the stagger's late streak re-anchors from
        _wfPending.Add(new WfPending(e.Enemy, own, lethal, dist, chest, axis, normal, h, GoreStreakRules.Scale(weight, lethal), weight == Weight.Heavy, seed, src,
            ownDist, shownAt >= 0 ? shown[shownAt].Position : default, shownAt >= 0, _connectedFor));
        if (_wfPending.Count > 512) { int cut = _wfPending.Count - 512; view.NoteDropped(cut); _wfPending.RemoveRange(0, cut); if (GoreCueDiagOn) _cueOpen.RemoveRange(0, Math.Min(cut, _cueOpen.Count)); }
        if (own && GoreCueDiagOn) { _cueStreak = CueStreak.Pending; _cuePendingIdx = _wfPending.Count - 1; }   // DIAG
    }

    /// <summary>Warfront's per-frame streak work (from the added content's frame): the prewarm once (finding L5: before the first hit, as Classic does).</summary>
    void StreakWarfrontFrame()
    {
        StreakWarfrontCueLog();   // gore-cues: the warfront cue priority: line (Warfront only; NetworkView.WarfrontCuePriority.cs)
        if (_wfPrewarmed || !MatchExtras.HasFlag(ContentExtras.Warfront) || !StreakDraws || _camera is not { } cam || !GodotObject.IsInstanceValid(cam)) return;
        _wfPrewarmed = true;
        GoreStreaks().Prewarm(cam.GlobalPosition - cam.GlobalTransform.Basis.Z * 3f);
    }

    /// <summary>
    /// The frame's admission (<see cref="GoreStreakView.BeforeFrame"/>): one ask per enemy (a killing one first), then <see cref="AdmitStreaks"/> (own first and nearest first, the own
    /// window and live caps, the bucket's token last) and the admitted ones drawn; the rest counted as dropped.
    /// gore-cues: the waiting own melee hits of the cleave stagger are offered after the fresh ones (purged first; a fresh hit on the same enemy supersedes one), drawn where their Ork
    /// is shown now, and settled after the admission; a fresh own melee hit refused by the own window or (fix 3) a cap starts waiting (<see cref="StaggerStarts"/>). With every <c>--old-*</c> switch of gore-cues this is the flush of before.
    /// </summary>
    void StreakWarfrontFlush()
    {
        if (_wfPending.Count == 0 && _wfStagger.Count == 0) return;
        var view = GoreStreaks();
        double now = _connectedFor;
        bool restarted = now - _wfOwnWindowAt >= WarfrontOwnWindow;
        if (restarted) { _wfOwnWindowAt = now; _wfOwnInWindow = 0; _wfOwnPlainInWindow = 0; }
        long lostBefore = _wfStagger.Lost;
        if (_wfStagger.Count > 0) _wfStagger.Purge(now, CleaveStaggerSeconds + StaggerGraceSeconds, _wfLastAtFn ??= WfLastStreakAt, _wfShownFn ??= WfShownNow);
        _wfAsks.Clear(); _wfFlushEnemies.Clear();
        bool ownOrder = !OldOwnHitOrder;
        int fresh = _wfPending.Count;
        if (_wfIsAsk.Length < fresh) _wfIsAsk = new bool[Math.Max(fresh, _wfIsAsk.Length * 2)];
        Array.Clear(_wfIsAsk, 0, fresh);
        // a killing hit wins its enemy's one ask this frame
        for (int pass = 0; pass < 2; pass++)
            for (int i = 0; i < fresh; i++)
            {
                var p = _wfPending[i];
                if (p.Lethal != (pass == 0) || !_wfFlushEnemies.Add(p.Enemy)) continue;
                _wfAsks.Add(new StreakAsk(p.Own, p.Lethal, ownOrder && p.Own ? p.OwnDistance : p.Distance, i));
                _wfIsAsk[i] = true;
            }
        // the waiting ones (the cleave stagger): an enemy with a fresh ask this frame supersedes its waiting hit
        for (int j = _wfStagger.Count - 1; j >= 0; j--) if (_wfFlushEnemies.Contains(_wfStagger[j].Enemy)) _wfStagger.Supersede(j);
        for (int j = 0; j < _wfStagger.Count; j++)
        {
            var p = _wfStagger[j].Item;
            _wfAsks.Add(new StreakAsk(true, false, ownOrder ? p.OwnDistance : p.Distance, fresh + j, Deferred: true));
        }
        if (ownOrder) StreakWarfrontReticleAsk(fresh);
        int n = fresh + _wfStagger.Count;
        if (_wfWhy.Length < n) _wfWhy = new Refusal[Math.Max(n, _wfWhy.Length * 2)];
        while (_wfLateStarts.Count > 0 && now - _wfLateStarts.Peek() >= LifeSeconds) _wfLateStarts.Dequeue();   // gore-cues fix 2: the late streaks still showing
        AdmitStreaks(_wfAsks, _wfOwnInWindow, view.LiveOwn, view.Live, _wfBucket, now, _wfAdmitted, new AdmitRules(!OldStreakShares, ownOrder, StreakLimitsX2), _wfWhy, _wfCounters,
            liveLate: _wfLateStarts.Count);
        var admitted = _wfAdmitted;
        foreach (int i in admitted)
        {
            bool late = i >= fresh;
            var p = late ? _wfStagger[i - fresh].Item : _wfPending[i];
            if (p.Own) { _wfOwnInWindow++; if (!p.Lethal) _wfOwnPlainInWindow++; }
            var chest = late ? StreakWarfrontReanchor(p) : p.Chest;
            SpawnStreak(chest, p.Axis, p.Normal, p.H, p.Scale, 0f, 0f, p.Lethal, p.Heavy, p.Seed, p.Src, victim: p.Enemy + 1, own: p.Own, unitCap: WarfrontUnitMetres);
            _wfEnemyLast[p.Enemy] = now;
            if (p.Own && GoreCueDiagOn) { var j = view.LastJoin; if (late) GoreCueStaggerShown(p.Enemy, j.ToString(), j != Join.Ignore); else GoreCueAdmission(i, j.ToString(), j != Join.Ignore); }   // DIAG
            if (late) _wfLateStarts.Enqueue(now);
        }
        if (_wfOwnPlainInWindow > _wfCounters.OwnWindowPeak) _wfCounters.OwnWindowPeak = _wfOwnPlainInWindow;
        // the waiting ones offered this frame, from the last down (removals keep the lower indices)
        for (int j = _wfStagger.Count - 1; j >= 0; j--) _wfStagger.Settle(j, _wfWhy[fresh + j], now, restarted);
        // the fresh ones not admitted: an own melee hit refused by the own window or (fix 3) a cap starts waiting (the stagger on); the rest dropped as before (a waiting one refused by a cap waits on: fix 2)
        int dropped = 0, windows = OldCleaveStagger ? 0 : StaggerWindows(CleaveStaggerSeconds);
        for (int i = 0; i < fresh; i++)
        {
            if (_wfIsAsk[i] && _wfWhy[i] == Refusal.None) continue;
            var p = _wfPending[i];
            if (_wfIsAsk[i] && StaggerStarts(windows, p.Own, p.Lethal, p.Src == Source.Sweep, p.WasShown, _wfWhy[i]))
            {
                _wfStagger.Add(p.Enemy, p.HitAt, windows, p, _wfWhy[i]);
                if (p.Own && GoreCueDiagOn) GoreCueStaggerWait(i, p.Enemy);   // DIAG: left open until the queue settles it
            }
            else
            {
                dropped++;
                if (p.Own && GoreCueDiagOn) GoreCueAdmission(i, _wfIsAsk[i] ? $"refused-{_wfWhy[i]}" : "frame-dup", false);   // DIAG: the admission's own reason
            }
        }
        if (GoreCueDiagOn) { GoreCuePriority(fresh); GoreCueFlushDone(); }   // DIAG
        view.NoteDropped(dropped + (int)(_wfStagger.Lost - lostBefore));
        if (_wfEnemyLast.Count > 2048) StreakWarfrontPrune();
        _wfPending.Clear();
    }

    /// <summary>Forgets the enemies whose last streak is past the per-enemy wait (lows: a full clear dropped every enemy's rate limit at once); the ones still waiting keep theirs.</summary>
    void StreakWarfrontPrune()
    {
        _wfStale.Clear();
        foreach (var (enemy, last) in _wfEnemyLast) if (EnemyReady(last, _connectedFor)) _wfStale.Add(enemy);
        foreach (var enemy in _wfStale) _wfEnemyLast.Remove(enemy);
    }

    /// <summary>The nearest recent detonation to <paramref name="chest"/> that the shooter's own weapon can have made (finding L4: the snapshot names no owner, so the shooter's last weapon must match the blast's; a thrown item, wargear "", matches any).</summary>
    int StreakNearestWarfrontBlast(Vector3 chest, string? shooterWargear)
    {
        int best = -1; float bestD = WarfrontBlastMetres;
        for (int i = 0; i < _wfBlasts.Length; i++)
        {
            var b = _wfBlasts[i];
            if (b.Wargear is null || _connectedFor - b.T > WarfrontBlastSeconds || _connectedFor < b.T) continue;
            if (b.Wargear.Length > 0 && shooterWargear != b.Wargear) continue;
            float d = b.At.DistanceTo(chest);
            if (d <= bestD) { bestD = d; best = i; }
        }
        return best;
    }
}
