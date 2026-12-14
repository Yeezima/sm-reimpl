using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SmContent;

namespace SmClient.Extras.Visuals;

/// <summary>
/// The player's visual settings (visuals-overhaul-1213; client only, never on the wire, never in a config hash): the VISUAL STYLE choice and the toggles of
/// the enhanced look's parts. Saved in <c>visual-settings.json</c> beside the client's other settings (the data root, as <c>weather-settings.json</c>);
/// the file lists the parts turned OFF and the parts turned ON, so a part added later (in neither list) starts at its default. A missing, unreadable or
/// hostile file reads as the default (DEFAULT, <see cref="VisualToggles.Defaults"/>: every part on but film grain and vignette, owner card 2026-12-14) and is
/// never written until a value changes. Changes take effect at the next map load.
/// </summary>
public static class VisualSettings
{
    public const string FileName = "visual-settings.json";
    const int MaxBytes = 4096;

    /// <summary>Test seam: the file to read and write (null: the data root's).</summary>
    public static string? PathOverride { get; set; }

    static string FilePath => PathOverride ?? System.IO.Path.Combine(GameInstall.DataRoot, FileName);

    sealed record Stored(string? Style, string[]? Off, string[]? On = null, bool? LowPoly = null);

    static (VisualStyleOption Style, VisualToggles Toggles, bool LowPoly)? _now;

    /// <summary>The stored style choice.</summary>
    public static VisualStyleOption Style
    {
        get => Load().Style;
        set { var (_, t, l) = Load(); Save(value, t, l); }
    }

    /// <summary>
    /// The LOW POLY choice (lowpoly-mode-1213 B1; owner 2026-12-13: "add a setting for everyone to toggle on and off low poly mode even if they were using forward+"):
    /// simplified meshes, flat colours, lighting effects off, decorative effects off (client/Extras/LowPoly). Off until changed; key <c>LowPoly</c> in the file
    /// (absent = off, so a file written before it reads as off). Applies at the next map load.
    /// </summary>
    public static bool LowPoly
    {
        get => Load().LowPoly;
        set { var (s, t, _) = Load(); Save(s, t, value); }
    }

    /// <summary>The stored toggles (<see cref="VisualToggles.Defaults"/> until changed).</summary>
    public static VisualToggles Toggles => Load().Toggles;

    /// <summary>Whether one part is on (as stored).</summary>
    public static bool Get(VisualPart part) => Load().Toggles[part];

    /// <summary>Turns one part on or off and saves.</summary>
    public static void Set(VisualPart part, bool on) { var (s, t, l) = Load(); Save(s, t.With(part, on), l); }

    /// <summary>Raised after a change (the next map load applies it).</summary>
    public static event Action? Changed;

    static (VisualStyleOption Style, VisualToggles Toggles, bool LowPoly) Load()
    {
        if (_now is { } now) return now;
        var style = VisualStyleOption.Default;
        var toggles = VisualToggles.Defaults;
        bool lowPoly = false;
        try
        {
            string path = FilePath;
            if (File.Exists(path) && new FileInfo(path).Length < MaxBytes && JsonSerializer.Deserialize<Stored>(File.ReadAllText(path)) is { } s)
            {
                if (VisualStyleRules.TryParse(s.Style, out var parsed)) style = parsed;
                lowPoly = s.LowPoly == true;
                if (s.Off is { Length: <= 64 } off) toggles = VisualStyleRules.Without(toggles, string.Join(',', off), new List<string>());
                if (s.On is { Length: <= 64 } on)
                    foreach (var word in on)
                        foreach (var part in Enum.GetValues<VisualPart>())
                            if (string.Equals(VisualStyleRules.Word(part), word?.Trim(), StringComparison.OrdinalIgnoreCase) && (s.Off is null || Array.IndexOf(s.Off, word) < 0)) toggles = toggles.With(part, true);
            }
        }
        catch (Exception) { /* a damaged file is the default */ }
        _now = (style, toggles, lowPoly);
        return _now.Value;
    }

    static void Save(VisualStyleOption style, VisualToggles toggles, bool lowPoly)
    {
        _now = (style, toggles, lowPoly);
        try
        {
            var off = new List<string>();
            var on = new List<string>();
            foreach (var part in Enum.GetValues<VisualPart>()) (toggles[part] ? on : off).Add(VisualStyleRules.Word(part));
            string path = FilePath;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored(VisualStyleRules.Word(style), off.ToArray(), on.ToArray(), lowPoly)));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception) { /* not saved: the choice still holds for this run */ }
        Changed?.Invoke();
    }

    /// <summary>Forget the in-memory values (tests).</summary>
    public static void Reset() => _now = null;
}
