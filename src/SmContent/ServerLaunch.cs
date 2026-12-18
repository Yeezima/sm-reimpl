namespace SmContent;

/// <summary>What the client's "Host a match" asks for: the mode, the UDP port and whether only this PC may connect.</summary>
/// <param name="Content">The client's <c>--content</c> profile name (docs/added-content.md), passed to the server so the two match; null: the server's default.</param>
/// <param name="Bots">fix/connect-timeout, fix/hosting-bots-logs: how many bots the front end starts once the server listens (<see cref="HostBots"/>; default none); with any,
/// the server keeps requested sides (<c>--honor-side-requests</c>) so the bots stay on theirs.</param>
/// <param name="Map">The map the server plays (<c>--map</c>); null: the server's default (Manufactorum). <paramref name="Maps"/>: a rotation (<c>--maps all</c>, classic-maps-all), instead of a map.</param>
/// <param name="DevTools">dev-tools (protocol 80): the server gets <c>--dev-tools</c> (and the executable and project its tools' bots run); only with "This PC only" (<paramref name="LocalOnly"/>), since the server ignores it on any other address.</param>
/// <param name="ExtraArgs">Extra server arguments appended last, verbatim (added content that starts its own kind of server, e.g. the local Warfront campaign); null: none, the list is unchanged.</param>
/// <param name="Weather">Weather W3 (added content, the extended profile only): the Classic PvP weather the server runs (<c>--weather</c>: a preset key such as <c>rain</c>, or <c>random</c>); null: none given, the server shows None. The Host panel (client/Extras/Weather) sets it; a null is the launch of every earlier build.</param>
/// <param name="WarfrontFaction">Chaos Warfront C1 (added content, the Warfront profile only): the enemy of the next new campaign (<c>--warfront-faction</c>: <c>orks</c> or <c>chaos</c>); null: none given, the server alternates (Orks first). The Host panel (client/Extras/Warfront/Chaos) sets it; a null is the launch of every earlier build.</param>
/// <param name="OldBolterPerks">b4 (2026-12-05): the client runs <c>--old-bolter-perks</c> (the Extended bolter's restore switch), so its hosted server and bots get it too (config hash).</param>
/// <param name="Rules">Host rules (fidelity close-out 2026-12-08, restored by classic-ui-1210 M1 with the approved GAME SETTINGS and MATCH RULES screens): the host's rules as a share code (<c>--rules SMR1-...</c>, Classic PvP host rules); null: the original rules (no flag, every earlier launch).</param>
/// <param name="OldCameraRayShots">barrel-shots-1213: the client runs <c>--old-camera-ray-shots</c> (the barrel shots' restore switch), so its hosted server and bots get it too (config hash).</param>
/// <param name="OldStimLifetime">stims-1213: the client runs <c>--old-stim-lifetime</c> (the Classic Extended stims' restore switch), so its hosted server and bots get it too (config hash).</param>
/// <param name="Difficulty">Easy: the server scales the damage bots deal (<c>--bot-damage-scale</c> <see cref="HostBots.EasyDamageScale"/>); Normal: unscaled.</param>
public sealed record HostOptions(string Mode, int Port, bool LocalOnly, string GameDir, bool AllowCustomEmblems = false, string? Content = null,
    int Bots = HostBots.DefaultCount, BotDifficulty Difficulty = BotDifficulty.Easy, string? Map = null, string? Maps = null,
    bool DevTools = false, string? DevBotExe = null, string? DevBotProject = null,
    IReadOnlyList<string>? ExtraArgs = null, string? Weather = null, string? WarfrontFaction = null, bool OldBolterPerks = false, string? Rules = null, bool OldCameraRayShots = false, bool OldStimLifetime = false);

/// <summary>
/// The pure parts of starting the bundled dedicated server from the client (the process handling is in the client): where the executable is looked for,
/// which command-line it gets, and the notes shown next to the button. The server's own flags are in <c>src/SmServer/Program.cs</c>
/// (<c>--port</c>, <c>--bind</c>, <c>--mode annihilation|seize</c>, <c>--game-dir</c>; there is no bot option).
/// </summary>
public static class ServerLaunch
{
    public const int DefaultPort = 27015;
    public const string ModeAnnihilation = "annihilation", ModeSeize = "seize";
    public const string LocalAddress = "127.0.0.1";
    /// <summary>The line the server prints once it is listening (<c>smserver on UDP &lt;port&gt;</c>).</summary>
    public const string ReadyPrefix = "smserver on UDP";
    /// <summary>The Extended bolter's restore switch (b4, 2026-12-05), the same on the server and the client.</summary>
    public const string OldBolterPerksSwitch = "--old-bolter-perks";
    /// <summary>The barrel shots' restore switch (barrel-shots-1213, 2026-12-13), the same on the server and the client.</summary>
    public const string OldCameraRayShotsSwitch = "--old-camera-ray-shots";

    /// <summary>
    /// Executable names looked for next to the client, in order: the platform's name directly beside it, then in a <c>server</c> folder below it, then in a
    /// <c>server</c> folder beside the client's own folder (the tester zip: the client in <c>game\</c>, the server in <c>server\</c>).
    /// </summary>
    public static IEnumerable<string> RelativeNames()
    {
        string name = OperatingSystem.IsWindows() ? "SmServer.exe" : "SmServer";
        yield return name;
        yield return Path.Combine("server", name);
        yield return Path.Combine("..", "server", name);
    }

    /// <summary>
    /// The server executable: <paramref name="overridePath"/> when it names a file (the client's <c>--server-exe</c> test aid), else the first of
    /// <see cref="RelativeNames"/> under <paramref name="baseDir"/> (the client executable's folder). Null when there is none: the Host button stays hidden.
    /// </summary>
    public static string? FindExecutable(string? baseDir, string? overridePath = null)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(overridePath)) return File.Exists(overridePath) ? Path.GetFullPath(overridePath) : null;
            if (string.IsNullOrWhiteSpace(baseDir)) return null;
            foreach (var relative in RelativeNames())
            {
                string path = Path.Combine(baseDir, relative);
                if (File.Exists(path)) return Path.GetFullPath(path);
            }
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { }
        return null;
    }

    /// <summary>A port from the text field: 1024 to 65535 (the privileged ports are refused). Null with a message when it is not.</summary>
    public static string? ValidatePort(string text, out int port)
    {
        if (!int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out port) || port is < 1024 or > 65535)
        {
            port = 0;
            return "The port must be a number from 1024 to 65535 (default 27015).";
        }
        return null;
    }

    /// <summary>
    /// null when UDP <paramref name="port"/> is free: no UDP listener on it in the system's table (any address), and this PC only (127.0.0.1) can be
    /// bound and released at once. Never binds every interface (0.0.0.0): that would make Windows Firewall ask the owner about the client or the test host.
    /// Otherwise a sentence saying it is taken (<see cref="HostStart.PortInUseText"/>; fix/connect-timeout): <paramref name="holderOf"/> names who holds it from
    /// the owning process ids (<see cref="HostStart.PortOwners"/>; null or no ids: not known). Checked before the server starts so a taken port gives a clear
    /// message, not a dead process.
    /// </summary>
    public static string? PortProblem(int port, Func<IReadOnlyList<int>, PortHolder>? holderOf = null)
    {
        string Taken()
        {
            var owners = HostStart.PortOwners(port);
            var holder = PortHolder.Unknown;
            if (owners.Count > 0) holder = holderOf?.Invoke(owners) ?? PortHolder.Other;
            return HostStart.PortInUseText(port, holder);
        }
        try
        {
            foreach (var listener in System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners())
                if (listener.Port == port)
                    return Taken();
        }
        catch (Exception e) when (e is System.Net.NetworkInformation.NetworkInformationException or PlatformNotSupportedException) { }   // no table here: the bind below still checks
        foreach (var address in new[] { System.Net.IPAddress.Loopback })
        {
            try
            {
                using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
                if (OperatingSystem.IsWindows()) socket.ExclusiveAddressUse = true;   // strict: fails if anyone else holds the port at all
                socket.Bind(new System.Net.IPEndPoint(address, port));
            }
            catch (System.Net.Sockets.SocketException)
            {
                return Taken();
            }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException or PlatformNotSupportedException) { }   // cannot probe here: let the server try
        }
        return null;
    }

    /// <summary>The server's arguments for these options (each flag with its value, as the server reads them in pairs). Throws on an unknown mode or a bad port.</summary>
    public static List<string> Arguments(HostOptions options)
    {
        if (options.Mode is not (ModeAnnihilation or ModeSeize)) throw new ArgumentException($"unknown mode '{options.Mode}'", nameof(options));
        if (options.Port is < 1 or > 65535) throw new ArgumentException($"bad port {options.Port}", nameof(options));
        var args = new List<string> { "--port", options.Port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--mode", options.Mode };
        if (options.LocalOnly) { args.Add("--bind"); args.Add(LocalAddress); }   // omitted: every interface (the server's default)
        if (!string.IsNullOrWhiteSpace(options.GameDir)) { args.Add("--game-dir"); args.Add(options.GameDir); }
        // Hosted games do not pull emblem images from strangers unless the host opts in (the server reads this flag before the pairs).
        if (!options.AllowCustomEmblems) args.Add("--no-custom-emblems");
        // Added content E1: the client's profile, so the hosted server's config hash matches the client joining it.
        if (!string.IsNullOrWhiteSpace(options.Content)) { args.Add("--content"); args.Add(options.Content); }
        if (!string.IsNullOrWhiteSpace(options.Map)) { args.Add("--map"); args.Add(options.Map); }   // draft 11: the client's --ashfall-layout field hosts tfw_war_field
        else if (!string.IsNullOrWhiteSpace(options.Maps)) { args.Add("--maps"); args.Add(options.Maps); }   // classic-maps-all: the lobby's ROTATION
        if (!string.IsNullOrWhiteSpace(options.Weather)) { args.Add("--weather"); args.Add(options.Weather); }   // weather W3: the Host panel's choice reaches the real server launch (the extended profile only; the server ignores it elsewhere)
        if (!string.IsNullOrWhiteSpace(options.WarfrontFaction)) { args.Add("--warfront-faction"); args.Add(options.WarfrontFaction); }   // Chaos Warfront C1: the Host panel's FACTION row (the Warfront profile only)
        if (!string.IsNullOrWhiteSpace(options.Rules)) { args.Add("--rules"); args.Add(options.Rules); }   // the host's rules (GAME SETTINGS / MATCH RULES; a share code, the server validates it)
        args.AddRange(HostBots.ServerArguments(options.Bots, options.Difficulty));   // bots: keep requested sides, Easy scales their damage
        if (options.DevTools && options.LocalOnly)   // dev-tools: the in-game developer tools; never on a LAN / Internet host (the server would ignore it there anyway)
        {
            args.Add("--dev-tools");
            if (!string.IsNullOrWhiteSpace(options.DevBotExe)) { args.Add("--dev-bot-exe"); args.Add(options.DevBotExe); }
            if (!string.IsNullOrWhiteSpace(options.DevBotProject)) { args.Add("--dev-bot-project"); args.Add(options.DevBotProject); }
        }
        if (options.OldBolterPerks) args.Add(OldBolterPerksSwitch);   // b4: the client's --old-bolter-perks reaches the server it hosts
        if (options.OldCameraRayShots) args.Add(OldCameraRayShotsSwitch);   // barrel-shots-1213: the client's --old-camera-ray-shots reaches the server it hosts
        if (options.OldStimLifetime) args.Add(GameplayTuning.OldStimLifetimeSwitch);   // stims-1213: the client's --old-stim-lifetime reaches the server it hosts
        if (options.ExtraArgs is { Count: > 0 }) args.AddRange(options.ExtraArgs);   // added content: its own flags, after everything else
        return args;
    }

    /// <summary>
    /// devtools-local-host (owner 2026-11-18): the Host panel always starts the in-game developer tools for a Classic PvP match hosted with "This PC only"; no flag, no toggle.
    /// LAN / Internet hosts and Musou Mode keep the old rule (none). The server still decides for itself: it obeys <c>--dev-tools</c> only on a loopback bind and only for loopback requests.
    /// </summary>
    public static bool HostStartsDevTools(bool localOnly, bool musou) => localOnly && !musou;

    /// <summary>The host to put in the Join screen's server field for a server started here.</summary>
    public static string LocalHost(int port) => $"{LocalAddress}:{port}";

    /// <summary>Tester builds and issues live here (the public repository; never the private one).</summary>
    public const string ReleasesUrl = "https://github.com/Yeezima/sm-reimpl-releases";

    /// <summary>The note under the host options. This PC only is the default and needs no note beyond itself; the firewall and router advice shows only for the opt-in.</summary>
    public static string ReachNote(int port, bool localOnly) => localOnly
        ? "Only this PC can connect (127.0.0.1). Choose LAN / Internet to let other players in."
        : $"Other players connect to this PC's address and UDP port {port}. Windows Firewall will ask once: allow it. Over the internet you also need to forward UDP port {port} on your router; " +
          "that does not work behind carrier-grade NAT (CGNAT), where a VPN such as Tailscale or ZeroTier does.";
}
