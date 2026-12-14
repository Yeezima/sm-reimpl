using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Extras.Visuals;
using SmContent.Extras.LowPoly;

namespace SmClient.Extras.LowPoly;

/// <summary>
/// The low-poly look's live state (lowpoly-mode-1213 B1): whether it is on for the map being drawn and which parts are live. Resolved at each map load from the
/// saved LOW POLY choice (<see cref="VisualSettings.LowPoly"/>, <c>visual-settings.json</c>) and the test aids (not saved): <c>--low-poly on|off</c> replaces the saved
/// choice for the run; <c>--low-poly-parts mesh,flat,light,fx</c> turns on only those parts (default all; <c>light</c> alone is "today with lighting off" for the
/// timing comparison). A bot or a headless client never builds it. Allowed under every content profile (a client performance option, owner 2026-12-13).
/// </summary>
public static class LowPolyState
{
    static string? Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--" + name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    static string? OnArg = Arg("low-poly");

    /// <summary>The player changed LOW POLY in OPTIONS: the saved choice counts from now on, not the run's <c>--low-poly</c>.</summary>
    public static void ClearArg() => OnArg = null;
    static readonly string? PartsArg = Arg("low-poly-parts");

    /// <summary>The <c>--low-poly</c> test aid was given (on or off): the perf probe then restarts at the tour's first place (each run measures the same frames).</summary>
    public static bool Asked => OnArg is not null;

    /// <summary>The LOW POLY choice in force for this run: <c>--low-poly on|off</c> when given (test aid; the OPTIONS row shows it too), else the saved one.</summary>
    public static bool Choice => OnArg is not null && LowPolyRules.TryParseSwitch(OnArg, out bool asked) ? asked : VisualSettings.LowPoly;

    /// <summary>On for the map being drawn.</summary>
    public static bool On { get; private set; }

    /// <summary>The live parts (none when off).</summary>
    public static LowPolyParts Live { get; private set; }

    static string _note = "";

    /// <summary>Works the state out again for a map (logs one line).</summary>
    public static void Resolve(string map, bool botOrHeadless)
    {
        var (on, why) = LowPolyRules.Resolve(VisualSettings.LowPoly, OnArg, botOrHeadless);
        var unknown = new List<string>();
        var parts = LowPolyRules.ParseParts(PartsArg, unknown);
        if (unknown.Count > 0) GD.PrintErr($"--low-poly-parts: unknown part(s) {string.Join(", ", unknown)} (known: mesh, flat, light, fx, all)");
        On = on && parts != LowPolyParts.None;
        Live = On ? parts : LowPolyParts.None;
        VisualsState.LowPolyOn = On;
        string note = $"low poly: {(On ? "ON" : "off")} ({why}){(On ? $"; parts {LowPolyRules.Describe(Live)}{(PartsArg is not null ? " from --low-poly-parts" : "")}" : "")}";
        if (note != _note || On) GD.Print($"{note} (map {map})");
        _note = note;
    }

    /// <summary>Whether a part is live.</summary>
    public static bool Has(LowPolyParts part) => (Live & part) != 0;

    // ---- the effect counts for the log ----

    static readonly Dictionary<string, int> Kept = new(StringComparer.Ordinal), Dropped = new(StringComparer.Ordinal);
    static readonly Dictionary<string, string> Why = new(StringComparer.Ordinal);

    /// <summary>Counts an effect decision (the log's <c>low poly fx</c> lines).</summary>
    public static void Count(string name, LowPolyFxDecision d)
    {
        var map = d.Keep ? Kept : Dropped;
        map[name] = map.GetValueOrDefault(name) + 1;
        if (!Why.ContainsKey(name)) Why[name] = d.Why;
    }

    /// <summary>The effects seen since the last report, kept and dropped (most played first); clears the counts.</summary>
    public static (string Kept, string Dropped) TakeFxReport()
    {
        static string Join(Dictionary<string, int> d) => d.Count == 0 ? "none" : string.Join(", ", d.OrderByDescending(p => p.Value).Take(40).Select(p => $"{p.Key} x{p.Value} ({Why.GetValueOrDefault(p.Key)})"));
        var r = (Join(Kept), Join(Dropped));
        Kept.Clear(); Dropped.Clear();
        return r;
    }
}
