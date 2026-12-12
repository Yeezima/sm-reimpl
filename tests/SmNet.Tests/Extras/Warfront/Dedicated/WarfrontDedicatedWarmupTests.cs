using System.Diagnostics;
using SmServer;
using SmSim;

namespace SmNet.Tests.Extras.Warfront.Dedicated;

/// <summary>Warfront dedicated server, map warm-up: the supervisor starts the low-priority <c>--warfront-prebuild</c> child once after a stage has run a while (dedicated only), never restarts it, and stops it with the stage; the child's loop builds each map in turn. Synthetic folders, fake children, nothing binds.</summary>
public class WarfrontDedicatedWarmupTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-wf-warm-" + Guid.NewGuid().ToString("N"));

    public WarfrontDedicatedWarmupTests() { Directory.CreateDirectory(_dir); WarfrontRunFiles.NewRun(_dir, 1234UL); }
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    sealed class Child(string dir, int code, int runMs, bool obeysStopFile) : IWarfrontStageProcess
    {
        readonly Stopwatch _w = Stopwatch.StartNew();
        public bool Killed;
        public int ExitCode => code;
        public bool WaitForExit(int ms)
        {
            var until = Stopwatch.StartNew();
            while (true)
            {
                if (Killed) return true;
                if (obeysStopFile && File.Exists(Path.Combine(dir, WarfrontRunFiles.StopFile))) return true;
                if (runMs >= 0 && _w.ElapsedMilliseconds >= runMs) return true;
                if (ms >= 0 && until.ElapsedMilliseconds >= ms) return false;
                Thread.Sleep(2);
            }
        }
        public void Kill() => Killed = true;
        public void Dispose() { }
    }

    sealed class StageLauncher(string dir, params (int Code, int RunMs)[] script) : IWarfrontStageLauncher
    {
        readonly Queue<(int Code, int RunMs)> _script = new(script);
        public int Starts;
        public IWarfrontStageProcess Start(string map)
        {
            Starts++;
            var next = _script.Count > 0 ? _script.Dequeue() : (Code: 0, RunMs: -1);
            return new Child(dir, next.Code, next.RunMs, obeysStopFile: true);
        }
    }

    /// <summary>
    /// flaky-tests-1212 S4: a stage child that ends on a condition, not on wall time. The 250 ms of wall clock the stages used to run could pass without one supervisor
    /// poll while the stage was at least <c>PrebuildAfter</c> old (a descheduled test thread in a full run), so no warm-up ever started. This one counts the supervisor's
    /// polls (<see cref="IWarfrontStageProcess.WaitForExit"/> calls) and leaves only after <see cref="PollsAfterAge"/> of them that began once it was <see cref="AgeMs"/> old
    /// have answered "still running" (its age never exceeds the supervisor's watch, which starts before <c>launcher.Start</c>, so after each of those answers the
    /// supervisor had the warm-up window open: 100 ms against <c>PrebuildAfter</c> 60 ms) and once
    /// <paramref name="also"/> holds (null: nothing more). A 60 s hang bound ends it anyway, so a missing warm-up fails the test's assertions instead of hanging.
    /// With <paramref name="pollsBeforeEnd"/> it instead answers "still running" to exactly that many polls, whatever its age, and ends at the next one.
    /// </summary>
    sealed class PolledStage(int code, Func<bool>? also, int? pollsBeforeEnd = null) : IWarfrontStageProcess
    {
        public const int AgeMs = 100, PollsAfterAge = 3;
        public static readonly TimeSpan HangBound = TimeSpan.FromSeconds(60);
        readonly Stopwatch _w = Stopwatch.StartNew();
        public int Polls, PollsOld;
        public bool HitHangBound;
        public int ExitCode => code;
        public bool WaitForExit(int ms)
        {
            Polls++;
            if (_w.ElapsedMilliseconds >= AgeMs) PollsOld++;
            if (pollsBeforeEnd is { } n) { if (Polls > n) return true; }
            else if (PollsOld > PollsAfterAge && (also is null || also())) return true;   // more than 3: the polls before this one each gave the supervisor its window
            if (_w.Elapsed >= HangBound) { HitHangBound = true; return true; }
            Thread.Sleep(Math.Clamp(ms, 0, 5));
            return false;
        }
        public void Kill() { }
        public void Dispose() { }
    }

    sealed class PolledStageLauncher(params (int Code, Func<bool>? Also)[] script) : IWarfrontStageLauncher
    {
        readonly Queue<(int Code, Func<bool>? Also)> _script = new(script);
        public readonly List<PolledStage> Stages = [];
        public int? PollsBeforeEnd;
        public IWarfrontStageProcess Start(string map)
        {
            var (code, also) = _script.Dequeue();   // the tests' scripts end the loop with a code other than the next-stage one
            var s = new PolledStage(code, also, PollsBeforeEnd);
            Stages.Add(s);
            return s;
        }
        public string Describe() => string.Join("; ", Stages.Select((s, i) => $"stage {i + 1}: {s.Polls} polls, {s.PollsOld} at {PolledStage.AgeMs} ms or older{(s.HitHangBound ? ", ended by the 60 s hang bound" : "")}"));
    }

    sealed class PrebuildLauncher(int code, int runMs) : IWarfrontPrebuildLauncher
    {
        public readonly List<Child> Children = [];
        public IWarfrontStageProcess Start() { var c = new Child(_dirNone, code, runMs, obeysStopFile: false); Children.Add(c); return c; }
        const string _dirNone = "";
    }

    static WarfrontSupervisorTiming Fast() => new()
    {
        Backoff = [TimeSpan.FromMilliseconds(10)], StableAfter = TimeSpan.FromSeconds(10), StopGrace = TimeSpan.FromMilliseconds(300),
        PollMilliseconds = 5, PrebuildAfter = TimeSpan.FromMilliseconds(60),
    };

    [Fact]
    public void The_warmup_starts_once_after_the_first_stage_has_run_a_while_in_dedicated_mode_and_stops_with_the_supervisor()
    {
        var stages = new StageLauncher(_dir);   // one stage that runs until asked
        var pre = new PrebuildLauncher(0, -1);
        var log = new System.Collections.Concurrent.ConcurrentQueue<string>();
        using var stop = new ManualResetEventSlim();
        // review N3 (flaky-tests-1212): the loop on its own thread, not the pool (in a full run the loaded pool started the loop's Task.Run more than 5 s late, series-37
        // integration, and 60 s was outrun by such a pool elsewhere in this batch); the wait for the warm-up is a 10-minute hang-only bound.
        var task = WarfrontDedicatedSupervisorTests.OwnThread(() => WarfrontSupervisor.Loop(_dir, stages, true, Fast(), stop, log.Enqueue, pre));
        Assert.True(SpinWait.SpinUntil(() => pre.Children.Count == 1, TimeSpan.FromMinutes(10)), $"no warm-up child (hang-only bound, 10 min); loop task {task.Status}; log: {string.Join(" | ", log)}");
        Thread.Sleep(100);
        Assert.Single(pre.Children);
        Assert.False(pre.Children[0].Killed);
        stop.Set();
        Assert.True(task.Wait(TimeSpan.FromSeconds(10)));
        Assert.Equal(0, task.Result);
        Assert.True(pre.Children[0].Killed);   // the supervisor's stop ends it too
        Assert.Contains(log, l => l.Contains("map warm-up started"));
        Assert.Contains(log, l => l.Contains("map warm-up stopped"));
    }

    [Fact]
    public void It_does_not_start_before_a_stage_has_run_long_enough()
    {
        // flaky-tests-1212 (the reverse of S4): a stage that answers "still running" to 3 supervisor polls and then ends, against a PrebuildAfter of 10 s in this test.
        // It used to be a 10 ms stage against 60 ms: a loop thread descheduled for about 55 ms right after a "still running" answer found the stage old enough and
        // started the warm-up. The supervisor still asks at every poll whether the stage is old enough; the stage's polls finish long before 10 s.
        var stages = new PolledStageLauncher((0, null)) { PollsBeforeEnd = 3 };
        var pre = new PrebuildLauncher(0, -1);
        var log = new List<string>();
        using var stop = new ManualResetEventSlim();
        var watch = Stopwatch.StartNew();
        Assert.Equal(0, WarfrontSupervisor.Loop(_dir, stages, true, Fast() with { PrebuildAfter = TimeSpan.FromSeconds(10) }, stop, log.Add, pre));
        Assert.True(pre.Children.Count == 0, $"{pre.Children.Count} warm-up children after {watch.Elapsed.TotalSeconds:0.0} s; {stages.Describe()}; log: {string.Join(" | ", log)}");
        Assert.True(stages.Stages.Single().Polls == 4, stages.Describe());   // 3 "still running" answers, each followed by the supervisor's age check, then the end
    }

    [Fact]
    public void Player_hosted_mode_never_starts_it()
    {
        var stages = new StageLauncher(_dir, (0, 200));
        var pre = new PrebuildLauncher(0, -1);
        using var stop = new ManualResetEventSlim();
        Assert.Equal(0, WarfrontSupervisor.Loop(_dir, stages, dedicated: false, Fast(), stop, _ => { }, pre));
        Assert.Empty(pre.Children);
    }

    [Fact]
    public void A_failed_warmup_is_logged_once_and_not_restarted_while_stages_go_on()
    {
        // stage 1 runs until the warm-up (started once the stage is 60 ms old, failing at once) has been seen ending, and asks for the next stage; stage 2 gives the
        // supervisor the same open window for 3 polls and leaves cleanly. Both end on polls, not wall time (PolledStage, flaky-tests-1212 S4).
        var log = new List<string>();
        var stages = new PolledStageLauncher((ServerCommandLine.WarfrontStageExit, () => log.Any(l => l.Contains("code 7"))), (0, null));
        var pre = new PrebuildLauncher(7, 0);
        using var stop = new ManualResetEventSlim();
        Assert.Equal(0, WarfrontSupervisor.Loop(_dir, stages, true, Fast(), stop, log.Add, pre));
        Assert.True(stages.Stages.Count == 2, stages.Describe());
        Assert.True(pre.Children.Count == 1, $"{pre.Children.Count} warm-up children; {stages.Describe()}; log: {string.Join(" | ", log)}");   // once per supervisor, also not after its failure or on the second stage
        Assert.Single(log, l => l.Contains("code 7") && l.Contains("not restarted"));
        Assert.DoesNotContain(stages.Stages, s => s.HitHangBound);
    }

    [Fact]
    public void A_finished_warmup_is_logged_and_the_loop_ends_with_the_stage_not_the_warmup()
    {
        var log = new List<string>();
        var stages = new PolledStageLauncher((0, () => log.Any(l => l.Contains("map warm-up finished after"))));   // ends on polls once the warm-up's end was logged (S4)
        var pre = new PrebuildLauncher(0, 0);
        using var stop = new ManualResetEventSlim();
        Assert.Equal(0, WarfrontSupervisor.Loop(_dir, stages, true, Fast(), stop, log.Add, pre));
        Assert.True(log.Count(l => l.Contains("map warm-up finished after")) == 1, $"{stages.Describe()}; log: {string.Join(" | ", log)}");
        Assert.DoesNotContain(stages.Stages, s => s.HitHangBound);
    }

    [Fact]
    public void The_child_gets_the_supervisors_arguments_with_the_prebuild_flag_and_no_stage_flags()
    {
        var child = WarfrontSupervisor.PrebuildArguments(["--warfront-dedicated", "--bind", "127.0.0.1", "--map", "x", "--warfront-new", "--warfront-stage"]);
        Assert.Equal(["--warfront-dedicated", "--bind", "127.0.0.1", "--warfront-prebuild"], child);
        Assert.True(ServerCommandLine.TryParse(child.ToArray(), out var a, out string error), error);
        Assert.True(a.WarfrontPrebuild); Assert.False(a.WarfrontStage);
    }

    [Fact]
    public void The_prebuild_flag_needs_dedicated_and_is_not_a_stage()
    {
        Assert.False(ServerCommandLine.TryParse(["--content", "warfront", "--warfront-prebuild"], out _, out string e1));
        Assert.Contains("--warfront-dedicated", e1);
        Assert.False(ServerCommandLine.TryParse(["--warfront-dedicated", "--warfront-stage", "--warfront-prebuild"], out _, out _));
    }

    // ---- the child's loop ----

    [Fact]
    public void The_prebuild_loop_builds_every_map_in_order_one_at_a_time_and_continues_after_a_failure()
    {
        var built = new List<string>();
        var log = new List<string>();
        int code = WarfrontPrebuildRun.Run(["a", "b", "c"], (name, _) =>
        {
            built.Add(name);
            if (name == "b") throw new InvalidOperationException("no data");
            return name + ": ok";
        }, () => false, log.Add, () => 300L * 1024 * 1024);
        Assert.Equal(["a", "b", "c"], built);
        Assert.Equal(1, code);   // one failed
        Assert.Contains(log, l => l.Contains("b failed") && l.Contains("no data"));
        Assert.Contains(log, l => l.Contains("2 of 3 maps, 1 failed") && l.Contains("peak working set 300 MB"));
    }

    [Fact]
    public void The_prebuild_loop_exits_zero_when_all_are_built_and_stops_between_maps_when_asked()
    {
        Assert.Equal(0, WarfrontPrebuildRun.Run(["a", "b"], (n, _) => n, () => false, _ => { }));
        var built = new List<string>();
        var log = new List<string>();
        bool stopNow = false;
        int code = WarfrontPrebuildRun.Run(["a", "b", "c"], (n, _) => { built.Add(n); stopNow = true; return n; }, () => stopNow, log.Add);
        Assert.Equal(["a"], built);
        Assert.Equal(0, code);
        Assert.Contains(log, l => l.Contains("stopped before b"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Concurrent_writers_of_one_cache_file_never_leave_a_reader_a_partial_file()
    {
        // The prebuild child and a stage may build the same map at once: every writer goes through its own temp file and a rename.
        var slot = SmSim.Extras.Warfront.Maps.WarfrontSlots.All[0];
        var build = SmSim.Extras.Warfront.Maps.WarfrontSlots.Build(slot);
        string dir = Path.Combine(Path.GetTempPath(), "sm-wf-warm-cache-" + Guid.NewGuid().ToString("N"));
        try
        {
            Func<SmSim.Extras.Warfront.Maps.WarfrontSlot, (SmSim.Extras.Musou.Ashfall.AshfallLevel, SmSim.Extras.Musou.Ashfall.AshfallDressing)> gen = _ => (build.Level, build.Dressing);
            var writers = Enumerable.Range(0, 4).Select(w => Task.Run(() =>
            {
                for (int i = 0; i < 3; i++) SmContent.Extras.Warfront.Maps.WarfrontLayoutCache.LoadOrGenerate(slot, dir, "dotnet", gen, out _);
            })).ToArray();
            Assert.True(Task.WaitAll(writers, TimeSpan.FromSeconds(120)));   // bounded: fails instead of hanging
            string path = SmContent.Extras.Warfront.Maps.WarfrontLayoutCache.PathIn(dir, slot, "dotnet");
            Assert.True(File.Exists(path));
            Assert.Empty(Directory.GetFiles(dir, "*.tmp"));   // no leftover temp file
            var read = SmContent.Extras.Warfront.Maps.WarfrontSharedCache.TryRead(dir, slot, "dotnet", out string note);
            Assert.NotNull(read);
            Assert.Equal(build.Level.Hash, read!.Value.Level.Hash);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void The_warmup_covers_every_slot()
    {
        Assert.Equal(11, WarfrontPrebuildRun.Names.Count);
        Assert.Equal(WarfrontPrebuildRun.Names.Count, WarfrontPrebuildRun.Names.Distinct().Count());
    }
}
