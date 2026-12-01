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
            foreach (var shot in h.Server.World.LastShots) shots[(shot.Tick, shot.Shooter)] = shot;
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
                var (origin, direction) = MoveFire.ShotRay(before, after, input, config);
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
        output.WriteLine($"{name}: the body moved {moved:F3} m on the shot tick; the origin is {Vector3.Distance(shot.Origin, start) * 100f:F3} cm from the camera ray's point");
        Assert.True(Vector3.Distance(shot.Origin, start) < 1e-3f, $"{name}: origin {shot.Origin} against {start}");
        Assert.True(Angle(shot.End - shot.Origin, Combat.ShotDirection(sent, On, after)) < 1e-3f);   // the direction: the camera ray with the scatter of the state after the tick
        // A Classic bot's aim error (direction offsets only, no origin offset): not a camera ray, the eye after the move as before move fire.
        var (_, botAfter, botShot, _) = RunWorld(On, sc, (input, p) => input with { ShotYawOffset = 0.01f, ShotPitchOffset = -0.005f }, out _);
        Assert.False(MoveFire.Converged(new PlayerInput(0, 0f, 0f, 0f, N) with { ShotYawOffset = 0.01f, ShotPitchOffset = -0.005f }));
        Assert.True(Vector3.Distance(botShot.Origin, Combat.EyePosition(botAfter, On)) < 1e-4f, $"{name}: the bot's shot left from {botShot.Origin}, not the eye after the move");
        // An input with no shot offsets at all: the eye after the move.
        var (_, plainAfter, plainShot, _) = RunWorld(On, sc, (input, p) => input, out _);
        Assert.True(Vector3.Distance(plainShot.Origin, Combat.EyePosition(plainAfter, On)) < 1e-4f);
    }

    [Fact]
    public void Item_1_keeps_the_eye_after_the_move_for_a_converged_shot()
    {
        // --old-move-fire: the sprint pull and the flight fire under item 1 too; their converged shot leaves from the camera ray's point carried by the tick's move (the eye after the move).
        foreach (var sc in Scenarios().Where(s => s.Name is "sprint pull" or "flight"))
        {
            var (pre, after, shot, _) = RunWorld(Item1, sc, (input, p) => Converge(input, p, Item1, out _, out _), out var start);
            var carried = start + (after.Position - pre.Position);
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

    sealed class Level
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
        // A Tactical sprints on a plateau 3 m high toward its edge and charges; the charge is held in the air off the edge (charge_air).
        var world = Ledge(0f, 3f);
        var start = At(On, Tactical, new Vector3(0f, -12f, 3f), WeaponSlot.Ranged);
        (InputButtons, float) Lead(int k) => k < 25 ? (S, 1f) : k == 25 ? (S | InputButtons.MeleeHeavy, 1f) : (N, 0f);
        var plain = RunIn(world, On, start, 80, Lead);
        var air = plain.Select((r, k) => (r, k)).Where(p => p.r.S.Rush != RushPhase.None && !p.r.S.Grounded).Select(p => p.k).ToList();
        Assert.True(air.Count >= 5, $"the charge was held in the air for {air.Count} ticks");
        int first = air[0];
        var fire = RunIn(world, On, start, 80, k => { var (b, my) = Lead(k); return (b | (k >= first && k % 3 == 0 ? F : N), my); });
        Assert.Contains(air, k => fire[k].E.Fired);
        // Aim from the first tick that starts in the air (on the tick the body leaves the edge it still starts on the ground, where Aim ends the charge).
        var aim = RunIn(world, On, start, 80, k => { var (b, my) = Lead(k); return (b | (k > first ? A : N), my); });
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
}
