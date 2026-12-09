namespace SmSim;

/// <summary>
/// The one rule for a player's display name text (batch 11, the nickname; owner cards 38 and 39, 2026-12-09: "Up to 24, anything ASCII"; ours): printable ASCII (0x20 to 0x7E) and nothing
/// else, leading and trailing spaces trimmed, at most <see cref="MaxLength"/> characters. No duplicate suffix and no word filter. Engine-free and in the shared base library, so the server
/// (<c>SmNet.PlayerNames.Sanitise</c>), the wire, the client's options file and the Options field all clean a name the same way. The simulation never reads it.
/// </summary>
public static class PlayerNameText
{
    /// <summary>The longest name on the wire and on screen (characters; the wire limit of protocol 41).</summary>
    public const int MaxLength = 24;

    /// <summary>Whether <paramref name="c"/> may stand in a name: a printable ASCII character, space included.</summary>
    public static bool Allowed(char c) => c is >= ' ' and <= '~';

    /// <summary>
    /// <paramref name="raw"/> as a name may travel and be drawn: every character that is not printable ASCII dropped, leading spaces dropped, at most <see cref="MaxLength"/> characters kept,
    /// trailing spaces dropped. Null gives "" (an empty name: the player shows as "P&lt;id&gt;").
    /// </summary>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return "";
        var sb = new System.Text.StringBuilder(System.Math.Min(raw.Length, MaxLength));
        foreach (char c in raw)
        {
            if (sb.Length >= MaxLength) break;
            if (!Allowed(c) || (c == ' ' && sb.Length == 0)) continue;
            sb.Append(c);
        }
        return sb.ToString().TrimEnd(' ');
    }

    /// <summary>
    /// <paramref name="typed"/> as the Options field keeps it while the player types: only the characters that may stand in a name, at most <see cref="MaxLength"/> of them, spaces where they
    /// were (the trim happens when the name is kept, <see cref="Clean"/>), so the caret does not jump while a space is typed.
    /// </summary>
    public static string Typing(string? typed)
    {
        if (string.IsNullOrEmpty(typed)) return "";
        var sb = new System.Text.StringBuilder(System.Math.Min(typed.Length, MaxLength));
        foreach (char c in typed) { if (sb.Length >= MaxLength) break; if (Allowed(c)) sb.Append(c); }
        return sb.ToString();
    }
}
