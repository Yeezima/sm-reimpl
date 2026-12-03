using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// Classic PvP fireteams, milestone M1 of the bot tactics overhaul (owner 2026-12-01, "Classic PvP bots: Fireteams"; test script, **ours**, not the original AI; engine-free
/// rules in <see cref="BotFireteam"/>, <see cref="BotBound"/>, <see cref="BotCoverMap"/>, <see cref="BotCoverPick"/> and <see cref="BotProfiles"/>). In Annihilation on a
/// Classic map, with an enemy (outside its spawn room and zone) within <see cref="BotFireteam.EngageRange"/> m, each bot pairs with a teammate (<see cref="BotFireteam.Buddy"/>):
/// the cover partner overwatches from a cover cell with a peek cycle (fire cell, hide cell), the mover bounds to the next cover cell 6 to 18 m on while its buddy is set, then
/// they swap (a pair of the same order key leapfrogs; a heavy displaces when left behind). Without a buddy a cover loadout overwatches and the others bound alone.
/// <para>
/// It drives the bot through the strategy's seams only: <see cref="FireteamPost"/> (a temporary post: no evade roll and no advance), <see cref="FireteamPostReturn"/> (step
/// back to the peek cell while firing), <see cref="FireteamFightGoal"/> (the bound while firing) and <see cref="FireteamIdle"/> (walk to the cell or hold it while nothing is in
/// sight). The retreat, the melee push, posts, grenades, stims, melee, charges and the jump script are untouched and win: the layer stands aside while the bot retreats or
/// pushes, holds a post, or has an enemy within <see cref="BotFireteam.YieldRange"/> m, and when no cover cell is found (the strafe fight as before).
/// </para>
/// <para>
/// Off: <c>--bot-no-fireteams</c> (everything as before the overhaul), Seize Ground (M3), a <c>--bot-goal</c> / <c>--bot-route</c> or <c>--bot-melee</c> test aid, or any
/// strategy but <see cref="ClassicBotStrategy"/> (the Warfront retainers). A per-bot "fireteam:" log line every <see cref="FireteamLogEvery"/> s carries the gate
/// measurements; its spread and both-moving samples are also taken with <c>--bot-no-fireteams</c> (reading only), so an A/B run has both sides.
/// </para>
/// </summary>
public sealed partial class ClassicBotBrain
{
    /// <summary><c>--bot-no-fireteams</c>: the master switch of the bot tactics overhaul (Classic PvP bots as before it).</summary>
    bool BotNoFireteams => CmdFlag("bot-no-fireteams");

    /// <summary>Seconds between the "fireteam:" log lines.</summary>
    const double FireteamLogEvery = 10.0;
    /// <summary>The least spacing of cover searches (s; plan "at most 1 per 1.0 s"), the hidden check of the held cell (s), and the retry after a search found nothing (s; ours).</summary>
    const double FtSearchEvery = 1.0, FtCheckEvery = 1.0, FtRetry = 2.0;
    /// <summary>Metres from the fire cell a peeking bot may strafe before it steps back (plan "Cover stray 2 m"), from the hide cell before it walks to it, and from a cell to count as arrived (ours).</summary>
    const float FtFireStray = 2f, FtHideArrive = 0.8f, FtArrive = 1.5f;
    /// <summary>The covered enemy moving this far (m) from where it was when the cell was picked asks for a new cell (ours).</summary>
    const float FtThreatMoved = 12f;
    /// <summary>A bound sprints while unseen when more than this many metres remain (ours).</summary>
    const float FtBoundSprint = 4f;
    /// <summary>A target fought within this many seconds counts as "in vision and range" for the heavy bolters' hold rule (the fight notes it every tick; ours).</summary>
    const double FtSightFresh = 0.3;
    /// <summary>M1 fix pass (ours): seconds between fireteam decisions (the state stands between them; the CPU budget).</summary>
    const double FtDecideEvery = 0.1;
    /// <summary>M1 fix pass (ours): a cell within this many metres of one whose walk got stuck is never chosen again this match; at most this many bad cells are kept (oldest dropped).</summary>
    const float FtBadRadius = 2f;
    const int FtBadMax = 64;

    /// <summary>
    /// Hook for hearing (owner 2026-12-01, "Awareness": sound gives an enemy's rough direction; M2): whether the bot is aware of an approaching enemy by sound. M1 has no hearing:
    /// always false. M2 fills it (the heavy bolters' hold rule already reads it through <see cref="BotBound.Facts.HeardApproach"/>).
    /// </summary>
    bool FtHeardApproach(PlayerState me) => false;

    enum FtGoal { None, Fire, Hide, Bound }

    BotBound? _ft;
    int _ftLife = int.MinValue;
    int _ftBuddy = -1;
    BotFireteam.Role _ftRole;
    bool _ftMover, _ftActive;
    FtGoal _ftGoal;
    V3 _ftSpot, _ftFace;
    BotPost? _ftPost;
    BotCoverPick.Pick? _ftCell, _ftBoundCell;
    V3 _ftCellThreat;
    Task<(BotCoverPick.Pick? Pick, double Ms)>? _ftTask;
    BotCoverPick.Purpose _ftTaskPurpose;
    string _ftTaskWhy = "";
    V3 _ftTaskThreat;
    double _ftSearchAt = double.NegativeInfinity, _ftCheckAt = double.NegativeInfinity, _ftNoCellUntil = double.NegativeInfinity, _ftNoBoundUntil = double.NegativeInfinity;
    double _ftLastSight = double.NegativeInfinity;
    double _ftBothSetSince = double.NaN;
    double _ftStepAt = double.NaN;
    int _ftJobs;
    Task<BotCoverMap>? _ftMapTask;
    BotCoverMap? _ftMap;
    int _ftMapGeneration = -1;
    Team _ftMapTeam;
    bool _ftMapFailed;
    string _ftWhyOff = "";
    int _ftStuckSeen;
    bool _ftStuckPending;
    /// <summary>Hide cells whose walk got stuck (M1 fix pass): never chosen again this match.</summary>
    readonly List<V3> _ftBad = [];
    /// <summary>Each weapon's fireteam preference by weapon index (M1 fix pass: computed once, not per teammate per tick).</summary>
    readonly Dictionary<int, float> _ftWeaponPref = new();

    sealed class FtMotion { public double SlowSince = double.NaN, FastSince = double.NaN; }
    readonly Dictionary<int, FtMotion> _ftMotion = new();
    /// <summary>The first primary each teammate was last seen holding (the slim snapshot shows only the weapon in hand), forgotten at its death.</summary>
    readonly Dictionary<int, int> _ftPrimary = new();

    // ---- gate measurements (the "fireteam:" line) ----
    double _ftLogAt = double.NegativeInfinity, _ftSampleAt = double.NegativeInfinity, _ftSpreadAt = double.NegativeInfinity;
    double _sEngaged, _sPaired, _sCover, _sMover, _sOverwatch, _sBound, _sSolo, _sActive;
    double _sVisBuddy, _sBothBuddy, _sVisNear, _sBothNear;
    int _sNoCell, _sNoBound, _sSearches, _sStepCount, _sCoverPushEnds, _sStuckCells;
    double _sSearchMs, _sSearchMax, _sStepUs, _sStepMax;
    readonly List<double> _sSearchList = [];
    readonly int[] _sSpread = new int[61];
    int _sSpreadSamples, _sNear3;
    int _ftEventsLogged;

    static float FlatSpeed(PlayerState s) => MathF.Sqrt(s.Velocity.X * s.Velocity.X + s.Velocity.Y * s.Velocity.Y);

    /// <summary>The fireteam layer applies to this bot now (see the class for when it is off). Reads the graph and the map plan (both start their builds as other code does).</summary>
    bool FireteamsOn(PlayerState me)
    {
        if (BotNoFireteams || !ReferenceEquals(_strategy, ClassicBotStrategy.Instance) || SeizeGround || BotGoal is not null || BotRoute is not null || _botMelee) { _ftWhyOff = "switched off"; return false; }
        if (_config is null || _client.Collision is null || me.Team == Team.None || !_client.MapName.StartsWith("mp_", StringComparison.OrdinalIgnoreCase)) { _ftWhyOff = "not a Classic map"; return false; }
        if (Nav is null) { _ftWhyOff = "no graph yet"; return false; }
        _ = Plan;
        if (_navCurrent is not { PlanDone: true }) { _ftWhyOff = "no map plan yet"; return false; }
        return true;
    }

    // ---- the strategy's calls (ClassicBotStrategy) ----

    /// <summary>
    /// Per bot tick after the Musou hook, the retreat and Seize Ground (<see cref="ClassicBotStrategy.BeforeFight"/>): the measurements, then (unless switched off) the pair,
    /// the roles and the bound cycle. <paramref name="retreating"/>: the strategy's input ahead of the fight was taken (the retreat).
    /// </summary>
    internal void FireteamStep(PlayerState me, bool retreating)
    {
        bool wasActive = _ftActive;
        _ftActive = false;
        if (!ReferenceEquals(_strategy, ClassicBotStrategy.Instance) || _config is null || _client.Collision is null || !_client.MapName.StartsWith("mp_", StringComparison.OrdinalIgnoreCase)) return;
        double now = _connectedFor;
        long observed = System.Diagnostics.Stopwatch.GetTimestamp();
        FtObserve(me, now);
        double obsUs = System.Diagnostics.Stopwatch.GetElapsedTime(observed).TotalMilliseconds * 1000.0;
        _sObserveUs += obsUs; _sObserveN++; _sObserveMax = Math.Max(_sObserveMax, obsUs);
        if (BotNoFireteams) { FtLog(me, now, "off"); return; }
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        // M1 fix pass: a walk the layer drove that got stuck since the last tick (the nav agent's count rose under a fireteam goal) marks its cell as bad.
        if (_navAgent is { } agent)
        {
            if (agent.StuckCount < _ftStuckSeen) _ftStuckSeen = agent.StuckCount;
            if (agent.StuckCount > _ftStuckSeen)
            {
                _ftStuckSeen = agent.StuckCount;
                if (wasActive && (_navPurpose.StartsWith("fireteam ", StringComparison.Ordinal) || _navPurpose == "back to post")) _ftStuckPending = true;
            }
        }
        // M1 fix pass (CPU): the decision runs every FtDecideEvery s; between decisions the last one stands (an active layer decides at once on a retreat, a death or a stuck walk).
        bool urgent = _ftStuckPending || (wasActive && (retreating || !me.Alive));
        if (!urgent && !double.IsNaN(_ftStepAt) && now - _ftStepAt < FtDecideEvery) _ftActive = wasActive && _ftGoal != FtGoal.None;
        else
        {
            double dt = double.IsNaN(_ftStepAt) ? 0.0 : Math.Clamp(now - _ftStepAt, 0.0, 0.5);
            _ftStepAt = now;
            FtDecideTimed(me, now, dt, retreating);
        }
        double us = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds * 1000.0;
        _sStepUs += us; _sStepCount++; _sStepMax = Math.Max(_sStepMax, us);
        FtLog(me, now, "on");
    }

    /// <summary>The bot fights <paramref name="target"/> this tick (it sees it): the no-sight clock of the heavy displacement restarts.</summary>
    internal void FireteamNoteFight(PlayerState me, PlayerState target)
    {
        if (BotNoFireteams) return;
        _ftLastSight = _connectedFor;
    }

    /// <summary>A temporary post at the peek or bound cell while the layer drives the bot (the fight layer then rolls and advances no more), else null.</summary>
    internal BotPost? FireteamPost(PlayerState me)
    {
        if (!_ftActive) return null;
        if (_ftPost is { } p && p.Spot == _ftSpot) return p;
        return _ftPost = new BotPost($"fireteam {_ftGoal.ToString().ToLowerInvariant()}", _ftSpot, _ftFace);
    }

    /// <summary>While fighting in Overwatch: the peek cell to step back onto (the fire cell beyond <see cref="FtFireStray"/> m, the hide cell beyond <see cref="FtHideArrive"/> m), else null.</summary>
    internal V3? FireteamPostReturn(PlayerState me)
    {
        if (!_ftActive || _ftGoal is not (FtGoal.Fire or FtGoal.Hide)) return null;
        float limit = _ftGoal == FtGoal.Fire ? FtFireStray : FtHideArrive;
        return Flat(me.Position, _ftSpot) > limit || MathF.Abs(me.Position.Z - _ftSpot.Z) > 2f ? _ftSpot : null;
    }

    /// <summary>
    /// M1 fix pass: while fighting in Overwatch on its peek cell (within the step-back limits of <see cref="FireteamPostReturn"/>), the bot stands set instead of strafing
    /// (owner gate "both moving under 15 %": the strafe at the fire cell counted as moving).
    /// </summary>
    internal bool FireteamHoldStill(PlayerState me) => _ftActive && _ftGoal is (FtGoal.Fire or FtGoal.Hide) && FireteamPostReturn(me) is null;

    /// <summary>While fighting in a bound: the bound cell (the bot walks there firing), else null.</summary>
    internal V3? FireteamFightGoal(PlayerState me, PlayerState target, float horizontal) =>
        _ftActive && _ftGoal == FtGoal.Bound && horizontal > BotFireteam.YieldRange ? _ftSpot : null;

    /// <summary>Nothing in sight while the layer drives the bot: walk to the bound or peek cell, or hold the peek cell facing the covered enemy; null when the layer stands aside.</summary>
    internal PlayerInput? FireteamIdle(PlayerState me, uint tick)
    {
        if (!_ftActive || !me.Alive) return null;
        float d = Flat(me.Position, _ftSpot);
        bool there = d <= (_ftGoal == FtGoal.Hide ? FtHideArrive : FtArrive) && MathF.Abs(me.Position.Z - _ftSpot.Z) <= 2f;
        if (_ftGoal == FtGoal.Bound || !there)
        {
            string purpose = _ftGoal switch { FtGoal.Bound => "fireteam bound", FtGoal.Fire => "fireteam fire cell", _ => "fireteam hide cell" };
            _botNote = $"{purpose} {d:F0} m ({_ftRole.ToString().ToLowerInvariant()}{(_ftBuddy >= 0 ? $" with P{_ftBuddy}" : "")})";
            var (to, speed, _, dropAhead) = BotSteer(me, _ftSpot, purpose);
            if (to.LengthSquared() < 1e-6f) return new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f);
            _yaw = MathF.Atan2(-to.X, to.Y);
            _pitch = 0f;
            float remaining = _navAgent is { Path: not null } agent ? agent.Remaining : d;
            bool sprint = _ftGoal == FtGoal.Bound && remaining > FtBoundSprint && !dropAhead && _navAgent is not { OnJumpLink: true };
            return BotMoveInput(tick, to * speed, (sprint ? InputButtons.Sprint : InputButtons.None) | _navJump);
        }
        _yaw = MathF.Atan2(-(_ftFace.X - me.Position.X), _ftFace.Y - me.Position.Y);
        _pitch = 0f;
        _botNote = $"fireteam overwatch ({(_ftGoal == FtGoal.Fire ? "peeking" : "hidden")}; {_ftRole.ToString().ToLowerInvariant()}{(_ftBuddy >= 0 ? $" with P{_ftBuddy}" : "")})";
        return new PlayerInput(tick, 0f, 0f, _yaw, InputButtons.None, 0f);
    }

    // ---- the decision ----

    void FtLogEvent(string text)
    {
        if (_ftEventsLogged++ < 400) GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} fireteam {text}");
    }

    /// <summary>Ends an engagement: Idle, no cells, a pending search dropped (its key forgotten; the job finishes unread, so a later engagement never takes a stale cell).</summary>
    void FtDisengage(string why)
    {
        if (_ft is { Now: not BotBound.State.Idle }) FtLogEvent($"stands aside ({why})");
        if (_ftTask is { } pending) { ForgetJob(pending); _ftTask = null; }
        _ftStuckPending = false;   // a stuck walk seen while the layer stands aside marks nothing
        _ft?.Disengage();
        _ftCell = null; _ftBoundCell = null; _ftGoal = FtGoal.None;
        _ftBothSetSince = double.NaN;
    }

    /// <summary>The side's cover cells (built once per side and map on the thread pool, shared by the process's brains); null until built.</summary>
    BotCoverMap? FtCoverMap(Team team, NavGraph graph, CollisionWorld world)
    {
        if (_ftMapGeneration != _navGeneration || _ftMapTeam != team) { _ftMapGeneration = _navGeneration; _ftMapTeam = team; _ftMap = null; _ftMapTask = null; _ftMapFailed = false; }
        if (_ftMap is not null || _ftMapFailed) return _ftMap;
        if (_ftMapTask is null)
        {
            var cancel = _navCancel.Token;
            _ftMapTask = MapJob($"fireteam cover {team}", () => BotCoverMap.Build(graph, world, cancel), cancel);
        }
        if (_ftMapTask.IsCompleted)
        {
            if (_ftMapTask.IsCompletedSuccessfully)
            {
                _ftMap = _ftMapTask.Result;
                GD.Print($"t {_connectedFor:F1} s: id {_client.PlayerId} fireteam cover map ({team}): {_ftMap.Cells.Count} cells in {_ftMap.BuildMilliseconds:F0} ms");
            }
            else { _ftMapFailed = true; GD.PrintErr($"fireteam cover map failed: {_ftMapTask.Exception?.GetBaseException().Message}"); }
            _ftMapTask = null;
        }
        return _ftMap;
    }

    /// <summary>The side's living players as the fireteam rules see them, this bot first (class tier, first primary's weapon preference, post holders excluded).</summary>
    List<BotFireteam.Member> FtTeam(PlayerState me, BotMapPlan? plan)
    {
        var c = _config!;
        var players = new List<PlayerState> { me };
        foreach (var o in _lastOthers) if (o.Alive && o.Team == me.Team && o.PlayerId > 0 && o.PlayerId != me.PlayerId) players.Add(o);
        string Role(PlayerState s) => Loadouts.ClassOf(c, s.Class)?.Role ?? "";
        // Posts (Annihilation: only with --bot-recent-ai today): their holders are left out of pairing, by the same duty rule every bot computes.
        bool posts = !BotNoPosts && BotRecentAi && plan is { Posts.Count: > 0 };
        var roles = posts ? players.Select(s => (s.PlayerId, Role(s))).ToList() : null;
        var team = new List<BotFireteam.Member>(players.Count);
        foreach (var s in players)
        {
            bool self = s.PlayerId == me.PlayerId;
            int primary = self ? Loadouts.WeaponIndex(c, s, WeaponSlot.Ranged) : _ftPrimary.TryGetValue(s.PlayerId, out int seen) ? Loadouts.WeaponIndex(c, s with { Primary = seen }, WeaponSlot.Ranged) : -1;
            float weapon = BotFireteam.NeutralWeapon;
            if (primary >= 0 && primary < c.Weapons.Count && !_ftWeaponPref.TryGetValue(primary, out weapon))
                _ftWeaponPref[primary] = weapon = BotFireteam.WeaponPreference(c, c.Weapons[primary].Name);
            bool excluded = posts && plan!.Posts.ContainsKey(BotPosts.DutyOf(s.PlayerId, roles!));
            team.Add(new BotFireteam.Member(s.PlayerId, s.Position, BotFireteam.Tier(Role(s)), weapon, excluded));
        }
        return team;
    }

    /// <summary>Whether <paramref name="p"/> is within <see cref="FtBadRadius"/> m (and 2 m of height) of a cell whose walk got this bot stuck (M1 fix pass).</summary>
    bool FtBadCell(V3 p) => _ftBad.Exists(b => Flat(b, p) <= FtBadRadius && MathF.Abs(b.Z - p.Z) <= 2f);

    bool FtSet(int id, double now) => _ftMotion.TryGetValue(id, out var m) && !double.IsNaN(m.SlowSince) && now - m.SlowSince >= BotFireteam.SetTime;
    bool FtMovingFor(int id, double now, double seconds) => _ftMotion.TryGetValue(id, out var m) && !double.IsNaN(m.FastSince) && now - m.FastSince >= seconds;

    void FtDecide(PlayerState me, double now, double dt, bool retreating)
    {
        if (_botLife != _ftLife) { _ftLife = _botLife; _ftBuddy = -1; FtDisengage("new life"); }
        if (!me.Alive || !FireteamsOn(me)) { FtDisengage(_ftWhyOff); _ftRole = BotFireteam.Role.None; return; }
        var c = _config!; var world = _client.Collision!; var graph = _nav!;
        var plan = Plan;
        string role = Loadouts.ClassOf(c, me.Class)?.Role ?? "";
        var profile = BotProfiles.For(_botPreset?.Preset.Key, role);

        // The pair and the roles.
        var team = FtTeam(me, plan);
        var self = team[0];
        _ftBuddy = self.Excluded ? -1 : BotFireteam.Buddy(me.PlayerId, team, _ftBuddy);
        int buddyIndex = _ftBuddy < 0 ? -1 : team.FindIndex(m => m.Id == _ftBuddy);
        if (buddyIndex < 0) _ftBuddy = -1;
        FtPhase(FtPhaseTeam);

        // Enemies outside their spawn room and no-loiter zone; the nearest within the engage range is the one the bot covers or bounds on.
        PlayerState? nearest = null; float nearestD = float.MaxValue;
        bool yield = false;
        var enemies = new List<V3>();
        V3 mid = buddyIndex >= 0 ? (me.Position + team[buddyIndex].Position) * 0.5f : me.Position;
        PlayerState? focus = null; float focusD = float.MaxValue;
        foreach (var o in _lastOthers)
        {
            if (!o.Alive || !World.Hostile(me.Team, o.Team)) continue;
            float d = Flat(o.Position, me.Position);
            if (d <= BotFireteam.YieldRange && MathF.Abs(o.Position.Z - me.Position.Z) <= 3f) yield = true;
            if (InEnemyRoom(me, o) || InEnemyZone(me, o)) continue;
            enemies.Add(o.Position);
            if (d < nearestD) { nearestD = d; nearest = o; }
            float fd = Flat(o.Position, mid);
            if (fd < focusD) { focusD = fd; focus = o; }
        }
        bool engaged = nearest is not null && nearestD <= BotFireteam.EngageRange;

        if (buddyIndex >= 0)
        {
            _ftMover = BotFireteam.DesignatedMover(self, team[buddyIndex], focus?.Position);
            _ftRole = _ftMover ? BotFireteam.Role.Mover : BotFireteam.Role.Cover;
        }
        else { _ftRole = self.Excluded ? BotFireteam.Role.None : BotFireteam.Role.Solo; _ftMover = profile.Job != BotPairJob.Cover; }

        // Measurements of the roles (engaged and alive).
        if (engaged)
        {
            _sEngaged += dt;
            if (buddyIndex >= 0)
            {
                _sPaired += dt;
                if (_ftMover) _sMover += dt; else _sCover += dt;
                if (_ft?.Now == BotBound.State.Bound) _sBound += dt; else if (_ft?.Now == BotBound.State.Overwatch) _sOverwatch += dt;
            }
            else if (_ftRole == BotFireteam.Role.Solo) _sSolo += dt;
        }

        bool pushing = _botPush is { Active: true };
        // Plan "A heavy in Overwatch with a buddy does not roll pushes": a push the heavy cover partner started ends at once.
        if (pushing && engaged && buddyIndex >= 0 && !_ftMover && self.Tier == BotFireteam.HeavyTier)
        {
            _botPush!.End(now, "fireteam cover partner");
            _sCoverPushEnds++;
            FtLogEvent($"ends the push: heavy cover partner of P{_ftBuddy}");
            pushing = false;
        }
        FtPhase(FtPhaseEnemies);
        var map = FtCoverMap(me.Team, graph, world);
        FtPhase(FtPhaseMap);
        string? aside = !engaged ? "no enemy within range" : retreating ? "retreating" : pushing ? "pushing" : self.Excluded ? "on a post" : map is null ? "no cover map yet" : null;
        if (aside is not null) { FtDisengage(aside); return; }

        _ft ??= new BotBound(Math.Max(_client.PlayerId, 0) * 7727 + 11);
        if (_ft.Now == BotBound.State.Idle) { _ft.Engage(now); FtLogEvent($"engages P{nearest!.Value.PlayerId} at {nearestD:F0} m: {_ftRole.ToString().ToLowerInvariant()}{(buddyIndex >= 0 ? $" with P{_ftBuddy}" : "")} ({profile.Key})"); }
        var threat = nearest!.Value;
        // The threats' eyes, built only when a search or a hidden check needs them (M1 fix pass: the CPU budget).
        List<V3>? eyesCache = null;
        List<V3> Eyes()
        {
            if (eyesCache is not null) return eyesCache;
            eyesCache = RetreatThreats(me).Select(o => o.Position + new V3(0, 0, c.EyeHeight)).ToList();
            if (eyesCache.Count == 0) eyesCache.Add(threat.Position + new V3(0, 0, c.EyeHeight));
            return eyesCache;
        }

        // M1 fix pass: a stuck walk to a cell marks it bad (never chosen again this match); Overwatch drops the cell and searches anew, a bound ends ("stuck").
        bool stuckNow = _ftStuckPending;
        _ftStuckPending = false;
        if (stuckNow)
        {
            var badCell = _ft.Now == BotBound.State.Bound ? _ftBoundCell?.Hide : _ftCell?.Hide;
            if (badCell is { } bc)
            {
                if (_ftBad.Count >= FtBadMax) _ftBad.RemoveAt(0);
                _ftBad.Add(bc);
                _sStuckCells++;
                FtLogEvent($"stuck on the way to the cell at {bc.X:F0},{bc.Y:F0},{bc.Z:F0}: never chosen again ({_ftBad.Count} bad)");
                if (_ft.Now == BotBound.State.Overwatch) _ftCell = null;
            }
        }

        // A search that landed.
        if (_ftTask is { IsCompleted: true } task)
        {
            _ftTask = null; ForgetJob(task);
            if (task.IsCompletedSuccessfully)
            {
                var (pick, ms) = task.Result;
                if (pick is not null && Flat(pick.Hide, me.Position) > BotCoverPick.SearchRadius + 10f) pick = null;   // planned from where the bot no longer is
                if (pick is not null && FtBadCell(pick.Hide)) pick = null;   // planned before its cell got a bot stuck
                _sSearches++; _sSearchMs += ms; _sSearchMax = Math.Max(_sSearchMax, ms);
                if (_sSearchList.Count < 4000) _sSearchList.Add(ms);
                if (_ftTaskPurpose == BotCoverPick.Purpose.Overwatch)
                {
                    if (pick is not null) { _ftCell = pick; _ftCellThreat = _ftTaskThreat; }
                    else { _sNoCell++; _ftNoCellUntil = now + FtRetry; }
                }
                else if (pick is not null && _ft.Now == BotBound.State.Overwatch)
                {
                    _ft.StartBound(now, _ftTaskWhy);
                    _ftBoundCell = pick;
                    FtLogEvent($"bound #{_ft.Bounds} ({_ftTaskWhy}) to {pick.Hide.X:F0},{pick.Hide.Y:F0},{pick.Hide.Z:F0}, {Flat(pick.Hide, me.Position):F0} m; {_ftRole.ToString().ToLowerInvariant()}{(buddyIndex >= 0 ? $" with P{_ftBuddy}" : "")}");
                }
                else if (pick is null) { _sNoBound++; _ftNoBoundUntil = now + FtRetry; }
            }
        }

        FtPhase(FtPhaseLand);
        var teammates = new List<V3>();
        foreach (var m in team) if (m.Id != me.PlayerId && FtSet(m.Id, now)) teammates.Add(m.Position);
        void SearchFor(BotCoverPick.Purpose purpose, string why)
        {
            if (_ftTask is not null || now - _ftSearchAt < FtSearchEvery) return;
            if (purpose == BotCoverPick.Purpose.Overwatch && now < _ftNoCellUntil) return;
            _ftSearchAt = now; _ftTaskPurpose = purpose; _ftTaskWhy = why; _ftTaskThreat = threat.Position;
            // The enemy's no-loiter zone and (M1 fix pass) the cells whose walk got a bot stuck; the bad list is copied (the search runs on the thread pool).
            var bad = _ftBad.ToArray();
            Func<V3, bool>? zone = plan is null ? null : plan.InNoLoiterZone;
            Func<V3, bool>? excluded = bad.Length == 0 ? zone : p => zone?.Invoke(p) == true || Array.Exists(bad, b => Flat(b, p) <= FtBadRadius && MathF.Abs(b.Z - p.Z) <= 2f);
            var request = new BotCoverPick.Request(me.Position, threat.Position, Eyes(), enemies, teammates, purpose, profile.BandMin, profile.BandMax, c.EyeHeight, excluded);
            var cancel = _navCancel.Token;
            var cover = map!;
            _ftTask = Search($"fireteam {++_ftJobs}", () =>
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var pick = BotCoverPick.Find(cover, graph, world, request, cancel);
                return (pick, System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds);
            }, cancel);
        }

        bool meSet = FtSet(me.PlayerId, now), buddySet = buddyIndex >= 0 && FtSet(_ftBuddy, now);
        if (meSet && buddySet) { if (double.IsNaN(_ftBothSetSince)) _ftBothSetSince = now; }
        else _ftBothSetSince = double.NaN;

        if (_ft.Now == BotBound.State.Bound && _ftBoundCell is { } bound)
        {
            bool arrived = Flat(me.Position, bound.Hide) <= FtArrive && MathF.Abs(me.Position.Z - bound.Hide.Z) <= 2f;
            bool seen = false;
            if (!arrived && !stuckNow && now - _ftCheckAt >= FtCheckEvery * 0.5) { _ftCheckAt = now; seen = !BotCover.Hidden(world, Eyes(), bound.Hide); }
            bool yieldToBuddy = buddyIndex >= 0 && !_ftMover && FtMovingFor(_ftBuddy, now, BotBound.YieldAfter);
            if (_ft.StepBound(now, arrived, seen, yieldToBuddy, stuck: stuckNow) is { } end)
            {
                FtLogEvent($"bound #{_ft.Bounds} ends: {end} ({Flat(me.Position, bound.Hide):F0} m from the cell)");
                _ftCell = end == "arrived" ? bound : null;
                _ftCellThreat = threat.Position;
                _ftBoundCell = null;
                _ftCheckAt = now;
            }
            else { _ftGoal = FtGoal.Bound; _ftSpot = bound.Hide; }
        }
        else if (_ft.Now == BotBound.State.Bound) _ft.StepBound(now, true, false, false);   // a bound without its cell (cannot happen): back to Overwatch
        FtPhase(FtPhaseBound);

        if (_ft.Now == BotBound.State.Overwatch)
        {
            if (_ftCell is null) SearchFor(BotCoverPick.Purpose.Overwatch, "cell");
            else if (now - _ftCheckAt >= FtCheckEvery)
            {
                _ftCheckAt = now;
                if (Flat(threat.Position, _ftCellThreat) > FtThreatMoved || !BotCover.Hidden(world, Eyes(), _ftCell.Hide)) SearchFor(BotCoverPick.Purpose.Overwatch, "recheck");
            }
            // M1 fix pass: while the buddy is on the move the bot holds its peek cell (no step between the fire and hide cells, so both are never moving at once), except
            // that a hit still sends it into cover.
            bool buddyMoving = buddyIndex >= 0 && FtMovingFor(_ftBuddy, now, 0.2) && _ftGoal is (FtGoal.Fire or FtGoal.Hide);
            bool hit = me.SinceDamage < 0.3f;
            bool hideEarly = me.ReloadLeft > 0f || me.Overheated || hit;
            bool firing = buddyMoving && !(hit && _ftGoal == FtGoal.Fire) ? _ftGoal == FtGoal.Fire : _ft.Peek(now, hideEarly, profile.PeekFire, profile.PeekHide);
            if (_ftCell is { } cell)
            {
                bool sameKey = buddyIndex >= 0 && BotFireteam.SameKey(self, team[buddyIndex]);
                bool displace = buddyIndex >= 0
                    ? !_ftMover && !sameKey && BotFireteam.ShouldDisplace(me.Position, team[buddyIndex].Position, focus?.Position, now - _ftLastSight)
                    : _ftRole == BotFireteam.Role.Solo && profile.Job == BotPairJob.Cover && now - _ftLastSight >= BotFireteam.DisplaceNoSight;
                var facts = new BotBound.Facts(_ftRole, _ftMover, buddySet, double.IsNaN(_ftBothSetSince) ? 0.0 : now - _ftBothSetSince,
                    buddyIndex >= 0 && !BotFireteam.CoversFirst(self, team[buddyIndex]), displace, _ftRole == BotFireteam.Role.Solo && _ftMover, profile.PeekFire, profile.Patience,
                    HoldWhileTarget: profile.HoldWhileTarget, TargetInSight: now - _ftLastSight < FtSightFresh, HeardApproach: FtHeardApproach(me));
                if (now >= _ftNoBoundUntil && _ft.WantsBound(now, facts, out string why)) SearchFor(BotCoverPick.Purpose.Bound, why);
                _ftGoal = firing ? FtGoal.Fire : FtGoal.Hide;
                _ftSpot = firing ? cell.Fire : cell.Hide;
            }
            else _ftGoal = FtGoal.None;
        }
        _ftFace = threat.Position;
        _ftActive = _ftGoal != FtGoal.None && !yield;
        if (_ftActive) _sActive += dt;
        FtPhase(FtPhaseWatch);
    }

    // ---- per-phase CPU breakdown (bot tactics M1, lead 44 ruling 2026-12-03: measure before tuning) ----

    const int FtPhaseTeam = 0, FtPhaseEnemies = 1, FtPhaseMap = 2, FtPhaseLand = 3, FtPhaseBound = 4, FtPhaseWatch = 5, FtPhaseCount = 6;
    static readonly string[] FtPhaseNames = ["team", "enemies", "map", "land", "bound", "watch"];
    /// <summary>A decision slower than this (us) logs its phases and the GC collections during it (at most <see cref="FtSpikeLogs"/> lines).</summary>
    const double FtSpikeUs = 2000;
    const int FtSpikeLogs = 40;
    readonly double[] _sPhaseUs = new double[FtPhaseCount], _sPhaseMax = new double[FtPhaseCount], _ftCallPhase = new double[FtPhaseCount];
    double _sObserveUs, _sObserveMax, _sDecideUs, _sDecideMax;
    int _sObserveN, _sDecideN, _sSpikes, _ftSpikesLogged;
    long _ftPhaseAt;

    /// <summary>Closes phase <paramref name="phase"/> of the current decision: the time since the last mark goes to its totals.</summary>
    void FtPhase(int phase)
    {
        long t = System.Diagnostics.Stopwatch.GetTimestamp();
        double us = (t - _ftPhaseAt) * 1_000_000.0 / System.Diagnostics.Stopwatch.Frequency;
        _ftPhaseAt = t;
        _sPhaseUs[phase] += us; _ftCallPhase[phase] += us;
        if (us > _sPhaseMax[phase]) _sPhaseMax[phase] = us;
    }

    /// <summary>One decision, timed: its total, and when it is a spike its phases and the GC collections it saw.</summary>
    void FtDecideTimed(PlayerState me, double now, double dt, bool retreating)
    {
        Array.Clear(_ftCallPhase);
        int gc0 = GC.CollectionCount(0), gc2 = GC.CollectionCount(2);
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        _ftPhaseAt = started;
        FtDecide(me, now, dt, retreating);
        double us = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds * 1000.0;
        _sDecideUs += us; _sDecideN++; _sDecideMax = Math.Max(_sDecideMax, us);
        if (us < FtSpikeUs) return;
        _sSpikes++;
        if (_ftSpikesLogged++ >= FtSpikeLogs) return;
        var parts = new System.Text.StringBuilder();
        for (int i = 0; i < FtPhaseCount; i++) parts.Append($" {FtPhaseNames[i]} {_ftCallPhase[i]:F0}");
        FtLogEvent($"slow decision {us:F0} us:{parts} us; gc0 +{GC.CollectionCount(0) - gc0} gc2 +{GC.CollectionCount(2) - gc2}");
    }

    /// <summary>The breakdown for the "fireteam:" line: decisions (count, mean, max), each phase's mean per decision and max, the observer's mean and max, the spikes.</summary>
    string FtPhaseText()
    {
        var b = new System.Text.StringBuilder();
        b.Append($"decide n {_sDecideN} mean {(_sDecideN > 0 ? _sDecideUs / _sDecideN : 0):F1} us max {_sDecideMax:F0} us spikes {_sSpikes};");
        for (int i = 0; i < FtPhaseCount; i++) b.Append($" {FtPhaseNames[i]} {(_sDecideN > 0 ? _sPhaseUs[i] / _sDecideN : 0):F1}/{_sPhaseMax[i]:F0}");
        b.Append($"; observe mean {(_sObserveN > 0 ? _sObserveUs / _sObserveN : 0):F1} us max {_sObserveMax:F0} us");
        return b.ToString();
    }

    // ---- measurements (both modes; reading only) ----

    /// <summary>
    /// Every tick: the teammates' motion (set or moving) and first primaries; every 0.2 s the both-moving sample (with the buddy, and with the nearest teammate within the buddy
    /// range, while an enemy within 60 m is in sight); every 0.5 s the nearest-teammate spread sample. Changes nothing the bot does.
    /// </summary>
    void FtObserve(PlayerState me, double now)
    {
        void Track(PlayerState s)
        {
            if (!s.Alive) { _ftMotion.Remove(s.PlayerId); return; }
            if (!_ftMotion.TryGetValue(s.PlayerId, out var m)) _ftMotion[s.PlayerId] = m = new FtMotion();
            if (FlatSpeed(s) < BotFireteam.SetSpeed) { if (double.IsNaN(m.SlowSince)) m.SlowSince = now; m.FastSince = double.NaN; }
            else { if (double.IsNaN(m.FastSince)) m.FastSince = now; m.SlowSince = double.NaN; }
        }
        Track(me);
        foreach (var o in _lastOthers)
        {
            if (o.Team != me.Team || o.PlayerId <= 0 || o.PlayerId == me.PlayerId) continue;
            Track(o);
            if (!o.Alive) _ftPrimary.Remove(o.PlayerId);
            else if (o.Slot == WeaponSlot.Ranged && o.Primary >= 0) _ftPrimary[o.PlayerId] = o.Primary;
        }
        if (!me.Alive || me.Team == Team.None) return;
        PlayerState? near = null; float nearD = float.MaxValue;
        foreach (var o in _lastOthers)
        {
            if (!o.Alive || o.Team != me.Team || o.PlayerId <= 0 || o.PlayerId == me.PlayerId) continue;
            float d = Flat(o.Position, me.Position);
            if (d < nearD) { nearD = d; near = o; }
        }
        if (now - _ftSpreadAt >= 0.5 && near is not null)
        {
            _ftSpreadAt = now;
            _sSpread[Math.Min((int)nearD, _sSpread.Length - 1)]++;
            _sSpreadSamples++;
            if (nearD < 3f) _sNear3++;
        }
        if (now - _ftSampleAt < 0.2) return;
        _ftSampleAt = now;
        bool visible = false;
        int looked = 0;
        foreach (var o in _lastOthers.Where(o => o.Alive && World.Hostile(me.Team, o.Team) && Flat(o.Position, me.Position) <= BotFireteam.EngageRange).OrderBy(o => V3.DistanceSquared(o.Position, me.Position)))
        {
            if (looked++ >= 3) break;
            if (BotSees(me, o)) { visible = true; break; }
        }
        if (!visible) return;
        bool meMoving = FlatSpeed(me) > BotFireteam.SetSpeed;
        if (near is { } n && nearD <= BotFireteam.BuddyRange)
        {
            _sVisNear += 0.2;
            if (meMoving && FlatSpeed(n) > BotFireteam.SetSpeed) _sBothNear += 0.2;
        }
        if (_ftBuddy >= 0 && _lastOthers.FirstOrDefault(o => o.PlayerId == _ftBuddy) is { Alive: true } buddy && buddy.PlayerId == _ftBuddy)
        {
            _sVisBuddy += 0.2;
            if (meMoving && FlatSpeed(buddy) > BotFireteam.SetSpeed) _sBothBuddy += 0.2;
        }
    }

    /// <summary>The "fireteam:" line every <see cref="FireteamLogEvery"/> s (cumulative since the bot joined; the gates read each bot's last line).</summary>
    void FtLog(PlayerState me, double now, string mode)
    {
        if (now - _ftLogAt < FireteamLogEvery) return;
        _ftLogAt = now;
        var c = _config!;
        string role = Loadouts.ClassOf(c, me.Class)?.Role ?? "";
        var profile = BotProfiles.For(_botPreset?.Preset.Key, role);
        double p50 = Percentile(_sSpread, _sSpreadSamples, 0.5);
        double p95 = 0;
        if (_sSearchList.Count > 0) { var sorted = _sSearchList.OrderBy(x => x).ToList(); p95 = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.95))]; }
        var b = _ft;
        int special = (b?.Deadlocks ?? 0) + (b?.Displacements ?? 0) + (b?.Patiences ?? 0);
        GD.Print($"t {now:F1} s: id {_client.PlayerId} fireteam: {mode} tier {BotFireteam.Tier(role)} key {_botPreset?.Preset.Key ?? "-"} profile {profile.Key} job {profile.Job.ToString().ToLowerInvariant()}; "
            + $"role {_ftRole.ToString().ToLowerInvariant()} buddy {(_ftBuddy >= 0 ? $"P{_ftBuddy}" : "none")} state {(b?.Now.ToString().ToLowerInvariant() ?? "idle")}{(mode == "on" && _ftRole == BotFireteam.Role.None ? $" ({_ftWhyOff})" : "")}; "
            + $"engaged {_sEngaged:F1} s active {_sActive:F1} s paired {_sPaired:F1} s cover {_sCover:F1} s mover {_sMover:F1} s overwatch {_sOverwatch:F1} s bound {_sBound:F1} s solo {_sSolo:F1} s; "
            + $"both-moving buddy {_sBothBuddy:F1}/{_sVisBuddy:F1} s nearest {_sBothNear:F1}/{_sVisNear:F1} s; "
            + $"bounds {b?.Bounds ?? 0} (turn/solo {(b?.Bounds ?? 0) - special} deadlock {b?.Deadlocks ?? 0} displace {b?.Displacements ?? 0} patience {b?.Patiences ?? 0}; arrived {b?.Arrivals ?? 0} timeout {b?.Timeouts ?? 0} seen {b?.Seen ?? 0} yield {b?.Yields ?? 0} stuck {b?.Stucks ?? 0}) stuck-cells {_sStuckCells} "
            + $"no-cell {_sNoCell} no-bound {_sNoBound} push-ends {_sCoverPushEnds}; "
            + $"searches {_sSearches} mean {(_sSearches > 0 ? _sSearchMs / _sSearches : 0):F1} ms p95 {p95:F1} ms max {_sSearchMax:F1} ms; step mean {(_sStepCount > 0 ? _sStepUs / _sStepCount : 0):F1} us max {_sStepMax:F0} us n {_sStepCount}; "
            + $"phases {FtPhaseText()}; "
            + $"spread n {_sSpreadSamples} p50 {p50:F1} m near3 {_sNear3}; hist {string.Join(",", _sSpread)}");
    }

    /// <summary>The <paramref name="q"/> quantile of a 1 m histogram (bucket i: i to i+1 m; the last: beyond), as the bucket's middle; 0 without samples.</summary>
    internal static double Percentile(int[] histogram, int samples, double q)
    {
        if (samples <= 0) return 0;
        double want = q * samples, seen = 0;
        for (int i = 0; i < histogram.Length; i++) { seen += histogram[i]; if (seen >= want) return i + 0.5; }
        return histogram.Length;
    }
}
