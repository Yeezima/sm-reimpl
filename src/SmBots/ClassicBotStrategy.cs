using SmNet;
using SmSim;
using V3 = System.Numerics.Vector3;

namespace SmBots;

/// <summary>
/// The Classic PvP bots' strategy (test script, **ours**, not the original AI; <see cref="IBotStrategy"/>): the code that ran at these points of the client's
/// BotInput before the move, unchanged. Its parts are the brain's partial files Chase (the chase and map centre), BotRoam (lives, lanes, the idle cycle, via points),
/// BotHunt, BotPosts, BotPush, BotCover (the retreat), Seize and the route test aid in Nav. Stateless: the state is the brain's.
/// <para>
/// Bot tactics M1 (owner 2026-12-01, Classic fireteams; ClassicBotBrain.BotFireteam.cs) is dispatched from here only, so the Warfront retainers (which call the shared
/// <c>Classic*</c> methods directly) and Musou Mode's bot (returned before <see cref="BeforeFight"/>) never reach it. Each fireteam call does nothing and returns null when
/// the layer is off (<c>--bot-no-fireteams</c>, Seize Ground, a test-aid route, no graph); then every member is exactly the old pass-through.
/// </para>
/// </summary>
public sealed class ClassicBotStrategy : IBotStrategy
{
    public static readonly ClassicBotStrategy Instance = new();

    public void Begin(ClassicBotBrain brain, PlayerState me) => brain.ClassicBegin(me);
    /// <summary>The retreat and Seize Ground first (unchanged); then the fireteam state steps (after the Musou hook, as the plan requires, and knowing whether the bot retreats).</summary>
    public PlayerInput? BeforeFight(ClassicBotBrain brain, PlayerState me, uint tick, double phase)
    {
        var input = brain.ClassicBeforeFight(me, tick, phase);
        brain.FireteamStep(me, input is not null);
        return input;
    }
    public void NoteFight(ClassicBotBrain brain, PlayerState me, PlayerState target) { brain.ClassicNoteFight(); brain.FireteamNoteFight(me, target); }
    public PlayerInput? FightMove(ClassicBotBrain brain, PlayerState me, PlayerState target, uint tick, float horizontal) => brain.ClassicFightMove(me, target, tick, horizontal);
    public BotPost? Post(ClassicBotBrain brain, PlayerState me) => brain.ClassicPost(me) ?? brain.FireteamPost(me);
    public V3? PostReturn(ClassicBotBrain brain, PlayerState me) => brain.ClassicPostReturn(me) ?? brain.FireteamPostReturn(me);
    public V3? FightGoal(ClassicBotBrain brain, PlayerState me, PlayerState target, float horizontal) => brain.FireteamFightGoal(me, target, horizontal);
    public PlayerInput? Idle(ClassicBotBrain brain, PlayerState me, uint tick) => brain.FireteamIdle(me, tick) ?? brain.ClassicIdle(me, tick);
    public bool HoldStill(ClassicBotBrain brain, PlayerState me) => brain.FireteamHoldStill(me);
    public float FightStrafe(ClassicBotBrain brain, PlayerState me, float strafe, out float forward) => brain.FireteamStrafe(me, strafe, out forward);
}

public sealed partial class ClassicBotBrain
{
    // The Classic strategy's entry points (ClassicBotStrategy), in the order the old BotInput ran them.

    internal void ClassicBegin(PlayerState me)
    {
        BotTrackLife(me);   // 2026-11-07: lives for the lane legs and the idle cycle (ClassicBotBrain.BotRoam.cs)
        if (_client?.Match.Effective() == MatchState.Countdown) ForgetRouteStalls();   // bots A2: a new match forgets the routes avoided in the last one
        if (!SeizeGround) BotPushStep(me);   // 2026-11-08: the periodic melee push, Annihilation (ClassicBotBrain.BotPush.cs)
    }

    internal PlayerInput? ClassicBeforeFight(PlayerState me, uint tick, double phase)
    {
        // 2026-11-08: at low health, cover first, then back into the fight (Classic PvP, both modes; ClassicBotBrain.BotCover.cs).
        if (BotRetreatInput(me, tick) is { } retreatInput) return retreatInput;
        // Seize Ground (M16): go to a point not held, fight on the way and hold it (ClassicBotBrain.Seize.cs).
        if (BotSeizeInput(me, tick, phase) is { } seizeInput) { _botNote = _botSeizeNote; return seizeInput; }
        return null;
    }

    internal void ClassicNoteFight() => BotNoteFight();

    internal PlayerInput? ClassicFightMove(PlayerState me, PlayerState target, uint tick, float horizontal) => BotPushFightInput(me, target, tick, horizontal);

    internal BotPost? ClassicPost(PlayerState me) => BotPostOf(me);

    internal V3? ClassicPostReturn(PlayerState me) => BotPostReturn(me);

    internal PlayerInput? ClassicIdle(PlayerState me, uint tick)
    {
        // --bot-goal / --bot-route (test aid): walk the route instead of chasing (ClassicBotBrain.Nav.cs).
        if (BotRouteInput(me, tick) is { } routeInput) return routeInput;
        if (!(BotFireWalls && NearestLivingTarget(me) is null) && BotChaseInput(me, tick) is { } chaseInput) return chaseInput;   // --bot-fire-walls: stays in its room when alone
        return null;
    }
}
