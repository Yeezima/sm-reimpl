using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Godot;

namespace SmClient;

/// <summary>
/// M40-T9: compiles the methods of the given assemblies on a background thread (<see cref="RuntimeHelpers.PrepareMethod(RuntimeMethodHandle)"/>), so that
/// the first run of a rarely used path (the first shot, reaction, death, blast, look swap) does not stop the main thread for the JIT compiler.
/// Only methods of non-generic types without open generic parameters are prepared (the runtime compiles the rest as needed). The thread runs
/// below normal priority and stops at once when asked; a method that cannot be prepared is skipped. Nothing here touches the game state or Godot objects.
/// **Client performance aid, ours.**
/// </summary>
sealed class JitPrewarm
{
    readonly Assembly[] _assemblies;
    volatile bool _stop;
    int _prepared, _skipped;
    double _seconds;
    volatile bool _done;

    JitPrewarm(Assembly[] assemblies) => _assemblies = assemblies;

    public static JitPrewarm Start(params Assembly[] assemblies)
    {
        JitProbe.StartIfAsked();   // perf-1221 P2 test aid (--jit-probe): before the prewarm thread, so its compiles are counted too
        var prewarm = new JitPrewarm(assemblies);
        new Thread(prewarm.Run) { IsBackground = true, Name = "JitPrewarm", Priority = ThreadPriority.BelowNormal }.Start();
        return prewarm;
    }

    public void Stop() => _stop = true;

    public bool Done => _done;
    public string Report => $"{_prepared} methods compiled in the background in {_seconds:F1} s ({_skipped} skipped, {_skippedTypes} client types with static constructors left to the main thread){(_done ? "" : ", still running")}";

    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    void Run()
    {
        var watch = Stopwatch.StartNew();
        JitProbe.NotePrewarmThread();
        try
        {
            foreach (var assembly in _assemblies)
            {
                Type[] types;
                try { types = assembly.GetTypes(); }
                catch (ReflectionTypeLoadException ex) { types = Array.FindAll(ex.Types, t => t is not null)!; }
                catch (Exception ex) when (ex is System.IO.IOException or BadImageFormatException or TypeLoadException or NotSupportedException or System.Security.SecurityException)
                {
                    GD.Print($"jit prewarm: {assembly.GetName().Name} skipped ({ex.GetType().Name}: {ex.Message})");
                    continue;
                }
                foreach (var type in types)
                {
                    if (_stop) return;
                    if (type.ContainsGenericParameters || type.IsInterface) continue;
                    if (SkipForStaticConstructor(type)) { _skippedTypes++; continue; }
                    try
                    {
                        foreach (var ctor in type.GetConstructors(All)) Prepare(ctor);
                        foreach (var method in type.GetMethods(All)) Prepare(method);
                    }
                    catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { _skipped++; }
                }
            }
        }
        catch (Exception ex)
        {
            // A background thread must never take the client down: say so and stop (what is compiled so far stays compiled).
            GD.PrintErr($"jit prewarm stopped: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            _seconds = watch.Elapsed.TotalSeconds;
            _done = true;
            GD.Print($"jit prewarm: {Report}");
        }
    }

    /// <summary>
    /// The JIT may run a type's static constructor while compiling a method that uses its statics, and this thread is not the main thread: the client's own types
    /// whose static constructors may call Godot (the OS, nodes, fonts, physics materials) are therefore left to the main thread. Compiler-generated closure classes
    /// (their constructor only makes the singleton) and the running <c>NetworkView</c> (its constructor has run) are exempt; the content, net, sim and format
    /// assemblies are plain managed code and are prepared as before.
    /// </summary>
    static bool SkipForStaticConstructor(Type type)
    {
        if (type.Assembly != typeof(JitPrewarm).Assembly) return false;
        if (type.TypeInitializer is null) return false;
        for (var t = type; t is not null; t = t.DeclaringType)
        {
            if (t == typeof(NetworkView)) return false;
            if (t.IsDefined(typeof(CompilerGeneratedAttribute), false)) return false;
        }
        return true;
    }

    int _skippedTypes;

    void Prepare(MethodBase method)
    {
        if (_stop) return;
        if (method.IsAbstract || method.ContainsGenericParameters || (method.GetMethodImplementationFlags() & MethodImplAttributes.InternalCall) != 0) return;
        try { RuntimeHelpers.PrepareMethod(method.MethodHandle); _prepared++; }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException)) { _skipped++; }
    }
}

/// <summary>
/// perf-1221 P2 test aid (<c>--jit-probe [seconds]</c>, default 120): splits the first part of a match by what the .NET runtime does, one line a second
/// (<c>jitprobe ...</c>): methods the JIT compiled and the time it took on the main thread, on the prewarm thread and on the others (with the
/// optimisation tier of the main thread's compiles: 1 min-opt, 2 optimised, 3 tier 0, 4 tier 1, 5 ReadyToRun-backed, 6 tier 1 OSR), the types the main thread loaded,
/// the garbage collections and their pause, the bytes allocated (main thread / all) and the types that took most of the allocations (the runtime's
/// allocation sample, one per about 100 KB). An in-process <see cref="EventListener"/> on the runtime's own events: it costs a little CPU, so timing runs go
/// without it. Nothing here touches the game state or Godot objects except <see cref="GD.Print(string)"/>. **Measuring aid, ours.**
/// </summary>
sealed class JitProbe : EventListener
{
    const string RuntimeSource = "Microsoft-Windows-DotNETRuntime";
    const long GcKeyword = 0x1, JitKeyword = 0x10, TypeDiagnosticKeyword = 0x8000000000;
    static JitProbe? _probe;
    static long _mainThread, _prewarmThread;

    /// <summary>The OS id of the calling thread (Windows; 0 elsewhere, where the probe cannot tell the threads apart).</summary>
    public static long CurrentOsThread() => OperatingSystem.IsWindows() ? GetCurrentThreadId() : 0;
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern uint GetCurrentThreadId();

    /// <summary>Called on the main thread by <see cref="JitPrewarm.Start"/>: starts the probe once when <c>--jit-probe</c> is on the command line.</summary>
    public static void StartIfAsked()
    {
        if (_probe is not null) return;
        string[] args = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(args, "--jit-probe");
        if (at < 0) return;
        double seconds = at + 1 < args.Length && double.TryParse(args[at + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0 ? s : 120;
        _mainThread = CurrentOsThread();
        _probe = new JitProbe(seconds);
    }

    /// <summary>The prewarm thread names itself, so its compiles are counted apart from the main thread's.</summary>
    public static void NotePrewarmThread() { if (_probe is not null) _prewarmThread = CurrentOsThread(); }

    readonly object _gate = new();
    readonly double _seconds;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly System.Threading.Timer _timer;
    // The window's counts (under _gate).
    readonly System.Collections.Generic.Dictionary<(long Thread, ulong Method), DateTime> _jitting = new();
    readonly System.Collections.Generic.Dictionary<string, long> _allocByType = new();
    readonly int[] _mainTiers = new int[8];
    readonly System.Collections.Generic.Dictionary<string, int> _mainJitByType = new();
    int _mainJit, _prewarmJit, _otherJit, _mainTypes;
    double _mainJitMs, _prewarmJitMs, _otherJitMs, _mainJitWorstMs, _mainTypeMs;
    string _mainJitWorst = "";
    long _allocSampledMain, _allocSampledAll;
    readonly System.Collections.Generic.Dictionary<long, DateTime> _typeLoad = new();
    // The previous second's totals.
    int _gc0 = GC.CollectionCount(0), _gc1 = GC.CollectionCount(1), _gc2 = GC.CollectionCount(2);
    double _pauseMs = GC.GetTotalPauseDuration().TotalMilliseconds;
    long _allocated = GC.GetTotalAllocatedBytes(false), _jitCount = System.Runtime.JitInfo.GetCompiledMethodCount(false);
    double _jitMs = System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds;
    double _last;

    JitProbe(double seconds)
    {
        _seconds = seconds;
        _timer = new System.Threading.Timer(_ => Window(), null, 1000, 1000);
        GD.Print($"jitprobe: on for {seconds:F0} s (main thread {_mainThread})");
    }

    protected override void OnEventSourceCreated(EventSource source)
    {
        // Runs inside the base constructor for the sources that exist already, before this class's fields are set: only enable here.
        if (source.Name == RuntimeSource) EnableEvents(source, EventLevel.Verbose, (EventKeywords)(GcKeyword | JitKeyword | TypeDiagnosticKeyword));
    }

    protected override void OnEventWritten(EventWrittenEventArgs e)
    {
        if (_gate is null || e.Payload is null) return;
        long thread = e.OSThreadId;
        bool main = thread == _mainThread && _mainThread != 0;
        try
        {
            lock (_gate)
            {
                switch (e.EventId)
                {
                    case 145:   // MethodJittingStarted
                        if (Get<ulong>(e, "MethodID") is { } started) _jitting[(thread, started)] = e.TimeStamp;
                        break;
                    case 143:   // MethodLoadVerbose: the compiled code is ready
                        if (Get<ulong>(e, "MethodID") is not { } id || !_jitting.Remove((thread, id), out var from)) break;
                        double ms = (e.TimeStamp - from).TotalMilliseconds;
                        if (main)
                        {
                            _mainJit++; _mainJitMs += ms;
                            int tier = (int)(((Get<uint>(e, "MethodFlags") ?? 0) >> 7) & 7);
                            _mainTiers[tier]++;
                            string owner = Text(e, "MethodNamespace") ?? "?";
                            _mainJitByType[owner] = _mainJitByType.GetValueOrDefault(owner) + 1;
                            if (ms > _mainJitWorstMs) { _mainJitWorstMs = ms; _mainJitWorst = $"{Text(e, "MethodNamespace")}.{Text(e, "MethodName")}"; }
                        }
                        else if (thread == _prewarmThread) { _prewarmJit++; _prewarmJitMs += ms; }
                        else { _otherJit++; _otherJitMs += ms; }
                        break;
                    case 73:   // TypeLoadStart
                        if (main && Get<uint>(e, "TypeLoadStartID") is { } ts) _typeLoad[ts] = e.TimeStamp;
                        break;
                    case 74:   // TypeLoadStop
                        if (main && Get<uint>(e, "TypeLoadStartID") is { } te && _typeLoad.Remove(te, out var t0)) { _mainTypes++; _mainTypeMs += (e.TimeStamp - t0).TotalMilliseconds; }
                        break;
                    case 10:   // GCAllocationTick: one sample per about 100 KB
                        long amount = Get<ulong>(e, "AllocationAmount64") is { } a64 ? (long)a64 : Get<uint>(e, "AllocationAmount") ?? 0;
                        string type = Text(e, "TypeName") ?? "?";
                        string key = (main ? "main" : thread == _prewarmThread ? "prewarm" : $"t{thread}") + ":" + type;
                        _allocByType[key] = _allocByType.GetValueOrDefault(key) + amount;
                        _allocSampledAll += amount;
                        if (main) _allocSampledMain += amount;
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    static T? Get<T>(EventWrittenEventArgs e, string name) where T : struct
    {
        int i = e.PayloadNames?.IndexOf(name) ?? -1;
        return i >= 0 && e.Payload![i] is T v ? v : null;
    }

    static string? Text(EventWrittenEventArgs e, string name)
    {
        int i = e.PayloadNames?.IndexOf(name) ?? -1;
        return i >= 0 ? e.Payload![i] as string : null;
    }

    /// <summary>"t1234:Type" becomes "t1234 'thread description':Type" (Windows: the name the runtime or Godot gave the OS thread).</summary>
    static string Named(string key)
    {
        if (!key.StartsWith('t') || !OperatingSystem.IsWindows()) return key;
        int colon = key.IndexOf(':');
        if (colon < 0 || !uint.TryParse(key.AsSpan(1, colon - 1), out uint id)) return key;
        string name = "?";
        IntPtr handle = OpenThread(0x0800, false, id);   // THREAD_QUERY_LIMITED_INFORMATION
        if (handle != IntPtr.Zero)
        {
            if (GetThreadDescription(handle, out IntPtr text) >= 0 && text != IntPtr.Zero)
            {
                name = System.Runtime.InteropServices.Marshal.PtrToStringUni(text) ?? "?";
                LocalFree(text);
            }
            CloseHandle(handle);
        }
        return $"{key[..colon]} '{name}'{key[colon..]}";
    }
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern int GetThreadDescription(IntPtr thread, out IntPtr description);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern IntPtr LocalFree(IntPtr memory);
    [System.Runtime.InteropServices.DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);

    void Window()
    {
        double now = _clock.Elapsed.TotalSeconds;
        string line;
        lock (_gate)
        {
            int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2);
            double pause = GC.GetTotalPauseDuration().TotalMilliseconds;
            long allocated = GC.GetTotalAllocatedBytes(false), jitCount = System.Runtime.JitInfo.GetCompiledMethodCount(false);
            double jitMs = System.Runtime.JitInfo.GetCompilationTime(false).TotalMilliseconds;
            var top = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, long>>(_allocByType);
            top.Sort((x, y) => y.Value.CompareTo(x.Value));
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(5, top.Count); i++) sb.Append(i == 0 ? "" : ", ").Append($"{Named(top[i].Key)} {top[i].Value / 1048576.0:F1}");
            var owners = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>>(_mainJitByType);
            owners.Sort((x, y) => y.Value.CompareTo(x.Value));
            var ob = new System.Text.StringBuilder();
            for (int i = 0; i < Math.Min(6, owners.Count); i++) ob.Append(i == 0 ? "" : ", ").Append($"{owners[i].Key} {owners[i].Value}");
            line = $"jitprobe {_last:F0}-{now:F0} s: jit main {_mainJit} in {_mainJitMs:F1} ms (worst {_mainJitWorstMs:F1} ms {_mainJitWorst}; tiers 1:{_mainTiers[1]} 2:{_mainTiers[2]} 3:{_mainTiers[3]} 4:{_mainTiers[4]} 5:{_mainTiers[5]} 6:{_mainTiers[6]}), " +
                   $"prewarm {_prewarmJit} in {_prewarmJitMs:F0} ms, other {_otherJit} in {_otherJitMs:F0} ms; runtime jit +{jitCount - _jitCount} in {jitMs - _jitMs:F0} ms; " +
                   $"types main {_mainTypes} in {_mainTypeMs:F1} ms; gc gen0 +{gc0 - _gc0} gen1 +{gc1 - _gc1} gen2 +{gc2 - _gc2} pause +{pause - _pauseMs:F1} ms; " +
                   $"alloc {(allocated - _allocated) / 1048576.0:F1} MB (sampled main {_allocSampledMain / 1048576.0:F1} MB of {_allocSampledAll / 1048576.0:F1}); top MB: {sb}; main jit by type: {ob}";
            _gc0 = gc0; _gc1 = gc1; _gc2 = gc2; _pauseMs = pause; _allocated = allocated; _jitCount = jitCount; _jitMs = jitMs; _last = now;
            _mainJit = _prewarmJit = _otherJit = _mainTypes = 0;
            _mainJitMs = _prewarmJitMs = _otherJitMs = _mainJitWorstMs = _mainTypeMs = 0;
            _mainJitWorst = "";
            Array.Clear(_mainTiers);
            _allocByType.Clear();
            _mainJitByType.Clear();
            _allocSampledMain = _allocSampledAll = 0;
            if (_jitting.Count > 4096) _jitting.Clear();
            if (_typeLoad.Count > 4096) _typeLoad.Clear();
        }
        GD.Print(line);
        if (now >= _seconds)
        {
            _timer.Dispose();
            Dispose();   // the listener stops; the runtime's events go back off
            GD.Print("jitprobe: off");
        }
    }
}
