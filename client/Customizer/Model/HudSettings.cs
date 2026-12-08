using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SmClient.Customizer.Model;

/// <summary>The seven HUD elements with an on/off switch and their own scale (Options, HUD tab, elements screen; owner 2026-12-01).</summary>
public enum HudElement { KillFeed, ScoreBox, WeaponBox, HitMarkers, DamageDirection, NameTags, PointMarkers }

/// <summary>
/// The parts HUD edit mode shows (owner-approved mockup r2, 06a/06b). The first six are movable: <see cref="Vitals"/> the armour and health bar (top centre), <see cref="ScoreBox"/> the time left and
/// the score limit, <see cref="WeaponBox"/>, <see cref="MatchBar"/> the side emblem with the two team score bars (bottom left), <see cref="Prompts"/> the centre lines (warm-up banner, reward lines,
/// pick-up prompt) and <see cref="KillFeed"/>. The last four are size-only (they follow the world or the crosshair): name tags, point markers, hit markers and damage direction.
/// </summary>
public enum HudPart { Vitals, ScoreBox, WeaponBox, MatchBar, Prompts, KillFeed, NameTags, PointMarkers, HitMarkers, DamageDirection }

/// <summary>The ally / enemy colour sets of the HUD tab (owner 2026-12-01, mockup r2 07; <see cref="TeamColours"/>).</summary>
public enum TeamColourSet { Original, BlueRed, Deuteranopia, Protanopia, Tritanopia, HighContrast, Custom }

/// <summary>
/// One part's layout (ours): its own scale (50-150 %, times the global HUD scale) and, once moved in edit mode, where it stands: the screen anchor (<see cref="Ax"/>, <see cref="Ay"/>: 0, 0.5 or 1 of the
/// screen's width and height, the nearest edges of where it was dropped) and the distance (<see cref="Dx"/>, <see cref="Dy"/>, virtual units of the 1080-high HUD space) from that screen point to the
/// same relative point of the part's box. Positions are therefore relative to the screen's edges and survive a resolution or aspect change (<see cref="HudLayout"/>).
/// </summary>
public sealed record HudPartLayout(float Scale = 1f, bool Moved = false, float Ax = 0f, float Ay = 0f, float Dx = 0f, float Dy = 0f)
{
    public static readonly HudPartLayout Default = new();

    public HudPartLayout Clamped() => this with
    {
        Scale = GameOptions.Snap(Scale, HudSettings.MinPartScale, HudSettings.MaxPartScale, HudSettings.PartScaleStep, 1f),
        Ax = Moved ? HudLayout.SnapAnchor(Ax) : 0f, Ay = Moved ? HudLayout.SnapAnchor(Ay) : 0f,
        Dx = Moved && float.IsFinite(Dx) ? Math.Clamp(MathF.Round(Dx), -HudLayout.MaxOffset, HudLayout.MaxOffset) : 0f,
        Dy = Moved && float.IsFinite(Dy) ? Math.Clamp(MathF.Round(Dy), -HudLayout.MaxOffset, HudLayout.MaxOffset) : 0f,
    };
}

/// <summary>
/// The HUD options (owner 2026-12-01, "HUD options"; ours, client only: no simulation, wire or config-hash meaning). Every default is today's HUD: 100 % scale and opacity, every element on at
/// its own size and place, the damage vignette at full strength, the kill feed's 3 lines for 4 s (the feed movie's rows and the footage's time), the Original team colours (with the
/// colour-blind nudge of the enemy red, <see cref="TeamColours"/>). Saved in <c>hud.json</c> beside <c>frontend.json</c> with the named profiles (<see cref="HudStore"/>). Show HUD is NOT here:
/// it is session-only (<see cref="HudSession"/>). The crosshair is not here either: it keeps its own settings and share code. Engine-free.
/// </summary>
public sealed record HudSettings
{
    public const float MinScale = 0.75f, MaxScale = 1.25f, ScaleStep = 0.05f;
    public const float MinOpacity = 0.4f, MaxOpacity = 1f, OpacityStep = 0.05f;
    public const float VignetteStep = 0.05f;
    public const float MinPartScale = 0.5f, MaxPartScale = 1.5f, PartScaleStep = 0.05f;
    public const int MinFeedLines = 3, MaxFeedLines = 8, DefaultFeedLines = 3;
    public const float MinFeedSeconds = 3f, MaxFeedSeconds = 10f, DefaultFeedSeconds = 4f, FeedSecondsStep = 1f;

    public static readonly int ElementCount = Enum.GetValues<HudElement>().Length, PartCount = Enum.GetValues<HudPart>().Length;

    /// <summary>The global HUD scale (75-125 %): every gameplay HUD element except the crosshair.</summary>
    public float Scale { get; init; } = 1f;
    /// <summary>The HUD's opacity (40-100 %); the crosshair keeps its own.</summary>
    public float Opacity { get; init; } = 1f;
    /// <summary>The damage vignette's strength (0-100 %).</summary>
    public float Vignette { get; init; } = 1f;
    public int FeedLines { get; init; } = DefaultFeedLines;
    public float FeedSeconds { get; init; } = DefaultFeedSeconds;
    public TeamColourSet Colours { get; init; } = TeamColourSet.Original;
    /// <summary>The CUSTOM set's colours (0xRRGGBBAA); used only while <see cref="Colours"/> is <see cref="TeamColourSet.Custom"/>.</summary>
    public uint CustomAlly { get; init; } = TeamColours.Of(TeamColourSet.Original).Ally;
    public uint CustomEnemy { get; init; } = TeamColours.Of(TeamColourSet.Original).Enemy;
    /// <summary>Options, Interface, POINT ICONS (seize-point-hud-1208): ORIGINAL (SM1's triangles) or NEW (the banner standards); Auto: NEW, ORIGINAL under the faithful profile.</summary>
    public PointIconMode PointIcons { get; init; } = PointIconMode.Auto;
    /// <summary>The HUD editor's capture point settings (seize-point-hud-1208, plate 3).</summary>
    public PointHudSettings Points { get; init; } = PointHudSettings.Default;

    bool[] _shown = Enumerable.Repeat(true, ElementCount).ToArray();
    HudPartLayout[] _parts = Enumerable.Repeat(HudPartLayout.Default, PartCount).ToArray();

    /// <summary>Each <see cref="HudElement"/>'s switch (all on by default).</summary>
    public IReadOnlyList<bool> Shown { get => _shown; init => _shown = Fit(value, ElementCount, true); }
    /// <summary>Each <see cref="HudPart"/>'s layout (its own scale, and its place once moved).</summary>
    public IReadOnlyList<HudPartLayout> Parts { get => _parts; init => _parts = Fit(value, PartCount, HudPartLayout.Default); }

    static T[] Fit<T>(IReadOnlyList<T>? v, int n, T fallback) { var a = new T[n]; for (int i = 0; i < n; i++) a[i] = v is not null && i < v.Count && v[i] is { } x ? x : fallback; return a; }

    public static HudSettings Default => new();

    public bool IsShown(HudElement e) => _shown[(int)e];
    public HudPartLayout Part(HudPart p) => _parts[(int)p];

    /// <summary>The element whose switch hides a part (null: always shown: the vitals and the prompts). The score box's switch hides the whole team score panel (its bars and its time and limit).</summary>
    public static HudElement? ElementOf(HudPart p) => p switch
    {
        HudPart.KillFeed => HudElement.KillFeed, HudPart.ScoreBox or HudPart.MatchBar => HudElement.ScoreBox, HudPart.WeaponBox => HudElement.WeaponBox,
        HudPart.HitMarkers => HudElement.HitMarkers, HudPart.DamageDirection => HudElement.DamageDirection, HudPart.NameTags => HudElement.NameTags, HudPart.PointMarkers => HudElement.PointMarkers,
        _ => null,
    };

    /// <summary>The part an element's own scale row edits (the elements screen).</summary>
    public static HudPart PartOf(HudElement e) => e switch
    {
        HudElement.KillFeed => HudPart.KillFeed, HudElement.ScoreBox => HudPart.ScoreBox, HudElement.WeaponBox => HudPart.WeaponBox, HudElement.HitMarkers => HudPart.HitMarkers,
        HudElement.DamageDirection => HudPart.DamageDirection, HudElement.NameTags => HudPart.NameTags, _ => HudPart.PointMarkers,
    };

    /// <summary>Whether a part is drawn (its element's switch).</summary>
    public bool PartShown(HudPart p) => ElementOf(p) is not { } e || IsShown(e);

    /// <summary>A part's drawn scale: its own scale times the global HUD scale.</summary>
    public float PartScale(HudPart p) => Scale * Part(p).Scale;

    /// <summary>The elements screen's scale row: the score box's row sizes the team score bars too (one element there; edit mode sizes the two apart).</summary>
    public HudSettings WithElementScale(HudElement e, float scale)
    {
        var s = WithPartScale(PartOf(e), scale);
        return e == HudElement.ScoreBox ? s.WithPartScale(HudPart.MatchBar, scale) : s;
    }

    public HudSettings WithShown(HudElement e, bool on) { var a = (bool[])_shown.Clone(); a[(int)e] = on; return this with { Shown = a }; }
    public HudSettings WithPart(HudPart p, HudPartLayout layout) { var a = (HudPartLayout[])_parts.Clone(); a[(int)p] = layout.Clamped(); return this with { Parts = a }; }
    public HudSettings WithPartScale(HudPart p, float scale) => WithPart(p, Part(p) with { Scale = scale });
    /// <summary>Every part back to its own place and size (edit mode's RESET ALL).</summary>
    public HudSettings WithLayoutReset() => this with { Parts = Enumerable.Repeat(HudPartLayout.Default, PartCount).ToArray() };

    /// <summary>The ally and enemy colours in use (0xRRGGBBAA).</summary>
    public (uint Ally, uint Enemy) TeamPair => Colours == TeamColourSet.Custom ? (CustomAlly, CustomEnemy) : (TeamColours.Of(Colours).Ally, TeamColours.Of(Colours).Enemy);

    /// <summary>Every value in its range (a damaged file, a hand edit, a pasted code).</summary>
    public HudSettings Clamped() => this with
    {
        Scale = GameOptions.Snap(Scale, MinScale, MaxScale, ScaleStep, 1f),
        Opacity = GameOptions.Snap(Opacity, MinOpacity, MaxOpacity, OpacityStep, 1f),
        Vignette = GameOptions.Snap(Vignette, 0f, 1f, VignetteStep, 1f),
        FeedLines = Math.Clamp(FeedLines, MinFeedLines, MaxFeedLines),
        FeedSeconds = GameOptions.Snap(FeedSeconds, MinFeedSeconds, MaxFeedSeconds, FeedSecondsStep, DefaultFeedSeconds),
        Colours = Enum.IsDefined(Colours) ? Colours : TeamColourSet.Original,
        PointIcons = Enum.IsDefined(PointIcons) ? PointIcons : PointIconMode.Auto,
        Points = (Points ?? PointHudSettings.Default).Clamped(),
        Parts = _parts.Select(p => p.Clamped()).ToArray(),
    };

    // ---- equality: the arrays by value ----

    public bool Equals(HudSettings? o) => o is not null && Scale == o.Scale && Opacity == o.Opacity && Vignette == o.Vignette && FeedLines == o.FeedLines && FeedSeconds == o.FeedSeconds
        && Colours == o.Colours && CustomAlly == o.CustomAlly && CustomEnemy == o.CustomEnemy && PointIcons == o.PointIcons && Equals(Points, o.Points) && _shown.SequenceEqual(o._shown) && _parts.SequenceEqual(o._parts);

    public override int GetHashCode() => HashCode.Combine(Scale, Opacity, Vignette, FeedLines, FeedSeconds, Colours, _parts.Count(p => p.Moved), _shown.Count(s => s));

    // ---- JSON ----

    public JsonObject Write()
    {
        var shown = new JsonObject();
        foreach (var e in Enum.GetValues<HudElement>()) shown[Camel(e.ToString())] = IsShown(e);
        var parts = new JsonObject();
        foreach (var p in Enum.GetValues<HudPart>())
        {
            var l = Part(p);
            if (l == HudPartLayout.Default) continue;
            var o = new JsonObject { ["scale"] = Math.Round(l.Scale, 3) };
            if (l.Moved) { o["ax"] = l.Ax; o["ay"] = l.Ay; o["dx"] = l.Dx; o["dy"] = l.Dy; }
            parts[Camel(p.ToString())] = o;
        }
        var o2 = new JsonObject
        {
            ["scale"] = Math.Round(Scale, 3), ["opacity"] = Math.Round(Opacity, 3), ["vignette"] = Math.Round(Vignette, 3), ["feedLines"] = FeedLines, ["feedSeconds"] = Math.Round(FeedSeconds, 3),
            ["teamColours"] = Colours.ToString(), ["customAlly"] = TeamColours.Hex(CustomAlly), ["customEnemy"] = TeamColours.Hex(CustomEnemy), ["shown"] = shown, ["parts"] = parts,
        };
        if (PointIcons != PointIconMode.Auto) o2["pointIcons"] = PointIcons.ToString();
        if (Points.Write() is { } points) o2["points"] = points;
        return o2;
    }

    static string Camel(string s) => char.ToLowerInvariant(s[0]) + s[1..];

    /// <summary>Reads a settings object; missing or wrong values are their defaults.</summary>
    public static HudSettings Read(JsonNode? node)
    {
        if (node is not JsonObject o) return Default;
        float F(JsonObject j, string name, float fallback) => j[name] is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? (float)d : fallback;
        int I(string name, int fallback) => o[name] is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;
        uint Hex(string name, uint fallback) => o[name] is JsonValue v && v.TryGetValue<string>(out var s) && TeamColours.TryParseHex(s, out var c) ? c : fallback;
        var colours = o["teamColours"] is JsonValue cv && cv.TryGetValue<string>(out var cs) && Enum.TryParse<TeamColourSet>(cs, true, out var set) && Enum.IsDefined(set) ? set : TeamColourSet.Original;
        var shown = Enumerable.Repeat(true, ElementCount).ToArray();
        if (o["shown"] is JsonObject so)
            foreach (var e in Enum.GetValues<HudElement>()) if (so[Camel(e.ToString())] is JsonValue b && b.TryGetValue<bool>(out var on)) shown[(int)e] = on;
        var parts = Enumerable.Repeat(HudPartLayout.Default, PartCount).ToArray();
        if (o["parts"] is JsonObject po)
            foreach (var p in Enum.GetValues<HudPart>())
                if (po[Camel(p.ToString())] is JsonObject l)
                {
                    bool moved = l["ax"] is not null && l["ay"] is not null && l["dx"] is not null && l["dy"] is not null && HudLayout.Def(p).Movable;
                    parts[(int)p] = new HudPartLayout(F(l, "scale", 1f), moved, F(l, "ax", 0f), F(l, "ay", 0f), F(l, "dx", 0f), F(l, "dy", 0f)).Clamped();
                }
        var def = Default;
        var icons = o["pointIcons"] is JsonValue iv && iv.TryGetValue<string>(out var isv) && Enum.TryParse<PointIconMode>(isv, true, out var mode) && Enum.IsDefined(mode) ? mode : PointIconMode.Auto;
        return new HudSettings
        {
            Scale = F(o, "scale", 1f), Opacity = F(o, "opacity", 1f), Vignette = F(o, "vignette", 1f), FeedLines = I("feedLines", DefaultFeedLines), FeedSeconds = F(o, "feedSeconds", DefaultFeedSeconds),
            Colours = colours, CustomAlly = Hex("customAlly", def.CustomAlly), CustomEnemy = Hex("customEnemy", def.CustomEnemy), Shown = shown, Parts = parts,
            PointIcons = icons, Points = PointHudSettings.Read(o["points"]),
        }.Clamped();
    }
}

/// <summary>A saved, named HUD profile (the HUD tab's PROFILE row): the HUD layout and settings only, never the crosshair.</summary>
public sealed record HudProfile(string Name, HudSettings Settings);

/// <summary>
/// <c>hud.json</c> beside <c>frontend.json</c> (the profile folder, else the user data folder): the HUD settings in use, the named profiles and the profile last picked. Engine-free; a missing or
/// damaged file gives the defaults; a store equal to the defaults removes the file (a fresh install has none).
/// </summary>
public sealed record HudStore(HudSettings Current, IReadOnlyList<HudProfile> Profiles, string Selected = "")
{
    public const string FileName = "hud.json";
    public const int MaxProfiles = 24, MaxNameLength = 24;
    public const long MaxFileBytes = 1_048_576;

    public static HudStore Default => new(HudSettings.Default, Array.Empty<HudProfile>());

    public bool IsDefault => Current.Equals(HudSettings.Default) && Profiles.Count == 0 && Selected.Length == 0;

    /// <summary>A profile name as kept: trimmed, upper case (the menu's lettering), letters, digits, spaces and - _ . only, at most <see cref="MaxNameLength"/>; empty when nothing usable is left.</summary>
    public static string CleanName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "";
        var chars = name.Trim().ToUpperInvariant().Where(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.').Take(MaxNameLength).ToArray();
        return new string(chars).Trim();
    }

    public HudProfile? Find(string name) { string n = CleanName(name); return Profiles.FirstOrDefault(p => p.Name == n); }

    /// <summary>SAVE: the current settings under <paramref name="name"/> (replacing a profile of that name; refused past <see cref="MaxProfiles"/> or with no usable name). Null when refused.</summary>
    public HudStore? SaveProfile(string name)
    {
        string n = CleanName(name);
        if (n.Length == 0) return null;
        var list = Profiles.Where(p => p.Name != n).ToList();
        if (list.Count >= MaxProfiles) return null;
        int at = Profiles.ToList().FindIndex(p => p.Name == n);
        var entry = new HudProfile(n, Current);
        if (at >= 0) list.Insert(Math.Min(at, list.Count), entry); else list.Add(entry);
        return this with { Profiles = list, Selected = n };
    }

    /// <summary>LOAD: the profile's settings become the current ones (applied at once). Null when there is no such profile.</summary>
    public HudStore? LoadProfile(string name) => Find(name) is { } p ? this with { Current = p.Settings, Selected = p.Name } : null;

    /// <summary>DELETE: removes the profile (the current settings stay as they are). Null when there is no such profile.</summary>
    public HudStore? DeleteProfile(string name)
    {
        if (Find(name) is not { } p) return null;
        return this with { Profiles = Profiles.Where(x => x.Name != p.Name).ToList(), Selected = Selected == p.Name ? "" : Selected };
    }

    public string ToJson()
    {
        var profiles = new JsonArray();
        foreach (var p in Profiles) profiles.Add(new JsonObject { ["name"] = p.Name, ["hud"] = p.Settings.Write() });
        var o = new JsonObject { ["version"] = 1, ["current"] = Current.Write(), ["selected"] = Selected, ["profiles"] = profiles };
        return o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    public static HudStore FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return Default;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return Default;
            var list = new List<HudProfile>();
            if (o["profiles"] is JsonArray a)
                foreach (var item in a)
                    if (item is JsonObject po && po["name"] is JsonValue nv && nv.TryGetValue<string>(out var name) && CleanName(name) is { Length: > 0 } n && list.All(p => p.Name != n) && list.Count < MaxProfiles)
                        list.Add(new HudProfile(n, HudSettings.Read(po["hud"])));
            string selected = o["selected"] is JsonValue sv && sv.TryGetValue<string>(out var s) ? CleanName(s) : "";
            if (list.All(p => p.Name != selected)) selected = "";
            return new HudStore(HudSettings.Read(o["current"]), list, selected);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return Default; }
    }

    public static HudStore ReadFile(string directory)
    {
        try
        {
            string path = Path.Combine(directory, FileName);
            if (!File.Exists(path) || new FileInfo(path).Length > MaxFileBytes) return Default;
            return FromJson(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return Default; }
    }

    /// <summary>Writes the file (temp file, then rename); the defaults remove it. Returns an error text or null.</summary>
    public string? WriteFile(string directory)
    {
        try
        {
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, FileName);
            if (IsDefault) { if (File.Exists(path)) File.Delete(path); return null; }
            string temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temp, ToJson());
            File.Move(temp, path, overwrite: true);
            return null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "Could not save the HUD settings: " + e.Message; }
    }
}

/// <summary>
/// The session-only HUD state (owner 2026-12-01: "It resets to shown at every launch"): Show HUD, flipped by the Hide HUD key and the SHOW HUD switch. Never written to a file; every launch
/// starts shown. Engine-free.
/// </summary>
public static class HudSession
{
    static bool _shown = true;

    /// <summary>Whether the 2D HUD is shown (true at every launch).</summary>
    public static bool Shown => _shown;

    /// <summary>Raised when <see cref="Shown"/> changes.</summary>
    public static event Action<bool>? Changed;

    public static void Set(bool shown)
    {
        if (_shown == shown) return;
        _shown = shown;
        Changed?.Invoke(shown);
    }

    public static void Toggle() => Set(!_shown);

    /// <summary>Back to the launch state (tests).</summary>
    public static void ResetForTests() => _shown = true;
}
