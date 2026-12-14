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

    public readonly record struct Snapshot(VisualStyleOption Style, VisualToggles Toggles, bool LowPoly);

    static Snapshot? _now;
    static bool _savePending;

    /// <summary>The current choices together, including any pending write.</summary>
    public static Snapshot Current => Load();

    /// <summary>A path-free reason the file could not be written, or null.</summary>
    public static string? LastSaveError { get; private set; }

    /// <summary>The stored style choice.</summary>
    public static VisualStyleOption Style
    {
        get => Load().Style;
        set => Restore(Current with { Style = value });
    }

    /// <summary>
    /// The LOW POLY choice (lowpoly-mode-1213 B1; owner 2026-12-13: "add a setting for everyone to toggle on and off low poly mode even if they were using forward+"):
    /// simplified meshes, flat colours, lighting effects off, decorative effects off (client/Extras/LowPoly). Off until changed; key <c>LowPoly</c> in the file
    /// (absent = off, so a file written before it reads as off). Applies at the next map load.
    /// </summary>
    public static bool LowPoly
    {
        get => Load().LowPoly;
        set => Restore(Current with { LowPoly = value });
    }

    /// <summary>The stored toggles (<see cref="VisualToggles.Defaults"/> until changed).</summary>
    public static VisualToggles Toggles => Load().Toggles;

    /// <summary>Whether one part is on (as stored).</summary>
    public static bool Get(VisualPart part) => Load().Toggles[part];

    /// <summary>Turns one part on or off and saves.</summary>
    public static void Set(VisualPart part, bool on) => Restore(Current with { Toggles = Current.Toggles.With(part, on) });

    /// <summary>Raised after a change (the next map load applies it).</summary>
    public static event Action? Changed;

    static Snapshot Load()
    {
        if (_now is { } now) return now;
        var style = VisualStyleOption.Default;
        var toggles = VisualToggles.Defaults;
        bool lowPoly = false;
        try
        {
            using var stream = File.OpenRead(FilePath);
            Span<byte> buffer = stackalloc byte[MaxBytes];
            int length = stream.ReadAtLeast(buffer, MaxBytes, throwIfEndOfStream: false);
            int bom = length >= 3 && buffer[0] == 0xef && buffer[1] == 0xbb && buffer[2] == 0xbf ? 3 : 0;
            if (length < MaxBytes && JsonSerializer.Deserialize<Stored>(buffer[bom..length]) is { } s)
            {
                if (VisualStyleRules.TryParse(s.Style, out var parsed)) style = parsed;
                lowPoly = s.LowPoly == true;
                var off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (s.Off is { Length: <= 64 } disabled)
                    off.UnionWith(string.Join(',', disabled).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
                if (off.Contains("all")) toggles = VisualToggles.None;
                else foreach (var part in Enum.GetValues<VisualPart>())
                    if (off.Contains(VisualStyleRules.Word(part))) toggles = toggles.With(part, false);
                if (s.On is { Length: <= 64 } on)
                    foreach (var word in on)
                        foreach (var part in Enum.GetValues<VisualPart>())
                            if (string.Equals(VisualStyleRules.Word(part), word?.Trim(), StringComparison.OrdinalIgnoreCase) && !off.Contains(VisualStyleRules.Word(part))) toggles = toggles.With(part, true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException) { /* unreadable settings use defaults */ }
        _now = new Snapshot(style, toggles, lowPoly);
        return _now.Value;
    }

    /// <summary>Updates and saves all visual choices in one write. An unchanged pending choice still retries the write.</summary>
    public static void Restore(Snapshot snapshot)
    {
        bool changed = snapshot != Current;
        if (changed) { _now = snapshot; _savePending = true; }
        SaveNow();
        if (changed) Changed?.Invoke();
    }

    /// <summary>Retries a pending write without advancing the page's Revert point.</summary>
    public static void SaveNow()
    {
        if (!_savePending) return;
        var (style, toggles, lowPoly) = Current;
        try
        {
            var off = new List<string>();
            var on = new List<string>();
            foreach (var part in Enum.GetValues<VisualPart>()) (toggles[part] ? on : off).Add(VisualStyleRules.Word(part));
            string path = FilePath;
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(new Stored(VisualStyleRules.Word(style), off.ToArray(), on.ToArray(), lowPoly)));
            File.Move(tmp, path, overwrite: true);
            _savePending = false;
            LastSaveError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            LastSaveError = "Could not write visual settings.";
        }
    }

    /// <summary>Forget the in-memory values (tests).</summary>
    public static void Reset() { _now = null; _savePending = false; LastSaveError = null; }
}
