using System;
using System.Linq;
using Godot;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// tuning-panel M1-T3: the gameplay tuning panel (<see cref="TuningPanel"/>), shown from the F7 tools menu, and the HUD's TUNED badge (<see cref="TunedBadge"/>). The panel reads and edits
/// the client's tuning state through <see cref="ITuneLink"/>: the client itself once M1-T2's <c>GameClient.Tune.cs</c> implements it, else a <see cref="LocalTuneLink"/> preview of the
/// match's config that sends nothing (the footer says so). Same gate as the F8 cancel matrix: a server that announced the developer tools (<c>--dev-tools</c>, loopback only), Classic PvP
/// (never Musou Mode or Warfront: <see cref="TuningApply.Allowed"/>). Test aid: <c>--tuning-panel</c> opens it once the server has announced the tools.
/// </summary>
public partial class NetworkView
{
    TuningPanel? _tuningPanel;
    TunedBadge? _tunedBadge;
    LocalTuneLink? _localTune;
    bool _tuningArgDone;

    /// <summary>
    /// The link the panel uses: the client when it implements <see cref="ITuneLink"/> (M1-T2), else the preview over the client's config (rebuilt when the config instance changes: a new
    /// match). Null without a client.
    /// </summary>
    ITuneLink? TuneLinkNow()
    {
        if (_client is null) return null;
        if ((object)_client is ITuneLink wired) return wired;
        if (_localTune is null || !ReferenceEquals(_localTune.TuneBaseline, _client.Config)) _localTune = new LocalTuneLink(_client.Config);
        return _localTune;
    }

    /// <summary>The export and import the panel offers: none until the tuning files are wired at integration (M1-T1's <c>TuningFile</c>).</summary>
    ITuneFiles? TuneFilesNow() => (object?)_client as ITuneFiles;

    string? TuningBlocked()
    {
        if (_client?.Dev is null) return NeedsDevTools;
        if (MusouActive || !TuningApply.Allowed(_client.Config)) return "Classic PvP only";
        return null;
    }

    void EnsureTuningPanel()
    {
        if (_tuningPanel is not null || _client is null) return;
        AddChild(_tuningPanel = new TuningPanel(TuneLinkNow, TuneFilesNow(), () => { _tools.PressEscape(); ApplyTools(); }));
    }

    /// <summary>The frame part: the panel's redraw while open, the TUNED badge, and <c>--tuning-panel</c>.</summary>
    void TuningPanelFrame()
    {
        if (_bot || _client is null) return;
        if (!_tuningArgDone && DevArgs.Contains(TuningPanel.PanelArg) && TuningBlocked() is null)
        {
            _tuningArgDone = true;
            _tools.PressF7(ToolBlocked);
            _tools.Pick(ToolWindow.Tuning, ToolBlocked);
            ApplyTools();
        }
        if (_tuningPanel?.IsOpen == true) _tuningPanel.Sync();
        var link = TuneLinkNow();
        int count = link?.TuneSet.Count ?? 0;
        if (count > 0 && _tunedBadge is null) AddChild(_tunedBadge = new TunedBadge());
        _tunedBadge?.Show(count, link is { TuneLive: false }, SmClient.Customizer.Model.HudSession.Shown);
    }

    /// <summary>The tuning panel's keys (from <see cref="ToolsMenuInput"/> while it is shown): Esc and B close it; the pad's LB / RB, D-pad, A, X and Y act on the panel; every key, click and pad event is swallowed.</summary>
    bool TuningPanelInput(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, PhysicalKeycode: Key.Escape } or InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B })
        {
            _tools.PressEscape();
            ApplyTools();
            return true;
        }
        if (e is InputEventJoypadButton { Pressed: true } pad) _tuningPanel?.PadPress(pad.ButtonIndex);
        return e is InputEventKey or InputEventMouse or InputEventJoypadButton or InputEventJoypadMotion;
    }
}
