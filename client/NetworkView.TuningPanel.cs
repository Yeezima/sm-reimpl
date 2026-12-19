using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmContent;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// tuning-panel M1-T3: the gameplay tuning panel (<see cref="TuningPanel"/>), shown from the F7 tools menu, and the HUD's TUNED badge (<see cref="TunedBadge"/>). The panel reads and edits
/// the client's tuning state (M1-T2's <c>GameClient.Tune.cs</c>) through <see cref="ITuneLink"/> (<see cref="ClientTuneLink"/>); exports and imports go to
/// <see cref="TuneFileStore.DefaultFolder"/>. Same gate as the F8 cancel matrix: a server that announced the developer tools (<c>--dev-tools</c>, loopback only), Classic PvP
/// (never Musou Mode or Warfront: <see cref="TuningApply.Allowed"/>). Test aids: <c>--tuning-panel</c> opens it once the server has announced the tools; <c>--dev-script</c> words starting
/// <c>tune:</c> (<see cref="TuneScriptWord"/>) edit, reset, export and import without the panel; every change of the client's live set is logged (<c>tuning: live hash ...</c>, bots too).
/// <c>--old-tuning</c> (restore switch, as <c>SM_OLD_TUNING=1</c>): this client loads no promoted tuning default (the server needs it too: config hash).
/// </summary>
public partial class NetworkView
{
    /// <summary>The client's restore switch (tuning-panel): no promoted tuning default, as <c>SM_OLD_TUNING=1</c> (the server's own <c>--old-tuning</c> must match: config hash).</summary>
    public const string OldTuningArg = "--old-tuning";

    TuningPanel? _tuningPanel;
    TunedBadge? _tunedBadge;
    ClientTuneLink? _tuneLink;
    TuneFileStore? _tuneFiles;
    bool _tuningArgDone;
    string _tuneLogged = "";

    /// <summary>The link the panel uses: the client's live tuning state (M1-T2). Null without a client.</summary>
    ITuneLink? TuneLinkNow()
    {
        if (_client is null) return null;
        if (_tuneLink is null || !ReferenceEquals(_tuneLink.Client, _client)) _tuneLink = new ClientTuneLink(_client);
        return _tuneLink;
    }

    /// <summary>The panel's export folder (<see cref="TuneFileStore.DefaultFolder"/>), named after this match's content profile.</summary>
    ITuneFiles? TuneFilesNow() => _client is null ? null : _tuneFiles ??= new TuneFileStore(TuneFileStore.DefaultFolder(), ContentProfiles.Name(_client.Config.Extras), "client");

    /// <summary>
    /// tuning-panel M1-T3: <see cref="ITuneLink"/> over the client (M1-T2): the join config as the original, the server's live set, its sync state, and the edits as <see cref="DevTuneEdit"/>
    /// requests. Edits are offered only on a server that announced the developer tools; until its first tuning beacon the footer says it is waiting.
    /// </summary>
    sealed class ClientTuneLink(GameClient client) : ITuneLink
    {
        public GameClient Client { get; } = client;
        public bool TuneLive => Client.Dev is not null;
        public SimConfig TuneBaseline => Client.TuneJoinConfig;
        public TuningSet TuneSet => Client.LiveTuning;
        public bool TuneInSync => Client.TuneInSync;
        public string TuneStatus => Client.Dev is null ? "this server takes no edits (it was not started with --dev-tools on 127.0.0.1)" : Client.TuneAnnounced ? "" : "waiting for the server's tuning beacon";
        public void SendTuneApply(IReadOnlyList<TuneEntry> entries) { if (entries.Count > 0) Client.SendTuneEdit(DevTuneOp.Apply, entries); }
        public void SendTuneReset(IReadOnlyList<TuneEntry> slots) { if (slots.Count > 0) Client.SendTuneEdit(DevTuneOp.ResetEntries, slots); }
        public void SendTuneResetAll() => Client.SendTuneEdit(DevTuneOp.ResetAll, []);
    }

    /// <summary>
    /// A <c>--dev-script</c> word for the tuning layer (tuning-panel M1-T3, for the tester's LIVE case); null when the word is not one (the developer panel takes it). Words:
    /// <c>tune:set:KEY=VALUE</c> (an export key, a list row's with its target's name; linked twins too, as the panel), <c>tune:reset:KEY</c>, <c>tune:resetall</c>, <c>tune:export</c>,
    /// <c>tune:import:latest|FILE</c> (reset all, then the file's set), <c>tune:hash</c> (logs the live hash). Each logs <c>tuning: script ...</c>.
    /// </summary>
    bool? TuneScriptWord(string word)
    {
        if (!word.StartsWith("tune:", StringComparison.Ordinal)) return null;
        if (TuneLinkNow() is not { } link || TuneFilesNow() is not { } files) return false;
        string rest = word[5..];
        int colon = rest.IndexOf(':');
        string verb = colon < 0 ? rest : rest[..colon], arg = colon < 0 ? "" : rest[(colon + 1)..];
        var baseline = link.TuneBaseline;
        var model = new TuningPanelModel(TuneCatalog.Default);
        TunePanelRow? RowOf(string key)
        {
            if (!TuneCatalog.Default.TryParseKey(key, baseline, out ushort row, out ushort target, out byte variant, out string why)) { GD.Print($"tuning: script {word}: {why}"); return null; }
            return model.AllRows(baseline, link.TuneSet).FirstOrDefault(r => r.Row.Id == row && r.Target == target && r.Variant == variant);
        }
        switch (verb)
        {
            case "set":
                int eq = arg.IndexOf('=');
                if (eq <= 0 || !float.TryParse(arg[(eq + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) || RowOf(arg[..eq]) is not { } r) return false;
                if (!r.Editable) { GD.Print($"tuning: script {word}: read-only here"); return false; }
                var edits = model.EditsFor(r, v, baseline);
                link.SendTuneApply(edits);
                GD.Print($"tuning: script set {arg[..eq]} = {TuningPanelModel.Format(r.Row, v)} ({edits.Count} entr{(edits.Count == 1 ? "y" : "ies")}; check {TuningPanelModel.Check(r, v, baseline)})");
                return true;
            case "reset":
                if (RowOf(arg) is not { } rr) return false;
                link.SendTuneReset(model.ResetsFor(rr, baseline));
                GD.Print($"tuning: script reset {arg}");
                return true;
            case "resetall":
                link.SendTuneResetAll();
                GD.Print("tuning: script reset all");
                return true;
            case "export":
                try { GD.Print($"tuning: script exported {files.Export(link.TuneSet, baseline)} ({link.TuneSet.Count} value(s), hash {link.TuneSet.Hash:x8})"); return true; }
                catch (Exception e) when (e is System.IO.IOException or UnauthorizedAccessException) { GD.Print($"tuning: script export failed: {e.Message}"); return false; }
            case "import":
                string name = arg == "latest" ? files.List().FirstOrDefault() ?? "" : arg;
                if (name.Length == 0) { GD.Print("tuning: script import: no exports yet"); return false; }
                var set = files.Import(name, baseline, out string note);
                if (set is null) { GD.Print($"tuning: script import refused: {note}"); return false; }
                link.SendTuneResetAll();
                if (!set.IsEmpty) link.SendTuneApply(set.Entries);
                GD.Print($"tuning: script imported {name}: {set.Count} value(s), hash {set.Hash:x8}{(note.Length > 0 ? "; " + note : "")}");
                return true;
            case "hash":
                GD.Print($"tuning: live hash {link.TuneSet.Hash:x8} ({link.TuneSet.Count} value(s)), in sync {link.TuneInSync}");
                return true;
        }
        return false;
    }

    /// <summary>Logs every change of the client's live set and its sync state (humans and bots): <c>tuning: live hash HHHHHHHH (n value(s)), in sync True|False</c>.</summary>
    void TuningLogFrame()
    {
        if (_client is null || (_client.Dev is null && _client.LiveTuning.IsEmpty)) return;
        string line = $"tuning: live hash {_client.LiveTuning.Hash:x8} ({_client.LiveTuning.Count} value(s)), in sync {_client.TuneInSync}";
        if (line == _tuneLogged) return;
        _tuneLogged = line;
        GD.Print(line);
    }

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
