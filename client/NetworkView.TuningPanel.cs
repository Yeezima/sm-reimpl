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
    bool _tuningArgDone, _tuningProofStarted;
    string _tuneLogged = "", _tuneRefusalLogged = "";

    /// <summary>The link the panel uses: the client's live tuning state (M1-T2). Null without a client.</summary>
    ITuneLink? TuneLinkNow()
    {
        if (_client is null) return null;
        if (_tuneLink is null || !ReferenceEquals(_tuneLink.Client, _client)) _tuneLink = new ClientTuneLink(_client, () => Observe);   // review P4: a spectator (observer mode) is sent the set but edits nothing
        return _tuneLink;
    }

    /// <summary>The panel's export folder (<see cref="TuneFileStore.DefaultFolder"/>), named after this match's content profile.</summary>
    ITuneFiles? TuneFilesNow() => _client is null ? null : _tuneFiles ??= new TuneFileStore(TuneFileStore.DefaultFolder(), ContentProfiles.Name(_client.Config.Extras), "client");

    /// <summary>
    /// tuning-panel M1-T3: <see cref="ITuneLink"/> over the client (M1-T2): the join config as the original, the server's live set, its sync state, and the edits as <see cref="DevTuneEdit"/>
    /// requests. Edits are offered only on a server that announced the developer tools; until its first tuning beacon the footer says it is waiting.
    /// </summary>
    sealed class ClientTuneLink(GameClient client, Func<bool> spectator) : ITuneLink
    {
        public GameClient Client { get; } = client;
        /// <summary>Review P4: a spectator's panel is read-only (the server never takes a spectator's edits, and the client sends none).</summary>
        public bool TuneCanEdit => !spectator();
        public bool TuneLive => Client.Dev is not null;
        public SimConfig TuneBaseline => Client.TuneJoinConfig;
        public TuningSet TuneSet => Client.LiveTuning;
        public bool TuneInSync => Client.TuneInSync;
        public string TuneStatus => Client.Dev is null ? "this server takes no edits (it was not started with --dev-tools on 127.0.0.1)" : Client.TuneAnnounced ? "" : "waiting for the server's tuning beacon";   // M3-P: the footer shows the first clause, the tooltip all of it
        readonly TuneAnswers _answers = new();
        string _explainedFrom = "", _explained = "";
        /// <summary>M2 (review N1): the server's answer to this client's last edit, from the developer state every client gets.</summary>
        public string TuneRefusal
        {
            get
            {
                if (Client.Dev is { } d) _answers.Observe(d.Note, d.NoteSerial, d.Text);
                const string Refused = "refused: ";
                if (!_answers.Line.StartsWith(Refused, StringComparison.Ordinal)) return _answers.Line;
                if (_explainedFrom != _answers.Line) { _explainedFrom = _answers.Line; _explained = Refused + TuningPanelModel.ExplainRefusal(_answers.Line[Refused.Length..], TuneCatalog.Default, TuneBaseline, TuneItemLabel); }   // review 1: the row's own relation note
                return _explained;
            }
        }
        /// <summary>M2: who the server sends the set to (players on a side, humans and bots, and its bot list), from the developer state.</summary>
        public string TuneAudience => Client.Dev is { } d ? TuningPanelModel.Audience(d.PlayersLoyalists + d.PlayersChaos, d.BotList.Count) : "";
        void Sent() => _answers.Sent(Client.Dev?.NoteSerial ?? 0);
        public void SendTuneApply(IReadOnlyList<TuneEntry> entries) { if (entries.Count > 0 && Client.SendTuneEdit(DevTuneOp.Apply, entries)) Sent(); }
        public void SendTuneReset(IReadOnlyList<TuneEntry> slots) { if (slots.Count > 0 && Client.SendTuneEdit(DevTuneOp.ResetEntries, slots)) Sent(); }
        public void SendTuneResetAll() { if (Client.SendTuneEdit(DevTuneOp.ResetAll, [])) Sent(); }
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
        var model = new TuningPanelModel(TuneCatalog.Default) { ReadOnly = !link.TuneCanEdit };
        // M3-P (review N13): a word that edits logs only what was sent; a spectator or a server without the tools sends nothing
        if (verb is "set" or "reset" or "resetall" or "import" && (!link.TuneLive || !link.TuneCanEdit))
        {
            GD.Print($"tuning: script {word}: not sent ({(!link.TuneCanEdit ? "a spectator cannot edit the set" : link.TuneStatus)})");
            return false;
        }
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
        if (!_bot && TuneLinkNow() is { TuneRefusal: { Length: > 0 } refusal } && refusal != _tuneRefusalLogged) GD.Print("tuning: server " + refusal);   // M2 (review N1)
        if (!_bot) _tuneRefusalLogged = TuneLinkNow()?.TuneRefusal ?? "";
        string line = $"tuning: live hash {_client.LiveTuning.Hash:x8} ({_client.LiveTuning.Count} value(s)), in sync {_client.TuneInSync}";
        if (line == _tuneLogged) return;
        _tuneLogged = line;
        GD.Print(line);
    }

    /// <summary>M2: an item's label in the tuning panel: the HUD's own name for wargear outside the multiplayer naming (the Ork's shoota, slugga, choppa, stikkbomb; the heavy classes' kick), else the model's.</summary>
    static string TuneItemLabel(string wargear)
    {
        if (wargear.Contains("_mp_", StringComparison.OrdinalIgnoreCase) && !wargear.EndsWith("_core_abil_heavy_evade", StringComparison.OrdinalIgnoreCase)) return TuningPanelModel.DefaultLabel(wargear);
        string hud = SmBots.BotLabels.Weapon(wargear);
        return hud.Length == 0 ? wargear : char.ToUpperInvariant(hud[0]) + hud[1..];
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
        AddChild(_tuningPanel = new TuningPanel(TuneLinkNow, TuneFilesNow(), () => { _tools.PressEscape(); ApplyTools(); }, TuneItemLabel));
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
        if (CmdArg("tuning-proof") is { } proof && !_tuningProofStarted && _client.Status == ClientStatus.Connected && TuningBlocked() is null) { _tuningProofStarted = true; _ = RunTuningProof(proof); }
        var link = TuneLinkNow();
        int count = link?.TuneSet.Count ?? 0;
        if (count > 0 && _tunedBadge is null) AddChild(_tunedBadge = new TunedBadge());
        _tunedBadge?.Show(count, link is { TuneLive: false }, SmClient.Customizer.Model.HudSession.Shown);
    }

    /// <summary>
    /// <c>--tuning-proof &lt;png prefix&gt;</c> (tuning-panel M2-B test aid; <c>godot.cmd --windowed</c> and a <c>--bind 127.0.0.1 --dev-tools</c> server): eight seconds into the match opens the panel
    /// on the Weapons tab (<c>_weapons.png</c>), edits the shown weapon's damage (linked: its twins too, <c>_weapons-edited.png</c>), sends a fall-off start past the fall-off end (the server refuses
    /// it: the footer shows why, <c>_refused.png</c>), unlinks the FIRE group (the twins listed on their own, <c>_unlinked.png</c>), links it again, shows the Equipment tab (<c>_equipment.png</c>)
    /// and the item list's second entry (<c>_equipment-2.png</c>); M3-P: walks the pad on the Weapons tab (items by D-pad left / right, rows, UNLINK / LINK and the top bar by up / down:
    /// <c>_pad-row.png</c>, <c>_pad-topbar.png</c>) and shows every tab with its text audit (<c>_tab-&lt;tab&gt;.png</c>), then resets everything and quits. Log lines <c>TUNING proof ...</c> with the footer, the items and the text audit.
    /// </summary>
    async System.Threading.Tasks.Task RunTuningProof(string prefix)
    {
        async System.Threading.Tasks.Task Wait(double s) => await ToSignal(GetTree().CreateTimer(s), SceneTreeTimer.SignalName.Timeout);
        void Shot(string n) => GD.Print($"TUNING proof shot {n}: {GetViewport().GetTexture().GetImage().SavePng($"{prefix}_{n}.png")} {prefix}_{n}.png");
        string Rows() => _tuningPanel is null ? "" : string.Join(", ", _tuningPanel.DrawnRows.Take(6).Select(r => $"{r.Row.Id}={TuningPanelModel.Format(r.Row, r.Value)}{(r.DataValue is { } d ? " (SM1 " + TuningPanelModel.Format(r.Row, d) + ")" : "")}"));
        float Shown(ushort id) => _tuningPanel?.DrawnRows.FirstOrDefault(r => r.Row.Id == id)?.Value ?? float.NaN;
        await Wait(8);
        _tools.PressF7(ToolBlocked); _tools.Pick(ToolWindow.Tuning, ToolBlocked); ApplyTools();
        await Wait(0.5);
        if (_tuningPanel is null || TuneLinkNow() is not { } link) { GD.Print("TUNING proof: no panel"); GetTree().Quit(1); return; }
        _tuningPanel.Press("tab:Weapons"); await Wait(0.6);
        var items = _tuningPanel.Model.ItemList(link.TuneBaseline);
        GD.Print($"TUNING proof weapons items: {items.Count}: {string.Join(" | ", items.Take(12).Select(i => i.Label + (i.Twins.Count > 0 ? $" (+{i.Twins.Count})" : "")))}");
        GD.Print($"TUNING proof weapons rows: {_tuningPanel.DrawnRows.Count}: {Rows()}");
        Shot("weapons");
        var audit = SmClient.FrontEnd.UiSelfTest.AuditText(_tuningPanel);
        GD.Print($"TUNING proof text audit weapons: {audit.Count} finding(s){(audit.Count > 0 ? ": " + string.Join(" | ", audit.Take(12)) : "")}");
        float damage = Shown(200);
        if (float.IsFinite(damage)) _tuningPanel.Press("setrow:200=" + (damage * 1.2f + 1f).ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Wait(1.2);
        GD.Print($"TUNING proof after the damage edit: {link.TuneSet.Count} value(s) in force; footer: {_tuningPanel.StatusText}");
        Shot("weapons-edited");
        float end = Shown(231);
        if (float.IsFinite(end)) _tuningPanel.Press("setrow:230=" + (end + 10f).ToString(System.Globalization.CultureInfo.InvariantCulture));
        await Wait(1.5);
        GD.Print($"TUNING proof after a fall-off start past its end: footer: {_tuningPanel.StatusText}");
        Shot("refused");
        bool unlinked = _tuningPanel.Press("unlink:FIRE");
        await Wait(0.6);
        GD.Print($"TUNING proof unlink FIRE: {unlinked}; items now {_tuningPanel.Model.ItemList(link.TuneBaseline).Count}");
        Shot("unlinked");
        _tuningPanel.Press("link:FIRE");
        await Wait(0.8);
        _tuningPanel.Press("tab:Equipment"); await Wait(0.6);
        var eq = _tuningPanel.Model.ItemList(link.TuneBaseline);
        GD.Print($"TUNING proof equipment items: {eq.Count}: {string.Join(" | ", eq.Select(i => i.Label + (i.Twins.Count > 0 ? $" (+{i.Twins.Count})" : "")))}");
        GD.Print($"TUNING proof equipment rows: {_tuningPanel.DrawnRows.Count}: {Rows()}");
        Shot("equipment");
        _tuningPanel.Press("item:1"); await Wait(0.5);
        Shot("equipment-2");
        _tuningPanel.Press("tab:Weapons"); await Wait(0.3);
        int bolter = _tuningPanel.Model.ItemList(link.TuneBaseline).ToList().FindIndex(i => i.Name.Contains("ranged_bolter", StringComparison.OrdinalIgnoreCase));
        if (bolter >= 0) { _tuningPanel.Press("item:" + bolter); await Wait(0.5); GD.Print($"TUNING proof bolter rows: {Rows()}"); Shot("bolter"); }
        audit = SmClient.FrontEnd.UiSelfTest.AuditText(_tuningPanel);
        GD.Print($"TUNING proof text audit equipment: {audit.Count} finding(s){(audit.Count > 0 ? ": " + string.Join(" | ", audit.Take(12)) : "")}");

        // M3-P: the P6 pad walk on the Weapons tab (D-pad right / left pick the item; up / down reach UNLINK / LINK and the top bar), then every tab with its text audit
        _tuningPanel.Press("tab:Weapons"); await Wait(0.4);
        string Picked() => _tuningPanel.Model.SelectedItem(link.TuneBaseline) is { } it ? it.Label : "(none)";
        var walk = new List<string> { "start " + Picked() };
        for (int i = 0; i < 2; i++) { _tuningPanel.Press("pad:right"); await Wait(0.2); walk.Add("right " + Picked()); }
        _tuningPanel.Press("pad:left"); await Wait(0.2); walk.Add("left " + Picked());
        GD.Print($"TUNING proof pad items: {string.Join(" | ", walk)}");
        var stops = new List<string>();
        for (int i = 0; i < 4; i++) { _tuningPanel.Press("pad:down"); await Wait(0.1); stops.Add(_tuningPanel.PadFocus); }
        Shot("pad-row");
        for (int i = 0; i < 8; i++) { _tuningPanel.Press("pad:up"); await Wait(0.1); stops.Add(_tuningPanel.PadFocus); }
        Shot("pad-topbar");
        GD.Print($"TUNING proof pad walk: {string.Join(" | ", stops)}");
        foreach (var tab in TuningPanelModel.Tabs)
        {
            _tuningPanel.Press("tab:" + tab); await Wait(0.5);
            var tabItems = _tuningPanel.Model.ItemList(link.TuneBaseline);
            var tabAudit = SmClient.FrontEnd.UiSelfTest.AuditText(_tuningPanel);
            GD.Print($"TUNING proof tab {tab}: {tabItems.Count} item(s), {_tuningPanel.DrawnRows.Count} row(s); text audit {tabAudit.Count} finding(s){(tabAudit.Count > 0 ? ": " + string.Join(" | ", tabAudit.Take(12)) : "")}");
            Shot("tab-" + tab.ToString().ToLowerInvariant());
        }
        link.SendTuneResetAll();
        await Wait(1.0);
        GD.Print($"TUNING proof reset: {link.TuneSet.Count} value(s) in force");
        GetTree().Quit(0);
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
