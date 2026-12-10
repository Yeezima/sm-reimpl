using System.Text.RegularExpressions;

namespace SmContent;

/// <summary>
/// classic-ui-1210 M1 (the owner's approved text ramp, 2026-12-10): the case of menu text. Rows, tabs, buttons and list items are Title Case; values are as written with lower-case units; hints and
/// descriptions are sentence case. Older menu code wrote many words in capitals ("SEIZE GROUND", "THIS PC ONLY", "4 S"); those are put back into words here, so the one rule holds without rewriting every
/// caller. A text that already has lower-case letters is the caller's own wording: a row only gets its words capitalised, a value or a hint is kept as written. Initialisms (HUD, FOV, PC, LAN), roman
/// numerals (Mk VII), single letters (key names, lane letters) and a few proper nouns stay as they should. Anything in double quotes (a player's or a loadout's name) is never touched.
/// The word lists cannot be complete: callers keep data strings (names from the install, player names) as written instead of passing them through here. Pure (no engine types), so the tests pin it. Ours.
/// </summary>
public static class MenuCase
{
    /// <summary>Words that stay in capitals whatever the source's case (initialisms the menus use, and roman numerals).</summary>
    static readonly HashSet<string> Initialisms = new(StringComparer.OrdinalIgnoreCase)
    {
        "HUD", "FOV", "FPS", "PC", "LAN", "AI", "XP", "ID", "UI", "TAA", "FXAA", "MSAA", "SMAA", "SSAA", "FSR", "DLSS", "SSAO", "SSR", "SSIL", "SDFGI", "DPI", "RGB", "HDR", "IP", "UDP", "FFA", "MP", "SM", "SM1", "CSM",
        "LMB", "RMB", "MMB", "LB", "RB", "LT", "RT", "LS", "RS", "L3", "R3", "OK", "TV", "SFX", "CPU", "GPU", "AO", "GI", "RPM", "UTC", "ESC", "NPC", "KDR",
        "AA", "HP", "HQ", "DMG", "WASD", "LOD", "API", "RAM", "VRAM",
        "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII",
    };

    /// <summary>Words with a fixed spelling of mixed case.</summary>
    static readonly Dictionary<string, string> Spellings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["VSYNC"] = "VSync", ["PVP"] = "PvP", ["PVE"] = "PvE", ["HZ"] = "Hz", ["OPENGL"] = "OpenGL", ["DIRECTX"] = "DirectX",
    };

    /// <summary>Proper nouns that keep their capitals inside a sentence made from an all-capitals source ("THE CHAOS LORD" -> "the Chaos Lord"); longest first.</summary>
    static readonly string[] ProperNouns =
    [
        "Chaos Space Marines", "Chaos Space Marine", "Space Marines", "Space Marine", "Chaos Lord", "Seize Ground", "Annihilation", "Exterminatus", "Warfront", "Manufactorum", "Chaos", "Orks", "Ork", "Emperor", "Imperium", "Steam",
    ];

    /// <summary>Small words that stay lower case inside a Title Case row (never the first or the last word, nor the first word after a bracket).</summary>
    static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase) { "a", "an", "and", "as", "at", "by", "for", "in", "of", "on", "or", "per", "the", "to", "vs", "with", "from", "into" };

    /// <summary>Unit words that are lower case after a number ("4 s", "1600 x 900", "20 seconds", "1,000 pts"). Hz and FPS keep their own spelling.</summary>
    static readonly HashSet<string> Units = new(StringComparer.OrdinalIgnoreCase) { "s", "ms", "x", "px", "pts", "points", "point", "seconds", "second", "minutes", "minute", "min", "m", "sec", "bots", "bot", "players", "player", "rounds", "round" };

    /// <summary>
    /// Words before a single letter that make it a key or a button when no plain word follows ("PRESS A +"), and words after it that an article is never followed by ("A TO", "A OR B"). classic-ui-m2 (Fable
    /// re-review 2 follow-up 1): a key verb alone no longer makes "A" a button, so "PRESS A KEY", "USE A WEAPON", "HOLD A POSITION" keep the article; use, key and button left the lists.
    /// </summary>
    static readonly HashSet<string> KeyVerbs = new(StringComparer.OrdinalIgnoreCase) { "press", "hold", "tap", "push", "release", "pressing", "holding" };
    static readonly HashSet<string> AfterKey = new(StringComparer.OrdinalIgnoreCase) { "to", "or", "and" };

    /// <summary>
    /// Whether the single letter at <paramref name="i"/> names a key, a button, a lane or a point (kept a capital even when it is "A"): a word after it that never follows an article ("A TO"), punctuation on the letter
    /// itself ("LANE A:"), only figures after it ("TEAM A 3": follow-up 2), or a key verb before it with no plain word after it.
    /// </summary>
    static bool KeyLetter(string[] words, int i)
    {
        string prev = "", next = "";
        for (int j = i - 1; j >= 0; j--) if (words[j].Length > 0) { prev = Bare(words[j]); break; }
        for (int j = i + 1; j < words.Length; j++) if (words[j].Length > 0) { next = Bare(words[j]); break; }
        string w = words[i].TrimStart('(');
        bool punctuated = w.Length > 1 && ",.:;)".Contains(w[^1]);
        bool figuresOnly = next.Length > 0 && words.Skip(i + 1).All(x => !HasLetter(x));
        return punctuated || AfterKey.Contains(next) || figuresOnly || KeyVerbs.Contains(prev) && !HasLetter(next);
    }

    /// <summary>The index of the text's last word when it has a letter, else -1: a trailing number is not a word to capitalise, and the small word before it stays small ("Squad 3 of 9").</summary>
    static int LastWord(string[] words)
    {
        int last = Array.FindLastIndex(words, w => w.Length > 0);
        return last >= 0 && HasLetter(words[last]) ? last : -1;
    }

    const char Quoted = '\u0001';   // stands for a quoted part while the rest is cased (no letter, no digit: every rule passes over it)
    static readonly Regex QuotedPart = new("\"[^\"]*\"", RegexOptions.CultureInvariant);

    static bool HasLower(string s) { foreach (char c in s) if (char.IsLower(c)) return true; return false; }
    static bool HasLetter(string s) { foreach (char c in s) if (char.IsLetter(c)) return true; return false; }
    static bool EndsWithDigit(string s) => s.Length > 0 && char.IsDigit(s[^1]);

    /// <summary>Runs <paramref name="cased"/> on the text with every quoted part ("my heavy") set aside, then puts the quoted parts back as they were.</summary>
    static string KeepQuoted(string text, Func<string, string> cased)
    {
        if (text.IndexOf('"') < 0) return cased(text);
        var parts = new List<string>();
        string bare = QuotedPart.Replace(text, m => { parts.Add(m.Value); return Quoted.ToString(); });
        string done = cased(bare);
        int i = 0;
        var sb = new System.Text.StringBuilder(done.Length + text.Length);
        foreach (char c in done) sb.Append(c == Quoted && i < parts.Count ? parts[i++] : c.ToString());
        return sb.ToString();
    }

    /// <summary>The text without its quoted parts (what the case rules look at).</summary>
    static string Unquoted(string text) => text.IndexOf('"') < 0 ? text : QuotedPart.Replace(text, "");

    /// <summary>Title Case: each word capitalised except small words inside the text; an all-capitals source is lowered first; initialisms, fixed spellings, quoted parts and names of mixed case ("McKay") kept.</summary>
    public static string Title(string text) => string.IsNullOrEmpty(text) || !HasLetter(Unquoted(text)) ? text : KeepQuoted(text, TitleBare);

    static string TitleBare(string text)
    {
        bool caps = !HasLower(text);
        var words = text.Split(' ');
        int first = Array.FindIndex(words, w => w.Length > 0);
        int last = LastWord(words);
        for (int i = 0; i < words.Length; i++)
        {
            if (words[i].Length == 0) continue;
            string previous = i > 0 ? words[i - 1] : "";
            words[i] = caps && EndsWithDigit(previous) && Units.Contains(Bare(words[i])) ? words[i].ToLowerInvariant() : Word(words[i], caps, i == first, i == last, title: true, KeyLetter(words, i));
        }
        return string.Join(' ', words);
    }

    /// <summary>Title Case only for an all-capitals source (a text in words is kept as written).</summary>
    public static string TitleIfCaps(string text) => string.IsNullOrEmpty(text) || HasLower(Unquoted(text)) ? text : Title(text);

    /// <summary>A value as written; an all-capitals source becomes words: Title Case for names ("Seize Ground", "This PC Only"), lower case for units after a number ("4 s", "1600 x 900").</summary>
    public static string Value(string text) => string.IsNullOrEmpty(text) || !HasLetter(Unquoted(text)) || HasLower(Unquoted(text)) ? text : Title(text);

    /// <summary>Sentence case for an all-capitals source (the first letter of each sentence, initialisms, single letters and proper nouns in capitals, the rest lower); a text in words is kept as written.</summary>
    public static string Sentence(string text)
    {
        if (string.IsNullOrEmpty(text) || !HasLetter(Unquoted(text)) || HasLower(Unquoted(text))) return text;
        return KeepQuoted(text, SentenceBare);
    }

    static string SentenceBare(string text)
    {
        var words = text.Split(' ');
        int last = LastWord(words);
        bool start = true;
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w.Length == 0) continue;
            string previous = i > 0 ? words[i - 1] : "";
            words[i] = EndsWithDigit(previous) && Units.Contains(Bare(w)) ? w.ToLowerInvariant() : Word(w, true, start, i == last, title: false, KeyLetter(words, i));
            if (w.EndsWith('.') || w.EndsWith('!') || w.EndsWith('?') || w.EndsWith(':')) start = true; else if (HasLetter(w) || w.Contains(Quoted)) start = false;   // a quoted name starts the sentence too
        }
        string s = string.Join(' ', words);
        foreach (string noun in ProperNouns)
            s = Regex.Replace(s, @"(?<![\p{L}\p{N}])" + Regex.Escape(noun) + @"(?![\p{L}\p{N}])", noun, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return s;
    }

    static string Bare(string w) => w.Trim('(', ')', ',', '.', ':', '*', ';');

    /// <summary>One word (with any punctuation round it) in its case.</summary>
    static string Word(string w, bool fromCaps, bool first, bool last, bool title, bool key = false)
    {
        // Leading and trailing punctuation stays as it is ("(OVERLAY)", "EMBLEMS,", "PLAYERS'", "FORWARD+").
        int a = 0, b = w.Length;
        while (a < b && !char.IsLetterOrDigit(w[a])) a++;
        while (b > a && !char.IsLetterOrDigit(w[b - 1])) b--;
        if (a >= b) return w;
        string lead = w[..a], core = w[a..b], tail = w[b..];
        if (title && lead.Contains('(')) first = true;   // "(On Its Own)": the first word in a bracket is a first word
        // Hyphenated words: only the first part capitalised ("ANTI-ALIASING" -> "Anti-aliasing", as the approved M0 sheet shows); slashed words: each part as a word ("LAN/INTERNET"); a key chord: every key ("SHIFT+F" -> "Shift+F").
        if (core.Contains('-') && !Initialisms.Contains(core))
        {
            var parts = core.Split('-');
            for (int i = 0; i < parts.Length; i++) parts[i] = Word(parts[i], fromCaps, first && i == 0, last && i == parts.Length - 1, title && i == 0);
            return lead + string.Join('-', parts) + tail;
        }
        if (core.Contains('/'))
        {
            var parts = core.Split('/');
            for (int i = 0; i < parts.Length; i++) parts[i] = Word(parts[i], fromCaps, first || (title && i > 0) || (title && !SmallWords.Contains(parts[i])), last && i == parts.Length - 1, title);
            return lead + string.Join('/', parts) + tail;
        }
        if (core.Contains('+'))
        {
            var parts = core.Split('+');
            for (int i = 0; i < parts.Length; i++) parts[i] = Word(parts[i], fromCaps, true, true, true);
            return lead + string.Join('+', parts) + tail;
        }
        if (Initialisms.Contains(core)) return lead + (fromCaps ? core.ToUpperInvariant() : core) + tail;   // a source in words keeps its own spelling ("Esc")
        if (Spellings.TryGetValue(core, out var spelling)) return lead + spelling + tail;
        if (core.Any(char.IsDigit))
        {
            // "F10" keeps its letter; a count such as "4V4", "8V8" or "16X" is lowered ("4v4", "16x").
            if (fromCaps && char.IsDigit(core[0])) return lead + core.ToLowerInvariant() + tail;
            return lead + core + tail;
        }
        if (core.Length == 1)
        {
            // A single letter is a key, a lane or a point ("USE E", "LANE A", "SHIFT+F"): it stays a capital. Only the article "A" inside a text is lowered ("HOST A MATCH" -> "Host a Match"), never a
            // controller button or a lane ("PRESS A TO JOIN", "TEAM A 3": KeyLetter).
            if (!fromCaps) return lead + core + tail;
            bool article = (core == "A" || core == "a") && !first && !last && !key;
            return lead + (article ? "a" : core.ToUpperInvariant()) + tail;
        }
        if (!fromCaps && core.Skip(1).Any(char.IsUpper)) return lead + core + tail;   // a word of mixed case (a name) is kept
        string lower = fromCaps ? core.ToLowerInvariant() : core;
        bool capital = first || (title && (last || !SmallWords.Contains(lower)));
        string cased = capital ? char.ToUpperInvariant(lower[0]) + lower[1..] : lower;
        return lead + cased + tail;
    }
}
