using System;
using System.Globalization;
using Godot;
using SmClient.Customizer.Model;

namespace SmClient;

/// <summary>
/// The HUD options in the engine (owner 2026-12-01, "HUD options"; ours): the <see cref="HudStore"/> of <c>hud.json</c> beside the front end's settings (the profile folder, else the user data
/// folder), changed live by the Options page's HUD tab and edit mode, saved half a second after the last change (a slider drag writes once). Show HUD is session-only (<see cref="HudSession"/>).
/// <para>Test aids (never saved: with any of them the file is not written): <c>--hud-layout-demo</c> (a moved and resized layout for screenshots), <c>--hud-scale &lt;percent&gt;</c>,
/// <c>--hud-opacity &lt;percent&gt;</c>, <c>--hud-colours &lt;set&gt;</c> (original, bluered, deuteranopia, protanopia, tritanopia, highcontrast), <c>--hud-custom-colours RRGGBB,RRGGBB</c> (custom), <c>--hud-hidden</c> (Show HUD off at launch).</para>
/// </summary>
public static class HudOptions
{
    static HudStore _store = HudStore.Default;
    static string? _directory;
    static bool _savePending, _noSave;
    static int _generation;

    /// <summary>The store in use (settings, profiles, the profile last picked).</summary>
    public static HudStore Store => _store;

    /// <summary>The HUD settings in use (edit mode's working layout while it is open).</summary>
    public static HudSettings Current => _preview ?? _store.Current;

    static HudSettings? _preview;

    /// <summary>Edit mode: draws the HUD with <paramref name="settings"/> without saving them (null: back to the saved ones). DONE then <see cref="Set"/>s them; CANCEL drops them.</summary>
    public static void Preview(HudSettings? settings)
    {
        _preview = settings?.Clamped();
        Changed?.Invoke();
    }

    /// <summary>Raised after any change (the HUD, the hide layers and the open Options page follow it).</summary>
    public static event Action? Changed;

    /// <summary>The short reason the last write failed, or null.</summary>
    public static string? LastSaveError { get; private set; }

    /// <summary>A test aid is on: the store is never written.</summary>
    public static bool TestAidActive => _noSave;

    /// <summary>Loads <c>hud.json</c> from <paramref name="directory"/> (the defaults when absent) and applies the test aids.</summary>
    public static void UseDirectory(string directory)
    {
        if (_directory == directory) return;
        _directory = directory;
        _store = HudStore.ReadFile(directory);
        LastSaveError = null;
        ApplyTestAids();
        Changed?.Invoke();
    }

    /// <summary>
    /// Makes sure a store is loaded when no front end chose a folder (a direct <c>--connect</c>): the folder of <c>--profile &lt;file&gt;</c> when given, as the customizer services use it later
    /// (so <c>hud.json</c> does not switch folders mid-match when the Esc menu builds them; review L6), else the user data folder. A <c>--profile</c> inside the repository or the game install
    /// (<paramref name="gameDir"/>, when known) is refused as the customizer services refuse it (re-review N3): the user data folder then.
    /// </summary>
    public static void Ensure(string? gameDir = null)
    {
        if (_directory is not null) return;
        string? profile = Arg("--profile");
        string? folder = null;
        if (!string.IsNullOrWhiteSpace(profile))
        {
            try
            {
                string full = System.IO.Path.GetFullPath(profile);
                string repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
                if (SmFormats.InstallPaths.IsWithin(full, repoRoot) || (!string.IsNullOrWhiteSpace(gameDir) && SmFormats.InstallPaths.IsWithin(full, gameDir)))
                    GD.PushWarning("HUD options: --profile must not be inside the repository or the game install: " + System.IO.Path.GetFileName(full) + "; hud.json stays in the user data folder");
                else folder = System.IO.Path.GetDirectoryName(full);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or System.IO.PathTooLongException) { folder = null; }
        }
        UseDirectory(string.IsNullOrEmpty(folder) ? ProjectSettings.GlobalizePath("user://") : folder);
    }

    /// <summary>Changes the store (profiles), applies it at once and saves it shortly.</summary>
    public static void Update(Func<HudStore, HudStore> change)
    {
        var next = change(_store);
        if (ReferenceEquals(next, _store)) return;
        _store = next with { Current = next.Current.Clamped() };
        Changed?.Invoke();
        ScheduleSave();
    }

    /// <summary>Changes the settings in use (the HUD tab's rows, edit mode).</summary>
    public static void Set(Func<HudSettings, HudSettings> change) => Update(s => s with { Current = change(s.Current) });

    static void ScheduleSave()
    {
        if (_noSave) return;
        _savePending = true;
        int generation = ++_generation;
        if (Engine.GetMainLoop() is SceneTree tree)
            tree.CreateTimer(CustomizerServicesSaveDelay).Timeout += () => { if (generation == _generation) FlushSave(); };
        else FlushSave();
    }

    const double CustomizerServicesSaveDelay = 0.5;

    /// <summary>Writes a pending change now (leaving the Options page, quitting).</summary>
    public static void FlushSave()
    {
        if (!_savePending || _noSave || _directory is null) return;
        _savePending = false;
        _generation++;
        LastSaveError = _store.WriteFile(_directory);
        if (LastSaveError is { } why) GD.PrintErr(why);
    }

    /// <summary>Writes pending changes and retries a previous failure when the Options page confirms a save.</summary>
    public static void SaveNow()
    {
        if (LastSaveError is not null) _savePending = true;
        FlushSave();
    }

    // ---- test aids ----

    static string? Arg(string name)
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static bool Flag(string name) => Array.IndexOf(OS.GetCmdlineUserArgs(), name) >= 0;

    static void ApplyTestAids()
    {
        var s = _store.Current;
        bool any = false;
        if (Arg("--hud-scale") is { } sc && float.TryParse(sc, NumberStyles.Float, CultureInfo.InvariantCulture, out var scale)) { s = s with { Scale = scale / 100f }; any = true; }
        if (Arg("--hud-opacity") is { } op && float.TryParse(op, NumberStyles.Float, CultureInfo.InvariantCulture, out var opacity)) { s = s with { Opacity = opacity / 100f }; any = true; }
        if (Arg("--hud-colours") is { } cs && Enum.TryParse<TeamColourSet>(cs, true, out var set)) { s = s with { Colours = set }; any = true; }
        // seize-point-hud-1208 capture aid: --hud-custom-colours RRGGBB,RRGGBB (the CUSTOM set with these ally and enemy colours).
        if (Arg("--hud-custom-colours") is { } cc && cc.Split(',') is { Length: 2 } two && TeamColours.TryParseHex(two[0], out var ally) && TeamColours.TryParseHex(two[1], out var enemy))
        { s = s with { Colours = TeamColourSet.Custom, CustomAlly = ally, CustomEnemy = enemy }; any = true; }
        if (Flag("--hud-layout-demo"))
        {
            // A layout far from the default (the weapon box top left, the kill feed bottom right, the vitals lower and larger, the match bar centred at the bottom), every edge inside the screen.
            s = s.WithPart(HudPart.WeaponBox, new HudPartLayout(0.9f, true, 0f, 0f, 24f, 24f))
                 .WithPart(HudPart.KillFeed, new HudPartLayout(1.1f, true, 1f, 1f, -30f, -40f))
                 .WithPart(HudPart.Vitals, new HudPartLayout(1.2f, true, 0.5f, 1f, 0f, -150f))
                 .WithPart(HudPart.MatchBar, new HudPartLayout(1f, true, 0.5f, 1f, 0f, -24f))
                 .WithPart(HudPart.ScoreBox, new HudPartLayout(1.15f, true, 1f, 0f, -40f, 90f))
                 .WithPart(HudPart.Prompts, new HudPartLayout(0.9f, true, 0.5f, 0.5f, 0f, 170f));
            any = true;
        }
        if (Flag("--hud-hidden")) { HudSession.Set(false); any = true; }
        if (!any) return;
        _noSave = true;
        _store = _store with { Current = s.Clamped() };
        GD.Print($"hud options: test aid on (scale {_store.Current.Scale:0.00}, opacity {_store.Current.Opacity:0.00}, colours {_store.Current.Colours}, shown {HudSession.Shown}); hud.json is not written this run");
    }
}
