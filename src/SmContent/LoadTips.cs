using System.Text;
using SmFormats.Obpk;
using SmFormats.Baf;
using SmFormats.Locale;

namespace SmContent;

/// <summary>One tip record of <c>global</c>'s <c>load_tip_settings/load_tips</c>: its game type, the text id and the filters the original applied.</summary>
public sealed record LoadTip(string GameType, int TextId, string CampaignUnlock, int ChapterNumber, bool HasFilters)
{
    /// <summary>Whether the tip has no campaign condition (no campaign unlock, no chapter, no entity or wargear list): the only ones a multiplayer loading screen can show.</summary>
    public bool Unconditional => (CampaignUnlock.Length == 0 || CampaignUnlock.Equals("none", StringComparison.OrdinalIgnoreCase)) && ChapterNumber == 0 && !HasFilters;
}

/// <summary>Which loading screen the tips are for.</summary>
public enum LoadTipMode
{
    /// <summary>Classic PvP (Annihilation, Seize Ground): the <c>multiplayer_pvp</c> tips, the generic <c>multiplayer</c> one and the global ones.</summary>
    Versus,
    /// <summary>A co-op mode: the <c>coop</c> tips, the generic <c>multiplayer</c> one and the global ones.</summary>
    Coop,
    /// <summary>Any other mode (ours: Warfront and Musou Mode, which the original did not have): the generic <c>multiplayer</c> tip and the global ones.</summary>
    Other,
}

/// <summary>
/// survey-extras (2026-12-08; the SM1 survey's item 54): the original's loading tips, read at runtime from the player's install: <c>data/packages/global.oppc</c>, entry <c>global</c>,
/// <c>extensions/load_tip_settings</c> (123 records: <c>multiplayer_pvp</c> 47, <c>campaign</c> 39, <c>invalid</c> 29, <c>coop</c> 7, <c>multiplayer</c> 1; and <c>cycle_time</c> = 6),
/// their text from <c>ucs.pc</c> (<see cref="LocaleTable"/>). Nothing is copied into the repository. **Interpretation**: <c>invalid</c> is the game type of the records named
/// "global" and "global thought of the day" (hints for every mode, and the 15 THOUGHT OF THE DAY lines), so a multiplayer screen shows them beside its own mode's;
/// the campaign-gated ones (an unlock, a chapter, an entity or wargear list) are campaign tips and never show. The order is ours (random, never the same tip twice in a row).
/// </summary>
public sealed class LoadTips
{
    public const string Package = "data/packages/global.oppc";
    public const string SettingsPath = "extensions/load_tip_settings";

    /// <summary>The game types each mode shows (see the class remarks).</summary>
    public static IReadOnlyList<string> GameTypes(LoadTipMode mode) => mode switch
    {
        LoadTipMode.Versus => ["multiplayer_pvp", "multiplayer", "invalid"],
        LoadTipMode.Coop => ["coop", "multiplayer", "invalid"],
        _ => ["multiplayer", "invalid"],
    };

    /// <summary>The data's seconds between two tips (<c>cycle_time</c>); <see cref="DefaultCycleSeconds"/> when the field is missing.</summary>
    public float CycleSeconds { get; }
    public const float DefaultCycleSeconds = 6f;

    public IReadOnlyList<LoadTip> Records { get; }

    public LoadTips(IReadOnlyList<LoadTip> records, float cycleSeconds)
    {
        Records = records;
        CycleSeconds = cycleSeconds > 0f && float.IsFinite(cycleSeconds) ? cycleSeconds : DefaultCycleSeconds;
    }

    /// <summary>The text ids of the tips a mode's loading screen shows, in data order.</summary>
    public IReadOnlyList<int> TextIds(LoadTipMode mode)
    {
        var types = GameTypes(mode);
        return Records.Where(r => r.Unconditional && types.Contains(r.GameType, StringComparer.OrdinalIgnoreCase)).Select(r => r.TextId).Distinct().ToList();
    }

    /// <summary>Reads the records from a <c>global</c> document (none when the table is missing).</summary>
    public static LoadTips Read(BafDocument global)
    {
        var settings = global.Root.Table(SettingsPath);
        var list = new List<LoadTip>();
        float cycle = DefaultCycleSeconds;
        if (settings is { } s)
        {
            cycle = Number(s["cycle_time"]) ?? DefaultCycleSeconds;
            if (s.Table("load_tips") is { } tips)
                foreach (var e in tips.Entries)
                {
                    if (e.Type != BafType.Table) continue;
                    var t = e.AsTable();
                    if (Number(t["tip"]) is not { } id || id <= 0) continue;
                    bool filters = (t.Table("entities")?.Entries.Any() ?? false) || (t.Table("wargear")?.Entries.Any() ?? false);
                    list.Add(new LoadTip(t.String("game_type") ?? "", (int)id, t.String("campaign_unlock") ?? "none", (int)(Number(t["chapter_number"]) ?? 0f), filters));
                }
        }
        return new LoadTips(list, cycle);
    }

    static float? Number(BafEntry? e) => e switch
    {
        { Type: BafType.Int } i => i.Raw,
        { Type: BafType.Float } f => f.AsFloat(),
        _ => null,
    };

    /// <summary>Reads the tips from the install (read-only); null when the package or the entry is missing.</summary>
    public static LoadTips? Load(string gameDir)
    {
        string path = Path.Combine(gameDir, Package);
        if (!File.Exists(path)) return null;
        BafDocument? global = null;
        using (var archive = ObpkArchive.Open(path))
            archive.ReadEntries(e => archive.GroupName(e) == "attr_pc" && e.FileName == "global", (_, d) => global = BafDocument.Read(d));
        return global is null ? null : Read(global);
    }

    /// <summary>
    /// A tip's text as shown: the locale's <c>\n</c> becomes a line break and each binding token (<c>%SPRINT%</c>, <c>%ABILITY_RELOAD%</c>, ...) the key
    /// <paramref name="keyFor"/> names for it; a token it does not know stays as written.
    /// </summary>
    public static string Expand(string text, Func<string, string?> keyFor)
    {
        var sb = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && text[i + 1] == 'n') { sb.Append('\n'); i++; continue; }
            if (c == '%')
            {
                int end = text.IndexOf('%', i + 1);
                if (end > i + 1 && IsToken(text.AsSpan(i + 1, end - i - 1)) && keyFor(text.Substring(i + 1, end - i - 1)) is { Length: > 0 } key)
                {
                    sb.Append(key);
                    i = end;
                    continue;
                }
            }
            sb.Append(c);
        }
        return sb.ToString();
    }

    static bool IsToken(ReadOnlySpan<char> s)
    {
        foreach (char c in s) if (!(char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')) return false;
        return true;
    }

    /// <summary>The texts of a mode's tips from a locale (ids without text are left out), not yet expanded.</summary>
    public IReadOnlyList<string> Texts(LoadTipMode mode, LocaleTable locale) =>
        TextIds(mode).Select(locale.Get).Where(t => !string.IsNullOrWhiteSpace(t)).Select(t => t!).ToList();
}

/// <summary>The order the loading screen shows the tips in (ours): a random tip, then every <see cref="LoadTips.CycleSeconds"/> another one, never the same one twice in a row.</summary>
public sealed class LoadTipCycle(int count, Random random)
{
    int _current = -1;
    double _shownAt = double.NegativeInfinity;

    /// <summary>The index of the tip to show at <paramref name="now"/> seconds (-1 without tips).</summary>
    public int At(double now, double cycleSeconds)
    {
        if (count <= 0) return -1;
        if (_current >= 0 && now - _shownAt < cycleSeconds) return _current;
        int next = count == 1 ? 0 : random.Next(count - (_current >= 0 ? 1 : 0));
        if (_current >= 0 && count > 1 && next >= _current) next++;
        _current = next;
        _shownAt = now;
        return _current;
    }
}
