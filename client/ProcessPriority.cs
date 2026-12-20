using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;

namespace SmClient;

/// <summary>
/// perf-1221 P1 (process priority; engine-free, so the test project compiles it): on a busy PC the frame dips came from other programs taking the cores the
/// game's main and render threads need (the P0 report, cause 1). So, unless <c>--no-priority</c> is given:
/// <list type="bullet">
/// <item>a player's client asks Windows for <see cref="InMatch"/> (AboveNormal) for its own process while it is in a match and goes back to Normal in the
/// front end (<see cref="SetInMatch"/>, called from <c>OptionsHost.SetInMatch</c>). Only a priority it raised itself is lowered again, and a client that
/// someone already set to another class than Normal (Task Manager, a launcher) is left as it is. Bots and headless clients never raise theirs;</item>
/// <item>the bots a front end hosts start at <see cref="HostedBot"/> (BelowNormal; <see cref="LowerHostedBot"/>), so they yield to the hosted server and the player;</item>
/// <item>the hosted server keeps Normal (<see cref="HostedServerTarget"/>): the authoritative simulation of the player's own match must not wait behind other
/// programs, and the raised client already comes first.</item>
/// </list>
/// Nothing a player sees, hears or does changes: only which program the system runs first when the cores are all busy. Never any other process.
/// </summary>
public static class ProcessPriority
{
    /// <summary>The command-line opt-out (before/after runs, or a player whose other programs must keep up): every rule here off.</summary>
    public const string OptOutFlag = "--no-priority";
    /// <summary>The player's client in a match.</summary>
    public const ProcessPriorityClass InMatch = ProcessPriorityClass.AboveNormal;
    /// <summary>A bot client the front end hosts.</summary>
    public const ProcessPriorityClass HostedBot = ProcessPriorityClass.BelowNormal;

    static bool _raised;

    /// <summary>Whether the client's user arguments carry <see cref="OptOutFlag"/>.</summary>
    public static bool OptedOut(IEnumerable<string> userArgs) => userArgs.Any(a => string.Equals(a, OptOutFlag, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The class the client's own process changes to now (null: leave it). In a match: AboveNormal, only from Normal. Out of one: Normal again, only when this
    /// rule raised it (<paramref name="raisedHere"/>) and it is still AboveNormal. A bot, a headless client or an opted-out client: never.
    /// </summary>
    public static ProcessPriorityClass? OwnTarget(bool inMatch, bool bot, bool headless, bool optedOut, ProcessPriorityClass current, bool raisedHere)
    {
        if (bot || headless || optedOut) return null;
        if (inMatch) return current == ProcessPriorityClass.Normal ? InMatch : null;
        return raisedHere && current == InMatch ? ProcessPriorityClass.Normal : null;
    }

    /// <summary>The class a hosted bot starts at (null: the system's default, Normal).</summary>
    public static ProcessPriorityClass? HostedBotTarget(bool optedOut) => optedOut ? null : HostedBot;

    /// <summary>The class the hosted server starts at: always the system's default (null), see the class summary.</summary>
    public static ProcessPriorityClass? HostedServerTarget(bool optedOut) => null;

    /// <summary>A match starts (<paramref name="inMatch"/> true) or ends: applies <see cref="OwnTarget"/> to this process. Returns the line to log, or null when nothing changed.</summary>
    public static string? SetInMatch(bool inMatch, bool bot, bool headless, IEnumerable<string> userArgs)
    {
        try
        {
            using var self = Process.GetCurrentProcess();
            var current = self.PriorityClass;
            if (OwnTarget(inMatch, bot, headless, OptedOut(userArgs), current, _raised) is not { } target)
            {
                if (!inMatch) _raised = false;   // someone else changed it meanwhile: it stays theirs
                return null;
            }
            self.PriorityClass = target;
            _raised = inMatch;
            return $"priority: {current} -> {target} ({(inMatch ? "in a match" : "front end")}; {OptOutFlag} keeps it)";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException or NotSupportedException)
        {
            return $"priority: not changed ({e.Message})";
        }
    }

    /// <summary>A bot the front end just started (<paramref name="process"/>, only ever one started here): to <see cref="HostedBotTarget"/>. Returns the line to log, or null.</summary>
    public static string? LowerHostedBot(Process process, IEnumerable<string> userArgs) => Apply(process, HostedBotTarget(OptedOut(userArgs)));

    /// <summary>The server the front end just started: to <see cref="HostedServerTarget"/> (today no change; one place to decide it).</summary>
    public static string? SetHostedServer(Process process, IEnumerable<string> userArgs) => Apply(process, HostedServerTarget(OptedOut(userArgs)));

    static string? Apply(Process process, ProcessPriorityClass? target)
    {
        if (target is not { } t) return null;
        try
        {
            if (process.HasExited) return null;
            process.PriorityClass = t;
            return $"priority {t}";
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or PlatformNotSupportedException or NotSupportedException)
        {
            return $"priority not changed ({e.Message})";
        }
    }
}
