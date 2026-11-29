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
}
