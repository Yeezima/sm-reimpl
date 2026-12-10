namespace SmContent;

/// <summary>
/// classic-ui-1210 M1 (the owner's approved text ramp, 2026-12-10): the case of menu text. Rows, tabs, buttons and list items are Title Case; values are as written with lower-case units; hints and
/// descriptions are sentence case. Older menu code wrote many words in capitals ("SEIZE GROUND", "THIS PC ONLY", "4 S"); those are put back into words here, so the one rule holds without rewriting every
/// caller. A text that already has lower-case letters is the caller's own wording: a row only gets its words capitalised, a value or a hint is kept as written. Initialisms (HUD, FOV, PC, LAN) stay capitals.
/// Pure (no engine types), so the tests pin it. Ours.
/// </summary>
public static class MenuCase
{
    /// <summary>Words that stay in capitals whatever the source's case (initialisms the menus use).</summary>
    static readonly HashSet<string> Initialisms = new(StringComparer.OrdinalIgnoreCase)
    {
        "HUD", "FOV", "FPS", "PC", "LAN", "AI", "XP", "ID", "UI", "TAA", "FXAA", "MSAA", "SMAA", "FSR", "DLSS", "SSAO", "SSR", "SSIL", "SDFGI", "DPI", "RGB", "HDR", "IP", "UDP", "FFA", "MP", "SM1", "CSM",
        "LMB", "RMB", "MMB", "LB", "RB", "LT", "RT", "LS", "RS", "L3", "R3", "OK", "TV", "SFX", "CPU", "GPU", "AO", "GI", "RPM", "UTC", "ESC", "II", "III", "IV", "NPC", "KDR",
    };

    /// <summary>Words with a fixed spelling of mixed case.</summary>
    static readonly Dictionary<string, string> Spellings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VSYNC"] = "VSync", ["PVP"] = "PvP", ["PVE"] = "PvE", ["HZ"] = "Hz",
    };

    /// <summary>Small words that stay lower case inside a Title Case row (never the first word).</summary>
    static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase) { "a", "an", "and", "as", "at", "by", "for", "in", "of", "on", "or", "per", "the", "to", "vs", "with", "from", "into" };

    /// <summary>Unit words that are lower case after a number ("4 s", "1600 x 900", "20 seconds", "1,000 pts").</summary>
    static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase) { "s", "ms", "x", "px", "pts", "points", "point", "seconds", "second", "minutes", "minute", "min", "m", "hz", "fps", "sec", "bots", "bot", "players", "player", "rounds", "round" };

    static bool HasLower(string s) { foreach (char c in s) if (char.IsLower(c)) return true; return false; }
    static bool HasLetter(string s) { foreach (char c in s) if (char.IsLetter(c)) return true; return false; }
    static bool EndsWithDigit(string s) => s.Length > 0 && char.IsDigit(s[^1]);

    /// <summary>Title Case: each word capitalised except small words inside the text; an all-capitals source is lowered first; initialisms, fixed spellings and names of mixed case ("McKay") kept.</summary>
    public static string Title(string text)
    {
        if (string.IsNullOrEmpty(text) || !HasLetter(text)) return text;
        bool caps = !HasLower(text);
        var words = text.Split(' ');
        int first = Array.FindIndex(words, w => w.Length > 0);
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i].Length == 0) continue;
            string previous = i > 0 ? words[i - 1] : "";
            words[i] = caps && EndsWithDigit(previous) && Units.Contains(Bare(words[i])) ? words[i].ToLowerInvariant() : Word(words[i], caps, i == first, title: true);
        }
        return string.Join(' ', words);
    }

    /// <summary>Title Case only for an all-capitals source (a text in words is kept as written).</summary>
    public static string TitleIfCaps(string text) => string.IsNullOrEmpty(text) || HasLower(text) ? text : Title(text);

    /// <summary>A value as written; an all-capitals source becomes words: Title Case for names ("Seize Ground", "This PC Only"), lower case for units after a number ("4 s", "1600 x 900").</summary>
    public static string Value(string text) => string.IsNullOrEmpty(text) || !HasLetter(text) || HasLower(text) ? text : Title(text);

    /// <summary>Sentence case for an all-capitals source (the first letter of each sentence and initialisms in capitals, the rest lower); a text in words is kept as written.</summary>
    public static string Sentence(string text)
    {
        if (string.IsNullOrEmpty(text) || !HasLetter(text) || HasLower(text)) return text;
        var words = text.Split(' ');
        bool start = true;
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w.Length == 0) continue;
            string previous = i > 0 ? words[i - 1] : "";
            words[i] = EndsWithDigit(previous) && Units.Contains(Bare(w)) ? w.ToLowerInvariant() : Word(w, true, start, title: false);
            if (w.EndsWith('.') || w.EndsWith('!') || w.EndsWith('?') || w.EndsWith(':')) start = true; else if (HasLetter(w)) start = false;
        }
        return string.Join(' ', words);
    }

    static string Bare(string w) => w.Trim('(', ')', ',', '.', ':', '*', ';');

    /// <summary>One word (with any punctuation round it) in its case.</summary>
    static string Word(string w, bool fromCaps, bool first, bool title)
    {
        // Leading and trailing punctuation stays as it is ("(OVERLAY)", "EMBLEMS,", "PLAYERS'").
        int a = 0, b = w.Length;
        while (a < b && !char.IsLetterOrDigit(w[a])) a++;
        while (b > a && !char.IsLetterOrDigit(w[b - 1])) b--;
        if (a >= b) return w;
        string lead = w[..a], core = w[a..b], tail = w[b..];
        // Hyphenated words: only the first part capitalised ("ANTI-ALIASING" -> "Anti-aliasing", as the approved M0 sheet shows); slashed words: each part as a word ("LAN/INTERNET").
        if (core.Contains('-') && !Initialisms.Contains(core))
        {
            var parts = core.Split('-');
            for (int i = 0; i < parts.Length; i++) parts[i] = Word(parts[i], fromCaps, first && i == 0, title && i == 0);
            return lead + string.Join('-', parts) + tail;
        }
        if (core.Contains('/'))
        {
            var parts = core.Split('/');
            for (int i = 0; i < parts.Length; i++) parts[i] = Word(parts[i], fromCaps, first || (title && i > 0) || (title && !SmallWords.Contains(parts[i])), title);
            return lead + string.Join('/', parts) + tail;
        }
        if (Initialisms.Contains(core)) return lead + (fromCaps ? core.ToUpperInvariant() : core) + tail;   // a source in words keeps its own spelling ("Esc")
        if (Spellings.TryGetValue(core, out var spelling)) return lead + spelling + tail;
        if (core.Any(char.IsDigit))
        {
            // "F10" keeps its letter; a count such as "4V4", "8V8" or "16X" is lowered ("4v4", "16x").
            if (fromCaps && char.IsDigit(core[0])) return lead + core.ToLowerInvariant() + tail;
            return lead + core + tail;
        }
        if (core.Length == 1 && fromCaps && !first && title) return lead + core.ToLowerInvariant() + tail;   // "HOST A MATCH" -> "Host a Match"
        if (!fromCaps && core.Skip(1).Any(char.IsUpper)) return lead + core + tail;   // a word of mixed case (a name) is kept
        string lower = fromCaps ? core.ToLowerInvariant() : core;
        bool capital = first || (title && !SmallWords.Contains(lower));
        string cased = capital ? char.ToUpperInvariant(lower[0]) + lower[1..] : lower;
        return lead + cased + tail;
    }
}
