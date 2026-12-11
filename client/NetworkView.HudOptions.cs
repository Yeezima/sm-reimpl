using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer.Model;

namespace SmClient;

/// <summary>
/// HUD options in the match (owner 2026-12-01; ours, client only): Hide HUD and the damage direction's switch and size.
/// <para>
/// <b>Hide HUD</b> (the rebindable Hide HUD key, default F10, and the Options page's SHOW HUD switch; session-only, shown at every launch: <see cref="HudSession"/>) hides the 2D HUD of the
/// match: the HUD with its crosshair, the damage vignette and the damage direction flash, the death vignette, the pick-up and loadout prompts, and every full-screen 2D layer (below). The Esc menu, the Tab scoreboard, the match flow's
/// countdown and result screens, Options, the F1 info and the F3 readout stay. In observer mode the key replaces H (which still works while the key is F10: F10 stays the observer's way back to
/// the menu) and also hides the observer's own lines, tags and rings.
/// </para>
/// <para>
/// <b>Everything 2D</b> (owner 2026-12-01, confirmed 2026-12-03 over lead 44's H1 ruling): Hide HUD also hides the full-screen layers <see cref="FullScreenLayers"/>: the blind grenade's
/// white-out (<c>Blindness</c>), the scope overlay and its mask (<c>ScopeOverlay</c>), the screen flash (<c>FxFlash</c>), the grenade blur (<c>FxBlur</c>) and the slash landing's flash
/// (<c>SlashFlashScreen</c>). Only their drawing hides: the simulation is untouched (a blinded player stays blinded on the server; the scope's aim stays). Added content hides its own 2D
/// items in its own code through <see cref="HudShown"/> (the weather warning, Musou's incoming-rocket edge, Warfront's down line). <c>--no-hud</c> and the HUD opacity keep those full-screen
/// layers as before (docs/commands.md). A connection or map status (<see cref="StatusLine"/>) still shows while the HUD is hidden: the HUD then draws its status banner only
/// (<see cref="Hud.StatusOnly"/>).
/// </para>
/// </summary>
public partial class NetworkView
{
    /// <summary>The parent of the HUD in the HUD's layer (hidden by Hide HUD; the scoreboard beside it stays). The scope overlay is not in it: it has its own layer under the HUD's.</summary>
    Control? _hudRoot;

    /// <summary>The 2D presentation layers Hide HUD and <c>--no-hud</c> hide (children of the view, by name; some are made on first use).</summary>
    static readonly HashSet<string> HideLayers = new(StringComparer.Ordinal) { "DeathVignette", "DamageFlash", "PickupPrompt", "LoadoutHint", "DeathScreen" };

    /// <summary>The full-screen 2D layers Hide HUD hides too (owner: "everything 2D"), by name; not <c>--no-hud</c>, which keeps them (see the summary). Drawing only: the simulation is untouched.</summary>
    static readonly HashSet<string> FullScreenLayers = new(StringComparer.Ordinal) { "Blindness", "ScopeOverlay", "FxFlash", "FxBlur", "SlashFlashScreen" };
    readonly List<CanvasLayer> _hideLayers = new(), _fullScreenLayers = new();
    int _hideScanAt = -1000;
    (bool Shown, bool Banner, bool FullScreen)? _hudShownApplied;

    /// <summary>The HUD's own layer holder (<see cref="AddHud"/>).</summary>
    Control HudRoot(CanvasLayer layer)
    {
        if (_hudRoot is null)
        {
            _hudRoot = new Control { Name = "HudRoot", MouseFilter = Control.MouseFilterEnum.Ignore };
            _hudRoot.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            layer.AddChild(_hudRoot);
        }
        return _hudRoot;
    }

    /// <summary>Whether the 2D HUD is drawn now (Show HUD, and not <c>--no-hud</c>).</summary>
    bool HudShown => HudSession.Shown && !NoHud;

    /// <summary>
    /// Per frame (also while not connected): shows or hides the 2D layers with Show HUD (layers made since the last look are found every second). While the HUD is hidden and a status is up
    /// (connecting, refused, disconnected, a map error), the HUD stays on with its status banner only.
    /// </summary>
    void ApplyHudShown()
    {
        bool shown = HudShown;
        bool banner = !shown && !NoHud && StatusLine().Text.Length > 0;
        bool fullScreen = HudSession.Shown;   // the full-screen layers: Hide HUD alone hides them
        int frame = (int)Engine.GetProcessFrames();
        if (frame - _hideScanAt >= 60)
        {
            _hideScanAt = frame;
            int before = _hideLayers.Count + _fullScreenLayers.Count;
            foreach (var child in GetChildren())
                if (child is CanvasLayer l)
                {
                    if (HideLayers.Contains(l.Name) && !_hideLayers.Contains(l)) _hideLayers.Add(l);
                    else if (FullScreenLayers.Contains(l.Name) && !_fullScreenLayers.Contains(l)) _fullScreenLayers.Add(l);
                }
            if (_hideLayers.Count + _fullScreenLayers.Count != before) _hudShownApplied = null;
        }
        HudEditDemo();
        if (_hudShownApplied == (shown, banner, fullScreen)) return;
        _hudShownApplied = (shown, banner, fullScreen);
        if (_hudRoot is not null) _hudRoot.Visible = shown || banner;
        if (_hudView is not null) _hudView.StatusOnly = banner;
        _hideLayers.RemoveAll(l => !IsInstanceValid(l));
        foreach (var l in _hideLayers) l.Visible = shown;
        _fullScreenLayers.RemoveAll(l => !IsInstanceValid(l));
        foreach (var l in _fullScreenLayers) l.Visible = fullScreen;
        if (!_bot) GD.Print($"t {_connectedFor:F1} s: hud {(shown ? "shown" : banner ? "hidden, status banner kept" : "hidden")}, full-screen layers {(fullScreen ? "shown" : "hidden")} (Hide HUD)");
    }

    /// <summary>
    /// The Hide HUD key (a bound keyboard or mouse input of <see cref="GameAction.HideHud"/>): flips Show HUD. In observer mode F10 stays the way back to the menu (the observer's H then hides).
    /// True when the event was used.
    /// </summary>
    bool HideHudInput(InputEvent e)
    {
        if (e is not (InputEventKey { Pressed: true, Echo: false } or InputEventMouseButton { Pressed: true })) return false;
        if (!ControlsInput.Is(e, GameAction.HideHud)) return false;
        if (Observe && e is InputEventKey { PhysicalKeycode: Key.F10 }) return false;   // the observer's F10 is the menu
        HudSession.Toggle();
        return true;
    }

    /// <summary>The observer's H: hides the HUD only while the Hide HUD key is F10 (the observer's menu key), so the default still has a key; with another Hide HUD key, that key replaces H.</summary>
    static bool ObserverHKeyHides()
    {
        foreach (var input in ControlsInput.Bindings.Inputs(BindDevice.Keyboard, GameAction.HideHud)) if (input != "Key:F10") return false;
        return true;
    }

    /// <summary>Screenshot aid <c>--hud-edit-demo [drag|points|points-end]</c>: edit mode opens over the live match 4 s after joining (with <c>drag</c> the weapon box held at a snap; with <c>points</c> the CAPTURE POINTS panel open, <c>points-end</c> scrolled to its end).</summary>
    static readonly string? EditDemo = Array.IndexOf(OS.GetCmdlineUserArgs(), "--hud-edit-demo") is int at and >= 0 ? (at + 1 < OS.GetCmdlineUserArgs().Length ? OS.GetCmdlineUserArgs()[at + 1] : "") : null;
    bool _editDemoOpened;

    void HudEditDemo()
    {
        if (EditDemo is null || _editDemoOpened || _bot || _connectedFor < 4.0) return;
        _editDemoOpened = true;
        var view = SmClient.FrontEnd.HudEditView.Open(this, true, _gameDir, () => { }, _config?.Extras ?? SmSim.ContentExtras.None);
        if (EditDemo == "drag") GetTree().CreateTimer(1.0).Timeout += () => { if (IsInstanceValid(view)) view.DemoDrag(); };
        if (EditDemo is "points" or "points-end") view.DemoPoints(EditDemo == "points-end");   // classic-ui-1210 M5: the CAPTURE POINTS panel over the live match
    }

    /// <summary>The damage direction's switch (off: the directional edge flash is not drawn) and its size (the flash band's width: its own scale times the HUD scale).</summary>
    bool DamageDirectionOff => !HudOptions.Current.IsShown(HudElement.DamageDirection);

    float DamageDirectionBand => HudOptions.Current.PartScale(HudPart.DamageDirection);
}
