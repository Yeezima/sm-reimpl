using System;
using System.Linq;
using Godot;
using SmNet;

namespace SmClient;

/// <summary>
/// tuning-panel M1-T3 (owner card 2026-12-19: "change the f7-f8 keys to be folded into f7. f7 opens a small menu that lets you toggle whether the window shown is tuning panel, animatino
/// cancel matrix editor, or sound mix editor. f6 is still dev tools only."): the F7 tools menu (<see cref="ToolsMenu"/>, rules in <see cref="ToolsMenuModel"/>). It chooses which one of the
/// gameplay tuning panel, the cancel matrix (F8 before) and the sound mix (F7 before) is shown. F8 no longer opens anything in a match (the Musou kit view's own F8 is unchanged). Gating as
/// before: the sound mix works in any match (not while dead); the tuning panel and the cancel matrix need a This PC only <c>--dev-tools</c> server (Classic PvP). While the menu or any of its
/// windows is up, <see cref="TunerOpen"/> (and so <c>PickerBusy</c>) holds: the game takes no input, F1 and F6 wait, and the mouse is free. Humans only.
/// Test aid: <c>--tools-proof &lt;png prefix&gt;</c> (see <see cref="RunToolsProof"/>).
/// </summary>
public partial class NetworkView
{
    readonly ToolsMenuModel _tools = new();
    ToolsMenu? _toolsMenu;
    bool _toolsWasBusy;
    Input.MouseModeEnum _toolsMouse = Input.MouseModeEnum.Captured;
    bool _toolsProofStarted;

    const string NeedsDevTools = "needs a --dev-tools server";

    /// <summary>Why a window cannot be picked now (null: it can).</summary>
    string? ToolBlocked(ToolWindow w) => w switch
    {
        ToolWindow.Sound => _tuner is null ? "not ready" : OwnDead ? "not while dead" : null,
        ToolWindow.Cancel => _client?.Dev is null ? NeedsDevTools : MusouActive ? "Classic PvP only" : _cancelPanel is null ? "not ready" : null,
        ToolWindow.Tuning => TuningBlocked(),
        _ => "not a window",
    };

    bool ToolWindowOpen(ToolWindow w) => w switch
    {
        ToolWindow.Sound => _tuner?.IsOpen == true,
        ToolWindow.Cancel => _cancelPanel?.IsOpen == true,
        ToolWindow.Tuning => _tuningPanel?.IsOpen == true,
        _ => false,
    };

    void SetToolWindow(ToolWindow w, bool open)
    {
        switch (w)
        {
            case ToolWindow.Sound: _tuner?.SetOpen(open); break;
            case ToolWindow.Cancel: _cancelPanel?.SetOpen(open); break;
            case ToolWindow.Tuning: if (open) EnsureTuningPanel(); _tuningPanel?.SetOpen(open); break;
        }
    }

    /// <summary>Makes the panels match the model (one window at most, none while the menu is open) and keeps the mouse free while the tools are up, as it was before once they all close.</summary>
    void ApplyTools()
    {
        foreach (var w in ToolsMenuModel.Order)
        {
            bool want = _tools.Shown == w;
            if (ToolWindowOpen(w) != want) SetToolWindow(w, want);
        }
        if (_tools.MenuOpen && _toolsMenu is null) AddChild(_toolsMenu = new ToolsMenu(_tools, ToolBlocked, PickTool));
        _toolsMenu?.Refresh();
        bool busy = _tools.TakesInput;
        if (busy && !_toolsWasBusy) _toolsMouse = _toolsCapturedAtOpen ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        if (busy) Input.MouseMode = Input.MouseModeEnum.Visible;
        else if (_toolsWasBusy) Input.MouseMode = _toolsMouse;
        _toolsWasBusy = busy;
    }

    /// <summary>Whether the mouse was captured when the tools came up (read every idle frame and at F7, before a window freed it): restored once every tools window is closed.</summary>
    bool _toolsCapturedAtOpen = true;

    void PickTool(ToolWindow w)
    {
        if (!_tools.Pick(w, ToolBlocked)) return;
        ApplyTools();
    }

    /// <summary>The frame: follows windows that closed or opened on their own, keeps the tuning panel and the TUNED badge current, and runs the test aid.</summary>
    void ToolsMenuFrame()
    {
        TuningLogFrame();   // bots too: the tester's LIVE case reads every client's live hash
        if (_bot || _client is null) return;
        if (!_tools.TakesInput) _toolsCapturedAtOpen = Input.MouseMode == Input.MouseModeEnum.Captured;
        _tools.Observe(ToolWindowOpen);
        if (_tools.Shown != ToolWindow.None && ToolBlocked(_tools.Shown) is not null && _tools.Shown != ToolWindow.Sound) _tools.PressEscape();   // the server stopped offering it (a new match without the tools)
        if (_tools.MenuOpen || _toolsWasBusy || _tools.TakesInput) ApplyTools();
        TuningPanelFrame();
        if (CmdArg("tools-proof") is { } prefix && !_toolsProofStarted && _client.Status == ClientStatus.Connected) { _toolsProofStarted = true; _ = RunToolsProof(prefix); }
    }

    /// <summary>
    /// Called first by <see cref="SoundTunerInput"/> (the old F7 entry). F7 opens the menu, or from a window brings the menu back, or from the menu returns to the window. While the menu is
    /// open: 1 / 2 / 3, Up / Down and Enter, the D-pad and A pick; Esc and B go back; every other key, click or pad event is swallowed. While the tuning panel is shown its own keys
    /// apply (<see cref="TuningPanelInput"/>). The cancel matrix and the sound mix keep their own Esc handling.
    /// </summary>
    bool ToolsMenuInput(InputEvent e)
    {
        if (_bot) return false;
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F7 })
        {
            if (!_tools.TakesInput && PickerBusy) return true;   // the Esc menu, the customizer, the spawn choice or the F6 panel is up
            if (!_tools.TakesInput) _toolsCapturedAtOpen = Input.MouseMode == Input.MouseModeEnum.Captured;
            _tools.PressF7(ToolBlocked);
            ApplyTools();
            return true;
        }
        if (_tools.MenuOpen)
        {
            switch (e)
            {
                case InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape }:
                case InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B }:
                    _tools.PressEscape(); break;
                case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Key1 or Key.Kp1 }: _tools.Pick(ToolWindow.Tuning, ToolBlocked); break;
                case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Key2 or Key.Kp2 }: _tools.Pick(ToolWindow.Cancel, ToolBlocked); break;
                case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Key3 or Key.Kp3 }: _tools.Pick(ToolWindow.Sound, ToolBlocked); break;
                case InputEventKey { Pressed: true, PhysicalKeycode: Key.Up }:
                case InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.DpadUp }:
                    _tools.MoveFocus(-1, ToolBlocked); break;
                case InputEventKey { Pressed: true, PhysicalKeycode: Key.Down }:
                case InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.DpadDown }:
                    _tools.MoveFocus(1, ToolBlocked); break;
                case InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Enter or Key.KpEnter }:
                case InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.A }:
                    _tools.PickFocused(ToolBlocked); break;
            }
            ApplyTools();
            return e is InputEventKey or InputEventMouse or InputEventJoypadButton or InputEventJoypadMotion;
        }
        if (_tools.Shown == ToolWindow.Tuning) return TuningPanelInput(e);
        return false;
    }

    /// <summary>
    /// <c>--tools-proof &lt;png prefix&gt;</c> (tuning-panel M1-T3 test aid, needs <c>godot.cmd --windowed</c> for the pictures and a <c>--bind 127.0.0.1 --dev-tools</c> server for the tuning
    /// panel and the cancel matrix): eight seconds into the match presses the keys a player would (through <c>Input.ParseInputEvent</c>): F7 (the menu, <c>_menu.png</c>), 1 (the tuning
    /// panel's Body &amp; regen tab, <c>_body.png</c>), edits the health and the armour regeneration rate (<c>_edited.png</c>), Changed only (<c>_changed.png</c>), the search "armour"
    /// (<c>_search.png</c>), the Scoring tab (<c>_scoring.png</c>), F7 from the panel (the menu over it, <c>_menu-over.png</c>), 2 (the cancel matrix, <c>_cancel.png</c>), F7 then 3 (the sound
    /// mix, <c>_sound.png</c>), Esc, then F8 alone (nothing may open, <c>_f8.png</c>), resets the edits and quits. Log lines <c>TOOLS proof ...</c>; the text audit of each window in the log.
    /// </summary>
    async System.Threading.Tasks.Task RunToolsProof(string prefix)
    {
        async System.Threading.Tasks.Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        void Shot(string n) => GD.Print($"TOOLS proof shot {n}: {GetViewport().GetTexture().GetImage().SavePng($"{prefix}_{n}.png")} {prefix}_{n}.png");
        void Key(Key k) { foreach (bool down in new[] { true, false }) Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = k, Keycode = k, Pressed = down }); }
        void State(string step) => GD.Print($"TOOLS proof {step}: menu {_tools.MenuOpen}, shown {_tools.Shown}, behind {_tools.Behind}, busy {PickerBusy}, tuning {ToolBlocked(ToolWindow.Tuning) ?? "ok"}, cancel {ToolBlocked(ToolWindow.Cancel) ?? "ok"}, sound {ToolBlocked(ToolWindow.Sound) ?? "ok"}");
        void Audit(string what, Node? root)
        {
            if (root is null) return;
            var found = SmClient.FrontEnd.UiSelfTest.AuditText(root);
            GD.Print($"TOOLS proof text audit {what}: {found.Count} finding(s){(found.Count > 0 ? ": " + string.Join(" | ", found.Take(12)) : "")}");
        }
        await Wait(8);
        Key(Godot.Key.F7); await Wait(0.6); State("F7"); Audit("menu", _toolsMenu); Shot("menu");
        Key(Godot.Key.Key1); await Wait(0.8); State("1");
        if (_tuningPanel is not null)
        {
            _tuningPanel.Press("tab:BodyRegen"); await Wait(0.5); Shot("body"); Audit("tuning panel", _tuningPanel);
            _tuningPanel.Press("set:body/marine/health_max=" + (TuneLinkNow()?.TuneBaseline.HealthMax + 50f)?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            _tuningPanel.Press("set:body/marine/armour_regen_rate=" + (TuneLinkNow()?.TuneBaseline.ShieldRegenRate * 2f)?.ToString(System.Globalization.CultureInfo.InvariantCulture));
            await Wait(1.0); Shot("edited"); GD.Print($"TOOLS proof status: {_tuningPanel.StatusText}; badge {_tunedBadge?.Text}");
            _tuningPanel.Press("changed:on"); await Wait(0.5); Shot("changed"); GD.Print($"TOOLS proof changed only rows: {_tuningPanel.DrawnRows.Count}");
            _tuningPanel.Press("changed:off"); _tuningPanel.Press("search:armour"); await Wait(0.5); Shot("search"); GD.Print($"TOOLS proof search rows: {_tuningPanel.DrawnRows.Count}");
            _tuningPanel.Press("search:"); _tuningPanel.Press("tab:Scoring"); await Wait(0.5); Shot("scoring");
            _tuningPanel.Press("tab:BodyRegen");
        }
        Key(Godot.Key.F7); await Wait(0.6); State("F7 from the panel"); Shot("menu-over");
        Key(Godot.Key.Key2); await Wait(0.8); State("2"); Shot("cancel");
        Key(Godot.Key.F7); await Wait(0.4); Key(Godot.Key.Key3); await Wait(0.8); State("F7 3"); Shot("sound");
        Key(Godot.Key.Escape); await Wait(0.6); State("Esc");
        Key(Godot.Key.F8); await Wait(0.8); State("F8"); Shot("f8");
        GD.Print($"TOOLS proof F8 opened nothing: {!_tools.TakesInput && _cancelPanel?.IsOpen != true && _tuner?.IsOpen != true}");
        TuneLinkNow()?.SendTuneResetAll();
        await Wait(0.5);
        GetTree().Quit(0);
    }
}
