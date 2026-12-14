using System.Numerics;
using SmServer;
using SmSim;
using Xunit.Abstractions;
using static SmNet.Tests.Extras.FirstShot.MoveFireKit;

namespace SmNet.Tests.Extras.FirstShot;

/// <summary>
/// Move fire (item 1b) review fixes (lead 43 rulings 2026-12-01): the client's own-shot ray agrees with the server's (I1), a trigger held through a move's end carries on as standing with Shift + W held
/// (I2), the pre-move origin only for a real camera ray (M1) checked at <c>World.Step</c> level for the charge, dash, tackle, sprint pull and flight (M4), and the collision, death and overheat cases (M5).
/// </summary>
public class MoveFireReviewTests(ITestOutputHelper output)
{
    /// <summary>Batch 4 (2026-12-05): these tests pin the 2026-12-01 move fire in the evades (a pistol fires in the roll, the heavy hop and the side hop), which Musou Mode and Warfront keep and
    /// <c>--old-move-fire-evades</c> restores in Classic; Classic's own rule since (no shot in those evades) is in <see cref="MoveFireNoEvadeShotTests"/>.</summary>
    static readonly SimConfig On = MoveFireKit.On1201;

    const float ViewYaw = 0.3f, ViewPitch = -0.05f;

    /// <summary>A synthetic camera 1 m right of, 1 m behind and 0.3 m above the eye of <paramref name="pre"/>, looking at a point 20 m along the input's view: the client's converged shot.</summary>
    static PlayerInput Converge(PlayerInput input, PlayerState pre, SimConfig c, out Vector3 start, out Vector3 ray)
    {
        var eye = Combat.EyePosition(pre, c);
        var view = Combat.AimDirection(input.Yaw, input.Pitch);
        var forward = Combat.AimDirection(input.Yaw, 0f);
        var right = new Vector3(forward.Y, -forward.X, 0f);
        var camera = eye + right - forward + new Vector3(0f, 0f, 0.3f);
        ray = Vector3.Normalize(eye + view * 20f - camera);
        start = camera + ray * MathF.Max(0f, Vector3.Dot(eye - camera, ray));
        return input.WithShot(start, ray, eye);
    }

    static float Angle(Vector3 a, Vector3 b) => MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f));

    // ---------------------------------------------------------------- I1: the client's own-shot ray is the server's

    [Theory]
    [InlineData(931, "move fire")]
    [InlineData(932, "move fire")]
    [InlineData(931, "old move fire")]
    public void The_clients_own_shot_ray_is_the_one_the_server_resolves_under_150ms_rtt_and_5pct_loss(int seed, string profile)
    {
        // The client's picture (NetworkView.SentShotRay): the input it sent as the wire carries it (SentInputRing: Protocol.Quantize of the sanitized input) and its predicted states after the tick
        // before and after the shot's tick, through MoveFire.ShotRay. The server: the ShotEvent's origin and direction. Converged shots (the client's camera ray from its predicted eye) fired while
        // dashing, tackling, flying, charging, rolling and sprinting.
        var config = (profile == "move fire" ? On : Item1) with { Weapons = [.. On.Weapons.Select(w => w with { Damage = 0f })], InputBufferWindow = 0.3f };
        var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
        var h = new Harness(link, seed, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
        int[] classes = [AssaultBolt, Tactical];
        for (int i = 0; i < classes.Length; i++) h.AddClient(nonce: (uint)(950 + i), options: new ClientOptions { RequestedClass = (byte)classes[i], SmoothInputLead = false });
        var sent = classes.Select(_ => new Dictionary<uint, PlayerInput>()).ToArray();
        var predicted = classes.Select(_ => new Dictionary<uint, PlayerState>()).ToArray();
        var truth = new Dictionary<uint, Dictionary<int, PlayerState>>();
        var shots = new Dictionary<(uint, int), ShotEvent>();
        var views = new Dictionary<(uint, int), IReadOnlyDictionary<int, PlayerState>>();   // barrel-shots-1213: the others as the shot saw them (the client's drawn players)
        var appliedInputs = new Dictionary<(uint, int), PlayerInput>();   // the server's applied inputs (its lag-compensation bound moves their view tick)
        h.Server.AppliedInputHookForTests = (player, applied) => appliedInputs[(applied.Tick, player)] = applied;
        PlayerInput Input(int i, uint t)
        {
            uint cycle = (t + (uint)i * 11) / 80, phase = (t + (uint)i * 11) % 80;
            var b = InputButtons.None;
            float my = 0f;
            if (phase == 1 && i == 1 && cycle % 2 == 0) b |= InputButtons.SlotPistol;
            if (phase == 1 && i == 1 && cycle % 2 == 1) b |= InputButtons.SlotPrimary;
            switch (cycle % 4)
            {
                case 0:   // the dash (Assault) or the roll (Tactical), fire through it
                    if (phase == 20) { b |= InputButtons.Jump; my = 1f; }
                    if (phase is > 20 and < 60 && phase % 3 == 0) b |= InputButtons.Fire;
                    break;
                case 1:   // the dash and its tackle (Assault) or a charge from a sprint (Tactical), fire through it
                    if (i == 0)
                    {
                        if (phase == 20) { b |= InputButtons.Jump; my = 1f; }
                        if (phase == 32) b |= InputButtons.Melee;
                    }
                    else
                    {
                        if (phase is >= 5 and < 40) { b |= InputButtons.Sprint; my = 1f; }
                        if (phase == 40) { b |= InputButtons.Sprint | InputButtons.MeleeHeavy; my = 1f; }
                    }
                    if (phase is > 33 and < 70 && phase % 3 == 0) b |= InputButtons.Fire;
                    break;
                case 2:   // a jump-pack flight (Assault) or a sprint with taps (Tactical: the sprint pull)
                    if (i == 0 && phase is >= 10 and < 23) b |= InputButtons.Jump;
                    if (i == 1 && phase is >= 5 and < 60) { b |= InputButtons.Sprint; my = 1f; }
                    if (phase is > 14 and < 60 && phase % 4 == 0) b |= InputButtons.Fire;
                    break;
                default:  // walking with taps
                    my = 1f;
                    if (phase % 5 == 0) b |= InputButtons.Fire;
                    break;
            }
            var input = new PlayerInput(t, 0f, my, ViewYaw + MathF.PI * i + 0.01f * phase, b, ViewPitch);
            var client = h.Clients[i];
            if (client.Status == ClientStatus.Connected && client.Predicted.Alive) input = Converge(input, client.Predicted, config, out _, out _);   // the client's Converged: from its predicted eye
            sent[i][t] = Protocol.Quantize(input.Sanitized());   // the client's SentInputRing
            return input;
        }
        uint lastTick = uint.MaxValue;
        h.Run(TimeSpan.FromSeconds(40), Input, () =>
        {
            for (int i = 0; i < classes.Length; i++)
                if (h.Clients[i].Status == ClientStatus.Connected) predicted[i][h.Clients[i].Tick] = h.Clients[i].Predicted;
            uint tick = h.Server.World.Tick;
            if (tick == lastTick) return;
            lastTick = tick;
            truth[tick] = new Dictionary<int, PlayerState>(h.Server.World.Players);
            foreach (var shot in h.Server.World.LastShots)
            {
                shots[(shot.Tick, shot.Shooter)] = shot;
                if (appliedInputs.TryGetValue((shot.Tick, shot.Shooter), out var applied))
                    views[(shot.Tick, shot.Shooter)] = new Dictionary<int, PlayerState>(h.Server.World.ShotView(applied));
            }
        });
        for (int i = 0; i < classes.Length; i++)
        {
            int id = h.Clients[i].PlayerId, compared = 0, moved = 0;
            float worstOrigin = 0f, worstAngle = 0f, worstOld = 0f;
            foreach (var ((tick, shooter), shot) in shots)
            {
                if (shooter != id || shot.End == shot.Origin) continue;
                if (!sent[i].TryGetValue(tick, out var input) || !predicted[i].TryGetValue(tick, out var after) || !predicted[i].TryGetValue(tick - 1, out var before)) continue;
                // Only ticks the client predicted right (the prediction test pins those at 0 mismatches): the picture is drawn from them.
                if (!truth.TryGetValue(tick, out var w1) || !w1.TryGetValue(id, out var real1) || real1 != after) continue;
                if (!truth.TryGetValue(tick - 1, out var w0) || !w0.TryGetValue(id, out var real0) || real0 != before) continue;
                // barrel-shots-1213: the aim point is the crosshair ray's first stop among the others too, so the picture passes the players the client draws (here: as the shot saw them).
                AimTargets? drawn = views.TryGetValue((tick, shooter), out var seen) ? (o, d, max) =>
                {
                    float? best = null;
                    foreach (var (other, p) in seen)
                        if (other != id && p.Alive && Combat.HitTest(o, d, p.Position, config.For(p.Class), max, p.Yaw) is { Zone: not HitZone.None } hit && hit.Distance <= max && (best is null || hit.Distance < best))
                            best = hit.Distance;
                    return best;
                } : null;
                var (origin, direction) = MoveFire.ShotRay(before, after, input, config, targets: drawn);
                worstOrigin = MathF.Max(worstOrigin, Vector3.Distance(origin, shot.Origin));
                worstAngle = MathF.Max(worstAngle, Angle(direction, shot.End - shot.Origin));
                // What the picture drew before the fix (the state after the tick only).
                var old = MoveFire.ShotRay(null, after, input, config);
                float oldMiss = Vector3.Distance(old.Origin, shot.Origin);
                worstOld = MathF.Max(worstOld, oldMiss);
                if (oldMiss > 0.05f) moved++;
                compared++;
            }
            output.WriteLine($"{profile} class {classes[i]}: {compared} shots compared, origin off by up to {worstOrigin * 100f:F3} cm, direction by {worstAngle * 1000f:F3} mrad; the after-state picture was off by up to {worstOld * 100f:F1} cm ({moved} shots over 5 cm)");
            Assert.True(compared >= 30, $"{profile} class {classes[i]}: only {compared} shots compared");
            Assert.True(worstOrigin < 1e-3f, $"origin {worstOrigin * 100f:F3} cm");
            Assert.True(worstAngle < 1e-3f, $"direction {worstAngle * 1000f:F3} mrad");
            if (profile == "move fire") Assert.True(moved >= 10, $"only {moved} shots on the move");
            else Assert.Equal(0, moved);   // --old-move-fire: the after-state ray is the server's
        }
    }

    // ---------------------------------------------------------------- M1 + M4: the pre-move origin at World.Step level, for a real camera ray only

    sealed record Scenario(string Name, int Cls, Func<int, (InputButtons B, float My)> Before, int Ticks, InputButtons Shot, float ShotMy, Func<PlayerState, bool> Check);

    static IEnumerable<Scenario> Scenarios() =>
    [
        new("charge", Tactical, k => k < 30 ? (S, 1f) : k == 30 ? (S | InputButtons.MeleeHeavy, 1f) : (N, 0f), 38, F, 0f, s => s.Rush == RushPhase.Rush),
        new("sprint pull", Tactical, k => (S, 1f), 30, S | F, 1f, s => s.Rush == RushPhase.None && s.EvadeTicks == 0),
        new("dash", AssaultBolt, k => (k == 0 ? J : N, k == 0 ? 1f : 0f), 10, F, 0f, s => s.EvadeTicks > 0),
        new("tackle", AssaultBolt, k => ((k == 0 ? J : N) | (k == 12 ? M : N), k == 0 ? 1f : 0f), 18, F, 0f, s => Rush.IsDash(s.Rush)),
        new("flight", AssaultBolt, k => (k < 13 ? J : N, 0f), 16, F, 0f, s => s.Jump != JumpPhase.None),
    ];

    /// <summary>Runs <paramref name="sc"/> in a World and fires its shot with <paramref name="shape"/> applied to the input; the state before and after the shot tick and the shot.</summary>
    static (PlayerState Pre, PlayerState After, ShotEvent Shot, PlayerInput Input) RunWorld(SimConfig c, Scenario sc, Func<PlayerInput, PlayerState, PlayerInput> shape, out Vector3 start)
    {
        var world = new World(c, null, [new SpawnPoint(Vector3.Zero, 0f)]);
        world.Spawn(1, sc.Cls);
        for (int k = 0; k < sc.Ticks; k++)
        {
            var (b, my) = sc.Before(k);
            var input = new PlayerInput((uint)(100 + k), 0f, my, ViewYaw, b, ViewPitch);
            world.Step(_ => input);
        }
        var pre = world.Players[1];
        var shotInput = shape(new PlayerInput((uint)(100 + sc.Ticks), 0f, sc.ShotMy, ViewYaw, sc.Shot, ViewPitch), pre);
        Converge(shotInput, pre, c, out start, out _);
        world.Step(_ => shotInput);
        var shots = world.LastShots;
        Assert.True(shots.Count == 1, $"{sc.Name}: {shots.Count} shots");
        return (pre, world.Players[1], shots[0], shotInput);
    }

    public static TheoryData<string> ScenarioNames() => [.. Scenarios().Select(s => s.Name)];

    [Theory]
    [MemberData(nameof(ScenarioNames))]
    public void A_world_shot_on_the_move_leaves_from_the_camera_rays_point_before_the_move_and_a_bots_from_the_eye_after_it(string name)
    {
        var sc = Scenarios().Single(s => s.Name == name);
        // The client's converged shot: the origin is the camera ray's point nearest the eye before the tick's move.
        var (pre, after, shot, sent) = RunWorld(On, sc, (input, p) => Converge(input, p, On, out _, out _), out var start);
        Assert.True(sc.Check(after) || sc.Check(pre), $"{name}: not in the state ({after.Rush}, {after.EvadeTicks}, {after.Jump})");
        float moved = Vector3.Distance(after.Position, pre.Position);
        Assert.True(moved > 0.05f, $"{name}: the body moved only {moved:F3} m on the shot tick, so the test shows nothing");
        // barrel-shots-1213: the shot leaves the muzzle of the body as it stood before the move (MoveFire.AimedFrom); who it hits is still decided along the camera ray from `start`.
        var from = MoveFire.AimedFrom(pre, after, sent, On);
        Assert.Equal(pre.Position, from.Position);
        var muzzle = BarrelShots.Muzzle(from, sent.Sanitized().Yaw, sent.Sanitized().Pitch, On)!.Value;
        output.WriteLine($"{name}: the body moved {moved:F3} m on the shot tick; the origin is {Vector3.Distance(shot.Origin, muzzle) * 100f:F3} cm from the pre-move muzzle (camera ray's point {start})");
        Assert.True(Vector3.Distance(shot.Origin, muzzle) < 1e-3f, $"{name}: origin {shot.Origin} against {muzzle}");
        Assert.True(Angle(shot.End - shot.Origin, MoveFire.ShotRay(pre, after, sent, On).Direction) < 1e-3f);   // the direction: the client's own-shot ray (prediction = server)
        // A Classic bot's aim error (direction offsets only, no origin offset): not a camera ray, the muzzle after the move as before move fire.
        var (_, botAfter, botShot, botSent) = RunWorld(On, sc, (input, p) => input with { ShotYawOffset = 0.01f, ShotPitchOffset = -0.005f }, out _);
        Assert.False(MoveFire.Converged(new PlayerInput(0, 0f, 0f, 0f, N) with { ShotYawOffset = 0.01f, ShotPitchOffset = -0.005f }));
        Assert.True(Vector3.Distance(botShot.Origin, BarrelShots.Muzzle(botAfter, botSent.Sanitized().Yaw, botSent.Sanitized().Pitch, On)!.Value) < 1e-4f, $"{name}: the bot's shot left from {botShot.Origin}, not the muzzle after the move");
        // An input with no shot offsets at all: the muzzle after the move.
        var (_, plainAfter, plainShot, plainSent) = RunWorld(On, sc, (input, p) => input, out _);
        Assert.True(Vector3.Distance(plainShot.Origin, BarrelShots.Muzzle(plainAfter, plainSent.Sanitized().Yaw, plainSent.Sanitized().Pitch, On)!.Value) < 1e-4f);
    }

    [Fact]
    public void Item_1_keeps_the_eye_after_the_move_for_a_converged_shot()
    {
        // --old-move-fire: the sprint pull and the flight fire under item 1 too; their converged shot leaves from the camera ray's point carried by the tick's move (the eye after the move).
        foreach (var sc in Scenarios().Where(s => s.Name is "sprint pull" or "flight"))
        {
            var (pre, after, shot, sent) = RunWorld(Item1, sc, (input, p) => Converge(input, p, Item1, out _, out _), out var start);
            var carried = BarrelShots.Muzzle(after, sent.Sanitized().Yaw, sent.Sanitized().Pitch, Item1)!.Value;   // barrel-shots-1213: the muzzle of the body after the move
            Assert.True(Vector3.Distance(shot.Origin, carried) < 1e-3f, $"{sc.Name}: {shot.Origin} against {carried}");
        }
    }

    // ---------------------------------------------------------------- I2: a trigger held through a move's end, Sprint held

    /// <summary>Shots (tick, stage) of a script; <paramref name="state"/> collects each tick's state.</summary>
    static List<(int Tick, int Stage)> Shots(SimConfig c, PlayerState s, int from, int to, Func<int, (InputButtons B, float My)> script, List<PlayerState>? state = null)
    {
        var shots = new List<(int, int)>();
        for (int k = from; k < to; k++)
        {
            var (b, my) = script(k);
            var e = Step(ref s, c, b, 0f, my, (uint)(k - from + 1));
            state?.Add(s);
            if (e.Fired) shots.Add((k, e.ShotStage));
        }
        return shots;
    }

    static int ExitTick(List<PlayerState> states, int from, Func<PlayerState, bool> inMove)
    {
        for (int k = 1; k < states.Count; k++) if (inMove(states[k - 1]) && !inMove(states[k])) return k + from;
        throw new InvalidOperationException("the move never ended");
    }

    [Theory]
    [InlineData("rush")]
    [InlineData("roll")]
    public void A_plasma_charge_carried_through_a_move_with_sprint_held_releases_after_it_as_standing(string move)
    {
        // TacticalPlasma, the pistol in hand, sprinting; a fresh press at -1 starts the charge (the sprint pull); the charge (or the roll: Space with the stick, which the stick then cuts) at 0;
        // Shift + W and the trigger held through the move's end; the trigger let go 6 ticks after the exit (Shift + W still held). The shots equal a standing body's hold of the same ticks.
        Func<PlayerState, bool> inMove = move == "rush" ? s => s.Rush != RushPhase.None : s => s.EvadeTicks > 0;
        InputButtons start = move == "rush" ? InputButtons.MeleeHeavy : J;
        var probe = new List<PlayerState>();
        Shots(On, Sprinted(On, TacticalPlasma, WeaponSlot.Pistol), -1, 60, k => ((k == 0 ? start : N) | S | F, 1f), probe);
        int exit = ExitTick(probe, -1, inMove);
        int release = exit + 6;
        var states = new List<PlayerState>();
        var moving = Shots(On, Sprinted(On, TacticalPlasma, WeaponSlot.Pistol), -1, release + 10, k => ((k == 0 ? start : N) | S | (k < release ? F : N), 1f), states);
        var standing = Shots(On, Fresh(On, TacticalPlasma, WeaponSlot.Pistol), -1, release + 10, k => (k < release ? F : N, 0f));
        output.WriteLine($"{move}: exit tick {exit}, release {release}; moving {string.Join(",", moving)}; standing {string.Join(",", standing)}");
        Assert.True(states[1].Charging && inMove(states[1]), $"{move}: the charge did not carry into the move");
        for (int k = exit; k < release; k++)
        {
            var s = states[k + 1];
            Assert.True(s.Charging, $"{move}: the charge was dropped on tick {k} (exit {exit})");
            Assert.True(SmSim.FirstShot.Latched(s, On), $"{move}: no sprint-pull latch on tick {k}");
        }
        Assert.Equal(standing, moving);
        Assert.Contains(moving, p => p.Tick == release && p.Stage > 0);
    }

    [Fact]
    public void A_full_auto_bolter_held_through_the_charges_end_with_sprint_held_fires_on_as_standing()
    {
        // The Tactical's bolter: a press while sprinting (the sprint pull), the charge, the trigger and Shift + W held through the charge and 20 ticks after it.
        var probe = new List<PlayerState>();
        Shots(On, Sprinted(On, Tactical), -1, 60, k => ((k == 0 ? InputButtons.MeleeHeavy : N) | S | F, 1f), probe);
        int exit = ExitTick(probe, -1, s => s.Rush != RushPhase.None);
        var states = new List<PlayerState>();
        var shots = Shots(On, Sprinted(On, Tactical), -1, exit + 20, k => ((k == 0 ? InputButtons.MeleeHeavy : N) | S | F, 1f), states);
        int cooldownTicks = (int)MathF.Ceiling(Rifle.ShotCooldown / Dt - 1e-3f);
        var ticks = shots.Select(p => p.Tick).ToList();
        output.WriteLine($"exit {exit}: shots at {string.Join(",", ticks)} (cooldown {cooldownTicks} ticks)");
        Assert.True(ticks.Count(t => t >= exit) >= 4, "full auto went dead after the charge");
        for (int n = 1; n < ticks.Count; n++) Assert.True(ticks[n] - ticks[n - 1] <= cooldownTicks + 1, $"a gap from {ticks[n - 1]} to {ticks[n]} (exit {exit})");
        for (int k = exit; k < exit + 20; k++) Assert.True(SmSim.FirstShot.Latched(states[k + 1], On), $"tick {k}: the sprint took over");
        // Let go: the sprint resumes and the trigger is dead again.
        var s = states[^1];
        for (int k = 0; k < 15; k++) Step(ref s, On, S, 0f, 1f);
        Assert.True(Speed(s) > On.RunSpeed + 0.5f, $"the sprint did not resume ({Speed(s):F2} m/s)");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_burst_across_a_charges_exit_tick_with_sprint_held_fires_all_its_rounds(int before)
    {
        // The burst rifle tapped `before` ticks before the charge's exit tick: its later rounds (0.1 s apart) fall on and after the exit; Shift + W held throughout.
        var probe = new List<PlayerState>();
        Shots(On, Sprinted(On, TacticalBurst), 0, 60, k => ((k == 0 ? InputButtons.MeleeHeavy : N) | S, 1f), probe);
        int exit = ExitTick(probe, 0, s => s.Rush != RushPhase.None);
        int tap = exit - before;
        var shots = Shots(On, Sprinted(On, TacticalBurst), 0, exit + 15, k => ((k == 0 ? InputButtons.MeleeHeavy : N) | S | (k == tap ? F : N), 1f));
        output.WriteLine($"exit {exit}, tap {tap}: rounds at {string.Join(",", shots.Select(p => p.Tick))}");
        Assert.Equal(Burst.BurstLength, shots.Count);
        Assert.Equal(tap, shots[0].Tick);
        Assert.Contains(shots, p => p.Tick > exit);
    }

    [Fact]
    public void Item_1_still_wipes_a_trigger_held_through_a_charges_end_with_sprint_held()
    {
        // Item 1 (--old-move-fire) still wipes the trigger at a charge's end with Shift + W held (its own rule: nothing fired in the charge to carry over).
        var probe = new List<PlayerState>();
        Shots(Item1, Sprinted(Item1, Tactical), -1, 60, k => ((k == 0 ? InputButtons.MeleeHeavy : N) | S | F, 1f), probe);
        int exit = ExitTick(probe, -1, s => s.Rush != RushPhase.None);
        var old = Shots(Item1, Sprinted(Item1, Tactical), -1, exit + 15, k => ((k == 0 ? InputButtons.MeleeHeavy : N) | S | F, 1f));
        Assert.DoesNotContain(old, p => p.Tick >= 0);
    }

    // ---------------------------------------------------------------- M5: collision, death, overheat

    internal sealed class Level
    {
        readonly List<Vector3> _v = new();
        readonly List<int> _i = new();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { int n = _v.Count; _v.AddRange([a, b, c, d]); _i.AddRange([n, n + 1, n + 2, n, n + 2, n + 3]); }
        public Level Box(Vector3 min, Vector3 max)
        {
            Vector3 P(int x, int y, int z) => new(x == 0 ? min.X : max.X, y == 0 ? min.Y : max.Y, z == 0 ? min.Z : max.Z);
            Quad(P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0)); Quad(P(0, 0, 1), P(0, 1, 1), P(1, 1, 1), P(1, 0, 1));
            Quad(P(0, 0, 0), P(0, 0, 1), P(1, 0, 1), P(1, 0, 0)); Quad(P(0, 1, 0), P(1, 1, 0), P(1, 1, 1), P(0, 1, 1));
            Quad(P(0, 0, 0), P(0, 1, 0), P(0, 1, 1), P(0, 0, 1)); Quad(P(1, 0, 0), P(1, 0, 1), P(1, 1, 1), P(1, 1, 0));
            return this;
        }
        public CollisionWorld World() { var m = new StaticMesh(_v.ToArray(), _i.ToArray()); return new CollisionWorld(m, m); }
    }

    /// <summary>A plateau <paramref name="height"/> m high at y &lt; <paramref name="edge"/>, the floor below it.</summary>
    static CollisionWorld Ledge(float edge, float height) => new Level().Box(new(-100, -100, -1), new(100, 200, 0)).Box(new(-100, -100, 0), new(100, edge, height)).World();
    /// <summary>The floor and a wall across the way at y = <paramref name="at"/>.</summary>
    static CollisionWorld Wall(float at) => new Level().Box(new(-100, -100, -1), new(100, 200, 0)).Box(new(-100, at, 0), new(100, at + 1f, 6f)).World();

    static List<(PlayerState S, SelfEvents E)> RunIn(CollisionWorld world, SimConfig c, PlayerState s, int ticks, Func<int, (InputButtons B, float My)> script)
    {
        var list = new List<(PlayerState, SelfEvents)>();
        for (int k = 0; k < ticks; k++)
        {
            var (b, my) = script(k);
            s = Combat.StepPlayer(s, new PlayerInput((uint)k, 0f, my, 0f, b), c, out var e, world);
            list.Add((s, e));
        }
        return list;
    }

    static PlayerState At(SimConfig c, int cls, Vector3 position, WeaponSlot slot = WeaponSlot.Pistol) =>
        Combat.Respawned(new PlayerState(1, position, Vector3.Zero, 0f, true) { Class = cls, Equipment = 0 }, c) with { Slot = slot, Grounded = true };

    [Fact]
    public void A_shortened_roll_off_a_ledge_keeps_its_timing_lands_and_clears_its_mark()
    {
        var world = Ledge(3f, 2f);
        var start = At(On, Tactical, new Vector3(0f, 0f, 2f));
        var plain = RunIn(world, On, start, 70, k => (k == 0 ? J : N, k == 0 ? 1f : 0f));
        var fired = RunIn(world, On, start, 70, k => ((k == 0 ? J : N) | (k == 3 ? F : N), k == 0 ? 1f : 0f));
        Assert.True(fired[3].E.Fired);
        Assert.Equal(plain.Select(r => r.S.EvadeTicks), fired.Select(r => r.S.EvadeTicks));   // the same timing, off the ledge too
        int end = plain.FindLastIndex(r => r.S.EvadeTicks > 0);
        Assert.True(plain.Take(end + 1).Any(r => !r.S.Grounded), "the plain roll never left the ledge");
        float full = plain[end].S.Position.Y - plain[2].S.Position.Y, shortened = fired[end].S.Position.Y - fired[2].S.Position.Y;
        output.WriteLine($"off the ledge: the roll covers {full:F3} m from tick 3, {shortened:F3} m firing ({shortened / full:F3})");
        Assert.True(MathF.Abs(shortened / full - MoveFire.RollFireDistance) < 0.02f, $"{shortened / full:F3}");
        Assert.True(fired[^1].S.Grounded && plain[^1].S.Grounded);
        Assert.True(fired[^1].S.Position.Z < 0.01f, "the fired body did not come down");
        Assert.True(fired.Skip(end + 1).All(r => !MoveFire.RollMarked(r.S, On) && r.S.ReadyTicks != MoveFire.RollMarkTicks(On)));
    }

    [Fact]
    public void A_roll_or_dash_into_a_wall_with_a_shot_ends_there_and_its_mark_reads_as_the_hold()
    {
        // The roll: a shot on tick 2 marks it; the wall ends it (Combat: wallHit, the mark-to-hold path); ReadyTicks is then the hold, never the mark, and the next tap fires.
        var world = Wall(3f);
        var start = At(On, Tactical, Vector3.Zero);
        var roll = RunIn(world, On, start, 40, k => ((k == 0 ? J : N) | (k == 2 ? F : N), k == 0 ? 1f : 0f));
        Assert.True(roll[2].E.Fired);
        int wallTick = roll.FindIndex(r => r.S.EvadeTicks == 0);
        Assert.True(wallTick > 2 && wallTick < 25, $"the roll did not stop at the wall ({wallTick})");
        Assert.Equal(MoveFire.RollMarkTicks(On), roll[wallTick - 1].S.ReadyTicks);
        Assert.Equal(On.ReadyHoldTicks, roll[wallTick].S.ReadyTicks);
        Assert.False(MoveFire.RollMarked(roll[wallTick].S, On));
        Assert.True(roll[wallTick].S.Position.Y < 3f);
        var tap = RunIn(world, On, roll[wallTick + 8].S, 3, k => (k == 0 ? F : N, 0f));
        Assert.True(tap[0].E.Fired);
        // The plain roll reaches the wall no later (the shortened one covers less each tick).
        var plainRoll = RunIn(world, On, start, 40, k => (k == 0 ? J : N, k == 0 ? 1f : 0f));
        Assert.True(plainRoll.FindIndex(r => r.S.EvadeTicks == 0) <= wallTick);
        // The dash: fire every other tick changes nothing of its path or its stop at the wall; no mark.
        var dashStart = At(On, AssaultBolt, Vector3.Zero);
        var dashPlain = RunIn(world, On, dashStart, 40, k => (k == 0 ? J : N, k == 0 ? 1f : 0f));
        var dashFire = RunIn(world, On, dashStart, 40, k => ((k == 0 ? J : N) | (k % 2 == 1 ? F : N), k == 0 ? 1f : 0f));
        Assert.True(dashFire.Count(r => r.E.Fired) >= 3);
        Assert.Equal(dashPlain.Select(r => r.S.EvadeTicks), dashFire.Select(r => r.S.EvadeTicks));
        for (int k = 0; k < dashPlain.Count; k++) Assert.True(Vector3.Distance(dashPlain[k].S.Position, dashFire[k].S.Position) < 1e-5f, $"dash tick {k}");
        Assert.True(dashPlain.Max(r => r.S.Position.Y) < 3f);
        Assert.DoesNotContain(dashFire, r => r.S.ReadyTicks == MoveFire.RollMarkTicks(On));
        output.WriteLine($"roll stopped at the wall on tick {wallTick} (plain {plainRoll.FindIndex(r => r.S.EvadeTicks == 0)}); dash {EvadeTicksOf(dashPlain).Count} ticks");
    }

    [Fact]
    public void A_charge_held_off_a_ledge_fires_with_its_path_unchanged_and_aim_neither_ends_it_nor_aims_in_the_air()
    {
        // The 12-01 rules (--old-move-fire-evades, Warfront): batch 4 round 3 takes the shot out of Classic's ledge charge (MoveFireRound3Tests). A Tactical sprints on a plateau 3 m high toward its edge and charges; the charge is held in the air off the edge (charge_air).
        var world = Ledge(0f, 3f);
        var start = At(On1201, Tactical, new Vector3(0f, -12f, 3f), WeaponSlot.Ranged);
        (InputButtons, float) Lead(int k) => k < 25 ? (S, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 1f) : (N, 0f);
        var plain = RunIn(world, On1201, start, 80, Lead);
        var air = plain.Select((r, k) => (r, k)).Where(p => p.r.S.Rush != RushPhase.None && !p.r.S.Grounded).Select(p => p.k).ToList();
        Assert.True(air.Count >= 5, $"the charge was held in the air for {air.Count} ticks");
        int first = air[0];
        var fire = RunIn(world, On1201, start, 80, k => { var (b, my) = Lead(k); return (b | (k >= first && k % 3 == 0 ? F : N), my); });
        Assert.Contains(air, k => fire[k].E.Fired);
        // Aim from the first tick that starts in the air (on the tick the body leaves the edge it still starts on the ground, where Aim ends the charge).
        var aim = RunIn(world, On1201, start, 80, k => { var (b, my) = Lead(k); return (b | (k > first ? A : N), my); });
        foreach (int k in air.Skip(1))
        {
            Assert.Equal(plain[k].S.Rush, fire[k].S.Rush);
            Assert.True(Vector3.Distance(plain[k].S.Position, fire[k].S.Position) < 1e-5f, $"fire, air tick {k}");
            Assert.Equal(plain[k].S.Rush, aim[k].S.Rush);   // Aim never ends a charge held in the air
            Assert.True(Vector3.Distance(plain[k].S.Position, aim[k].S.Position) < 1e-5f, $"aim, air tick {k}");
            Assert.False(aim[k].S.Aiming, $"aim mode in the air on tick {k}");
        }
        output.WriteLine($"held in the air ticks {air[0]}..{air[^1]}; {air.Count(k => fire[k].E.Fired)} shots there");
    }

    [Theory]
    [InlineData(Move.Roll)]
    [InlineData(Move.Dash)]
    public void Death_mid_move_ends_its_fire_and_leaves_no_mark(Move m)
    {
        var run = RunMove(On, m, k => k % 2 == 1 ? F : N, ticks: 8);
        var s = run[^1].S;
        Assert.True(s.EvadeTicks > 0 && run.Any(r => r.E.Fired));
        s = Combat.Killed(s, On);
        for (int k = 0; k < 20; k++) Assert.False(Step(ref s, On, F | (k % 2 == 0 ? N : J), 0f, 1f, (uint)(100 + k)).Fired, $"{m}: a dead body fired on tick {k}");
        Assert.False(s.Alive);
        Assert.False(MoveFire.RollMarked(s, On));
        var back = Combat.Respawned(s, On);
        Assert.NotEqual(MoveFire.RollMarkTicks(On), back.ReadyTicks);
        Assert.Equal(0, back.EvadeTicks);
    }

    [Fact]
    public void Death_mid_charge_ends_its_fire()
    {
        var s = Sprinted(On, Tactical);
        Step(ref s, On, S | InputButtons.MeleeHeavy, 0f, 1f);
        for (int k = 0; k < 5; k++) Step(ref s, On, F, 0f, 0f);
        Assert.Equal(RushPhase.Rush, s.Rush);
        s = Combat.Killed(s, On);
        for (int k = 0; k < 20; k++) Assert.False(Step(ref s, On, F, 0f, 0f).Fired);
        // In a World a shooter who dies on the tick fires nothing (World.Step: fired && next.Alive) and its move is over at the respawn.
        Assert.Equal(0, Combat.Respawned(s, On).EvadeTicks);
        Assert.Equal(RushPhase.None, Combat.Respawned(s, On).Rush);
    }

    [Theory]
    [InlineData(Move.Roll)]
    [InlineData(Move.Dash)]
    public void Overheating_mid_move_stops_the_shots_but_not_the_move_and_no_vent_starts_in_it(Move m)
    {
        // The plasma pistol near its overheat: taps in the move overheat it; from then the trigger does nothing, the move plays on with its timing, and no vent starts while it lasts.
        int cls = m == Move.Dash ? AssaultPlasma : TacticalPlasma;
        var heat = PlasmaPistol.Heat!;
        PlayerState Hot(PlayerState s) => s with { Heat = heat.Overheat - 1.5f * heat.PerShot };
        var plain = RunMove(On, m, _ => N, cls0: cls, setup: Hot);
        var run = RunMove(On, m, k => k % 2 == 1 ? F : N, cls0: cls, setup: Hot);
        int over = run.FindIndex(r => r.S.Overheated);
        Assert.True(over > 0 && run[over].S.EvadeTicks > 0, $"{m}: the overheat did not come in the move ({over})");
        Assert.Equal(plain.Select(r => r.S.EvadeTicks), run.Select(r => r.S.EvadeTicks));
        int end = EvadeTicksOf(plain)[^1];
        for (int k = over + 1; k <= end; k++)
        {
            Assert.False(run[k].E.Fired, $"{m}: a shot while overheated on tick {k}");
            Assert.False(run[k].S.Venting, $"{m}: a vent started in the move on tick {k}");
        }
        if (m == Move.Dash) for (int k = 0; k < plain.Count; k++) Assert.True(Vector3.Distance(plain[k].S.Position, run[k].S.Position) < 1e-5f);
        // After the move the weapon cools as a standing body's would from the same heat (the overheat's own rules).
        Assert.True(run[^1].S.Heat < run[end].S.Heat || !run[^1].S.Overheated);
        output.WriteLine($"{m}: overheated on tick {over}, move ends on {end}, heat {run[end].S.Heat:F1} -> {run[^1].S.Heat:F1}");
    }

    // ---------------------------------------------------------------- re-review: moves that end inside the tick's step (IMP-1), rifles (MIN-1), readiness (MIN-2), the client's "before" (MIN-3)

    static int FirstWhere(List<(PlayerState S, SelfEvents E)> run, int from, Func<PlayerState, bool> p)
    {
        for (int k = from; k < run.Count; k++) if (p(run[k].S)) return k;
        return -1;
    }

    [Fact]
    public void A_full_auto_pistol_held_through_a_roll_into_a_wall_with_sprint_held_fires_on()
    {
        // The True Grit bolter (a full-auto pistol-slot weapon) held from the roll's start, Shift + W held: the wall ends the roll inside its tick's step (no exit tick of its own).
        var world = Wall(2f);
        var noWall = new Level().Box(new(-100, -100, -1), new(100, 200, 0)).World();   // the floor alone
        var start = At(On, TrueGritTactical, Vector3.Zero);
        (InputButtons, float) Script(int k) => ((k == 0 ? J : N) | S | F, 1f);
        var run = RunIn(world, On, start, 40, Script);
        var free = RunIn(noWall, On, start, 40, Script);
        int w = FirstWhere(run, 1, s => s.EvadeTicks == 0);
        Assert.True(w > 1 && free[w].S.EvadeTicks > 0, $"the wall did not end the roll ({w})");
        Assert.True(run[w].S.Position.Y < 2f);
        for (int k = w; k < w + 12; k++) Assert.True(SmSim.FirstShot.Latched(run[k].S, On), $"tick {k}: the sprint took over after the wall (wall tick {w})");
        Assert.True(run.Skip(w + 1).Take(12).Count(r => r.E.Fired) >= 3, "full auto went dead after the wall");
    }

    [Fact]
    public void A_plasma_charge_held_through_a_dash_into_a_wall_with_sprint_held_carries_on()
    {
        var world = Wall(2.5f);
        var start = At(On, AssaultPlasma, Vector3.Zero);
        int release = -1;
        List<(PlayerState S, SelfEvents E)> Run(int rel) => RunIn(world, On, start, 50, k => ((k == 0 ? J : N) | (k >= 1 ? S : N) | (k < rel ? F : N), k == 0 || k >= 1 ? 1f : 0f));
        var probe = Run(1000);
        int w = FirstWhere(probe, 1, s => s.EvadeTicks == 0);
        Assert.True(w > 1 && probe[w].S.Position.Y < 2.5f && probe[w - 1].S.EvadeTicks > 0 && !probe[w - 1].S.EvadeLanded, $"the dash did not stop at the wall in its flight ({w})");
        // The body falls after the wall (no sprint pull in the air: the latch is kept there), lands, and Shift + W then finds the trigger latched; released 3 ticks after the landing
        // (past the charge's heavy stage), the charged shot leaves.
        int ground = FirstWhere(probe, w, s => s.Grounded);
        Assert.True(ground > w, "the body never landed");
        release = Math.Max(ground + 3, 22);
        var run = Run(release);
        for (int k = w; k < release; k++)
        {
            Assert.True(run[k].S.Charging, $"tick {k}: the charge was dropped after the wall (wall tick {w})");
            Assert.True(SmSim.FirstShot.Latched(run[k].S, On), $"tick {k}: no latch");
        }
        Assert.True(run[release].E.Fired && run[release].E.ShotStage > 0, "the charged shot did not leave on release");
    }

    [Fact]
    public void A_full_auto_trigger_held_through_a_charge_landing_off_a_ledge_with_sprint_held_fires_on()
    {
        // The Tactical's bolter: the charge held in the air off a 3 m plateau ends on landing inside the tick's step (Rush.Move -> Landed).
        var world = Ledge(0f, 3f);
        var start = At(On, Tactical, new Vector3(0f, -12f, 3f), WeaponSlot.Ranged);
        var run = RunIn(world, On, start, 90, k => k < 25 ? (S, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 1f) : (S | F, 1f));
        int air = FirstWhere(run, 26, s => s.Rush != RushPhase.None && !s.Grounded);
        Assert.True(air > 0, "the charge was never held in the air");
        int land = FirstWhere(run, air, s => s.Rush == RushPhase.None);
        Assert.True(land > air && !run[land - 1].S.Grounded && run[land].S.Grounded, $"the charge did not end on its landing ({land})");
        for (int k = land; k < land + 12; k++) Assert.True(SmSim.FirstShot.Latched(run[k].S, On), $"tick {k}: the sprint took over after the landing (landing tick {land})");
        Assert.True(run.Skip(land + 1).Take(12).Count(r => r.E.Fired) >= 3, "full auto went dead after the landing");
    }

    [Fact]
    public void A_plasma_charge_held_through_a_tackle_landing_with_sprint_held_carries_on()
    {
        // The Assault's tackle started over a high plateau (within its 3 m) and carried off the plateau's edge: still in the air at the lunge's end it is held, and its landing ends it inside the
        // tick's step (EndsOnLanding). Edges tried until one does.
        const float height = 12f;
        foreach (float edge in new[] { 2f, 3f, 4f, 5f, 6f, 7f, 8f, 9f, 10f })
        {
            var world = Ledge(edge, height);
            var start = At(On, AssaultPlasma, new Vector3(0f, 0f, height));
            List<(PlayerState S, SelfEvents E)> Run(int rel) => RunIn(world, On, start, 90, k => ((k == 0 ? J : N) | (k == 12 ? M : N) | (k >= 13 ? S : N) | (k is >= 5 && k < rel ? F : N), k == 0 || k >= 13 ? 1f : 0f));
            var probe = Run(1000);
            int land = -1;
            for (int k = 13; k < probe.Count; k++)
                if (probe[k - 1].S.Rush == RushPhase.DashAttack && !probe[k - 1].S.Grounded && probe[k].S.Rush == RushPhase.None && probe[k].S.Grounded) { land = k; break; }
            if (land < 0)
            {
                output.WriteLine($"edge {edge}: " + string.Join(" ", probe.Select((r, k) => $"{k}:{r.S.Rush}/{(r.S.Grounded ? "g" : "a")}/{r.S.Position.Y:F1}/{r.S.Position.Z:F1}").Skip(10).Take(45)));
                continue;
            }
            int release = land + 5;
            var run = Run(release);
            for (int k = land; k < release; k++)
            {
                Assert.True(run[k].S.Charging, $"edge {edge}, tick {k}: the charge was dropped after the tackle's landing ({land})");
                Assert.True(SmSim.FirstShot.Latched(run[k].S, On), $"edge {edge}, tick {k}: no latch");
            }
            Assert.True(run[release].E.Fired && run[release].E.ShotStage > 0);
            output.WriteLine($"tackle landing off the edge at {edge} m: tick {land}");
            return;
        }
        Assert.Fail("no plateau edge gave a held tackle that lands");
    }

    [Theory]
    [InlineData(Tactical)]
    public void A_rifle_held_through_the_roll_with_sprint_held_fires_from_the_tick_after_its_cut(int cls)
    {
        // The primary held from the roll's start with Shift + W: blocked in the roll and on its cut tick (the stick cuts it), then firing on, with no sprint tick between (MIN-1).
        var c = On;
        var s = Fresh(c, cls);
        var run = new List<(PlayerState S, SelfEvents E)>();
        for (int k = 0; k < 60; k++) { var e = Step(ref s, c, (k == 0 ? J : N) | S | F, 0f, 1f, (uint)k); run.Add((s, e)); }
        int cut = FirstWhere(run, 1, st => st.EvadeTicks == 0);
        Assert.True(cut > 1, "the move never ended");
        Assert.DoesNotContain(run.Take(cut + 1), r => r.E.Fired);   // the block stays in the move and on its cut tick
        Assert.True(run[cut + 1].E.Fired, $"no shot on the tick after the cut ({cut})");
        int cooldown = (int)MathF.Ceiling(Loadouts.InHand(c, run[cut].S)!.ShotCooldown / Dt - 1e-3f);
        var ticks = run.Select((r, k) => (r, k)).Where(p => p.r.E.Fired).Select(p => p.k).ToList();
        Assert.True(ticks.Count >= 5);
        for (int n = 1; n < ticks.Count; n++) Assert.True(ticks[n] - ticks[n - 1] <= cooldown + 1, $"a gap from {ticks[n - 1]} to {ticks[n]}");
        for (int k = cut; k < run.Count; k++) Assert.True(SmSim.FirstShot.Latched(run[k].S, c), $"tick {k}: the sprint took over");
    }

    [Fact]
    public void A_dry_or_overheated_weapon_held_through_a_charges_end_lets_the_sprint_take_over()
    {
        // MIN-2: only a weapon that could fire latches at a move's end. A dry bolter and an overheated plasma pistol held through the charge with Shift + W: the sprint resumes after it.
        foreach (var (cls, slot, setup) in new (int, WeaponSlot, Func<PlayerState, PlayerState>)[]
        {
            (Tactical, WeaponSlot.Ranged, st => st with { Clip = 0 }),
            (TacticalPlasma, WeaponSlot.Pistol, st => st with { Heat = PlasmaPistol.Heat!.Overheat, Overheated = true }),
        })
        {
            var s = setup(Sprinted(On, cls, slot));
            var run = new List<(PlayerState S, SelfEvents E)>();
            for (int k = 0; k < 70; k++) { var e = Step(ref s, On, (k == 0 ? InputButtons.MeleeHeavy : N) | S | F, 0f, 1f, (uint)(100 + k)); run.Add((s, e)); }
            int exit = FirstWhere(run, 1, st => st.Rush == RushPhase.None);
            Assert.True(exit > 1);
            Assert.DoesNotContain(run, r => r.E.Fired);
            for (int k = exit; k < run.Count; k++) Assert.False(SmSim.FirstShot.Latched(run[k].S, On), $"class {cls}: latched on tick {k}");
            Assert.True(Speed(run[^1].S) > On.RunSpeed + 0.5f, $"class {cls}: the sprint did not take over ({Speed(run[^1].S):F2} m/s)");
            Assert.Equal(0f, run[exit].S.ReloadLeft);   // the dry trigger starts no reload under the sprint
        }
    }

    [Fact]
    public void The_state_before_a_tick_is_the_kept_prediction_then_the_acknowledged_state_then_the_newest_predecessor()
    {
        var a = Fresh(On, Tactical) with { Position = new Vector3(1f, 0f, 0f) };
        var b = a with { Position = new Vector3(2f, 0f, 0f) };
        var c = a with { Position = new Vector3(3f, 0f, 0f) };
        var kept = new Dictionary<uint, PlayerState> { [10] = a, [11] = b };
        PlayerState? History(uint t) => kept.TryGetValue(t, out var v) ? v : null;
        // The kept prediction after the tick before.
        Assert.True(SmNet.PredictedBefore.Select(12, History, 9, c, 12, c, out var st) && st == b);
        Assert.True(SmNet.PredictedBefore.Select(11, History, 9, c, 12, c, out st) && st == a);
        // The tick before already acknowledged (its prediction dropped): the acknowledged server state, also for a catch-up frame's older tick (R-1).
        Assert.True(SmNet.PredictedBefore.Select(10, History, 9, c, 12, b, out st) && st == c);
        // Neither: the newest tick's predecessor.
        Assert.True(SmNet.PredictedBefore.Select(20, History, 9, a, 20, c, out st) && st == c);
        // None at all.
        Assert.False(SmNet.PredictedBefore.Select(15, History, 9, a, 20, c, out _));
        Assert.False(SmNet.PredictedBefore.Select(0, History, 0, a, 0, c, out _));
    }

    [Fact]
    public void A_catch_up_frames_oldest_tick_finds_the_acknowledged_state_as_its_before()
    {
        // R-1 in a live link (150 ms round trip, 5 % loss): at every moment the oldest kept prediction's tick t0 has its tick before acknowledged; TryPredictedBefore(t0) gives the
        // server's state of t0 - 1 (before MIN-3 the picture had none there and drew the after-move origin).
        var config = On with { Weapons = [.. On.Weapons.Select(w => w with { Damage = 0f })] };
        var link = new LinkConditions(TimeSpan.FromMilliseconds(75), TimeSpan.FromMilliseconds(10), 0.05);
        var h = new Harness(link, 941, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
        h.AddClient(nonce: 960, options: new ClientOptions { RequestedClass = (byte)AssaultBolt, SmoothInputLead = false });
        var truth = new Dictionary<uint, Dictionary<int, PlayerState>>();
        int checkedAck = 0, wrong = 0, viaHistory = 0;
        h.Run(TimeSpan.FromSeconds(20), (i, t) => new PlayerInput(t, 0f, (t / 40) % 2 == 0 ? 1f : 0f, 0.002f * t, t % 45 == 3 ? InputButtons.Jump : InputButtons.None), () =>
        {
            truth[h.Server.World.Tick] = new Dictionary<int, PlayerState>(h.Server.World.Players);
            var client = h.Clients[0];
            if (client.Status != ClientStatus.Connected || !client.Predicted.Alive) return;
            uint t0 = client.Tick;
            while (t0 > 1 && client.TryPredictedAfter(t0 - 1, out _)) t0--;
            if (!client.TryPredictedAfter(t0, out _)) return;
            if (!client.TryPredictedBefore(t0, out var before)) return;
            if (truth.TryGetValue(t0 - 1, out var w) && w.TryGetValue(client.PlayerId, out var real))
            {
                checkedAck++;
                if (Vector3.Distance(real.Position, before.Position) > 1e-4f) wrong++;
            }
            if (client.TryPredictedAfter(client.Tick - 1, out var prev) && client.TryPredictedBefore(client.Tick, out var b2) && b2 == prev) viaHistory++;
        });
        output.WriteLine($"acknowledged path checked {checkedAck} times, {wrong} wrong; history path {viaHistory}");
        Assert.True(checkedAck > 1000, $"only {checkedAck}");
        Assert.Equal(0, wrong);
        Assert.True(viaHistory > 1000);
    }

    // ---------------------------------------------------------------- re-review minors (M-1, M-2, M-4)

    [Fact]
    public void A_charge_ending_into_a_roll_with_a_shot_on_that_tick_keeps_the_rolls_mark()
    {
        // M-1: the True Grit bolter (full auto, pistol slot) firing through the charge; Jump (with the stick) ends the charge into a roll; on a tick where that roll starts with a shot, the
        // roll's mark is written (not the exit latch), so the roll is shortened from that shot.
        for (int t = 2; t < 40; t++)
        {
            var s = Sprinted(On, TrueGritTactical, WeaponSlot.Pistol);
            var run = new List<(PlayerState S, SelfEvents E)>();
            for (int k = 0; k < 60; k++)
            {
                var b = (k == 0 ? S | InputButtons.MeleeHeavy : N) | (k >= 1 ? F : N) | (k == t ? J : N);
                var e = Step(ref s, On, b, 0f, k == 0 || k == t ? 1f : 0f, (uint)(100 + k));
                run.Add((s, e));
            }
            if (!(run[t - 1].S.Rush != RushPhase.None && run[t].S.Rush == RushPhase.None && run[t].S.EvadeTicks > 0 && run[t].E.Fired)) continue;
            Assert.Equal(MoveFire.RollMarkTicks(On), run[t].S.ReadyTicks);
            Assert.True(MoveFire.RollMarked(run[t].S, On));
            output.WriteLine($"charge into a roll with a shot on tick {t}: marked");
            return;
        }
        Assert.Fail("no tick where the charge ended into a roll with a shot");
    }

    static readonly SimConfig ChargeRifle = On with
    {
        Weapons = [.. On.Weapons, ChargeTests.PlasmaGun with { RaiseDelay = 0.2f }],
        Classes = [.. On.Classes.Select((k, i) => i == Tactical ? k with { Primary = On.Weapons.Count } : k)],
    };

    [Theory]
    [InlineData("semi-auto")]
    [InlineData("charge rifle")]
    public void A_bare_hold_that_fires_nothing_held_through_a_roll_with_sprint_held_sprints_after_it(string kind)
    {
        // M-2 (lead ruling): a bare Fire hold counts at a move's end only where a hold fires. The burst rifle (semi-automatic: its rounds done) and the plasma gun (a charge the roll cancelled),
        // held through a roll with Shift + W, sprint after it and fire nothing.
        var c = kind == "semi-auto" ? On : ChargeRifle;
        int cls = kind == "semi-auto" ? TacticalBurst : Tactical;
        var s = Fresh(c, cls);
        if (kind == "charge rifle") { Assert.NotNull(Loadouts.InHand(c, s)!.Charge); for (int k = 0; k < 5; k++) Step(ref s, c, F, 0f, 0f, (uint)k); Assert.True(s.Charging); }
        var run = new List<(PlayerState S, SelfEvents E)>();
        for (int k = 0; k < 60; k++) { var e = Step(ref s, c, (k == 0 ? J : N) | S | F, 0f, 1f, (uint)(10 + k)); run.Add((s, e)); }
        int cut = FirstWhere(run, 1, st => st.EvadeTicks == 0);
        Assert.True(cut > 1);
        Assert.DoesNotContain(run, r => r.E.Fired);
        for (int k = cut; k < run.Count; k++) Assert.False(SmSim.FirstShot.Latched(run[k].S, c), $"{kind}: latched on tick {k}");
        Assert.True(Speed(run[^1].S) > c.RunSpeed + 0.5f, $"{kind}: the sprint did not resume ({Speed(run[^1].S):F2} m/s)");
    }

    [Fact]
    public void A_release_in_the_air_then_a_landing_with_sprint_held_sprints()
    {
        // The plasma charge carried through a dash into a wall and released while falling: nothing is engaged at the landing, so Shift + W sprints.
        var world = Wall(2.5f);
        var start = At(On, AssaultPlasma, Vector3.Zero);
        var probe = RunIn(world, On, start, 50, k => ((k == 0 ? J : N) | (k >= 1 ? S : N) | F, 1f));
        int w = FirstWhere(probe, 1, st => st.EvadeTicks == 0);
        int ground = FirstWhere(probe, w, st => st.Grounded);
        Assert.True(w > 1 && ground > w + 2, $"wall {w}, ground {ground}");
        int release = ground - 2;
        var run = RunIn(world, On, start, 60, k => ((k == 0 ? J : N) | (k >= 1 ? S : N) | (k < release ? F : N), 1f));
        Assert.True(run[release].E.Fired);
        Assert.False(run[release].S.Grounded);
        for (int k = ground + 1; k < run.Count; k++) Assert.False(SmSim.FirstShot.Latched(run[k].S, On), $"tick {k}: latched after the release");
        // The body stands against the wall (forward is blocked), so the sprint shows in the state, not the speed: a sprinting body's weapon is down (ReadyTicks 0; a latched or firing one keeps
        // it up).
        Assert.Equal(0, run[^1].S.ReadyTicks);
    }

    [Fact]
    public void A_lapsed_ground_latch_then_shift_sprints_and_blocks_the_trigger()
    {
        // The bolter held through a charge's end without Shift (W only): the exit latch lapses on the next ground tick; Shift pressed two ticks later onto the held trigger sprints and blocks it
        // (item 1's rule).
        var s = Sprinted(On, Tactical);
        var run = new List<(PlayerState S, SelfEvents E)>();
        int exit = -1, shift = -1;
        for (int k = 0; k < 70; k++)
        {
            bool shiftNow = shift >= 0 && k >= shift;
            var e = Step(ref s, On, (k == 0 ? S | InputButtons.MeleeHeavy : N) | F | (shiftNow ? S : N), 0f, 1f, (uint)(100 + k));
            run.Add((s, e));
            if (exit < 0 && k > 0 && s.Rush == RushPhase.None) { exit = k; shift = k + 3; }
        }
        Assert.True(exit > 0);
        Assert.NotEqual(RushPhase.None, run[exit - 1].S.Rush);   // the charge really ran up to the exit
        Assert.True(run.Skip(exit).Take(3).Any(r => r.E.Fired), "the held bolter did not fire after the charge");
        Assert.False(SmSim.FirstShot.Latched(run[exit + 1].S, On), "the latch did not lapse on the ground without Shift");
        Assert.DoesNotContain(run.Skip(shift), r => r.E.Fired);
        Assert.True(Speed(run[^1].S) > On.RunSpeed + 0.5f, "Shift onto the held trigger did not sprint");
    }

    /// <summary>
    /// The kit with a ledge charge for the jump-pack classes (the bull rush, as the install's Assault Marine and Raptor have it), the input buffer and the pack's hold tiers (so a Jump press
    /// that ends a charge held in the air opens the air jump and a long press lifts the pack: sim/hop-rules, sim/ledge-charge-hop), and the True Grit bolter as the bolt-pistol Assault's
    /// pistol (a full-auto trigger on a jump-pack class).
    /// </summary>
    static readonly SimConfig PackAir = On with
    {
        InputBufferWindow = 0.3f,
        JumpPacks = [On.JumpPacks[0] with { HoldTiers = true }],
        Classes = [.. On.Classes.Select((k, i) => i == AssaultPlasma ? k with { MeleeRush = RushTests.Spec } : i == AssaultBolt ? k with { MeleeRush = RushTests.Spec, Pistol = 5 } : k)],
    };

    [Theory]
    [InlineData(AssaultPlasma)]   // a plasma charge held
    [InlineData(AssaultBolt)]     // full auto held (the True Grit bolter)
    public void A_latch_carried_into_an_air_jump_drops_at_the_packs_take_off_and_the_dive_fires_nothing(int cls)
    {
        // Review Q6 and the pound/slash dive: sprint off an 8 m plateau and charge; the charge is held in the air; a Jump press ends it there (the air jump opens) and is held, so the pack
        // lifts in the air. Fire is held from before the edge, Shift + W throughout. The charge's exit latches the trigger in the fall; the pack's take-off drops it (as a ground take-off
        // does), so it never rides into the flight; a melee press in the flight starts the dive, in which nothing fires; after the pack's landing with Shift + W held the trigger is not latched.
        var c = PackAir;
        var world = Ledge(0f, 8f);
        var s = At(c, cls, new Vector3(0f, -12f, 8f));
        var run = new List<(PlayerState S, SelfEvents E)>();
        int air = -1, jumpAt = -1, takeOff = -1, meleeAt = -1;
        for (int k = 0; k < 150; k++)
        {
            var b = (k == 25 ? InputButtons.MeleeHeavy : N) | S | (k >= 27 ? F : N);
            if (jumpAt >= 0 && k >= jumpAt && k < jumpAt + 10) b |= J;
            if (meleeAt >= 0 && k == meleeAt) b |= M;
            s = Combat.StepPlayer(s, new PlayerInput((uint)k, 0f, 1f, 0f, b), c, out var e, world);
            run.Add((s, e));
            if (air < 0 && k > 25 && s.Rush != RushPhase.None && !s.Grounded) { air = k; jumpAt = k + 1; }
            if (takeOff < 0 && jumpAt >= 0 && s.Jump != JumpPhase.None) { takeOff = k; meleeAt = k + 6; }
        }
        Assert.True(air > 0, "the charge was never held in the air");
        Assert.True(takeOff > jumpAt, $"the pack did not lift in the air (jump pressed {jumpAt}, take-off {takeOff})");
        Assert.False(run[takeOff - 1].S.Grounded);
        Assert.True(SmSim.FirstShot.Latched(run[takeOff - 1].S, c), "the charge's exit did not latch the held trigger in the fall");
        int dive = FirstWhere(run, takeOff, st => JumpPack.Pounding(st.Jump) || st.JumpSlash);
        Assert.True(dive > takeOff, "no dive started");
        for (int k = takeOff; k < dive; k++) Assert.False(SmSim.FirstShot.Latched(run[k].S, c), $"tick {k}: the latch rode into the pack's flight (take-off {takeOff})");
        for (int k = dive; k < run.Count && (JumpPack.Pounding(run[k].S.Jump) || run[k].S.JumpSlash); k++) Assert.False(run[k].E.Fired, $"tick {k}: a shot in the dive");
        int landed = FirstWhere(run, dive, st => st.Grounded && st.Jump == JumpPhase.None);
        Assert.True(landed > dive, "the pack never landed");
        for (int k = landed; k < run.Count; k++) Assert.False(SmSim.FirstShot.Latched(run[k].S, c), $"tick {k}: latched after the pack's landing");
        output.WriteLine($"class {cls}: charge in the air {air}, jump {jumpAt}, take-off {takeOff}, dive {dive}, landed {landed}");
    }

    [Fact]
    public void Aim_held_on_the_charges_exit_tick_ends_it_into_aimed_fire_with_no_sprint()
    {
        // The bolter held through the charge with Shift + W; Aim pressed on tick 6 and held: the charge ends there into aim mode, the bolter fires on (aimed), the body does not sprint.
        var s = Sprinted(On, Tactical);
        var run = new List<(PlayerState S, SelfEvents E)>();
        for (int k = 0; k < 30; k++) { var e = Step(ref s, On, (k == 0 ? InputButtons.MeleeHeavy : N) | S | F | (k >= 6 ? A : N), 0f, 1f, (uint)(100 + k)); run.Add((s, e)); }
        Assert.NotEqual(RushPhase.None, run[5].S.Rush);   // the charge really ran up to the Aim press
        Assert.Equal(RushPhase.None, run[6].S.Rush);
        Assert.True(run[6].S.Aiming);
        Assert.True(run.Skip(6).Count(r => r.E.Fired) >= 4, "aimed full auto went dead after the charge");
        Assert.True(Speed(run[^1].S) <= On.AimRunSpeed + 0.5f, $"sprinting while aiming ({Speed(run[^1].S):F2} m/s)");
    }

    [Fact]
    public void No_latch_from_a_weapon_that_is_venting_switching_or_reloading_on_the_wall_landing_and_airborne_paths()
    {
        // CanCarry itself.
        var w = Rifle;
        Assert.True(MoveFire.CanCarry(w, 0f, 5, false, false, 0f));
        Assert.False(MoveFire.CanCarry(w, 0f, 5, false, true, 0f));    // venting
        Assert.False(MoveFire.CanCarry(w, 0.3f, 5, false, false, 0f)); // mid-switch
        Assert.False(MoveFire.CanCarry(w, 0f, 5, false, false, 0.5f)); // reloading
        Assert.False(MoveFire.CanCarry(w, 0f, 0, false, false, 0f));   // dry
        Assert.False(MoveFire.CanCarry(w, 0f, 5, true, false, 0f));    // overheated
        Assert.False(MoveFire.CanCarry(null, 0f, 5, false, false, 0f));

        // The wall path: the True Grit bolter reloading through a roll into a wall (a reload under way runs on in the move): no latch at the wall.
        var wallRun = RunIn(Wall(2f), On, At(On, TrueGritTactical, Vector3.Zero) with { Clip = 3, ReloadLeft = 2f }, 20, k => ((k == 0 ? J : N) | S | F, 1f));
        int wt = FirstWhere(wallRun, 1, st => st.EvadeTicks == 0);
        var freeRoll = RunIn(new Level().Box(new(-100, -100, -1), new(100, 200, 0)).World(), On, At(On, TrueGritTactical, Vector3.Zero) with { Clip = 3, ReloadLeft = 2f }, 20, k => ((k == 0 ? J : N) | S | F, 1f));
        Assert.True(wt > 1 && freeRoll[wt].S.EvadeTicks > 0, $"the wall did not end the roll early ({wt})");   // the wall's own exit (innerExit), not the roll's natural end
        Assert.True(wallRun[wt].S.ReloadLeft > 0f);
        Assert.False(SmSim.FirstShot.Latched(wallRun[wt].S, On), "reloading: latched at the wall");

        // The landing path: the bolter mid-switch (a long switch put on during the charge) through a charge landing off a ledge: no latch at the landing.
        var ledge = Ledge(0f, 3f);
        var st0 = At(On, Tactical, new Vector3(0f, -12f, 3f), WeaponSlot.Ranged);
        var landRun = new List<(PlayerState S, SelfEvents E)>();
        for (int k = 0; k < 90; k++)
        {
            var (b, my) = k < 25 ? (S, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 1f) : (S | F, 1f);
            if (k == 30) st0 = st0 with { SwitchLeft = 3f };
            st0 = Combat.StepPlayer(st0, new PlayerInput((uint)k, 0f, my, 0f, b), On, out var e, ledge);
            landRun.Add((st0, e));
        }
        int air = FirstWhere(landRun, 26, st => st.Rush != RushPhase.None && !st.Grounded);
        int land = FirstWhere(landRun, Math.Max(air, 0), st => st.Rush == RushPhase.None);
        Assert.True(air > 0 && land > air && landRun[land].S.SwitchLeft > 0f, $"air {air}, land {land}");
        Assert.False(SmSim.FirstShot.Latched(landRun[land].S, On), "mid-switch: latched at the landing");

        // The airborne path: a plasma charge through a dash into a wall, the weapon overheated and venting put on after the wall: the latch is not kept in the fall.
        var dashRun = new List<(PlayerState S, SelfEvents E)>();
        var d = At(On, AssaultPlasma, Vector3.Zero);
        var wall = Wall(2.5f);
        int hit = -1;
        for (int k = 0; k < 30; k++)
        {
            d = Combat.StepPlayer(d, new PlayerInput((uint)k, 0f, 1f, 0f, (k == 0 ? J : N) | (k >= 1 ? S : N) | F), On, out var e, wall);
            dashRun.Add((d, e));
            if (hit < 0 && k > 0 && d.EvadeTicks == 0) { hit = k; Assert.True(SmSim.FirstShot.Latched(d, On)); d = d with { Overheated = true, Venting = true, Heat = PlasmaPistol.Heat!.Overheat }; }
        }
        Assert.True(hit > 0 && !dashRun[hit + 1].S.Grounded);
        Assert.False(SmSim.FirstShot.Latched(dashRun[hit + 1].S, On), "venting: the latch was kept in the fall");
    }
}
