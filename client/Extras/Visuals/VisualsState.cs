using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmSim;

namespace SmClient.Extras.Visuals;

/// <summary>
/// The enhanced look's live state (visuals-overhaul-1213): the style the client draws and the parts that are on, resolved from the stored settings
/// (<see cref="VisualSettings"/>), the content profile and the renderer (<see cref="VisualStyleRules"/>). Resolved at each map load
/// (<c>NetworkView.ExtrasMapLooking</c>) and on first use before that (the front end's viewport). Test aids (not saved): <c>--visual-style
/// default|enhanced|classic</c> replaces the stored choice for the run; <c>--visuals-off &lt;parts&gt;</c> turns parts off (comma list of
/// <see cref="VisualStyleRules.Word(VisualPart)"/> words, or <c>all</c>).
/// </summary>
public static class VisualsState
{
    static string? Arg(string name)
    {
        var a = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(a, "--" + name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    static readonly string? StyleArg = Arg("visual-style");
    static readonly string? OffArg = Arg("visuals-off");

    static bool _resolved;
    static VisualToggles _live;
    static string _note = "";
    static ContentExtras? _match;
    static string? _map;   // waste-haze-1217: the last map resolved for, so a later resolve without a map keeps that map's rule

    /// <summary>What the client draws now.</summary>
    public static VisualStyle Style { get; private set; }

    /// <summary>The parts that are on (none under today's look, and none while <see cref="Suppressed"/>).</summary>
    public static VisualToggles Live
    {
        get
        {
            if (!_resolved) Resolve(null);
            return Suppressed ? VisualToggles.None : _live;
        }
    }

    /// <summary>lowpoly-mode-1213: the low-poly look is on for this map (set by client/Extras/LowPoly before <see cref="Resolve"/>); the enhanced look is then off.</summary>
    public static bool LowPolyOn { get; set; }

    /// <summary>Test aid (the perf A/B): while set, every part reads as off, so the look constants merge as today's.</summary>
    public static bool Suppressed { get; set; }

    /// <summary>The match's content flags (null: not in a match); Musou Mode and Warfront draw today's look; a faithful match leaves the client's choice (owner card 2026-12-14).</summary>
    public static void SetMatch(ContentExtras? extras) => _match = extras;

    /// <summary>
    /// The client's OWN content profile (a1c, review B1): <c>--content</c> when it parses, else the lobby's saved CONTENT choice (<c>frontend.json</c>), else the
    /// build's default. Never the session's <c>CustomizerServices.Content</c>: the in-match picker (<c>NetworkView.OfMatch</c>, at the first Esc) and a followed
    /// server profile (host rules M2) overwrite that with the match's flags, which made a faithful server force today's look from the next map on, and a
    /// faithful client draw the enhanced look on an Extended server. Before the front end's services exist, the saved choice is read once from <c>user://</c>
    /// (not with <c>--profile</c>, whose folder only the services know).
    /// </summary>
    public static ContentExtras ClientProfile()
    {
        ContentExtras? saved = SmClient.Customizer.CustomizerServices.Latest is { } services ? services.Settings.ContentExtras : StartupSaved();
        return VisualStyleRules.OwnProfile(Arg("content"), saved);
    }

    static ContentExtras? _startupSaved;
    static bool _startupRead;

    static ContentExtras? StartupSaved()
    {
        if (_startupRead) return _startupSaved;
        _startupRead = true;
        if (Arg("profile") is not null) return null;
        try { _startupSaved = SmClient.Customizer.Model.FrontEndSettings.Load(ProjectSettings.GlobalizePath("user://")).ContentExtras; }
        catch (Exception) { _startupSaved = null; }
        return _startupSaved;
    }

    /// <summary>The choice in force for this run: <c>--visual-style</c> when given (test aid; the OPTIONS row shows it too), else the saved one.</summary>
    public static VisualStyleOption Choice => StyleArg is not null && VisualStyleRules.TryParse(StyleArg, out var asked) ? asked : VisualSettings.Style;

    /// <summary>What the OPTIONS page's VISUAL STYLE row resolves to for <paramref name="option"/> outside a match (the front end's profile and renderer), and why.</summary>
    public static (VisualStyle Style, string Why) ForMenu(VisualStyleOption option) => VisualStyleRules.ResolveForMatch(option, ClientProfile(), null, SafeMode.Active);

    /// <summary>Works the style out again (logs one line when it changes).</summary>
    public static void Resolve(string? map)
    {
        var option = VisualSettings.Style;
        if (StyleArg is not null && !VisualStyleRules.TryParse(StyleArg, out option))
        {
            GD.PrintErr($"--visual-style '{StyleArg}' is not known (default, enhanced, classic); the saved choice is used");
            option = VisualSettings.Style;
        }
        var own = ClientProfile();
        var (style, why) = VisualStyleRules.UnderLowPoly(VisualStyleRules.ResolveForMatch(option, own, _match, SafeMode.Active), LowPolyOn);
        var unknown = new List<string>();
        var toggles = VisualStyleRules.Without(VisualSettings.Toggles, OffArg, unknown);
        if (unknown.Count > 0) GD.PrintErr($"--visuals-off: unknown part(s) {string.Join(", ", unknown)} (known: {string.Join(", ", Enum.GetValues<VisualPart>().Select(VisualStyleRules.Word))}, all)");
        var unmapped = VisualStyleRules.Live(style, toggles);
        if (map is not null) _map = map;
        var live = VisualStyleRules.ForMap(unmapped, _map);   // waste-haze-1217: no Distance haze on Waste Management (the saved toggles stay as they are)
        string note = $"visuals: {(style == VisualStyle.Enhanced ? "ENHANCED" : "today's look")} ({why}; choice {VisualStyleRules.Word(option).ToUpperInvariant()}"
                      + $"{(StyleArg is not null ? " from --visual-style" : "")}; own profile {(own == ContentExtras.None ? "faithful" : "extended")}{(Arg("content") is { } ca ? $" from --content {ca}" : "")}); parts on: "
                      + (live.Bits == 0 ? "none" : string.Join(", ", Enum.GetValues<VisualPart>().Where(p => live[p]).Select(VisualStyleRules.Word)))
                      + (live.Bits != unmapped.Bits ? "; haze off on this map (Waste Management)" : "")
                      + (toggles.Bits != VisualToggles.All.Bits ? $"; parts off: {string.Join(", ", Enum.GetValues<VisualPart>().Where(p => !toggles[p]).Select(VisualStyleRules.Word))}" : "");
        _resolved = true;
        Style = style;
        _live = live;
        if (note != _note || map is not null) GD.Print(map is null ? note : $"{note} (map {map})");
        _note = note;
    }
}
