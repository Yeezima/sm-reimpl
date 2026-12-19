using System.Diagnostics;
using SmContent;
using SmNet;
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
    /// The child tells its supervisor what the developer tools picked by writing it to the file the supervisor named (<see cref="PickText"/>); nothing without one. Host rules M2: one
    /// <see cref="MatchPick"/> (map, mode override, home mode, host rules, content profile) in key=value lines.
    /// </summary>
    public static void WritePick(MatchPick pick)
    {
        if (Environment.GetEnvironmentVariable(PickFileVariable) is { Length: > 0 } path)
            try { File.WriteAllText(path, PickText(pick)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"rotation: the picked map could not be handed to the supervisor ({e.Message})"); }
    }

    /// <summary>
    /// Protocol 97 round 2 (devtools-bot-controls): a change of map without a pick (a <c>--maps</c> rotation's next map, SKIP) hands only the bot counts to the supervisor: a pick file with the one line
    /// <c>bots=l,c,ol,oc</c> (<see cref="TakeHandover"/>). Nothing without a pick file variable.
    /// </summary>
    public static void WriteBots(DevBotRestore bots)
    {
        if (bots.IsEmpty) return;
        if (Environment.GetEnvironmentVariable(PickFileVariable) is { Length: > 0 } path)
            try { File.WriteAllText(path, BotsText(bots)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.WriteLine($"rotation: the bot counts could not be handed to the supervisor ({e.Message})"); }
    }

    /// <summary>Round 2: the text of a bots-only pick file (<see cref="WriteBots"/>).</summary>
    public static string BotsText(DevBotRestore bots) => BotsKey + bots.Text;

    /// <summary>
    /// The text of a pick file (host rules M2: key=value throughout): <c>map=</c> the Classic archive name or the map file's full path, then when given <c>fallback=annihilation</c> (this match only:
    /// the map cannot run the server's mode), <c>home=seize|annihilation</c> (the server's mode from now on), <c>rules=</c> a share code (the host rules from now on) and <c>content=</c> a profile name
    /// (the content profile from now on).
    /// </summary>
    public static string PickText(MatchPick pick)
    {
        var lines = new List<string> { MapKey + pick.Map };
        if (pick.ModeOverride is { } fallback) lines.Add(FallbackKey + fallback);
        if (pick.Home is { } home) lines.Add(HomeKey + home);
        if (pick.Rules is { } rules) lines.Add(RulesKey + RuleShareCode.Encode(rules));
        if (pick.Content is { } content) lines.Add(ContentKey + ContentProfiles.Name(content));
        if (pick.Bots is { IsEmpty: false } bots) lines.Add(BotsKey + bots.Text);   // protocol 97 (devtools-bot-controls): the bots the next match brings back
        if (pick.Voted) lines.Add(VotedLine);   // W4b review (L4): the players' vote chose the map, not the developer tools
        return string.Join("\n", lines);
    }

    const string MapKey = "map=", FallbackKey = "fallback=", HomeKey = "home=", RulesKey = "rules=", ContentKey = "content=", BotsKey = "bots=", VotedLine = "source=vote";

    /// <summary>
    /// The pick a child left in its pick file, or null: no file, or a file that is not a whole valid pick (no <c>map=</c> line, a map that is neither a Classic archive name nor an existing
    /// <c>.smmap</c> file's full path, an unknown key, a value a pick never gives: a code this build cannot run, a Musou or Warfront profile). Nothing of a refused file is used. The file is removed.
    /// </summary>
    public static MatchPick? TakePick(string path) => TakeHandover(path).Pick;

    /// <summary>
    /// Protocol 97 round 2: what a child left in its pick file: a whole pick (<see cref="ParsePick"/>; its bots with it), or only the bot counts (a file of the one line <c>bots=</c>, <see cref="WriteBots"/>),
    /// or nothing. The file is removed.
    /// </summary>
    public static (MatchPick? Pick, DevBotRestore? Bots) TakeHandover(string path)
    {
        try
        {
            if (!File.Exists(path)) return (null, null);
            var lines = File.ReadAllText(path).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            File.Delete(path);
            return ParseHandover(lines);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return (null, null); }
    }

    /// <summary>Round 2: <see cref="TakeHandover"/> for a pick file's lines.</summary>
    internal static (MatchPick? Pick, DevBotRestore? Bots) ParseHandover(IReadOnlyList<string> lines)
    {
        if (lines.Count == 1 && lines[0].StartsWith(BotsKey, StringComparison.Ordinal))
            return DevBotRestore.TryParse(lines[0][BotsKey.Length..], out var only) && !only.IsEmpty ? (null, only) : (null, null);
        var pick = ParsePick(lines);
        return (pick, pick?.Bots);
    }

    /// <summary>The pick in a pick file's lines (<see cref="TakePick"/>), or null.</summary>
    internal static MatchPick? ParsePick(IEnumerable<string> lines)
    {
        string? map = null, fallback = null, home = null;
        RuleSet? rules = null;
        ContentExtras? content = null;
        DevBotRestore? bots = null;
        bool voted = false;
        foreach (var line in lines)
        {
            if (line.StartsWith(MapKey, StringComparison.Ordinal) && map is null)
            {
                string text = line[MapKey.Length..];
                map = System.Text.RegularExpressions.Regex.IsMatch(text, "^mp_[A-Za-z0-9_]{1,40}$") ? text
                    : IsMapFilePick(text) && File.Exists(text) ? Path.GetFullPath(text) : null;   // devtools-god-custommap: a saved Mapmaker map the tools picked
                if (map is null) return null;
            }
            else if (line == FallbackKey + ModeWords.Annihilation) fallback = ModeWords.Annihilation;
            else if (line.StartsWith(HomeKey, StringComparison.Ordinal) && ModeWords.PickMode(line[HomeKey.Length..]) is { } homeMode) home = ModeWords.Word(homeMode);
            else if (line.StartsWith(RulesKey, StringComparison.Ordinal) && RuleShareCode.TryDecode(line[RulesKey.Length..], out var decoded, out _) && decoded.Validate(out _)) rules = decoded;
            else if (line.StartsWith(ContentKey, StringComparison.Ordinal) && ContentProfiles.TryParse(line[ContentKey.Length..], out var extras, out _) && IsPickableContent(extras)) content = extras;
            else if (line.StartsWith(BotsKey, StringComparison.Ordinal) && bots is null && DevBotRestore.TryParse(line[BotsKey.Length..], out var restore)) bots = restore;   // protocol 97
            else if (line == VotedLine) voted = true;   // W4b review (L4)
            else return null;   // an unknown key, a second map or a value a pick never gives: the whole pick is refused
        }
        return map is null ? null : new MatchPick(map, fallback, home, rules, content, bots, voted);
    }

    /// <summary>Host rules M2: a content profile a pick may give: Classic PvP only (never Musou Mode or Warfront, which have their own servers), and only what this build has.</summary>
    public static bool IsPickableContent(ContentExtras content) =>
        (content & (ContentExtras.Musou | ContentExtras.Warfront)) == 0 && (content & ~ContentExtras.Known) == 0 && (content == ContentExtras.None || ContentExtras.Compiled);

    /// <summary>
    /// Host rules M2 (generalising the mode pick's <c>WithMode</c>): the supervisor's arguments for its next child with the sticky choices of <paramref name="settings"/> laid over them. A home mode
    /// replaces every <c>--mode</c> (<c>ffa</c> included: a pick always names a team mode); a content profile replaces <c>--content</c>. Host rules: when the settings carry rules, or change the mode,
    /// the child gets the whole set as one <c>--rules</c> code (none for the original rules) and no <c>--score-limit</c>, <c>--time-limit</c>, <c>--friendly-fire</c> or <c>--countdown</c> (the
    /// mode-pick review: an explicit <c>--score-limit</c> must not follow a mode change, because each mode's score limit is its own rule); with no rules of their own those flags are first folded into
    /// the rules the arguments give (<see cref="ServerCommandLine.HostRules"/>, so a <c>--score-limit</c> keeps to the mode it was given for). Nothing set: the arguments themselves.
    /// </summary>
    public static IReadOnlyList<string> WithMatch(IReadOnlyList<string> args, MatchSettings settings)
    {
        if (settings.IsEmpty) return args;
        RuleSet? rules = settings.Rules;
        if (rules is null && settings.Home is not null && ServerCommandLine.TryParse(args, out var cli, out _)) rules = ServerCommandLine.HostRules(cli);   // the older flags, folded once for the mode they were given with
        var list = new List<string>();
        for (int i = 0; i < args.Count; i++)
        {
            bool drop = (settings.Home is not null && args[i] == "--mode") || (settings.Content is not null && args[i] == "--content")
                || (rules is not null && args[i] is "--rules" or "--score-limit" or "--time-limit" or "--friendly-fire" or "--countdown");
            if (drop) { i++; continue; }
            list.Add(args[i]);
        }
        if (settings.Home is { } home) { list.Add("--mode"); list.Add(home); }
        if (rules is { IsDefault: false }) { list.Add("--rules"); list.Add(RuleShareCode.Encode(rules)); }
        if (settings.Content is { } content) { list.Add("--content"); list.Add(ContentProfiles.Name(content)); }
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
    /// Runs the server itself as a child with these arguments; its exit code, what its developer tools picked (null: nothing) and whether it got as far as listening (<see cref="WriteStarted"/>).
    /// </summary>
    static (int Code, MatchPick? Pick, bool Started, DevBotRestore? Bots) RunChild(string exe, string[] host, IEnumerable<string> childArgs, Action<Process?> track, string? homeMode, bool watchStarted = false)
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
        var (pick, bots) = TakeHandover(pickFile);
        bool started = false;
        try { started = watchStarted && File.Exists(startedFile); if (started) File.Delete(startedFile); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return (code, pick, started, bots);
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

    /// <summary>The home mode a child reads (<see cref="HomeModeVariable"/>), when its supervisor gave one and it is a mode the command line takes (<c>ffa</c> plays on Annihilation's rules).</summary>
    public static GameMode? HomeModeFromEnvironment() => ModeWords.Mode(Environment.GetEnvironmentVariable(HomeModeVariable));

    /// <summary>
    /// devtools-map-pick: the supervisor of a <c>--dev-tools</c> server that plays one map. It runs the server as a child (<c>--dev-supervised</c>, the arguments as given) and, when the tools pick another map,
    /// starts the child again on it (the picked map replaces any <c>--map</c>); the picked map stays until the next pick. Any other exit ends the supervisor with that code. devtools-god-custommap: the
    /// server may play a map file (<c>--custom-map</c>, added content) and the tools may pick one; a pick the server's mode cannot run plays in Annihilation (its <c>--mode</c> replaced for that match).
    /// Host rules M2: a pick's mode, host rules and content profile stay for every later child (<see cref="DevPlan.Settings"/>, <see cref="WithMatch"/>) until another pick changes them or the server restarts.
    /// </summary>
    public static int RunDev(IReadOnlyList<string> args)
    {
        var (exe, host) = Self();
        Process? running = null;
        string carry = TuningCarryPath();   // tuning-panel: the live tuning set travels from child to child (map pick, NEW MATCH)
        Console.CancelKeyPress += (_, e) =>
        {
            try { if (running is { HasExited: false }) running.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            DeleteQuietly(carry);   // tuning-panel review R2: Ctrl+C ends the process without unwinding the finally below
        };
        var plan = new DevPlan();
        try { SweepStaleStartedFiles(Path.GetTempPath()); } catch (Exception e) { Console.WriteLine($"dev tools: the leftover marker sweep was skipped ({e.GetType().Name})"); }   // housekeeping must never stop the supervisor
        try { SweepStaleTuningCarry(Path.GetDirectoryName(carry)!); } catch (Exception e) { Console.WriteLine($"dev tools: the leftover tuning carry-over sweep was skipped ({e.GetType().Name})"); }   // tuning-panel review R2
        args = WithWeatherSeed(args, (uint)Random.Shared.NextInt64(0, uint.MaxValue));   // weather W3: one Random seed for every child of this supervisor
        try
        {
            for (int turn = 0; ; turn++)
            {
                if (turn > 0) Console.WriteLine($"dev tools: starting the match on {MapLabel(plan.Map) ?? "the first map"}{(plan.Mode is not null ? $" in {plan.Mode} (the map cannot run the server's mode)" : "")}{DescribeSettings(plan.Settings, "the server's")}");
                var turnArgs = WithMatch(args, plan.Settings);   // a picked mode, rules and profile are the server's own from then on
                var child = WithTuningCarry(WithDevBots(DevChildArguments(turnArgs, plan.Map, turn, plan.Mode), plan.Bots), carry, File.Exists(carry));
                var (code, pick, started, bots) = RunChild(exe, host, child, p => running = p, ModeOf(turnArgs), watchStarted: true);
                string? failed = plan.Map;
                if (!plan.Next(code, pick, started, bots)) return code;
                if (code != ServerCommandLine.RotationExit) Console.WriteLine($"dev tools: the match on {MapLabel(failed)} could not run (exit code {code}); back to {MapLabel(plan.Map) ?? "the first map"}");
            }
        }
        finally
        {
            DeleteQuietly(carry);   // the edits live as long as the server (an export keeps them)
        }
    }

    static void DeleteQuietly(string file)
    {
        foreach (var f in new[] { file, file + ".tmp" })
            try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// tuning-panel review R2: removes the carry-over files (<c>sm-tuning-&lt;supervisor id&gt;-&lt;guid&gt;.json</c> and a half-written <c>.tmp</c>) of supervisors that no longer run (a hard kill, a
    /// crash) from <paramref name="dir"/>; a live supervisor's file and any file not of that shape are left alone. Returns the number removed (0 when the folder does not exist).
    /// </summary>
    public static int SweepStaleTuningCarry(string dir, Func<int, bool>? isRunning = null)
    {
        isRunning ??= ProcessRuns;
        if (!Directory.Exists(dir)) return 0;
        int removed = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "sm-tuning-*"))
            {
                var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(file), @"^sm-tuning-(\d{1,10})-[0-9a-f]{32}\.json(?:\.tmp)?$");
                if (!m.Success || !int.TryParse(m.Groups[1].Value, out int owner) || isRunning(owner)) continue;
                try { File.Delete(file); removed++; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return removed;
    }

    /// <summary>tuning-panel: this supervisor's carry-over file, <c>%LOCALAPPDATA%\sm-reimpl\tmp\tuning-carry\sm-tuning-&lt;pid&gt;-&lt;guid&gt;.json</c> (not created here: the first child writes it).</summary>
    static string TuningCarryPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "sm-reimpl", "tmp", "tuning-carry",
        $"sm-tuning-{Environment.ProcessId}-{Guid.NewGuid():N}.json");

    /// <summary>
    /// tuning-panel (protocol 101): a developer-tools child's arguments with the live tuning set's carry-over: <c>--tuning-carry FILE</c> (the child writes its set there on every change) and, once the
    /// file exists (a child before it wrote one), <c>--tuning FILE</c> in place of any given one, so the next match after a map pick or NEW MATCH starts with the edits. Only with <c>--dev-tools</c> (the
    /// child obeys both only on a loopback bind); without it the arguments are returned as they are. Inherited carry arguments are always replaced.
    /// </summary>
    public static List<string> WithTuningCarry(List<string> child, string carryFile, bool carryExists)
    {
        if (!child.Contains("--dev-tools")) return child;
        for (int i = child.Count - 2; i >= 0; i--)
            if (child[i] == "--tuning-carry" || (carryExists && child[i] == "--tuning")) child.RemoveRange(i, 2);
        child.Add("--tuning-carry"); child.Add(carryFile);
        if (carryExists) { child.Add("--tuning"); child.Add(carryFile); }
        return child;
    }

    /// <summary>The sticky choices for server.log ("; the server's mode is seize, its host rules 3 changed (SMR1-...), its content profile faithful (picked with the developer tools)"), or "".</summary>
    internal static string DescribeSettings(MatchSettings s, string whose)
    {
        if (s.IsEmpty) return "";
        var parts = new List<string>();
        if (s.Home is { } home) parts.Add($"{whose} mode is {home}");
        if (s.Rules is { } rules) parts.Add(rules.IsDefault ? "the original host rules" : $"host rules {rules.Describe()} ({RuleShareCode.Encode(rules)})");
        if (s.Content is { } content) parts.Add($"content profile {ContentProfiles.Name(content)}");
        return $"; {string.Join(", ", parts)} (picked with the developer tools)";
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
    /// a pick, before it said it listens (<see cref="WriteStarted"/>), falls back once to the map, mode and settings before it, instead of ending the server; any other exit ends it, a failure of a picked
    /// map's match that was up included (review: a play test's Stop kills the child before the supervisor, and that is no reason to start another child). Host rules M2: the sticky
    /// <see cref="Settings"/> (mode, host rules, content profile) a pick gave stay through later picks that do not name them, and through every match end.
    /// </summary>
    public sealed class DevPlan
    {
        (string? Map, string? Mode, MatchSettings Settings) _previous = (null, null, MatchSettings.None);
        bool _picked;

        /// <summary>The map (archive name or map file) the next child plays; null: the server's own arguments.</summary>
        public string? Map { get; private set; }
        /// <summary>The mode override of the next child (<c>annihilation</c>: this match only, the map cannot run the server's mode), else null.</summary>
        public string? Mode { get; private set; }
        /// <summary>Host rules M2: the server's mode, host rules and content profile the picks chose (each null: the arguments' own).</summary>
        public MatchSettings Settings { get; private set; } = MatchSettings.None;
        /// <summary>Protocol 97 (devtools-bot-controls): the bots the next child brings back (the counts the last child handed over at its change of map, with or without a pick; kept for the fallback child of a picked map that could not start); null: none.</summary>
        public DevBotRestore? Bots { get; private set; }
        /// <summary>devtools-mode-pick (protocol 96): the server's mode a pick chose (<c>seize</c> or <c>annihilation</c>; it replaces <c>--mode</c> for every later child); null: the arguments' own.</summary>
        public string? Home => Settings.Home;

        /// <summary>After a child exited (<paramref name="started"/>: it had said it listens): true and the next map, mode and settings to start, or false (the supervisor ends with the child's code).</summary>
        public bool Next(int code, MatchPick? pick, bool started, DevBotRestore? bots = null)
        {
            if (code == ServerCommandLine.RotationExit)
            {
                if (pick is not null) { _previous = (Map, Mode, Settings); Map = pick.Map; Mode = pick.ModeOverride; Settings = Settings.With(pick); _picked = true; }
                else _picked = false;
                Bots = pick?.Bots ?? bots;   // protocol 97 round 2: every change of map brings the bots back (a restart or a same-map skip stays in the child and keeps them)
                return true;
            }
            if (_picked && code != 0 && !started)
            {
                (Map, Mode, Settings) = _previous; _picked = false;   // once: a failure of the fallback ends the server
                return true;
            }
            return false;
        }
    }

    /// <summary>Protocol 97 (devtools-bot-controls): a child's arguments with <c>--dev-restore-bots</c> for <paramref name="bots"/> (none when null or empty; an inherited one is always dropped).</summary>
    public static List<string> WithDevBots(List<string> child, DevBotRestore? bots)
    {
        for (int i = child.Count - 2; i >= 0; i--) if (child[i] == "--dev-restore-bots") child.RemoveRange(i, 2);   // never an inherited one
        if (bots is { IsEmpty: false }) { child.Add("--dev-restore-bots"); child.Add(bots.Text); }
        return child;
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
    /// when a child's developer tools picked one; the rotation then plays in that mode from the picked map on (<see cref="RotationTurns"/>). Host rules M2: <paramref name="startRules"/> are the
    /// rotation's own host rules (its <c>--rules</c> and older flags); their shuffled-rotation rule plays each round in a shuffled order, and a pick's rules, mode and profile stay for every later match.
    /// </summary>
    public static int Run(IReadOnlyList<string> args, List<string> maps, Func<GameMode, List<string>?>? replan = null, RuleSet? startRules = null)
    {
        var (exe, host) = Self();
        int seed = Random.Shared.Next();
        var turns = new RotationTurns(maps, replan, startRules?.ShuffledRotation == true, seed, ModeOf(args));
        DevBotRestore? rotationBots = null;
        Console.WriteLine($"rotation: {maps.Count} map{(maps.Count == 1 ? "" : "s")}, one match each, then round again{(turns.Shuffled ? $", each round in a shuffled order (seed {seed})" : "")}: {string.Join(", ", maps)}");
        Process? running = null;
        Console.CancelKeyPress += (_, e) => { try { if (running is { HasExited: false }) running.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } };
        args = WithWeatherSeed(args, (uint)Random.Shared.NextInt64(0, uint.MaxValue));   // weather W3: one Random seed for the whole rotation; each map load draws by its count
        int loads = 0;
        while (true)
        {
            var turnArgs = WithMatch(args, turns.Settings);   // a picked mode, rules and profile are the rotation's own from then on
            Console.WriteLine($"rotation: match {Math.Max(turns.Turn, 0) + 1} on {MapLabel(turns.Map)}{(turns.Voted ? " (the players' vote)" : turns.Forced ? " (picked with the developer tools)" : "")}{(turns.ForcedMode is not null ? $" in {turns.ForcedMode}" : "")}{DescribeSettings(turns.Settings, "the rotation's")}");
            var childArgs = WithVoteMaps(WithDevBots(ChildArguments(turnArgs, turns.Map, loads++, turns.ForcedMode), rotationBots), VoteChoices(turns, turns.Map, Random.Shared));   // W4b: the next-map vote's choices
            var (code, pick, _, bots) = RunChild(exe, host, childArgs, p => running = p, ModeOf(turnArgs));
            rotationBots = code == ServerCommandLine.RotationExit ? pick?.Bots ?? bots : null;   // protocol 97 round 2: the bots come back in the next match, picked or the rotation's own next map
            if (code != ServerCommandLine.RotationExit) return code;
            bool wasShuffled = turns.Shuffled;
            if (turns.Next(pick) is { } changed) Console.WriteLine($"rotation: the mode is now {turns.Home}; {changed.Count} map{(changed.Count == 1 ? "" : "s")}: {string.Join(", ", changed.Select(MapLabel))}");   // a picked map file by its file name only
            if (turns.Shuffled != wasShuffled) Console.WriteLine($"rotation: each round now plays {(turns.Shuffled ? $"in a shuffled order (seed {seed})" : "in the list's order")} (the picked host rules)");
        }
    }

    /// <summary>
    /// W4b (protocol 98; ours): the next-map vote's choices for the match on <paramref name="current"/>: the rotation's own next map (<see cref="RotationTurns.Upcoming"/>) first, then up to two other maps
    /// of the rotation drawn at random, never the map being played unless the rotation has too few others. Fewer than 2 (a one-map rotation): none, no vote. Only Classic archive names (a map file is
    /// never offered).
    /// </summary>
    public static IReadOnlyList<string> VoteChoices(RotationTurns turns, string current, Random random)
    {
        string next = turns.Upcoming;
        if (!Protocol.IsMapName(next)) return [];
        var choices = new List<string> { next };
        bool Taken(string m) => choices.Any(c => c.Equals(m, StringComparison.OrdinalIgnoreCase));
        var others = turns.Maps.Where(m => Protocol.IsMapName(m) && !m.Equals(next, StringComparison.OrdinalIgnoreCase) && !m.Equals(current, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        while (choices.Count < Protocol.MaxVoteChoices && others.Count > 0)
        {
            int at = random.Next(others.Count);
            choices.Add(others[at]); others.RemoveAt(at);
        }
        if (choices.Count < Protocol.MaxVoteChoices && Protocol.IsMapName(current) && turns.Maps.Any(m => m.Equals(current, StringComparison.OrdinalIgnoreCase)) && !Taken(current)) choices.Add(current);
        return choices.Count >= 2 ? choices : [];
    }

    /// <summary>W4b: the child's arguments with <c>--vote-maps</c> (replacing any) when there are choices; unchanged otherwise.</summary>
    public static List<string> WithVoteMaps(List<string> args, IReadOnlyList<string> choices)
    {
        for (int i = args.Count - 2; i >= 0; i--)
            if (args[i] == "--vote-maps") args.RemoveRange(i, 2);
        if (choices.Count >= 2) { args.Add("--vote-maps"); args.Add(string.Join(",", choices)); }
        return args;
    }

    /// <summary>
    /// The <c>--maps</c> rotation's turns (devtools-map-pick, devtools-mode-pick, host rules M2): the list's own map in turn, or a map the developer tools picked (its match takes the list's turn). A mode
    /// pick replaces the list with the new mode's (<paramref name="replan"/>); when the picked map is in the new list it plays as that list's turn and the rotation goes on after it, else it plays first
    /// and the new list starts from its beginning. A replan that fails (null, or an empty list; or no <paramref name="replan"/>) leaves the picked map alone as the list (review: never the old mode's maps
    /// in the new mode). Host rules M2: <paramref name="shuffle"/> (the shuffled-rotation rule; a pick's rules change it) plays each round of the list in an order drawn from <paramref name="seed"/> and the
    /// round's number, never starting a round with the map that ended the one before; a pick's mode, rules and profile stay (<see cref="Settings"/>). A picked map with a mode override (it cannot run the
    /// new mode) never stands for the new list's turn (the mode-pick review: its override used to be dropped there).
    /// </summary>
    public sealed class RotationTurns(List<string> maps, Func<GameMode, List<string>?>? replan = null, bool shuffle = false, int seed = 0, string? argsMode = null)
    {
        List<string> _maps = maps;
        string? _forced;
        bool _forcedByVote;
        int _orderRound = -1;
        List<string> _order = maps;

        /// <summary>The list's turn (the match number less one, picks not counted).</summary>
        public int Turn { get; private set; }
        /// <summary>The rotation's list (the picked mode's after a mode pick), in its own order.</summary>
        public IReadOnlyList<string> Maps => _maps;
        /// <summary>Whether each round plays in a shuffled order (the shuffled-rotation host rule).</summary>
        public bool Shuffled { get; private set; } = shuffle;
        /// <summary>The map the next child plays.</summary>
        public string Map => _forced ?? Order(Math.Max(Turn, 0) / _maps.Count)[Math.Max(Turn, 0) % _maps.Count];
        /// <summary>W4b: the map the child after <see cref="Map"/>'s plays when nothing is picked (<see cref="Next"/> without a pick takes the list's next turn).</summary>
        public string Upcoming { get { int next = Math.Max(Turn + 1, 0); return Order(next / _maps.Count)[next % _maps.Count]; } }
        /// <summary>Whether <see cref="Map"/> was picked with the developer tools (or, <see cref="Voted"/>, by the players' vote).</summary>
        public bool Forced => _forced is not null;
        /// <summary>W4b review (L4): whether the picked <see cref="Map"/> is the next-map vote's winner (<see cref="MatchPick.Voted"/>), not a developer-tools pick.</summary>
        public bool Voted => _forced is not null && _forcedByVote;
        /// <summary>The picked map's mode override (<c>annihilation</c>), else null.</summary>
        public string? ForcedMode { get; private set; }
        /// <summary>Host rules M2: the rotation's mode, host rules and content profile the picks chose (each null: the arguments' own).</summary>
        public MatchSettings Settings { get; private set; } = MatchSettings.None;
        /// <summary>The rotation's mode after a mode pick (<c>seize</c> or <c>annihilation</c>), else null (the arguments' own).</summary>
        public string? Home => Settings.Home;

        /// <summary>The order of round <paramref name="round"/>: the list itself, or (shuffled) a draw from the seed and the round that never starts with the previous round's last map.</summary>
        public IReadOnlyList<string> Order(int round)
        {
            if (!Shuffled || _maps.Count < 2) return _maps;
            if (round < _orderRound || _orderRound < 0) { _orderRound = -1; _order = _maps; }
            while (_orderRound < round)
            {
                int next = _orderRound + 1;
                var order = new List<string>(_maps);
                var random = new Random(RoundSeed(seed, next));
                for (int i = order.Count - 1; i > 0; i--) { int j = random.Next(i + 1); (order[i], order[j]) = (order[j], order[i]); }
                if (_orderRound >= 0 && order[0] == _order[^1]) (order[0], order[1]) = (order[1], order[0]);   // never the same map twice across a round's edge
                _order = order; _orderRound = next;
            }
            return _order;
        }

        void ResetOrder() { _orderRound = -1; _order = _maps; }

        /// <summary>The seed of one round's draw: a fixed mix (review nit: <c>HashCode.Combine</c> differs from process to process, so the logged seed would not repeat a run).</summary>
        internal static int RoundSeed(int seed, int round) => unchecked((int)((uint)seed * 0x9E3779B1u ^ (uint)round * 0x85EBCA77u ^ 0x5EEDu));

        /// <summary>The rotation's mode as it plays now: a pick's, else its arguments' own <c>--mode</c> (Annihilation without one).</summary>
        string EffectiveMode(MatchSettings settings) => settings.Home ?? argsMode?.ToLowerInvariant() ?? ModeWords.Annihilation;

        /// <summary>After a child left for the next map: the pick it handed over, if any. Returns the new list when a mode pick changed it, else null.</summary>
        public List<string>? Next(MatchPick? pick)
        {
            List<string>? changed = null;
            if (pick is not null)
            {
                var before = Settings;
                Settings = Settings.With(pick);
                if (pick.Rules is { } rules && rules.ShuffledRotation != Shuffled) { Shuffled = rules.ShuffledRotation; ResetOrder(); }
                if (pick.Home is not null && pick.Home != EffectiveMode(before))   // review L4: a NEW MATCH in the mode being played is no mode change (the list and its shuffled order stay)
                {
                    var list = replan?.Invoke(ModeWords.Mode(pick.Home) ?? GameMode.Annihilation) is { Count: > 0 } planned ? planned : [pick.Map];   // a failed replan: the picked map alone, which offers the mode
                    _maps = changed = list;
                    ResetOrder();
                    int at = Order(0).ToList().FindIndex(m => m.Equals(pick.Map, StringComparison.OrdinalIgnoreCase));
                    if (at >= 0 && pick.ModeOverride is null) { Turn = at; _forced = null; ForcedMode = null; return changed; }   // the picked map is the new list's own: it plays as that turn, and the rotation goes on after it
                    Turn = -1;   // the picked map plays first; the turn its match uses up (as any picked map's does) is the new list's start
                }
            }
            _forced = pick?.Map; ForcedMode = pick?.ModeOverride; _forcedByVote = pick?.Voted == true;
            if (pick is null) Turn++;
            return changed;
        }
    }
}

/// <summary>
/// Host rules M2: what a server's developer tools hand their supervisor at a match's end (the pick file, <see cref="RotationSupervisor.PickText"/>): the map (a Classic archive name or a map file's
/// full path) and, for that match only, <paramref name="ModeOverride"/> (<c>annihilation</c>: the map cannot run the server's mode); then the choices that stay for every later match:
/// <paramref name="Home"/> (the server's mode, <c>seize</c> or <c>annihilation</c>), <paramref name="Rules"/> (its host rules) and <paramref name="Content"/> (its content profile). Each null: unchanged.
/// A map pick carries the map alone, a mode pick the map and the mode, NEW MATCH (<c>DevNewMatch</c>) all of them. W4b: the next-map vote's winner travels as a map pick with
/// <paramref name="Voted"/> set (the pick file's <c>source=vote</c> line), so the logs name the vote, not the developer tools.
/// </summary>
public sealed record MatchPick(string Map, string? ModeOverride = null, string? Home = null, RuleSet? Rules = null, ContentExtras? Content = null, DevBotRestore? Bots = null, bool Voted = false);

/// <summary>
/// Protocol 97 (devtools-bot-controls; the owner 2026-12-07: "Yes, same counts again"): the bots a match had when the developer tools picked another map, mode or custom map, which the next match brings
/// back. <paramref name="Loyalists"/> and <paramref name="Chaos"/>: every bot of that side (any origin, queued starts included); <paramref name="OwnLoyalists"/> and <paramref name="OwnChaos"/>: those the
/// tools started or had queued (their processes end with the old server child, so the new one starts them again through its queue). Bots from elsewhere (bots.cmd, the Host panel) rejoin by themselves
/// and count toward the side's total, so a side is never doubled. Text form <c>l,c,ol,oc</c>.
/// </summary>
public sealed record DevBotRestore(int Loyalists, int Chaos, int OwnLoyalists, int OwnChaos)
{
    /// <summary>The most bots a side brings back (a whole match).</summary>
    public const int Max = Protocol.MaxMatchPlayers;

    public bool IsEmpty => Loyalists == 0 && Chaos == 0;

    public string Text => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Loyalists},{Chaos},{OwnLoyalists},{OwnChaos}");

    /// <summary>Reads <see cref="Text"/>: four whole numbers, each side 0..<see cref="Max"/>, each own count at most its side's.</summary>
    public static bool TryParse(string? text, out DevBotRestore restore)
    {
        restore = new(0, 0, 0, 0);
        var parts = (text ?? "").Split(',');
        if (parts.Length != 4) return false;
        var n = new int[4];
        for (int i = 0; i < 4; i++)
            if (!int.TryParse(parts[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out n[i]) || n[i] > Max) return false;
        if (n[2] > n[0] || n[3] > n[1]) return false;
        restore = new(n[0], n[1], n[2], n[3]);
        return true;
    }
}

/// <summary>Host rules M2: the choices a supervisor keeps from pick to pick (each null: the server's own arguments): mode, host rules, content profile. They last until changed or until the server restarts.</summary>
public sealed record MatchSettings(string? Home = null, RuleSet? Rules = null, ContentExtras? Content = null)
{
    public static readonly MatchSettings None = new();
    /// <summary>Nothing chosen: the arguments as given.</summary>
    public bool IsEmpty => Home is null && Rules is null && Content is null;
    /// <summary>These choices with a pick's laid over them (a choice the pick does not name stays).</summary>
    public MatchSettings With(MatchPick pick) => new(pick.Home ?? Home, pick.Rules ?? Rules, pick.Content ?? Content);
}
