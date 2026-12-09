using System.Numerics;
using SmServer;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// feel/flight-camera (player feel batch items 3 + 4): the own marine's draw timeline on the steady frame clock (<see cref="FrameClock"/>, <see cref="ClientOptions.SteadyDrawClock"/>),
/// the bounded run-on (<see cref="ViewSmoothing.RunOnTicks"/>), the spring blend of a tick's step (<see cref="GameClient.BlendKernel"/>, <see cref="ClientOptions.SmoothDrawBlend"/>) and
/// the speed-aware correction fade (<see cref="ViewSmoothing.CorrectionFadeLimit"/>, <see cref="ClientOptions.SpeedAwareFade"/>).
/// </summary>
public class FlightDrawTests(ITestOutputHelper output)
{
    const double Frame = 1.0 / 60.0;
    const double Tick = 1.0 / 30.0;

    static PlayerInput Forward(uint t) => new(t, 0, 1, 0f, InputButtons.None);

    /// <summary>
    /// Frames at a constant <see cref="Frame"/> delta, each run at its nominal time plus a seeded jitter of up to <paramref name="jitterMs"/> (the real clock against the frame
    /// delta); the server and the network step every millisecond. <paramref name="frame"/> runs after each client update.
    /// </summary>
    static void Frames(Harness h, GameClient c, double seconds, double jitterMs, int seed, Func<uint, PlayerInput> input, bool giveDelta, Action<int>? frame = null)
    {
        var rng = new Random(seed);
        double start = h.Clock.Now.TotalSeconds;
        int frames = (int)(seconds * 60);
        long nextMs = 0;
        var due = new long[frames];
        for (int k = 0; k < frames; k++)
        {
            double at = (k + 1) * Frame * 1000 + (rng.NextDouble() * 2 - 1) * jitterMs;
            due[k] = Math.Max((long)Math.Round(at), k == 0 ? 1 : due[k - 1]);
        }
        int next = 0;
        for (long ms = 1; next < frames; ms++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(1));
            h.Server.Update();
            while (next < frames && due[next] <= ms)
            {
                c.Update(input, false, giveDelta ? Frame : double.NaN);
                frame?.Invoke(next);
                next++;
            }
            nextMs = ms;
        }
        _ = start; _ = nextMs;
    }

    static (Harness H, GameClient C) Joined(ClientOptions options, LinkConditions? link = null, int seed = 3, SimConfig? config = null, ServerOptions? server = null)
    {
        var h = new Harness(link ?? new LinkConditions(TimeSpan.FromMilliseconds(30), TimeSpan.Zero, 0), seed, 0, config, server);
        var c = h.AddClient(nonce: 100, options: options);
        h.Run(TimeSpan.FromSeconds(2));
        Assert.Equal(ClientStatus.Connected, c.Status);
        return (h, c);
    }

    // ---- the steady timeline ----

    [Fact]
    public void Steady_clock_runs_one_tick_every_two_frames_and_the_fraction_advances_evenly()
    {
        var (h, c) = Joined(new ClientOptions());
        var ticksPerFrame = new List<int>();
        var advance = new List<double>();
        uint lastTick = c.Tick; int lastJumps = c.LeadJumps;
        float lastFraction = float.NaN;
        double lastTickSeconds = c.CurrentTickSeconds, maxStretch = 0;
        Frames(h, c, 10, 8, 11, Forward, giveDelta: true, k =>
        {
            Assert.True(c.FrameClockSteady);
            var (_, _, f) = c.DrawPair();
            Assert.True(f < 1f, "the fraction never stands at 1");
            int ticks = (int)(c.Tick - lastTick);
            // The lead's slew stretches the tick by a few per cent (it is how the lead is steered): the fraction is measured against the tick in force.
            if (k >= 60 && c.LeadJumps == lastJumps)
            {
                ticksPerFrame.Add(ticks);
                if (float.IsFinite(lastFraction)) advance.Add((f - lastFraction + ticks) * lastTickSeconds / Frame);
                maxStretch = Math.Max(maxStretch, Math.Abs(lastTickSeconds / Tick - 1));
            }
            lastTick = c.Tick; lastJumps = c.LeadJumps; lastFraction = f; lastTickSeconds = c.CurrentTickSeconds;
        });
        int zero = 0, one = 0, two = 0;
        for (int i = 1; i < ticksPerFrame.Count; i++)
        {
            int pair = ticksPerFrame[i - 1] + ticksPerFrame[i];
            if (pair == 1) one++; else if (pair == 0) zero++; else two++;
        }
        output.WriteLine($"{ticksPerFrame.Count} frames: frame pairs with one tick {one}, none {zero}, two or more {two}; fraction advance x tick / delta {advance.Min():F4}..{advance.Max():F4} (want 1); largest lead slew {maxStretch:P1}");
        Assert.True(ticksPerFrame.Count > 400, "enough frames");
        // A slew of s per cent shifts the two-frame pattern once every 1/s ticks; at most that many pairs may hold no tick or two.
        int allowed = (int)Math.Ceiling(maxStretch * ticksPerFrame.Count / 2) + 1;
        Assert.True(zero + two <= allowed, $"one tick per two frames ({zero + two} pairs off, {allowed} allowed by the slew)");
        Assert.All(advance, a => Assert.InRange(a, 0.98, 1.02));
    }

    [Fact]
    public void Old_clock_with_the_same_jitter_steps_unevenly()
    {
        // The record of the fault (D3, F3a): on the wall clock the same frames give 0, 1 or 2 ticks a frame pair and an uneven fraction.
        var (h, c) = Joined(new ClientOptions { SteadyDrawClock = false });
        var advance = new List<double>();
        uint lastTick = c.Tick; float lastFraction = float.NaN;
        Frames(h, c, 10, 8, 11, Forward, giveDelta: true, k =>
        {
            Assert.False(c.FrameClockSteady);
            var (_, _, f) = c.DrawPair();
            int ticks = (int)(c.Tick - lastTick);
            if (k >= 60 && float.IsFinite(lastFraction)) advance.Add(f - lastFraction + ticks);
            lastTick = c.Tick; lastFraction = f;
        });
        output.WriteLine($"old: fraction advance {advance.Min():F4}..{advance.Max():F4}");
        Assert.True(advance.Max() - advance.Min() > 0.3, "the wall clock's jitter shows in the fraction");
    }

    [Fact]
    public void Steady_and_old_clocks_predict_the_same_states_for_the_same_tick_numbers()
    {
        var runs = new List<(Dictionary<uint, PlayerState> States, GameClient C)>();
        foreach (bool steady in new[] { true, false })
        {
            var (h, c) = Joined(new ClientOptions { SteadyDrawClock = steady });
            var states = new Dictionary<uint, PlayerState>();
            Frames(h, c, 10, 8, 5, t => Harness.Scripted(0, t), giveDelta: true, _ => states[c.Tick] = c.Predicted);
            runs.Add((states, c));
        }
        var (a, ca) = runs[0]; var (b, cb) = runs[1];
        int compared = 0, mismatched = 0;
        foreach (var (tick, sa) in a)
        {
            if (!b.TryGetValue(tick, out var sb)) continue;
            compared++;
            if (sa.Position != sb.Position || sa.Velocity != sb.Velocity || sa.Yaw != sb.Yaw) mismatched++;
        }
        output.WriteLine($"compared {compared} ticks, mismatched {mismatched}; ticks steady {ca.Tick} old {cb.Tick}; correction errors max steady {ca.CorrectionErrors.DefaultIfEmpty().Max()} old {cb.CorrectionErrors.DefaultIfEmpty().Max()}");
        Assert.True(compared > 250);
        Assert.Equal(0, mismatched);
        Assert.All(ca.CorrectionErrors, e => Assert.Equal(0f, e));
        Assert.All(cb.CorrectionErrors, e => Assert.Equal(0f, e));
        Assert.InRange((long)ca.Tick - cb.Tick, -1, 1);
    }

    [Theory]
    [InlineData(75, 10, 0.0, 21)]
    [InlineData(75, 10, 0.05, 22)]
    public void Lagged_link_keeps_the_prediction_exact_and_the_lead_as_before(int oneWayMs, int jitterMs, double loss, int seed)
    {
        var results = new List<(GameClient C, double Slack)>();
        foreach (bool steady in new[] { true, false })
        {
            // 5 % loss: the old lead steering, as InputBufferTests does (its about 5 ticks survive several losses in a row).
            var options = new ClientOptions { SteadyDrawClock = steady, SmoothInputLead = loss == 0 };
            var (h, c) = Joined(options, new LinkConditions(TimeSpan.FromMilliseconds(oneWayMs), TimeSpan.FromMilliseconds(jitterMs), loss), seed,
                server: new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) });
            Frames(h, c, 20, 8, seed, t => Harness.Scripted(0, t), giveDelta: true);
            results.Add((c, c.FilteredInputSlack));
        }
        var (s, o) = (results[0].C, results[1].C);
        output.WriteLine($"{oneWayMs}±{jitterMs} ms, loss {loss:P0}: correction errors max steady {s.CorrectionErrors.DefaultIfEmpty().Max():F4} old {o.CorrectionErrors.DefaultIfEmpty().Max():F4}; " +
                         $"missed inputs {s.MissedInputs} / {o.MissedInputs}; lead jumps {s.LeadJumps} / {o.LeadJumps}; filtered slack {results[0].Slack:F1} / {results[1].Slack:F1} ms");
        Assert.All(s.CorrectionErrors, e => Assert.Equal(0f, e));
        Assert.True(s.MissedInputs <= o.MissedInputs + 1);
        Assert.True(s.LeadJumps <= o.LeadJumps + 1);
        if (double.IsFinite(results[0].Slack) && double.IsFinite(results[1].Slack)) Assert.InRange(results[0].Slack - results[1].Slack, -5, 5);
    }

    [Fact]
    public void Update_without_a_frame_delta_reads_the_live_clock_as_before()
    {
        var draws = new List<List<(float F, Vector3 P, float Clip)>>();
        foreach (var options in new[] { new ClientOptions(), new ClientOptions { SteadyDrawClock = false } })
        {
            var (h, c) = Joined(options);
            var list = new List<(float, Vector3, float)>();
            Frames(h, c, 3, 8, 7, Forward, giveDelta: false, _ =>
            {
                Assert.False(c.FrameClockSteady);
                var (_, _, f) = c.DrawPair();
                list.Add((f, c.OwnDrawnPosition(), c.ClipFraction));
            });
            draws.Add(list);
        }
        Assert.Equal(draws[0].Count, draws[1].Count);
        for (int i = 0; i < draws[0].Count; i++) Assert.Equal(draws[1][i], draws[0][i]);
    }

    // ---- the run-on ----

    [Fact]
    public void Run_on_allows_a_quarter_tick_past_a_due_tick_and_keeps_the_teleport_rule()
    {
        const double t = Tick;
        Assert.Equal(1.25f, ViewSmoothing.TickFraction(10 + 0.25 * t, 10, t, 0.25f), 5);
        Assert.Equal(1.25f, ViewSmoothing.TickFraction(10 + 0.6 * t, 10, t, 0.25f), 5);
        Assert.Equal(1.1f, ViewSmoothing.TickFraction(10 + 0.1 * t, 10, t, 0.25f), 4);
        Assert.Equal(0f, ViewSmoothing.TickFraction(10 - 3 * t, 10, t, 0.25f));
        Assert.Equal(1f, ViewSmoothing.TickFraction(10 + 0.25 * t, 10, t), 5);   // the old overload still clamps at 1
        var a = new Vector3(0, 0, 0); var b = new Vector3(0, 1, 0);
        Assert.Equal(new Vector3(0, 1.25f, 0), ViewSmoothing.Interpolate(a, b, 1.25f, 0.25f));
        Assert.Equal(new Vector3(0, 1.25f, 0), ViewSmoothing.Interpolate(a, b, 2f, 0.25f));
        Assert.Equal(new Vector3(0, 4, 0), ViewSmoothing.Interpolate(a, new Vector3(0, 4, 0), 1.25f, 0.25f));   // over 3 m: not crossed
        Assert.Equal(b, ViewSmoothing.Interpolate(a, b, 1.25f));   // the old overload clamps at 1
    }

    // ---- the blend kernel ----

    [Fact]
    public void Blend_kernel_starts_flat_falls_monotonically_and_has_a_small_second_difference()
    {
        var s = new Vector3(1f, 0, 0);
        var (x0, v0) = GameClient.BlendKernel(s, Vector3.Zero, 0, GameClient.DrawBlendRate);
        Assert.Equal(s, x0); Assert.Equal(Vector3.Zero, v0);
        Assert.True(GameClient.BlendKernel(s, Vector3.Zero, 0.24, GameClient.DrawBlendRate).X.X < 0.05f, "under 5 % after 0.24 s");
        foreach (double fps in new[] { 60.0, 144.0 })
        {
            double dt = 1 / fps, maxD2 = 0, prev = 1, prev2 = 1;
            for (int i = 1; i < fps; i++)
            {
                double x = GameClient.BlendKernel(s, Vector3.Zero, i * dt, GameClient.DrawBlendRate).X.X;
                Assert.True(x <= prev + 1e-7, "monotonic");
                if (i >= 2) maxD2 = Math.Max(maxD2, Math.Abs(x - 2 * prev + prev2));
                else maxD2 = Math.Max(maxD2, Math.Abs(x - 2 * prev + 1));   // the frame before the step: x was 1 there too (a step taken up from rest)
                prev2 = prev; prev = x;
            }
            output.WriteLine($"{fps} fps: largest second difference {maxD2:F4} x step");
            Assert.True(maxD2 < (fps == 60 ? 0.07 : 0.02));
        }
    }

    [Fact]
    public void Blend_kernel_superposes_and_keeps_its_velocity_across_a_new_step_unlike_the_old_one()
    {
        var s1 = new Vector3(1f, 0, 0); var s2 = new Vector3(0, 0.6f, 0);
        double t1 = 0.05, t2 = 0.12, r = GameClient.DrawBlendRate;
        var (x1, v1) = GameClient.BlendKernel(s1, Vector3.Zero, t1, r);
        var (xs, _) = GameClient.BlendKernel(x1 + s2, v1, t2 - t1, r);
        var sum = GameClient.BlendKernel(s1, Vector3.Zero, t2, r).X + GameClient.BlendKernel(s2, Vector3.Zero, t2 - t1, r).X;
        Assert.True(Vector3.Distance(xs, sum) < 1e-4f);
        // The velocity just before and just after the new step's add is the same (it starts with zero velocity of its own).
        var (_, vAfter) = GameClient.BlendKernel(x1 + s2, v1, 0, r);
        Assert.Equal(v1, vAfter);
        // The old kernel (linear over 3 ticks, re-seeded): the slope of the remainder jumps at the re-seed.
        double T = 3 * Tick;
        double OldSlope(double remainder) => -remainder / T;
        double before = OldSlope(1 - t1 / T);              // the first step's remainder fading
        double after = OldSlope(1 - t1 / T + 0.6);         // re-seeded with the remainder plus the new step
        Assert.NotEqual(before, after, 3);
    }

    /// <summary>The drawn own position per frame (as the client draws it, no correction fade) while running forward and then strafing: its largest second difference, the largest
    /// step the blend took up, and the largest change of the draw pair's own per-frame motion (the sim's turn).</summary>
    static (double MaxD2, double MaxStep, double VelocityTerm) StrafeTurn(ClientOptions options)
    {
        var (h, c) = Joined(options);
        var drawn = new List<Vector3>(); var pairStep = new List<Vector3>();
        double maxStep = 0;
        uint strafeAt = 0;
        Frames(h, c, 3, 0, 1, t =>
        {
            if (strafeAt == 0) strafeAt = t + 45;
            return t < strafeAt ? new PlayerInput(t, 0, 1, 0f, InputButtons.None) : new PlayerInput(t, 1, 0, 0f, InputButtons.None);
        }, giveDelta: true, k =>
        {
            var (from, to, _) = c.DrawPair();
            drawn.Add(c.OwnDrawnPosition()); pairStep.Add(to.Position - from.Position);
            maxStep = Math.Max(maxStep, c.DrawBlendOffset().Length());
        });
        double maxD2 = 0, velTerm = 0;
        for (int i = 62; i < drawn.Count; i++)
        {
            maxD2 = Math.Max(maxD2, (drawn[i] - 2 * drawn[i - 1] + drawn[i - 2]).Length());
            // The sim's own turn: the draw pair's per-frame motion changing between consecutive pairs (the drawn marine turns onto its new path at once, by design).
            velTerm = Math.Max(velTerm, (pairStep[i] - pairStep[i - 1]).Length() * Frame / Tick);
        }
        return (maxD2, maxStep, velTerm);
    }

    [Fact]
    public void A_new_input_makes_no_kink_in_the_drawn_position_and_the_old_blend_does()
    {
        var spring = StrafeTurn(new ClientOptions());
        var linear = StrafeTurn(new ClientOptions { SmoothDrawBlend = false });
        output.WriteLine($"spring: max second difference {spring.MaxD2 * 100:F2} cm (largest step {spring.MaxStep * 100:F1} cm, velocity term {spring.VelocityTerm * 100:F2} cm); " +
                         $"linear: {linear.MaxD2 * 100:F2} cm (step {linear.MaxStep * 100:F1} cm)");
        Assert.True(spring.MaxD2 <= 0.07 * spring.MaxStep + spring.VelocityTerm + 1e-4, "within the kernel's bound plus the sim's own velocity change");
        Assert.True(linear.MaxD2 > spring.MaxD2, "the old blend's numbers come back with it off");
    }

    // ---- the correction fade ----

    [Fact]
    public void Correction_fade_limit_follows_the_speed_and_the_replay_length()
    {
        float t = (float)Tick;
        Assert.Equal(3f, ViewSmoothing.CorrectionFadeLimit(0, 0, t));
        Assert.Equal(5.4f, ViewSmoothing.CorrectionFadeLimit(16.5f, 6, t), 2);
        Assert.Equal(12f, ViewSmoothing.CorrectionFadeLimit(60, 6, t));
        Assert.Equal(3f, ViewSmoothing.CorrectionFadeLimit(float.NaN, 6, t));
        Assert.Equal(4.3f, ViewSmoothing.CorrectionFadeLimit(10, 8, t), 1);
        var join = new Vector3(4.36f, 0, 0);
        var faded = new CorrectionOffset(); faded.Add(join, 5.4f);
        Assert.Equal(4.36f, faded.Offset.Length(), 4);
        Assert.Equal(4.36f * MathF.Exp(-1f), faded.Step(0.1f).Length(), 3);
        var snapped = new CorrectionOffset(); snapped.Add(join);
        Assert.Equal(Vector3.Zero, snapped.Offset);
        var teleport = new CorrectionOffset(); teleport.Add(new Vector3(30, 0, 0), 12f);
        Assert.Equal(Vector3.Zero, teleport.Offset);
    }

    [Fact]
    public void Correction_limit_is_the_old_three_metres_with_the_option_off()
    {
        foreach (bool aware in new[] { true, false })
        {
            var (h, c) = Joined(new ClientOptions { SpeedAwareFade = aware });
            Frames(h, c, 2, 0, 2, Forward, giveDelta: true);
            output.WriteLine($"speed-aware {aware}: last limit {c.LastCorrectionLimit:F2} m at {c.Predicted.Velocity.Length():F1} m/s");
            if (aware) Assert.True(c.LastCorrectionLimit >= ViewSmoothing.TeleportDistance);
            else Assert.Equal(ViewSmoothing.TeleportDistance, c.LastCorrectionLimit);
        }
    }

    // ---- the landing step (ClientOptions.StopStep) ----

    [Fact]
    public void Stop_step_takes_the_course_from_the_way_the_marine_went_only_at_a_stop()
    {
        var last = new Vector3(0, 10f, 1f);
        var course = new Vector3(0, 10.6f, 0.2f);   // the old pair's line carried on (through the ground)
        var stopped = new Vector3(0, 10.3f, 0f);    // the new pair stands at the landing
        // A stop (the new pair moves less than half as fast): the nearest point of last -> course to the new pair, so the step leaves no overshoot past it.
        var b = GameClient.StopStepCourse(last, course, stopped, newPairStep: 0f, lastPairStep: 1.28f);
        float along = Vector3.Dot(b - last, Vector3.Normalize(course - last));
        float stopAlong = Vector3.Dot(stopped - last, Vector3.Normalize(course - last));
        Assert.True(along <= stopAlong + 1e-4f, "not past the stop point");
        Assert.True(Vector3.Distance(b, stopped) < Vector3.Distance(course, stopped), "nearer the stop than the carried-on course");
        // A steady run (same speed) or a turn (the new pair as fast, another direction): the course itself.
        Assert.Equal(course, GameClient.StopStepCourse(last, course, course, 1.28f, 1.28f));
        Assert.Equal(course, GameClient.StopStepCourse(last, course, new Vector3(0.3f, 10.5f, 0.2f), 1.1f, 1.28f));
        // No last frame: the course.
        Assert.Equal(course, GameClient.StopStepCourse(null, course, stopped, 0f, 1.28f));
    }

    /// <summary>Run forward, then let go of the stick (a stop): how far the drawn position goes past where the predicted marine comes to rest, along the run.</summary>
    static (double Overshoot, List<Vector3> Drawn) RunThenStop(ClientOptions options)
    {
        var (h, c) = Joined(options);
        uint stopAt = 0;
        var drawn = new List<Vector3>();
        Frames(h, c, 3, 0, 4, t =>
        {
            if (stopAt == 0) stopAt = t + 45;
            return t < stopAt ? new PlayerInput(t, 0, 1, 0f, InputButtons.None) : new PlayerInput(t, 0, 0, 0f, InputButtons.None);
        }, giveDelta: true, _ => drawn.Add(c.OwnDrawnPosition()));
        float rest = c.Predicted.Position.Y;
        return (drawn.Max(p => p.Y) - rest, drawn);
    }

    [Fact]
    public void A_stop_does_not_overshoot_with_the_landing_step_and_does_with_it_off()
    {
        // perf-batch1-1209 L4 draws only a movement start at once; a stop is blended in both modes, so the landing step is shown with the default options.
        var on = RunThenStop(new ClientOptions());
        var off = RunThenStop(new ClientOptions { StopStep = false });
        var startBlended = RunThenStop(new ClientOptions { MoveEdgeAtOnce = false });
        output.WriteLine($"overshoot past the rest place: landing step on {on.Overshoot * 100:F2} cm, off {off.Overshoot * 100:F2} cm; with --old-move-edge {startBlended.Overshoot * 100:F2} cm");
        Assert.True(off.Overshoot > 0.02, "the harness stop does overshoot with the option off (otherwise this test proves nothing)");
        Assert.True(on.Overshoot <= off.Overshoot + 1e-4, "never more overshoot with the landing step");
        Assert.True(on.Overshoot < 0.02, "on: under 2 cm past the rest place");
        Assert.True(startBlended.Overshoot < 0.02, "the same with the movement start blended (--old-move-edge)");
    }

    /// <summary>perf-batch1-1209 L4: frame by frame, the own drawn position's step around a movement start (and a stop after it), the frames whose update ran a start's tick, and the client.</summary>
    static (List<double> Steps, List<int> StartFrames, GameClient C) StartThenStop(ClientOptions options, SimConfig? config = null, Func<uint, uint, PlayerInput>? input = null, double seconds = 4)
    {
        var (h, c) = Joined(options, config: config);
        uint startAt = 0;
        var steps = new List<double>();
        var starts = new List<int>();
        Vector3? last = null;
        int startsSeen = c.MoveStarts;
        Frames(h, c, seconds, 0, 5, t =>
        {
            if (startAt == 0) startAt = t + 30;
            if (input is not null) return input(t, startAt);
            bool moving = t >= startAt && t < startAt + 45;
            return new PlayerInput(t, 0, moving ? 1 : 0, 0f, InputButtons.None);
        }, giveDelta: true, k =>
        {
            var p = c.OwnDrawnPosition();
            steps.Add(last is { } l ? Vector3.Distance(p, l) : 0);
            last = p;
            if (c.MoveStarts != startsSeen) { starts.Add(k); startsSeen = c.MoveStarts; }
        });
        return (steps, starts, c);
    }

    static double TickTravel(SimConfig config) => config.RunSpeed * config.TickSeconds;

    [Fact]
    public void A_movement_start_is_drawn_on_the_frame_of_its_tick_and_no_frame_steps_more_than_a_tick()
    {
        var on = StartThenStop(new ClientOptions());
        var off = StartThenStop(new ClientOptions { MoveEdgeAtOnce = false });
        Assert.Single(on.StartFrames);
        Assert.Single(off.StartFrames);
        Assert.Equal(on.StartFrames[0], off.StartFrames[0]);
        int start = on.StartFrames[0];
        output.WriteLine($"start frame step: at once {on.Steps[start] * 1000:F2} mm (the step left in {on.C.LastMoveStartStep * 1000:F2} mm), blended (old) {off.Steps[start] * 1000:F2} mm; next frame {on.Steps[start + 1] * 1000:F2} / {off.Steps[start + 1] * 1000:F2} mm");
        Assert.Equal(1, on.C.MoveStartsAtOnce);
        Assert.Equal(0, off.C.MoveStartsAtOnce);
        Assert.True(on.Steps[start] > 1e-3, "at once: the drawn marine moves on the frame whose update ran the start's tick");
        Assert.True(off.Steps[start] < on.Steps[start], "blended (old): less movement on that frame");
        Assert.Equal(on.Steps.Take(start), off.Steps.Take(start));   // identical up to the start frame: only the start differs
        // The bound below is a ceiling both modes keep, not what tells them apart (the start frame above does): the largest frame step is under a tick's travel at run speed either way.
        double tickTravel = TickTravel(new SimConfig());
        output.WriteLine($"largest frame step: at once {on.Steps.Max() * 1000:F2} mm, blended {off.Steps.Max() * 1000:F2} mm (one tick at run speed {tickTravel * 1000:F1} mm)");
        Assert.True(on.Steps.Max() <= tickTravel, "at once: no frame steps more than a tick's travel at run speed");
        Assert.True(off.Steps.Max() <= tickTravel, "blended: the same ceiling");
    }

    [Fact]
    public void Start_drawn_at_once_needs_one_tick_and_a_step_within_a_tick_of_travel()
    {
        const float bound = 5f / 30f;
        Assert.True(GameClient.StartDrawnAtOnce(true, 1, 0.05f, bound));
        Assert.True(GameClient.StartDrawnAtOnce(true, 1, bound, bound));
        Assert.False(GameClient.StartDrawnAtOnce(true, 2, 0.05f, bound), "two ticks in one update: blended");
        Assert.False(GameClient.StartDrawnAtOnce(true, 4, 0.05f, bound), "a long frame's ticks: blended");
        Assert.False(GameClient.StartDrawnAtOnce(true, 1, 0.36f, bound), "a step over a tick's travel (an evade, a launch): blended");
        Assert.False(GameClient.StartDrawnAtOnce(true, 1, null, bound), "not drawn ahead: blended");
        Assert.False(GameClient.StartDrawnAtOnce(true, 1, float.NaN, bound));
        Assert.False(GameClient.StartDrawnAtOnce(false, 1, 0.05f, bound), "no start: blended");
        Assert.True(GameClient.MoveStart(false, true));
        Assert.False(GameClient.MoveStart(true, false), "a stop is not drawn at once");
        Assert.False(GameClient.MoveStart(null, true));
        Assert.False(GameClient.MoveStart(true, true));
    }

    /// <summary>
    /// perf-batch1-1209 L4 repair (review finding 4): frames at 60 fps with one frame <paramref name="hitchMs"/> late (its delta says so: a hitch, a long frame), the movement starting
    /// at the <paramref name="startOffset"/>-th tick that late frame's update runs. Returns the drawn position per frame, the frame of the start and the client.
    /// </summary>
    static (List<Vector3> Drawn, int StartFrame, int HitchFrame, GameClient C) StartInLongFrame(ClientOptions options, int hitchMs, uint startOffset)
    {
        var (h, c) = Joined(options);
        const int frames = 150, hitchFrame = 90;
        uint startAt = uint.MaxValue;
        var drawn = new List<Vector3>();
        int startFrame = -1, startsSeen = c.MoveStarts;
        var due = new long[frames];
        for (int k = 0; k < frames; k++) due[k] = (long)Math.Round((k + 1) * Frame * 1000) + (k >= hitchFrame ? hitchMs : 0);
        int next = 0;
        for (long ms = 1; next < frames; ms++)
        {
            h.Clock.Advance(TimeSpan.FromMilliseconds(1));
            h.Server.Update();
            while (next < frames && due[next] <= ms)
            {
                if (next == hitchFrame) startAt = c.Tick + startOffset;   // the late frame's update runs ticks c.Tick + 1, + 2, ...: the move starts at one of them
                double delta = next == 0 ? Frame : (due[next] - due[next - 1]) / 1000.0;
                c.Update(t => new PlayerInput(t, 0, t >= startAt ? 1 : 0, 0f, InputButtons.None), false, delta);
                drawn.Add(c.OwnDrawnPosition());
                if (c.MoveStarts != startsSeen) { startFrame = next; startsSeen = c.MoveStarts; }
                next++;
            }
        }
        return (drawn, startFrame, hitchFrame, c);
    }

    [Theory]
    [InlineData(50, 1u)]    // a 67 ms frame: two ticks, the start in the first
    [InlineData(130, 2u)]   // a 147 ms frame: four ticks, the start in the second (the review's probe: 359 mm in one frame drawn at once)
    public void A_start_inside_a_long_frame_is_blended_as_before(int hitchMs, uint startOffset)
    {
        var on = StartInLongFrame(new ClientOptions(), hitchMs, startOffset);
        var off = StartInLongFrame(new ClientOptions { MoveEdgeAtOnce = false }, hitchMs, startOffset);
        Assert.Equal(on.HitchFrame, on.StartFrame);
        Assert.Equal(1, on.C.MoveStarts);
        Assert.Equal(0, on.C.MoveStartsAtOnce);
        int k = on.StartFrame;
        double step = Vector3.Distance(on.Drawn[k], on.Drawn[k - 1]);
        output.WriteLine($"{hitchMs} ms late frame, start at its tick {startOffset}: the frame steps {step * 1000:F1} mm, the step the blend took up {on.C.LastMoveStartStep * 1000:F1} mm; drawn at once {on.C.MoveStartsAtOnce}");
        Assert.True(on.C.LastMoveStartStep > 0f, "the start had a step to blend");
        Assert.Equal(off.Drawn, on.Drawn);   // blended exactly as with --old-move-edge, every frame
    }

    [Theory]
    [InlineData(1, 1, 0)]    // the Tactical class's roll, Jump pressed for one tick with the start: its step (spec: 562 mm) is over a tick's travel, so it blends
    [InlineData(0, 10, 1)]   // the Assault class's jump pack, Jump held 10 ticks with the start (the take-off): its step (spec: 55 mm) is within a tick, so it is drawn at once
    public void A_start_together_with_an_evade_or_a_jump_pack_launch_blends_or_stays_within_a_tick(int playerClass, int jumpTicks, int drawnAtOnce)
    {
        var config = EvadeTests.Config;
        PlayerInput Input(uint t, uint startAt) =>
            new(t, 0, t >= startAt ? 1 : 0, 0f, t >= startAt && t < startAt + jumpTicks ? InputButtons.Jump : InputButtons.None);
        var on = StartThenStop(new ClientOptions { RequestedClass = (byte)playerClass }, config, Input, seconds: 3);
        var off = StartThenStop(new ClientOptions { RequestedClass = (byte)playerClass, MoveEdgeAtOnce = false }, config, Input, seconds: 3);
        Assert.Single(on.StartFrames);
        int start = on.StartFrames[0];
        Assert.Equal(start, off.StartFrames.Single());
        double tickTravel = TickTravel(config);
        double extra = on.Steps[start] - off.Steps[start];
        output.WriteLine($"class {playerClass}: start step left {on.C.LastMoveStartStep * 1000:F1} mm, drawn at once {on.C.MoveStartsAtOnce}; start frame step {on.Steps[start] * 1000:F1} mm against {off.Steps[start] * 1000:F1} blended; " +
                         $"evading {Evade.Evading(on.C.Predicted)}, grounded {on.C.Predicted.Grounded}; largest frame step {on.Steps.Max() * 1000:F1} / {off.Steps.Max() * 1000:F1} mm");
        Assert.True(off.Steps.Max() > tickTravel, "the evade or the launch did happen (frames step faster than a run; otherwise this test proves nothing)");
        Assert.True(on.C.MoveStartsAtOnce == 0 || on.C.LastMoveStartStep <= tickTravel, "drawn at once only with a step within a tick's travel at run speed");
        Assert.True(Math.Abs(extra) <= tickTravel + 1e-4, "the start frame differs from the blended draw by at most a tick's travel");
        Assert.Equal(on.Steps.Take(start), off.Steps.Take(start));
        // perf-batch1 re-review finding 4: each case's outcome pinned, not "either".
        Assert.Equal(drawnAtOnce, on.C.MoveStartsAtOnce);
        if (drawnAtOnce == 0) Assert.Equal(off.Steps, on.Steps);   // the roll blends exactly as with --old-move-edge, every frame
        else Assert.True(on.C.LastMoveStartStep <= tickTravel, "the take-off's step is within a tick's travel");
    }

    [Fact]
    public void The_landing_step_leaves_a_steady_run_and_a_turn_alone()
    {
        // The strafe turn of the blend test: the new pair is as fast as the old one, so the course is the same with the option on or off, frame for frame.
        List<Vector3> Drawn(ClientOptions o)
        {
            var (h, c) = Joined(o);
            var list = new List<Vector3>();
            uint turnAt = 0;
            Frames(h, c, 3, 0, 1, t =>
            {
                if (turnAt == 0) turnAt = t + 45;
                return t < turnAt ? new PlayerInput(t, 0, 1, 0f, InputButtons.None) : new PlayerInput(t, 1, 1, 0f, InputButtons.None);
            }, giveDelta: true, _ => list.Add(c.OwnDrawnPosition()));
            return list;
        }
        var on = Drawn(new ClientOptions()); var off = Drawn(new ClientOptions { StopStep = false });
        Assert.Equal(off.Count, on.Count);
        double worst = 0;
        for (int i = 0; i < on.Count; i++) worst = Math.Max(worst, Vector3.Distance(on[i], off[i]));
        output.WriteLine($"run and turn: largest difference on vs off {worst * 1000:F3} mm");
        Assert.True(worst < 1e-4);
    }

    // ---- a correction between 3 m and the fade limit (the speed-aware fade in a real reconciliation) ----

    /// <summary>A server transport that drops every packet both ways while <see cref="Dropping"/> (the link lost for a while).</summary>
    sealed class DropLink(IServerTransport inner) : IServerTransport
    {
        public bool Dropping;
        public void Send(int connection, byte[] packet) { if (!Dropping) inner.Send(connection, packet); }
        public bool TryReceive(out int connection, out byte[] packet)
        {
            while (inner.TryReceive(out connection, out packet)) if (!Dropping) return true;
            return false;
        }
        public void Disconnect(int connection) => inner.Disconnect(connection);
        public void Pin(int connection) => inner.Pin(connection);
    }

    /// <summary>
    /// A fast marine (30 m/s) runs forward; the link is lost both ways for <paramref name="dropMs"/> while the client turns back, so the server runs on forward (it repeats the last
    /// input) and the client's prediction goes the other way: the first reconciliation after it corrects by metres. Returns the largest correction and its fade limit.
    /// </summary>
    static (float Correction, float Limit) LostUplinkCorrection(int dropMs, bool speedAware)
    {
        var config = new SimConfig() with { RunSpeed = 30f, StrafeSpeed = 30f, BackSpeed = 30f, SprintSpeed = 30f, MaxAcceleration = 1000f, GroundTimeToMaxSpeed = 0.01f };
        DropLink? drop = null;
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(30), TimeSpan.Zero, 0), 5, 0, config, new ServerOptions { PeerTimeout = TimeSpan.FromMinutes(5) },
            wrapServer: t => drop = new DropLink(t));
        var c = h.AddClient(nonce: 100, options: new ClientOptions { SpeedAwareFade = speedAware });
        h.Run(TimeSpan.FromSeconds(2));
        Assert.Equal(ClientStatus.Connected, c.Status);
        bool back = false;
        float best = 0f, bestLimit = 0f;
        int serial = c.CorrectionSerial;
        for (int ms = 0; ms < 2500; ms++)
        {
            if (ms == 1000) { drop!.Dropping = true; back = true; }
            if (ms == 1000 + dropMs) drop!.Dropping = false;
            if (ms == 1000 + dropMs + 300) back = false;
            h.Clock.Advance(TimeSpan.FromMilliseconds(1));
            h.Server.Update();
            if (ms % 16 != 0) continue;
            c.Update(t => new PlayerInput(t, 0, back ? -1 : 1, 0f, InputButtons.None), false, 1.0 / 60);
            if (c.CorrectionSerial != serial)
            {
                serial = c.CorrectionSerial;
                float l = c.LastCorrection.Length();
                if (l > best) { best = l; bestLimit = c.LastCorrectionLimit; }
            }
        }
        return (best, bestLimit);
    }

    [Fact]
    public void A_correction_between_three_metres_and_the_fade_limit_fades_and_the_old_limit_snaps_it()
    {
        // With the link lost both ways no snapshot corrects the client meanwhile, so the first one after it carries the whole difference (the server ran on forward).
        foreach (int dropMs in new[] { 40, 60, 80, 100, 120, 140, 170, 200 })
        {
            var (corr, limit) = LostUplinkCorrection(dropMs, speedAware: true);
            output.WriteLine($"link lost {dropMs} ms: largest correction {corr:F2} m, its fade limit {limit:F2} m");
            if (corr <= ViewSmoothing.TeleportDistance || corr > limit) continue;
            // The renderer's fade keeps it (the drawn marine does not snap) ...
            var faded = new CorrectionOffset(); faded.Add(new Vector3(corr, 0, 0), limit);
            Assert.Equal(corr, faded.Offset.Length(), 3);
            // ... and the same loss with the option off reports the fixed limit, so the same correction snaps.
            var (corrOff, limitOff) = LostUplinkCorrection(dropMs, speedAware: false);
            Assert.Equal(ViewSmoothing.TeleportDistance, limitOff);
            // The same loss gives the same correction (the option changes only the limit), so the off side is a real over-3 m case, not skipped silently.
            Assert.True(corrOff > ViewSmoothing.TeleportDistance, $"the off run's correction {corrOff:F2} m should also be over 3 m");
            var snapped = new CorrectionOffset(); snapped.Add(new Vector3(corrOff, 0, 0), limitOff);
            Assert.Equal(Vector3.Zero, snapped.Offset);
            return;
        }
        Assert.Fail("no lost-link window gave a correction between 3 m and its fade limit");
    }

    // ---- a respawn snaps (re-review N2) ----

    [Fact]
    public void A_round_respawn_reconciles_at_the_fixed_three_metre_limit()
    {
        // Short rounds (as SpreadTests): at each restart the server moves every living player to a spawn in one tick (World.StartRound). The reconciliation that carries it
        // must use the fixed 3 m limit, so a fast player is snapped to the spawn, not slid there; between restarts the speed-aware limit applies as usual.
        // A fast marine (30 m/s), so the speed-aware limit would be well over 3 m at the respawn: only the respawn rule keeps it at 3.
        var rules = new SmSim.MatchRules { TimeLimit = 2f, CountdownTime = 0.5f, RestartDelay = 0.3f, ScoreLimit = 1000 };
        var config = new SimConfig() with { RunSpeed = 30f, StrafeSpeed = 30f, BackSpeed = 30f, SprintSpeed = 30f, MaxAcceleration = 1000f, GroundTimeToMaxSpeed = 0.01f };
        var h = new Harness(new LinkConditions(TimeSpan.FromMilliseconds(40), TimeSpan.FromMilliseconds(5), 0), 9, 0, config,
            new ServerOptions { Match = rules, PeerTimeout = TimeSpan.FromMinutes(5) });
        var a = h.AddClient(nonce: 100, options: new ClientOptions { RequestedSide = Team.SpaceMarines });
        h.AddClient(nonce: 101, options: new ClientOptions { RequestedSide = Team.Chaos });
        var atRespawn = new List<float>();
        float otherMax = 0f;
        int seen = 0, serial = 0;
        h.Run(TimeSpan.FromSeconds(8), (i, t) => new PlayerInput(t, MathF.Sin(t * 0.2f), i == 0 ? 1 : 0, 0f, InputButtons.None), () =>
        {
            if (a.CorrectionSerial == serial) return;
            serial = a.CorrectionSerial;
            int n = a.SpreadOutcomes[(int)SpreadReconcile.Outcome.RoundRespawn];
            if (n != seen) { seen = n; atRespawn.Add(a.LastCorrectionLimit); }
            else otherMax = MathF.Max(otherMax, a.LastCorrectionLimit);
        });
        output.WriteLine($"round respawns seen {atRespawn.Count}; correction limits at them: {string.Join(", ", atRespawn.Select(x => x.ToString("F2")))}; largest limit between them {otherMax:F2} m");
        Assert.True(atRespawn.Count >= 2, "the short rounds restarted at least twice");
        Assert.True(otherMax > ViewSmoothing.TeleportDistance, "between respawns the fast marine's limit is speed-aware (over 3 m), so the respawn rule is what keeps it at 3");
        Assert.All(atRespawn, limit => Assert.Equal(ViewSmoothing.TeleportDistance, limit));
    }

    // ---- a replayed demo keeps the live clock ----

    [Fact]
    public void A_replayed_demo_keeps_the_live_clock_path()
    {
        // The Godot client passes no frame delta while a demo plays (its DemoClock advances by the frame delta itself): the ticks and the drawn fraction are exactly the old
        // clock's, with or without the option, frame for frame.
        var lists = new List<List<(uint Tick, float Fraction)>>();
        foreach (var options in new[] { new ClientOptions(), new ClientOptions { SteadyDrawClock = false } })
        {
            var (h, c) = Joined(options);
            var list = new List<(uint, float)>();
            Frames(h, c, 3, 0, 9, Forward, giveDelta: false, _ =>
            {
                Assert.False(c.FrameClockSteady);
                list.Add((c.Tick, c.DrawPair().Fraction));
            });
            lists.Add(list);
        }
        Assert.Equal(lists[1], lists[0]);
    }
}
