using System;
using System.Collections.Generic;
using SmSim;

namespace SmClient.Extras.Visuals;

/// <summary>The VISUAL STYLE choice a player stores (visuals-overhaul-1213; client only, never on the wire).</summary>
public enum VisualStyleOption
{
    /// <summary>The game's default: the enhanced look on Forward+ outside the faithful profile, today's look otherwise.</summary>
    Default,
    /// <summary>The enhanced look (D3 "blend"); still today's look on the faithful profile and in the Compatibility renderer.</summary>
    Enhanced,
    /// <summary>Today's look (the "Faithful Remaster" lighting look of before this batch), everywhere.</summary>
    Classic,
}

/// <summary>What the client draws.</summary>
public enum VisualStyle { Today, Enhanced }

/// <summary>
/// The enhanced look's parts, each a settings toggle (owner 2026-12-13: "add toggles in the settings for these and any other visual additions we make").
/// The V1-V9 items of the 2026-11-06 proposal (docs/visual-overhaul-proposal.md) are grouped: <see cref="EyeAdaptation"/> V1, <see cref="ContactShadows"/> V2,
/// <see cref="SharpShadows"/> V3, <see cref="ImageClarity"/> V4 V5 V6 V8, <see cref="SmogSky"/> V7, <see cref="Atmosphere"/> V9 with the D3 fog and smog keys.
/// </summary>
public enum VisualPart
{
    ColourGrade, Atmosphere, ContactShadows, SharpShadows, EyeAdaptation, ImageClarity, SmogSky, DistanceHaze, FilmGrain, Vignette,
}
// fog-glow-1218 T2 (owner 2026-12-18, "remove that"): the rim light part is gone. Saved settings store words, not bits, so a file that still lists "rim" reads
// as before without it (VisualSettings ignores a word no part has).

/// <summary>The toggles, one bit per <see cref="VisualPart"/> (a set bit = on).</summary>
public readonly record struct VisualToggles(int Bits)
{
    /// <summary>Every part on (the enhanced look with film grain and vignette as well).</summary>
    public static VisualToggles All { get; } = new((1 << Enum.GetValues<VisualPart>().Length) - 1);

    /// <summary>
    /// The parts on until the player changes them (owner card 2026-12-14, "Rim on, grain + vignette off"; the rim light itself was removed 2026-12-18): every part but <see cref="VisualPart.FilmGrain"/> and
    /// <see cref="VisualPart.Vignette"/>.
    /// </summary>
    public static VisualToggles Defaults { get; } = All.With(VisualPart.FilmGrain, false).With(VisualPart.Vignette, false);
    public static VisualToggles None { get; } = new(0);

    public bool this[VisualPart part] => (Bits & (1 << (int)part)) != 0;

    public VisualToggles With(VisualPart part, bool on) => new(on ? Bits | (1 << (int)part) : Bits & ~(1 << (int)part));
}

/// <summary>
/// The style resolution (pure; tested in VisualStyleRulesTests). Owner 2026-12-13: the D3 look is the new default on Forward+; the old look stays selectable;
/// <c>--content faithful</c> on the client always shows today's look ("Yes, faithful shows today's look"); the Compatibility renderer is unaffected; a faithful server
/// leaves the choice to the client (owner card 2026-12-14).
/// </summary>
public static class VisualStyleRules
{
    /// <summary>
    /// What the client draws for a stored choice. <paramref name="faithful"/>: the client's content profile is the faithful one (no added content);
    /// <paramref name="compatibility"/>: the Compatibility renderer (or safe mode). Returns the style and a short reason for the log.
    /// </summary>
    public static (VisualStyle Style, string Why) Resolve(VisualStyleOption option, bool faithful, bool compatibility)
    {
        if (option == VisualStyleOption.Classic) return (VisualStyle.Today, "CLASSIC LOOK chosen");
        if (faithful) return (VisualStyle.Today, "faithful profile: today's look");
        if (compatibility) return (VisualStyle.Today, "Compatibility renderer or safe mode: today's look");
        return (VisualStyle.Enhanced, option == VisualStyleOption.Enhanced ? "ENHANCED chosen" : "DEFAULT on Forward+: enhanced");
    }

    /// <summary>
    /// The style for a match (or the front end, <paramref name="match"/> null). <paramref name="clientProfile"/> is the client's own content profile: only that one
    /// makes DEFAULT and ENHANCED today's look when it is the faithful one. A faithful SERVER does not (owner card 2026-12-14, "No, client's choice": the client's
    /// VISUAL STYLE decides; before, a faithful match forced today's look on every client). Musou Mode and Warfront matches still draw today's look (Classic maps only for now).
    /// </summary>
    public static (VisualStyle Style, string Why) ResolveForMatch(VisualStyleOption option, ContentExtras clientProfile, ContentExtras? match, bool compatibility)
    {
        var (style, why) = Resolve(option, clientProfile == ContentExtras.None, compatibility);
        if (style == VisualStyle.Enhanced && match is { } m && (m.HasFlag(ContentExtras.Musou) || m.HasFlag(ContentExtras.Warfront)))
            return (VisualStyle.Today, "Musou Mode or Warfront match: today's look (Classic maps only for now)");
        return (style, why);
    }

    /// <summary>
    /// The client's own content profile for the look (a1c, review B1): <paramref name="contentArg"/> (<c>--content</c>) when it parses, else the lobby's saved
    /// choice <paramref name="savedLobby"/>, else <see cref="ContentProfiles.Default"/>. The session profile a match or a followed server writes is no input.
    /// </summary>
    public static ContentExtras OwnProfile(string? contentArg, ContentExtras? savedLobby) =>
        ContentProfiles.TryParse(contentArg, out var asked, out _) ? asked : savedLobby ?? ContentProfiles.Default;

    /// <summary>
    /// lowpoly-mode-1213: under the LOW POLY look the enhanced look is off whatever the VISUAL STYLE says (its haze, grade and screen passes cost
    /// what the low-poly look saves and clash with its flat colours): today's look, which the low-poly look then reduces.
    /// </summary>
    public static (VisualStyle Style, string Why) UnderLowPoly((VisualStyle Style, string Why) resolved, bool lowPoly) =>
        lowPoly && resolved.Style == VisualStyle.Enhanced ? (VisualStyle.Today, "LOW POLY on: the enhanced look is off under it") : resolved;

    /// <summary>The parts that are live: the toggles under the enhanced style, none under today's look.</summary>
    public static VisualToggles Live(VisualStyle style, VisualToggles toggles) => style == VisualStyle.Enhanced ? toggles : VisualToggles.None;

    /// <summary>
    /// fog-glow-1218 T1 (owner cards 2026-12-18 "Enhanced haze, enclosed maps" and 2026-12-19 "Five plus Chem Refinery"; replaces waste-haze-1217's Waste
    /// Management only): the enclosed maps whose effective Distance haze is off: Waste Management, Manufactorum, Basilica, Hab Center, Dome Mechanicus and
    /// Chem Refinery. playtest-fixes-1221 H1 (owner 2026-12-21, "remove the haze on the wall on the prison yard map"): the Mapmaker map Prison Yard
    /// (<c>cm_prison_yard</c>, the map the VM server plays; its .smmap file has no haze setting) joins them. Every other Mapmaker (<c>cm_</c>) map and every other
    /// map keep it.
    /// </summary>
    public static readonly IReadOnlySet<string> HazeFreeMaps = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "mp_tdm_01", "mp_tdm_09", "mp_tdm_11", "mp_tdm_18", "mp_dlc2_map4", "mp_dlc2_map1", "cm_prison_yard",
    };

    /// <summary>
    /// <paramref name="map"/> is one of <see cref="HazeFreeMaps"/>. The exact internal name after trimming, compared ordinal and case-insensitive as the loader's
    /// map tables (<c>MapDecorLists.Sets</c>) do; no prefix or substring match. Null (the front end, no map) is no map.
    /// </summary>
    public static bool HazeExcluded(string? map) => map is not null && HazeFreeMaps.Contains(map.Trim());

    /// <summary>
    /// The live parts on <paramref name="map"/>: on an enclosed map (<see cref="HazeFreeMaps"/>) the Distance haze part is off (no far-haze node, no footprint,
    /// no <c>haze.*</c> look keys); every other part and every other map as <paramref name="live"/>. The saved toggles are not touched: the next map resolves
    /// from them again.
    /// </summary>
    public static VisualToggles ForMap(VisualToggles live, string? map) => HazeExcluded(map) ? live.With(VisualPart.DistanceHaze, false) : live;

    /// <summary>The option's settings word (<c>default</c>, <c>enhanced</c>, <c>classic</c>).</summary>
    public static string Word(VisualStyleOption option) => option switch
    {
        VisualStyleOption.Enhanced => "enhanced", VisualStyleOption.Classic => "classic", _ => "default",
    };

    /// <summary>Reads a settings word or a command-line value (<c>default</c>, <c>enhanced</c>, <c>classic</c>; <c>today</c> and <c>off</c> mean classic).</summary>
    public static bool TryParse(string? text, out VisualStyleOption option)
    {
        switch (text?.Trim().ToLowerInvariant())
        {
            case "default": option = VisualStyleOption.Default; return true;
            case "enhanced" or "on" or "d3": option = VisualStyleOption.Enhanced; return true;
            case "classic" or "today" or "off": option = VisualStyleOption.Classic; return true;
            default: option = VisualStyleOption.Default; return false;
        }
    }

    /// <summary>The part's settings word (<c>--visuals-off</c> and the settings file use it).</summary>
    public static string Word(VisualPart part) => part switch
    {
        VisualPart.ColourGrade => "grade", VisualPart.Atmosphere => "atmosphere", VisualPart.ContactShadows => "contact-shadows",
        VisualPart.SharpShadows => "sharp-shadows", VisualPart.EyeAdaptation => "eye-adaptation", VisualPart.ImageClarity => "clarity",
        VisualPart.SmogSky => "smog-sky", VisualPart.DistanceHaze => "haze", VisualPart.FilmGrain => "grain",
        _ => "vignette",
    };

    /// <summary>A comma list of part words (<c>--visuals-off haze,grain</c>); <paramref name="unknown"/> gets the words no part has.</summary>
    public static VisualToggles Without(VisualToggles toggles, string? list, List<string> unknown)
    {
        if (string.IsNullOrWhiteSpace(list)) return toggles;
        foreach (var raw in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string w = raw.ToLowerInvariant();
            if (w == "all") { toggles = VisualToggles.None; continue; }
            bool found = false;
            foreach (var part in Enum.GetValues<VisualPart>())
                if (Word(part) == w) { toggles = toggles.With(part, false); found = true; }
            if (!found) unknown.Add(raw);
        }
        return toggles;
    }
}
