using System;
using SmNet;
using SmSim;

namespace SmClient;

/// <summary>
/// devtools-mode-pick (protocol 96; the owner 2026-12-01): the developer panel's MODE row and its <c>mode:</c> script word, engine-free so tests can pin them (linked into SmNet.Tests). The row offers
/// the two Classic PvP modes in this order; the wire carries the <see cref="GameMode"/> itself (<see cref="DevCommandKind.PickMode"/>).
/// </summary>
public static class DevModeWords
{
    /// <summary>The modes the MODE row offers, in its order, with their labels.</summary>
    public static readonly (GameMode Mode, string Label)[] Choices = [(GameMode.Annihilation, "ANNIHILATION"), (GameMode.SeizeGround, "SEIZE GROUND")];

    /// <summary>The mode of a <c>mode:</c> word's argument (<c>annihilation</c> or <c>seize</c>, any case), else null.</summary>
    public static GameMode? Parse(string word) => word.ToLowerInvariant() switch
    {
        "annihilation" => GameMode.Annihilation,
        "seize" => GameMode.SeizeGround,
        _ => null,
    };

    /// <summary>The request a script word asks for: <c>mode:annihilation</c> or <c>mode:seize</c> give <see cref="DevCommandKind.PickMode"/> with the mode; anything else false.</summary>
    public static bool TryCommand(string name, string arg, out DevCommandKind kind, out byte argument)
    {
        kind = DevCommandKind.PickMode; argument = 0;
        if (name != "mode" || Parse(arg) is not { } mode) return false;
        argument = (byte)mode;
        return true;
    }
}

/// <summary>A NEW MATCH a <c>newmatch:</c> script word asks for (host rules M2): the fields of a <see cref="DevNewMatch"/> but the session.</summary>
public sealed record DevNewMatchRequest(GameMode Mode, DevMatchMap Map, string MapName, ContentExtras Content, RuleSet Rules);

/// <summary>
/// Host rules M2: the <c>--dev-script</c> word that sends the developer tools' NEW MATCH until the NEW MATCH window (M3) exists. Engine-free so tests can pin it (linked into SmNet.Tests). The word is
/// <c>newmatch:</c> and semicolon-separated <c>key=value</c> parts (the script itself splits on commas): <c>mode=annihilation|seize</c>, <c>map=current|&lt;archive name&gt;</c>, <c>rules=original|SMR1-...</c>
/// (a share code), <c>content=faithful|extended|&lt;list&gt;</c>. A part left out keeps what the server plays now (its mode, the current map, its rules and profile).
/// </summary>
public static class DevNewMatchWords
{
    /// <summary>Parses a <c>newmatch:</c> word's argument against what the server plays now; false with a one-line <paramref name="error"/> for an unknown key or value.</summary>
    public static bool TryParse(string arg, GameMode currentMode, RuleSet currentRules, ContentExtras currentContent, out DevNewMatchRequest request, out string error)
    {
        var mode = currentMode; var map = DevMatchMap.Current; string mapName = ""; var rules = currentRules; var content = currentContent;
        request = null!; error = "";
        foreach (var part in arg.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = part.IndexOf('=');
            string key = eq < 0 ? part : part[..eq].Trim().ToLowerInvariant(), value = eq < 0 ? "" : part[(eq + 1)..].Trim();
            switch (key)
            {
                case "mode" when DevModeWords.Parse(value) is { } m: mode = m; break;
                case "map" when value.Equals("current", StringComparison.OrdinalIgnoreCase): map = DevMatchMap.Current; mapName = ""; break;
                case "map" when System.Text.RegularExpressions.Regex.IsMatch(value, "^mp_[A-Za-z0-9_]{1,40}$"): map = DevMatchMap.Classic; mapName = value; break;
                case "rules" when value.Equals("original", StringComparison.OrdinalIgnoreCase): rules = RuleSet.Default; break;
                case "rules" when RuleShareCode.TryDecode(value, out var decoded, out _): rules = decoded; break;
                case "content" when ContentProfiles.TryParse(value, out var extras, out _): content = extras; break;
                default: error = $"newmatch: '{part}' is not mode=annihilation|seize, map=current|mp_..., rules=original|SMR1-... or content=<profile>"; return false;
            }
        }
        request = new DevNewMatchRequest(mode, map, mapName, content, rules);
        return true;
    }
}
