using System.Diagnostics;
using SmContent;
using SmSim;

namespace SmServer;

/// <summary>
/// The map rotation (classic-maps-all, 2026-11-15; <c>--maps all|a,b,c</c>): one server process per match. This supervisor starts the server itself as a child on the first map
/// (<c>--map m --rotation-child</c>, the other arguments as given), waits for it, and starts the next map of the list when the child exits with
/// <see cref="ServerCommandLine.RotationExit"/> (its match ended and it said so in its snapshots; protocol 79); any other exit code ends the supervisor with that code. The list repeats.
/// Each map's mode support is checked against the install's front-end data (<see cref="MapCatalog"/>) before anything starts; a map that is not playable here or does not offer the
/// chosen mode is an error, not skipped silently (except in <c>all</c>, which takes the maps that are).
/// </summary>
static class RotationSupervisor
{
    /// <summary>The ordered map list the arguments ask for, or an error line (exit code 1).</summary>
    public static bool TryPlan(string install, ServerArguments cli, out List<string> maps, out string error) =>
        TryPlan(MapCatalog.Read(install), cli, out maps, out error);

    /// <summary><see cref="TryPlan(string, ServerArguments, out List{string}, out string)"/> against a given roster (tests).</summary>
    public static bool TryPlan(IReadOnlyList<MapEntry> catalog, ServerArguments cli, out List<string> maps, out string error)
    {
        maps = []; error = "";
        bool Offers(MapEntry m) => cli.Mode == GameMode.SeizeGround ? m.SupportsSeize : m.SupportsAnnihilation;
        if (cli.Maps!.Count == 1 && cli.Maps[0].Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            maps = catalog.Where(m => m.Playable && Offers(m)).Select(m => m.Name).ToList();
            if (maps.Count == 0) error = "--maps all: the install lists no playable competitive map for this mode";
            return error.Length == 0;
        }
        foreach (var name in cli.Maps)
        {
            var entry = catalog.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (entry is null) { error = $"--maps: '{name}' is not a competitive map of this install (smtool maps-audit lists them)"; return false; }
            if (!entry.Playable) { error = $"--maps: '{entry.Name}' ({entry.DisplayName}) has no collision, spawn or point data in this install; it cannot be played"; return false; }
            if (!Offers(entry)) { error = $"--maps: '{entry.Name}' ({entry.DisplayName}) does not offer {(cli.Mode == GameMode.SeizeGround ? "Seize Ground" : "Annihilation")} in its data"; return false; }
            if (!maps.Contains(entry.Name)) maps.Add(entry.Name);
        }
        return maps.Count > 0;
    }

    /// <summary>
    /// The child's arguments: the supervisor's own with <c>--maps</c> replaced by <c>--map m</c>, plus <c>--rotation-child</c>. devtools-god-custommap: a map file the developer tools picked
    /// (<see cref="IsMapFilePick"/>) is played with <c>--custom-map</c> instead, and <paramref name="modeOverride"/> (the pick's fallback, <c>annihilation</c>) replaces <c>--mode</c> for that match only.
    /// </summary>
    public static List<string> ChildArguments(IReadOnlyList<string> args, string map, int weatherDraw = 0, string? modeOverride = null)
    {
        var child = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--maps" || args[i] == "--custom-map" || (modeOverride is not null && args[i] == "--mode")) { i++; continue; }
            child.Add(args[i]);
        }
        child.Add(IsMapFilePick(map) ? "--custom-map" : "--map"); child.Add(map); child.Add("--rotation-child");
        if (modeOverride is not null) { child.Add("--mode"); child.Add(modeOverride); }
        return WithWeatherLoad(child, weatherDraw);
    }

    /// <summary>
    /// devtools-god-custommap: whether a pick names a saved Mapmaker map file (a rooted path ending in <c>.smmap</c>) rather than a Classic map's archive name. The text alone decides: whether the file
    /// exists is checked where a pick is read (<see cref="TakePick(string, out string?)"/>).
    /// </summary>
    public static bool IsMapFilePick(string? pick) => pick is not null && Path.IsPathRooted(pick) && pick.EndsWith(".smmap", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Weather W3: a server given <c>--weather</c> tells each child which map load it is (<c>--weather-draw n</c>, replacing any), so a Random choice differs from map to map and is reproducible from the seed (<see cref="WithWeatherSeed"/>);
    /// without <c>--weather</c> the arguments are returned unchanged. Text only: the supervisor never names the catalog.
    /// </summary>
    public static List<string> WithWeatherLoad(List<string> args, int draw)
    {
        if (!args.Contains("--weather")) return args;
        for (int i = args.Count - 2; i >= 0; i--)
            if (args[i] == "--weather-draw") args.RemoveRange(i, 2);
        args.Add("--weather-draw"); args.Add(draw.ToString(System.Globalization.CultureInfo.InvariantCulture));
        return args;
    }

    /// <summary>Weather W3: with <c>--weather</c> and no <c>--weather-seed</c>, the arguments plus one seed chosen now, so every child of this supervisor draws from the same one.</summary>
    public static IReadOnlyList<string> WithWeatherSeed(IReadOnlyList<string> args, uint seed)
    {
        if (!args.Contains("--weather") || args.Contains("--weather-seed")) return args;
        return [.. args, "--weather-seed", seed.ToString(System.Globalization.CultureInfo.InvariantCulture)];
    }

    /// <summary>
    /// The environment variables a supervisor gives its child: the file the child writes a picked map to (devtools-map-pick), the supervisor's own process id (the child leaves when it is gone) and
    /// (devtools-god-custommap) the mode the supervisor was started in, so a child that plays a fallen-back match knows which mode a pick returns to.
    /// </summary>
    public const string PickFileVariable = "SM_ROTATION_PICK_FILE", SupervisorPidVariable = "SM_SUPERVISOR_PID", HomeModeVariable = "SM_DEV_HOME_MODE";

    /// <summary>
    /// devtools-god-custommap (review): the file a child creates once it listens (its "smserver on UDP" line, the map loaded), so its supervisor knows a later failure is not "the picked map could not
    /// start" (a play test's Stop kills the child before the supervisor: that exit code 1 must not start a fallback child).
    /// </summary>
    public const string StartedFileVariable = "SM_ROTATION_STARTED_FILE";

    /// <summary>The child says it is listening, by creating the file its supervisor named; nothing without one.</summary>
    public static void WriteStarted() => WriteStarted(Environment.GetEnvironmentVariable(StartedFileVariable));

    /// <summary><see cref="WriteStarted()"/> to this file (null or empty: nothing; no process-wide variable involved).</summary>
    public static void WriteStarted(string? path)
    {
        if (path is { Length: > 0 })
            try { File.WriteAllText(path, "listening"); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"rotation: the supervisor could not be told the match is up ({e.Message})"); }
    }

    /// <summary>
    /// The child tells its supervisor which map the developer tools picked by writing it to the file the supervisor named; nothing without one. devtools-god-custommap: the map is a Classic archive
    /// name or a map file's full path, and a second line <c>annihilation</c> says the next match plays in Annihilation (the map cannot run the server's mode). devtools-mode-pick (protocol 96): a line
    /// <c>home=seize</c> or <c>home=annihilation</c> (<see cref="PickText"/>) says the server's mode changes to that one, for this match and every later one.
    /// </summary>
    public static void WritePick(string map, string? modeOverride = null, string? homeMode = null)
    {
        if (Environment.GetEnvironmentVariable(PickFileVariable) is { Length: > 0 } path)
            try { File.WriteAllText(path, PickText(map, modeOverride, homeMode)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"rotation: the picked map could not be handed to the supervisor ({e.Message})"); }
    }

    /// <summary>The text of a pick file: the map, then the mode override line (<c>annihilation</c>) and the home mode line (<c>home=seize</c> / <c>home=annihilation</c>) when given.</summary>
    public static string PickText(string map, string? modeOverride = null, string? homeMode = null) =>
        map + (modeOverride is null ? "" : "\n" + modeOverride) + (homeMode is null ? "" : "\n" + HomeLinePrefix + homeMode);

    const string HomeLinePrefix = "home=";

    /// <summary>The map a child left in its pick file (null: none, or not a map name); the file is removed.</summary>
    public static string? TakePick(string path) => TakePick(path, out _);

    /// <summary>
    /// The map a child left in its pick file and the mode it plays in (<paramref name="modeOverride"/>: <c>annihilation</c>, or null for the server's own); null: none, or neither a Classic map name
    /// nor an existing <c>.smmap</c> file's full path. The file is removed.
    /// </summary>
    public static string? TakePick(string path, out string? modeOverride) => TakePick(path, out modeOverride, out _);

    /// <summary>
    /// <see cref="TakePick(string, out string?)"/> with the home mode a mode pick gave (devtools-mode-pick, protocol 96: <c>seize</c> or <c>annihilation</c>, the server's mode from now on), else null.
    /// </summary>
    public static string? TakePick(string path, out string? modeOverride, out string? homeMode)
    {
        modeOverride = null; homeMode = null;
        try
        {
            if (!File.Exists(path)) return null;
            var lines = File.ReadAllText(path).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            File.Delete(path);
            if (lines.Length == 0) return null;
            string text = lines[0];
            foreach (var line in lines.Skip(1))
            {
                if (line == "annihilation") modeOverride = "annihilation";
                else if (line is HomeLinePrefix + "seize" or HomeLinePrefix + "annihilation") homeMode = line[HomeLinePrefix.Length..];
            }
            string? map = System.Text.RegularExpressions.Regex.IsMatch(text, "^mp_[A-Za-z0-9_]{1,40}$") ? text
                : IsMapFilePick(text) && File.Exists(text) ? Path.GetFullPath(text) : null;   // devtools-god-custommap: a saved Mapmaker map the tools picked
            if (map is null) { modeOverride = null; homeMode = null; }
            return map;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { modeOverride = null; homeMode = null; return null; }
    }

    /// <summary>
    /// devtools-mode-pick (protocol 96): <paramref name="args"/> with every <c>--mode</c> replaced by <c>--mode <paramref name="mode"/></c> (null: unchanged). The supervisors start their children from it after a
    /// mode pick, so the picked mode is the server's own from then on.
    /// </summary>
    public static IReadOnlyList<string> WithMode(IReadOnlyList<string> args, string? mode)
    {
        if (mode is null) return args;
        var list = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            if (args[i] == "--mode") { i++; continue; }
            list.Add(args[i]);
        }
        list.Add("--mode"); list.Add(mode);
        return list;
    }

    /// <summary>
    /// devtools-mode-pick (protocol 96): a <c>--maps</c> rotation's list for another mode, after a mode pick: <c>all</c> takes every playable map that offers it (as <see cref="TryPlan(IReadOnlyList{MapEntry}, ServerArguments, out List{string}, out string)"/>);
    /// a named list keeps its maps that offer it, in order; when none does, the mode's pickable maps (<see cref="DevMapPicks.For"/>). Null: no map offers the mode at all.
    /// </summary>
    public static List<string>? PlanForMode(IReadOnlyList<MapEntry> catalog, ServerArguments cli, GameMode mode)
    {
        bool Offers(MapEntry m) => m.Playable && (mode == GameMode.SeizeGround ? m.SupportsSeize : m.SupportsAnnihilation);
        List<string> maps;
        if (cli.Maps is null || cli.Maps.Count == 1 && cli.Maps[0].Equals("all", StringComparison.OrdinalIgnoreCase)) maps = catalog.Where(Offers).Select(m => m.Name).ToList();
        else maps = cli.Maps.Select(n => catalog.FirstOrDefault(m => m.Name.Equals(n, StringComparison.OrdinalIgnoreCase))).OfType<MapEntry>().Where(Offers).Select(m => m.Name).Distinct().ToList();
        if (maps.Count == 0) maps = DevMapPicks.For(catalog, mode).Select(m => m.Name).ToList();
        return maps.Count > 0 ? maps : null;
    }

    /// <summary>The <see cref="GameMode"/> of a <c>--mode</c> word (<c>seize</c>; anything else Annihilation, as the command line reads it).</summary>
    public static GameMode ModeFromWord(string? word) => word == "seize" ? GameMode.SeizeGround : GameMode.Annihilation;

    /// <summary>The value of <c>--mode</c> in <paramref name="args"/> (the last one), else null.</summary>
    static string? ModeOf(IReadOnlyList<string> args)
    {
        string? mode = null;
        for (int i = 0; i + 1 < args.Count; i++) if (args[i] == "--mode") mode = args[i + 1];
        return mode;
    }

    /// <summary>
    /// Whether this process's supervisor is gone (the child was left behind by a kill of the supervisor alone): then the child exits too. The supervisor passes its own id in
    /// <see cref="SupervisorPidVariable"/>; with none there is no supervisor to lose.
    /// </summary>
    public static bool SupervisorGone() => SupervisorGone(Environment.GetEnvironmentVariable(SupervisorPidVariable));

    /// <summary><see cref="SupervisorGone()"/> for the supervisor id as text (null or not a number: no supervisor to lose).</summary>
    public static bool SupervisorGone(string? supervisorPid)
    {
        if (!int.TryParse(supervisorPid, out int pid)) return false;
        try { using var parent = Process.GetProcessById(pid); return parent.HasExited; }
        catch (ArgumentException) { return true; }
        catch (InvalidOperationException) { return true; }
        catch (System.ComponentModel.Win32Exception) { return false; }   // a process this user cannot open (access denied) is not known to be gone
    }

    static (string Exe, string[] Host) Self()
    {
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("no process path");
        return (exe, Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? [Environment.GetCommandLineArgs()[0]] : []);
    }

    /// <summary>
    /// Runs the server itself as a child with these arguments; its exit code, the map it asked for (null: none), the mode that map plays in (null: the server's own) and whether it got as far as
    /// listening (<see cref="WriteStarted"/>).
    /// </summary>
    static (int Code, string? Pick, string? Mode, string? Home, bool Started) RunChild(string exe, string[] host, IEnumerable<string> childArgs, Action<Process?> track, string? homeMode, bool watchStarted = false)
    {
        string id = $"{Environment.ProcessId}-{Guid.NewGuid():N}";
        string pickFile = Path.Combine(Path.GetTempPath(), $"sm-pick-{id}.txt"), startedFile = Path.Combine(Path.GetTempPath(), $"sm-started-{id}.txt");
        var info = new ProcessStartInfo(exe) { UseShellExecute = false };
        foreach (var h in host) info.ArgumentList.Add(h);
        foreach (var a in childArgs) info.ArgumentList.Add(a);
        ApplyChildEnvironment(info, pickFile, startedFile, homeMode, watchStarted);
        var running = Process.Start(info) ?? throw new InvalidOperationException("the rotation child did not start");
        track(running);
        running.WaitForExit();
        int code = running.ExitCode;
        running.Dispose(); track(null);
        string? pick = TakePick(pickFile, out string? mode, out string? home);
        bool started = false;
        try { started = watchStarted && File.Exists(startedFile); if (started) File.Delete(startedFile); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (code, pick, pick is null ? null : mode, pick is null ? null : home, started);
    }

    /// <summary>
    /// The variables a supervisor gives its child. playtest-stop-cleanup-1129: only the dev supervisor (<paramref name="watchStarted"/>) names a started marker, because only it reads one; the plain
    /// <c>--maps</c> rotation names none (and drops an inherited one), so a killed rotation leaves no file behind.
    /// </summary>
    internal static void ApplyChildEnvironment(ProcessStartInfo info, string pickFile, string startedFile, string? homeMode, bool watchStarted)
    {
        info.Environment[PickFileVariable] = pickFile;
        if (watchStarted) info.Environment[StartedFileVariable] = startedFile; else info.Environment.Remove(StartedFileVariable);
        info.Environment[SupervisorPidVariable] = Environment.ProcessId.ToString();
        if (homeMode is not null) info.Environment[HomeModeVariable] = homeMode;
        else info.Environment.Remove(HomeModeVariable);   // never an inherited one (a supervisor started from another server's child)
    }

    /// <summary>The home mode a child reads (<see cref="HomeModeVariable"/>), when its supervisor gave one and it is a mode the command line takes.</summary>
    public static SmSim.GameMode? HomeModeFromEnvironment() => Environment.GetEnvironmentVariable(HomeModeVariable) switch
    {
        "seize" => SmSim.GameMode.SeizeGround,
        "annihilation" or "ffa" => SmSim.GameMode.Annihilation,
        _ => null,
    };

    /// <summary>
    /// devtools-map-pick: the supervisor of a <c>--dev-tools</c> server that plays one map. It runs the server as a child (<c>--dev-supervised</c>, the arguments as given) and, when the tools pick another map,
    /// starts the child again on it (the picked map replaces any <c>--map</c>); the picked map stays until the next pick. Any other exit ends the supervisor with that code. devtools-god-custommap: the
    /// server may play a map file (<c>--custom-map</c>, added content) and the tools may pick one; a pick the server's mode cannot run plays in Annihilation (its <c>--mode</c> replaced for that match).
    /// </summary>
    public static int RunDev(IReadOnlyList<string> args)
    {
        var (exe, host) = Self();
        Process? running = null;
        Console.CancelKeyPress += (_, e) => { try { if (running is { HasExited: false }) running.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } };
        var plan = new DevPlan();
        try { SweepStaleStartedFiles(Path.GetTempPath()); } catch (Exception e) { Console.WriteLine($"dev tools: the leftover marker sweep was skipped ({e.GetType().Name})"); }   // housekeeping must never stop the supervisor
        args = WithWeatherSeed(args, (uint)Random.Shared.NextInt64(0, uint.MaxValue));   // weather W3: one Random seed for every child of this supervisor
        for (int turn = 0; ; turn++)
        {
            if (turn > 0) Console.WriteLine($"dev tools: starting the match on {MapLabel(plan.Map) ?? "the first map"}{(plan.Mode is not null ? $" in {plan.Mode} (the map cannot run the server's mode)" : "")}{(plan.Home is not null ? $"; the server's mode is {plan.Home} (picked with the developer tools)" : "")}");
            var turnArgs = WithMode(args, plan.Home);   // devtools-mode-pick: a picked mode is the server's own from then on
            var (code, pick, pickMode, pickHome, started) = RunChild(exe, host, DevChildArguments(turnArgs, plan.Map, turn, plan.Mode), p => running = p, ModeOf(turnArgs), watchStarted: true);
            string? failed = plan.Map;
            if (!plan.Next(code, pick, pickMode, started, pickHome)) return code;
            if (code != ServerCommandLine.RotationExit) Console.WriteLine($"dev tools: the match on {MapLabel(failed)} could not run (exit code {code}); back to {MapLabel(plan.Map) ?? "the first map"}");
        }
    }

    /// <summary>
    /// playtest-stop-cleanup-1129: removes the <c>sm-started-&lt;supervisor id&gt;-&lt;guid&gt;.txt</c> markers (and the <c>sm-pick-...</c> files) a killed supervisor left in <paramref name="dir"/>. A file is deleted only when the process
    /// that owns it (the id in its name) no longer runs, so a live supervisor's marker is never touched; a name that is not of that shape is left alone. Returns the number removed.
    /// </summary>
    public static int SweepStaleStartedFiles(string dir, Func<int, bool>? isRunning = null)
    {
        isRunning ??= ProcessRuns;
        int removed = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "sm-*-*.txt"))
            {
                var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(file), @"^sm-(?:started|pick)-(\d{1,10})-[0-9a-f]{32}\.txt$");
                if (!m.Success || !int.TryParse(m.Groups[1].Value, out int owner) || isRunning(owner)) continue;
                try { File.Delete(file); removed++; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    static bool ProcessRuns(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (System.ComponentModel.Win32Exception) { return true; }   // access denied (a service, the System process): not known to be gone, so its file is kept
    }

    /// <summary>A map for server.log: a Classic archive name as it is, a picked map file by its file name only (never a folder of this PC; review).</summary>
    public static string? MapLabel(string? map) => map is not null && IsMapFilePick(map) ? Path.GetFileName(map) : map;

    /// <summary>
    /// devtools-god-custommap: the dev supervisor's map and mode from turn to turn. A pick replaces them for the next child; a child that fails (an exit code other than 0 and the rotation's) right after
    /// a pick, before it said it listens (<see cref="WriteStarted"/>), falls back once to the map and mode before it, instead of ending the server; any other exit ends it, a failure of a picked map's
    /// match that was up included (review: a play test's Stop kills the child before the supervisor, and that is no reason to start another child).
    /// </summary>
    public sealed class DevPlan
    {
        string? _previousMap, _previousMode, _previousHome;
        bool _picked;

        /// <summary>The map (archive name or map file) the next child plays; null: the server's own arguments.</summary>
        public string? Map { get; private set; }
        /// <summary>The mode override of the next child (<c>annihilation</c>), else null.</summary>
        public string? Mode { get; private set; }
        /// <summary>devtools-mode-pick (protocol 96): the server's mode a mode pick chose (<c>seize</c> or <c>annihilation</c>; it replaces <c>--mode</c> for every later child); null: the arguments' own.</summary>
        public string? Home { get; private set; }

        /// <summary>
        /// After a child exited (<paramref name="started"/>: it had said it listens): true and the next map and mode to start, or false (the supervisor ends with the child's code). <paramref name="pickHome"/>:
        /// the server's new mode a mode pick gave (it stays through later map picks), else null.
        /// </summary>
        public bool Next(int code, string? pick, string? pickMode, bool started, string? pickHome = null)
        {
            if (code == ServerCommandLine.RotationExit)
            {
                if (pick is not null) { _previousMap = Map; _previousMode = Mode; _previousHome = Home; Map = pick; Mode = pickMode; Home = pickHome ?? Home; _picked = true; }
                else _picked = false;
                return true;
            }
            if (_picked && code != 0 && !started)
            {
                Map = _previousMap; Mode = _previousMode; Home = _previousHome; _picked = false;   // once: a failure of the fallback ends the server
                return true;
            }
            return false;
        }
    }

    /// <summary>
    /// The dev child's arguments: the supervisor's own plus <c>--dev-supervised</c>, with <c>--map</c> (and <c>--custom-map</c>) replaced by <paramref name="map"/> when one was picked: a Classic map with
    /// <c>--map</c>, a map file (devtools-god-custommap) with <c>--custom-map</c>; <paramref name="modeOverride"/> replaces <c>--mode</c>.
    /// </summary>
    public static List<string> DevChildArguments(IReadOnlyList<string> args, string? map, int weatherDraw = 0, string? modeOverride = null)
    {
        var child = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            if (map is not null && (args[i] == "--map" || args[i] == "--custom-map")) { i++; continue; }
            if (modeOverride is not null && args[i] == "--mode") { i++; continue; }
            child.Add(args[i]);
        }
        if (map is not null) { child.Add(IsMapFilePick(map) ? "--custom-map" : "--map"); child.Add(map); }
        if (modeOverride is not null) { child.Add("--mode"); child.Add(modeOverride); }
        child.Add("--dev-supervised");
        return WithWeatherLoad(child, weatherDraw);
    }

    /// <summary>
    /// The <c>--maps</c> rotation. devtools-mode-pick (protocol 96): <paramref name="replan"/> gives the list for another mode (<see cref="PlanForMode"/>; null or empty: the picked map alone is played)
    /// when a child's developer tools picked one; the rotation then plays in that mode from the picked map on (<see cref="RotationTurns"/>).
    /// </summary>
    public static int Run(IReadOnlyList<string> args, List<string> maps, Func<GameMode, List<string>?>? replan = null)
    {
        var (exe, host) = Self();
        Console.WriteLine($"rotation: {maps.Count} map{(maps.Count == 1 ? "" : "s")}, one match each, then round again: {string.Join(", ", maps)}");
        Process? running = null;
        Console.CancelKeyPress += (_, e) => { try { if (running is { HasExited: false }) running.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } };
        var turns = new RotationTurns(maps, replan);   // devtools-map-pick: a map the tools picked plays next; the list's own turn is not used up by it
        args = WithWeatherSeed(args, (uint)Random.Shared.NextInt64(0, uint.MaxValue));   // weather W3: one Random seed for the whole rotation; each map load draws by its count
        int loads = 0;
        while (true)
        {
            var turnArgs = WithMode(args, turns.Home);   // devtools-mode-pick: a picked mode is the rotation's own from then on
            Console.WriteLine($"rotation: match {Math.Max(turns.Turn, 0) + 1} on {MapLabel(turns.Map)}{(turns.Forced ? " (picked with the developer tools)" : "")}{(turns.ForcedMode is not null ? $" in {turns.ForcedMode}" : "")}{(turns.Home is not null ? $"; the rotation's mode is {turns.Home} (picked with the developer tools)" : "")}");
            var (code, pick, pickMode, pickHome, _) = RunChild(exe, host, ChildArguments(turnArgs, turns.Map, loads++, turns.ForcedMode), p => running = p, ModeOf(turnArgs));
            if (code != ServerCommandLine.RotationExit) return code;
            if (turns.Next(pick, pickMode, pickHome) is { } changed) Console.WriteLine($"rotation: the mode is now {turns.Home}; {changed.Count} map{(changed.Count == 1 ? "" : "s")}: {string.Join(", ", changed.Select(MapLabel))}");   // a picked map file by its file name only
        }
    }

    /// <summary>
    /// The <c>--maps</c> rotation's turns (devtools-map-pick, devtools-mode-pick): the list's own map in turn, or a map the developer tools picked (it does not use up the list's turn). A mode pick replaces
    /// the list with the new mode's (<paramref name="replan"/>); when the picked map is in the new list it plays as that list's turn and the rotation goes on after it, else it plays first and the new list
    /// starts from its beginning. A replan that fails (null, or an empty list; or no <paramref name="replan"/>) leaves the picked map alone as the list (review: never the old mode's maps in the new mode).
    /// </summary>
    public sealed class RotationTurns(List<string> maps, Func<GameMode, List<string>?>? replan = null)
    {
        List<string> _maps = maps;
        string? _forced;

        /// <summary>The list's turn (the match number less one, picks not counted).</summary>
        public int Turn { get; private set; }
        /// <summary>The rotation's list (the picked mode's after a mode pick).</summary>
        public IReadOnlyList<string> Maps => _maps;
        /// <summary>The map the next child plays.</summary>
        public string Map => _forced ?? _maps[Turn % _maps.Count];
        /// <summary>Whether <see cref="Map"/> was picked with the developer tools.</summary>
        public bool Forced => _forced is not null;
        /// <summary>The picked map's mode override (<c>annihilation</c>), else null.</summary>
        public string? ForcedMode { get; private set; }
        /// <summary>The rotation's mode after a mode pick (<c>seize</c> or <c>annihilation</c>), else null (the arguments' own).</summary>
        public string? Home { get; private set; }

        /// <summary>After a child left for the next map: the pick it handed over, if any. Returns the new list when a mode pick changed it, else null.</summary>
        public List<string>? Next(string? pick, string? pickMode, string? pickHome)
        {
            List<string>? changed = null;
            if (pick is not null && pickHome is not null && pickHome != Home)
            {
                Home = pickHome;
                var list = replan?.Invoke(ModeFromWord(pickHome)) is { Count: > 0 } planned ? planned : [pick];   // a failed replan: the picked map alone, which offers the mode
                _maps = changed = list;
                int at = list.FindIndex(m => m.Equals(pick, StringComparison.OrdinalIgnoreCase));
                if (at >= 0) { Turn = at; _forced = null; ForcedMode = null; return changed; }   // the picked map is the new list's own: it plays as that turn, and the rotation goes on after it
                Turn = -1;   // the picked map plays first; the turn its match uses up (as any picked map's does) is the new list's start
            }
            _forced = pick; ForcedMode = pickMode;
            if (pick is null) Turn++;
            return changed;
        }
    }
}
