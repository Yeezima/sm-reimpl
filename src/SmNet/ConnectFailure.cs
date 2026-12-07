using SmSim;

namespace SmNet;

/// <summary>
/// fix/connect-timeout (the owner's report of the tester release: "i just sit here like this forever"): what a join that goes nowhere tells the player.
/// A client whose Hellos get no answer gives up after <see cref="DefaultTimeout"/> (ours) instead of showing "Connecting" forever; a server that refuses
/// says why in plain words. Engine-free; the networked view shows these lines with Esc back to the menu.
/// </summary>
public static class ConnectFailure
{
    /// <summary>
    /// How long a connecting client waits for any answer to its Hellos (ours; spec "Connect timeout"). A server of this version answers the first Hello at once
    /// (a Challenge); 10 s covers a slow or lossy link many times over, and the map load a Challenge starts is not counted.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Whether a wait that began at <paramref name="since"/> has run out at <paramref name="now"/> (strictly longer than <paramref name="timeout"/>).</summary>
    public static bool TimedOut(TimeSpan now, TimeSpan since, TimeSpan timeout) => now - since > timeout;

    /// <summary>The line for a server that never answered.</summary>
    public static string NoAnswerText(string target) =>
        $"No answer from {target}. Is a server running there, and is it the same version as yours?";

    /// <summary>The line for a refusal: the reason in plain words, then the server's own detail when it sent one.</summary>
    public static string RejectText(RejectReason? reason, string? detail)
    {
        string plain = reason switch
        {
            RejectReason.ProtocolMismatch => "The server runs another version of the game. Everyone in a match needs the same version",
            RejectReason.ContentMismatch => "The server's game files differ from yours",
            RejectReason.ConfigMismatch => "Enable extended mode before reconnecting to the server",
            RejectReason.MapMismatch => "The server's map could not be loaded here, or differs from yours",
            RejectReason.ServerFull => "The server is full",
            RejectReason.RulesUnreadable => RulesUnreadableText.TrimEnd('.'),
            RejectReason.Kicked => "The developer tools removed you from the match",   // protocol 97: only bots are kicked
            null => "The server refused to let you in",
            _ => $"The server refused to let you in ({reason})",
        };
        return reason == RejectReason.ConfigMismatch || string.IsNullOrWhiteSpace(detail) ? plain + "." : $"{plain} ({detail.Trim()}).";   // the owner, 2026-11-02: that one line alone
    }

    /// <summary>Host rules review F2: the line for a server whose host rules this version cannot read (another rules version, a damaged blob, or a rule this build does not apply yet).</summary>
    public const string RulesUnreadableText = "The server's host rules cannot be read by this version.";

    /// <summary>
    /// Host rules M1 (protocol 96): the refusal line when the Challenge named the server's content profile. A config mismatch between two profiles says what to do in words the player
    /// can act on (lead ruling 2026-12-02): the lobby's choice for a profile the lobby offers (FAITHFUL, EXTENDED), "This server runs another content profile (name)." for any other,
    /// and "This build plays Faithful only." in a build without added content. An unreadable rules blob (<see cref="RejectReason.RulesUnreadable"/>) reads
    /// <see cref="RulesUnreadableText"/>; anything else reads as <see cref="RejectText(RejectReason?, string?)"/>. Host rules M2: the Godot client follows a Classic PvP server's profile by itself
    /// (<see cref="ProfileFollow"/>), so the lobby line shows only where it does not (Musou Mode, Warfront, too many switches in a row, <c>--no-profile-follow</c>); a config mismatch between two
    /// clients of the same profile reads <see cref="SettingsDifferText"/> (another build, or a restore switch on one side), never the old "Enable extended mode" line.
    /// </summary>
    public static string RejectText(RejectReason? reason, string? detail, ContentExtras? serverContent, ContentExtras ownContent, bool extrasCompiled = true)
    {
        if (reason == RejectReason.RulesUnreadable) return RulesUnreadableText;
        if (reason == RejectReason.ConfigMismatch && serverContent is { } server && Joined(server) != Joined(ownContent))
        {
            if (!extrasCompiled) return "This build plays Faithful only.";
            string theirs = ProfileName(server);
            if (theirs is ContentProfiles.Faithful or ContentProfiles.Extended)
                return $"The server plays the {Title(theirs)} content profile and you run {Title(ProfileName(ownContent))}: choose {theirs.ToUpperInvariant()} in the lobby before reconnecting.";
            return $"This server runs another content profile ({theirs}).";
        }
        if (reason == RejectReason.ConfigMismatch && serverContent is not null) return SettingsDifferText;   // host rules M2: the same profile, so something else in the config differs
        return RejectText(reason, detail);
    }

    /// <summary>Host rules M2: the line for a config mismatch between a client and server of the same content profile.</summary>
    public const string SettingsDifferText = "The server's game settings differ from yours (another build, or a test switch on one side). Everyone in a match needs the same build and switches.";

    static ContentExtras Joined(ContentExtras extras) => extras & ~ContentExtras.Weather;   // weather is not part of the join check

    /// <summary>A profile's name: extended with or without the weather bit is "extended".</summary>
    static string ProfileName(ContentExtras extras)
    {
        var named = Joined(extras);
        if (named == Joined(ContentExtras.All)) named = ContentExtras.All;
        return ContentProfiles.Name(named);
    }

    static string Title(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];
}
