using System.Diagnostics;
using SmServer;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.Warfront.Stage;

/// <summary>Warfront perf pass: the autosave's off-thread writer keeps the order of the saves, replaces a waiting text with the latest, and has everything on disk after <see cref="WarfrontAsyncWriter.Flush"/>.</summary>
public class WarfrontAsyncWriterTests(ITestOutputHelper output) : IDisposable
{
    readonly string _dir = CreateDir();
    readonly List<string> _log = new();
    /// <summary>
    /// A hang guard only. The writer drains on the thread pool, which a parallel full test run starves: flaky-tests-1208 found it starved past 10 s (Flush's own default, a failing-disk bound,
    /// unchanged), and flaky-tests-1212b saw <c>TwoFilesBothLand</c> fail its 60 s flush in a full run with a test loop alongside. These tests check what lands on disk and in what order, not how
    /// soon the pool runs the drain, so they wait up to 10 minutes and say on failure whether the pool ran anything at all meanwhile.
    /// </summary>
    const int HangMs = 600_000;

    static string CreateDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "sm-wf-async-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    /// <summary>Flush under the hang guard. A probe queued on the pool with the flush tells a starved pool (the probe never ran either) from a writer stuck while the pool runs.</summary>
    void Flushed(WarfrontAsyncWriter w, string step)
    {
        var clock = Stopwatch.StartNew();
        long probe = -1;
        ThreadPool.UnsafeQueueUserWorkItem(_ => Interlocked.Exchange(ref probe, clock.ElapsedMilliseconds), null);
        bool done = w.Flush(HangMs);
        long ran = Interlocked.Read(ref probe);
        output.WriteLine($"{step}: flush {clock.ElapsedMilliseconds} ms, pool probe {(ran < 0 ? "not run yet" : $"ran after {ran} ms")}, written {w.Written}, failed {w.Failed}");
        Assert.True(done, $"hang guard: {step}: Flush did not finish in {HangMs / 1000} s; written {w.Written}, failed {w.Failed}; a pool item queued with the flush "
            + (ran < 0 ? "never ran either (the thread pool is starved)" : $"ran after {ran} ms (the pool runs: the writer is stuck)"));
    }

    [Fact]
    public void FlushLeavesTheLatestTextOnDiskAndNoTempFile()
    {
        var w = new WarfrontAsyncWriter(_log.Add);
        string path = Path.Combine(_dir, "run.json");
        for (int i = 0; i < 200; i++) w.Submit(path, "version " + i);
        Flushed(w, "200 versions of one file");
        Assert.Equal("version 199", File.ReadAllText(path));
        Assert.False(File.Exists(path + ".tmp"));
        Assert.Empty(_log);
        Assert.True(w.Written >= 1 && w.Written <= 200);
    }

    [Fact]
    public void TwoFilesBothLand()
    {
        var w = new WarfrontAsyncWriter(_log.Add);
        string a = Path.Combine(_dir, "squads.json"), b = Path.Combine(_dir, "run.json");
        w.Submit(a, "squads"); w.Submit(b, "run");
        Flushed(w, "two files");
        Assert.Equal("squads", File.ReadAllText(a));
        Assert.Equal("run", File.ReadAllText(b));
    }

    [Fact]
    public void AFailedWriteIsLoggedAndTheWriterKeepsWorking()
    {
        var w = new WarfrontAsyncWriter(_log.Add);
        w.Submit(Path.Combine(_dir, "missing", "run.json"), "x");   // the folder does not exist
        Flushed(w, "the failed write");
        Assert.Single(_log);
        string ok = Path.Combine(_dir, "run.json");
        w.Submit(ok, "fine");
        Flushed(w, "the write after it");
        Assert.Equal("fine", File.ReadAllText(ok));
    }

    [Fact]
    public void FlushOnAnIdleWriterReturnsAtOnce()
    {
        var w = new WarfrontAsyncWriter(_log.Add);
        Assert.True(w.Flush(50));
    }
}
