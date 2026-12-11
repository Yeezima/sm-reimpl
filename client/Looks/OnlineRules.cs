using SmNet;

namespace SmClient.Looks;

/// <summary>
/// classic-ui-m4: the engine-free rules of the online pages and the CONNECTING page (tests link this file; no Godot types here). Ours.
/// </summary>
public static class OnlineRules
{
    /// <summary>The CONNECTING page's preference line ("Seize Ground preferred"); empty for a direct join or an unknown mode.</summary>
    public static string PreferredLine(string? mode) => mode switch
    {
        "seize" => "Seize Ground preferred",
        "annihilation" => "Annihilation preferred",
        _ => "",
    };

    /// <summary>
    /// The CONNECTING page's title for a failed join: "Could not join" (a local error, such as a map this PC would not load), "No answer" (nothing answered within the connect timeout),
    /// "Server full", "Another version" (a protocol refusal), "Refused" (any other refusal), "Connection lost" (the server went quiet after answering).
    /// </summary>
    public static string FailureTitle(ClientStatus? status, RejectReason? reason, bool localError) => (localError, status, reason) switch
    {
        (true, _, _) => "Could not join",
        (_, ClientStatus.NoAnswer, _) => "No answer",
        (_, ClientStatus.Rejected, RejectReason.ServerFull) => "Server full",
        (_, ClientStatus.Rejected, RejectReason.ProtocolMismatch) => "Another version",
        (_, ClientStatus.Rejected, _) => "Refused",
        (_, ClientStatus.Disconnected, _) => "Connection lost",
        _ => "Could not join",
    };

    /// <summary>What the CONNECTING page shows this frame.</summary>
    public enum Show { Nothing, Connecting, Failed }

    /// <summary>
    /// The page over a join: CONNECTING while the client waits for the server's first answer; FAILED once the join failed (a refusal, no answer, a lost server, a load error); nothing (hidden) once the
    /// server has answered (the map's loading screen takes over; a refusal after the answer shows the page again) or when there is no networked view.
    /// </summary>
    public static Show PageFor(bool hasView, bool failed, bool stillConnecting, bool serverAnswered) =>
        !hasView ? Show.Nothing : failed ? Show.Failed : stillConnecting && !serverAnswered ? Show.Connecting : Show.Nothing;

    /// <summary>
    /// The public lobby's line of join choices beside the local player: the side preference and spectating when they are not the defaults ("Side: Chaos", "Spectating"); empty with Auto and
    /// playing. <paramref name="side"/>: 0 Auto, 1 Space Marines, 2 Chaos.
    /// </summary>
    public static string ChoicesLine(int side, bool spectate) =>
        spectate ? "Spectating" : side switch { 1 => "Side: Space Marines", 2 => "Side: Chaos", _ => "" };
}
