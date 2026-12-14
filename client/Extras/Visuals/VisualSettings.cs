using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SmContent;

namespace SmClient.Extras.Visuals;

/// <summary>
/// The player's visual settings (visuals-overhaul-1213; client only, never on the wire, never in a config hash): the VISUAL STYLE choice and the toggles of
/// the enhanced look's parts. Saved in <c>visual-settings.json</c> beside the client's other settings (the data root, as <c>weather-settings.json</c>);
/// the file lists the parts turned OFF, so a part added later starts on. A missing, unreadable or hostile file reads as the default (DEFAULT, every
/// part on) and is never written until a value changes. Changes take effect at the next map load.
/// </summary>
public static class VisualSettings
{
    public const string FileName = "visual-settings.json";
    const int MaxBytes = 4096;

    /// <summary>Test seam: the file to read and write (null: the data root's).</summary>
    public static string? PathOverride { get; set; }

    static string FilePath => PathOverride ?? System.IO.Path.Combine(GameInstall.DataRoot, FileName);

    sealed record Stored(string? Style, string[]? Off);

    static (VisualStyleOption Style, VisualToggles Toggles)? _now;

    /// <summary>The stored style choice.</summary>
    public static VisualStyleOption Style
    {
        get => Load().Style;
        set { var (_, t) = Load(); Save(value, t); }
    }

    /// <summary>The stored toggles (every part on by default).</summary>
    public static VisualToggles Toggles => Load().Toggles;

    /// <summary>Whether one part is on (as stored).</summary>
    public static bool Get(VisualPart part) => Load().Toggles[part];

    /// <summary>Turns one part on or off and saves.</summary>
    public static void Set(VisualPart part, bool on) { var (s, t) = Load(); Save(s, t.With(part, on)); }

    /// <summary>Raised after a change (the next map load applies it).</summary>
    public static event Action? Changed;

    static (VisualStyleOption Style, VisualToggles Toggles) Load()
    {
        if (_now is { } now) return now;
        var style = VisualStyleOption.Default;
        var toggles = VisualToggles.All;
        try
        {
            string path = FilePath;
            if (File.Exists(path) && new FileInfo(path).Length < MaxBytes && JsonSerializer.Deserialize<Stored>(File.ReadAllText(path)) is { } s)
            {
                if (VisualStyleRules.TryParse(s.Style, out var parsed)) style = parsed;
                if (s.Off is { Length: <= 64 } off) toggles = VisualStyleRules.Without(toggles, string.Join(',', off), new List<string>());
            }
        }
        catch (Exception) { /* a damaged file is the default */ }
        _now = (style, toggles);
        return _now.Value;
    }

    static void Save(VisualStyleOption style, VisualToggles toggles)
    {
        _now = (style, toggles);
        try
        {
            var off = new List<string>();
            foreach (var part in Enum.GetValues<VisualPart>()) if (!toggles[part]) off.Add(VisualStyleRules.Word(part));
            string path = FilePath;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored(VisualStyleRules.Word(style), off.ToArray())));
            File.Move(tmp, path, overwrite: true);
        }
        catch (Exception) { /* not saved: the choice still holds for this run */ }
        Changed?.Invoke();
    }

    /// <summary>Forget the in-memory values (tests).</summary>
    public static void Reset() => _now = null;
}
