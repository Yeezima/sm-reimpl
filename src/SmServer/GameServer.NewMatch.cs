using SmContent;
using SmNet;
using SmSim;

namespace SmServer;

/// <summary>
/// Host rules M2 (decision 2026-12-01-host-rules-match-chooser: the dev-tools match chooser; ours, a test aid, never on a public server): the NEW MATCH request (<see cref="DevNewMatch"/>). It
/// generalises the map and mode picks rather than running beside them: the same gates (<see cref="MatchPickPossible"/>), the same end of the match (<see cref="World.DevPickEnd"/>), the same pick
/// (<see cref="MatchPick"/>) handed to the supervisor, which keeps the chosen mode, host rules and content profile for every later match until another pick or a server restart. A map file
/// (added content) goes through the map-file pick's own off-tick check with the chosen settings riding along (<see cref="_pendingNewMatch"/>). The UI (the NEW MATCH window) is M3; the
/// <c>--dev-script</c> word <c>newmatch:</c> sends it meanwhile.
/// </summary>
public sealed partial class GameServer
{
    /// <summary>The settings a NEW MATCH with a map file carries while the file is checked off the tick (<see cref="ExtrasDevPoll"/> lays them on its pick); null for a plain file pick.</summary>
    sealed record PendingNewMatch(GameMode Mode, RuleSet Rules, ContentExtras Content);

    PendingNewMatch? _pendingNewMatch;

    /// <summary>The answer to a map file asked of a server or profile without custom maps.</summary>
    internal const string NoCustomMapsText = "Custom maps are added content: this server runs without them (--content faithful, or a build without added content).";

    void OnDevNewMatch(int connection, Peer peer, DevNewMatch m)
    {
        if (!DevRequestAllowed(connection, peer, limited: true)) return;
        NewMatch(peer, m);
        _devDirty = true;
        if (DevToolsOn) SendDevStates();   // at once, not at the next tick: a paused server runs no ticks
    }

    void NewMatch(Peer peer, DevNewMatch m)
    {
        if (!MatchPickPossible("new match", "NEW MATCH is Classic PvP only; Musou Mode and Warfront run their own servers.", out var modeMaps)) return;
        var mode = m.Mode;
        if (!RuleSetCodec.TryDecode(m.RulesBlob, out var rules, out string rulesError) || !rules.Validate(out rulesError))
        {
            Log?.Invoke($"dev tools: new match refused: the host rules cannot be used ({rulesError})");
            Answer(DevNote.BadValue, $"The host rules cannot be used: {rulesError}.");
            return;
        }
        var content = m.Content;
        if (ContentRefusal(content) is { } contentWhy)
        {
            Log?.Invoke($"dev tools: new match refused: content profile {ContentProfiles.Name(content)}: {contentWhy}");
            Answer(DevNote.NotInThisMode, contentWhy);
            return;
        }
        var list = modeMaps.TryGetValue(mode, out var maps) ? maps : [];
        string? map, label;
        switch (m.Map)
        {
            case DevMatchMap.File:
            {
                if (content == ContentExtras.None) { Log?.Invoke("dev tools: new match refused: a map file under the faithful profile"); Answer(DevNote.NotInThisMode, "Custom maps are added content: pick another profile than Faithful for a map file."); return; }
                bool handled = false;
                _pendingNewMatch = new PendingNewMatch(mode, rules, content);
                ExtrasDevPickFile(peer.PlayerId, m.FileIndex, m.FileCheck, ref handled);   // EXTRAS-HOOK: the map-file pick's own check, off the tick; its pick carries these settings
                if (!handled) { _pendingNewMatch = null; Log?.Invoke("dev tools: new match refused: this build or content profile has no custom maps"); Answer(DevNote.NotInThisMode, NoCustomMapsText); }
                else if (!_devFilePickBusy) _pendingNewMatch = null;   // refused before any check started
                return;
            }
            case DevMatchMap.Classic:
            {
                var entry = list.FirstOrDefault(e => e.Name.Equals(m.MapName, StringComparison.OrdinalIgnoreCase));
                if (entry is null) { Log?.Invoke($"dev tools: new match refused: {m.MapName} is not a pickable {ModeWords.Name(mode)} map of this install"); Answer(DevNote.MapRefused, $"{m.MapName} is not a {ModeWords.Name(mode)} map of this install; the match goes on."); return; }
                (map, label) = (entry.Name, entry.DisplayName);
                break;
            }
            default:
            {
                if (CurrentMapFor(mode, list, out bool isFile) is not { } current)
                {
                    Log?.Invoke($"dev tools: new match refused: {Map?.Name ?? "this map"} does not offer {ModeWords.Name(mode)}");
                    Answer(DevNote.MapRefused, $"This map does not offer {ModeWords.Name(mode)}; pick another map. The match goes on.");
                    return;
                }
                if (isFile && content == ContentExtras.None) { Log?.Invoke("dev tools: new match refused: this map file under the faithful profile"); Answer(DevNote.NotInThisMode, "This map is a custom map (added content): pick another map, or another profile than Faithful."); return; }
                (map, label) = current;
                break;
            }
        }
        bool sameMap = _options.DevTools?.CurrentMapFile is { } playedFile ? string.Equals(Path.GetFullPath(playedFile), map, StringComparison.OrdinalIgnoreCase) : map.Equals(Map?.Name, StringComparison.OrdinalIgnoreCase);
        if (sameMap && !ChangesSettings(mode, rules, content))
        {
            if (World.DevRestartMatch()) { Log?.Invoke($"dev tools: new match is the match being played (same map, mode, rules and profile): restart match, fresh scores (player {peer.PlayerId})"); Answer(DevNote.Applied, "Nothing changed: the match restarted with fresh scores."); }
            else Answer(DevNote.NotPlaying);
            return;
        }
        if (!World.DevPickEnd(MatchFlowWire.RotationRejoinTicks)) { Answer(DevNote.NotPlaying); return; }
        SetPick(new MatchPick(map, null, ModeWords.Word(mode), rules, content));
        string summary = NewMatchSummary(mode, label, rules, content);
        Log?.Invoke($"dev tools: new match {summary} (map {RotationSupervisor.MapLabel(map)}; rules {(rules.IsDefault ? "original" : RuleShareCode.Encode(rules))}): the match ends now and the supervisor starts it (player {peer.PlayerId}); clients rejoin as after a rotation; the mode, rules and profile stay the server's");
        Answer(DevNote.Applied, $"{summary}: everyone rejoins in a few seconds.");
    }

    /// <summary>Whether a NEW MATCH in <paramref name="mode"/> with these rules and profile differs from what this server plays (its home mode included: a match that fell back to Annihilation differs).</summary>
    bool ChangesSettings(GameMode mode, RuleSet rules, ContentExtras content) =>
        mode != (World.Rules?.Mode ?? GameMode.Annihilation) || mode != HomeMode || !rules.Equals(World.Config.Rules) || content != World.Config.Extras;

    /// <summary>
    /// Why a NEW MATCH cannot run <paramref name="content"/>, or null: never Musou Mode or Warfront (their own servers), never a flag this build does not know, and added content only in a build that
    /// has it (<see cref="RotationSupervisor.IsPickableContent"/>).
    /// </summary>
    internal static string? ContentRefusal(ContentExtras content) =>
        (content & (ContentExtras.Musou | ContentExtras.Warfront)) != 0 ? "Musou Mode and Warfront run their own servers; NEW MATCH picks a Classic PvP profile."
        : (content & ~ContentExtras.Known) != 0 ? "That content profile is not known to this build."
        : content != ContentExtras.None && !ContentExtras.Compiled ? "This build plays Faithful only."
        : null;

    /// <summary>A NEW MATCH in the panel's words: "Seize Ground on Manufactorum, 2 rules changed, Extended".</summary>
    static string NewMatchSummary(GameMode mode, string label, RuleSet rules, ContentExtras content)
    {
        int changed = rules.Changed.Count();
        string profile = ContentProfiles.Name(content & ~ContentExtras.Weather) is { Length: > 0 } name ? char.ToUpperInvariant(name[0]) + name[1..] : "";
        return $"{ModeWords.Name(mode)} on {label}, {(changed == 0 ? "the original rules" : $"{changed} rule{(changed == 1 ? "" : "s")} changed")}, {profile}";
    }

    /// <summary>
    /// The map-file pick's result as a pick (core; the added content's <see cref="ExtrasDevPoll"/> calls it): the file, Annihilation for this match when it cannot run the target mode, and the
    /// settings a NEW MATCH sent with it (none for a plain file pick).
    /// </summary>
    static MatchPick FilePick(string file, bool fallback, PendingNewMatch? pending) =>
        new(file, fallback ? ModeWords.Annihilation : null, pending is { } p ? ModeWords.Word(p.Mode) : null, pending?.Rules, pending?.Content);

    /// <summary>The mode a map-file pick must run: the NEW MATCH's mode, else the server's own (<see cref="HomeMode"/>).</summary>
    GameMode FilePickTarget(PendingNewMatch? pending) => pending?.Mode ?? HomeMode;

    /// <summary>Whether a map-file pick of the file being played, unchanged, is only a restart: no NEW MATCH settings with it, or none that differ from this match's.</summary>
    bool FilePickOnlyRestarts(PendingNewMatch? pending) => pending is null || !ChangesSettings(pending.Mode, pending.Rules, pending.Content);
}
