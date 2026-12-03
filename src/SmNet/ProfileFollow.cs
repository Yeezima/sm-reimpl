using SmSim;

namespace SmNet;

/// <summary>What a client does when the server's Challenge names another content profile (<see cref="ProfileFollow.Decide"/>).</summary>
public enum ProfileFollowDecision
{
    /// <summary>Join as it is: the same profile (weather aside), or a Musou Mode or Warfront profile on either side, which is never followed (the server's own refusal, or the Musou join retry, speaks).</summary>
    Join,
    /// <summary>Stop this join and join again on the server's profile.</summary>
    Switch,
    /// <summary>Stop this join with the refusal line: this build cannot play the server's profile (a build without added content, an unknown flag), or the switches ran out.</summary>
    Refuse,
}

/// <summary>
/// Host rules M2 (owner 2026-12-01, verbatim: "Players automatically swap to the server they joins active profile, and follow it if it changes later"; lead: the auto-switch does not overwrite
/// the remembered lobby profile, it lasts for that server only). Engine-free: the Godot client's join and its rotation rejoin follow a Classic PvP server's profile, so a profile that changes at
/// a match boundary (the supervisor starting a NEW MATCH on another profile) is followed by the rejoin's own Challenge. Musou Mode and Warfront are never joined this way; a build without added
/// content gets the clear refusal ("This build plays Faithful only.") and never loops; at most <see cref="MaxSwitches"/> switches in a row without a join that worked (the count rides in
/// <see cref="ClientOptions.ProfileSwitchesSoFar"/>, so this is the rule the client runs). A Musou Mode or Warfront client never follows a Classic PvP server either (lead ruling 2026-12-03).
/// </summary>
public static class ProfileFollow
{
    /// <summary>Switches in a row (no join in between that reached the match) after which the client stops following and shows the refusal line (ours).</summary>
    public const int MaxSwitches = 3;

    /// <summary>
    /// The decision for a Challenge's <paramref name="server"/> profile and the client's <paramref name="own"/> (weather aside: it is not part of the join check). <paramref name="switchesSoFar"/>: the
    /// switches already made in a row for this join.
    /// </summary>
    public static ProfileFollowDecision Decide(ContentExtras server, ContentExtras own, bool extrasCompiled, int switchesSoFar = 0)
    {
        if (Joined(server) == Joined(own)) return ProfileFollowDecision.Join;
        if ((server & (ContentExtras.Musou | ContentExtras.Warfront)) != 0) return ProfileFollowDecision.Join;   // never auto-joined
        if ((own & (ContentExtras.Musou | ContentExtras.Warfront)) != 0) return ProfileFollowDecision.Join;   // nor left (lead ruling 2026-12-03: Musou Mode and Warfront stay apart from Classic PvP; the server's refusal speaks)
        if (Joined(server) != ContentExtras.None && !extrasCompiled) return ProfileFollowDecision.Refuse;   // "This build plays Faithful only."
        if ((server & ~ContentExtras.Known) != 0) return ProfileFollowDecision.Refuse;   // a flag this build does not know
        return switchesSoFar >= MaxSwitches ? ProfileFollowDecision.Refuse : ProfileFollowDecision.Switch;
    }

    static ContentExtras Joined(ContentExtras extras) => extras & ~ContentExtras.Weather;
}
