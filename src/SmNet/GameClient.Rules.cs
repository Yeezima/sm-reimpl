using SmSim;

namespace SmNet;

/// <summary>
/// Host rules M1 (protocol 96; decision 2026-12-01-host-rules-match-chooser): the server's Challenge carries its content profile and the match's host rules. The client plays by
/// <c>RuleSet.Apply(its base config, the rules)</c> from then on and hashes that config for its Hello, so its prediction runs the server's respawn time, armour and perks. The
/// rules never touch the class, weapon or perk lists, so every index the client already holds stays valid. The networked view takes <see cref="Config"/> after the Challenge.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>The host rules the server sent (<see cref="RuleSet.Default"/> before the Challenge or from a server that sent the original rules).</summary>
    public RuleSet Rules => _config.Rules;

    /// <summary>Whether a Challenge's rules have been taken (the view adopts <see cref="Config"/> once this is true).</summary>
    public bool RulesReceived { get; private set; }

    /// <summary>The content profile the server named in its Challenge (null before one). Host rules M2: a client that follows profiles joins again on it (<see cref="SwitchProfileTo"/>).</summary>
    public ContentExtras? ServerContent { get; private set; }

    /// <summary>The content profile this client runs (its base config's, without the weather bit, which is not part of the join check).</summary>
    public ContentExtras OwnContent => _baseConfig.Extras & ~ContentExtras.Weather;

    /// <summary>
    /// Whether the server runs another content profile than this client (the weather bit aside): the join will be refused with a config mismatch, and
    /// <see cref="ConnectFailure.RejectText(RejectReason?, string?, ContentExtras?, ContentExtras)"/> says which profile to pick.
    /// </summary>
    public bool ProfileDiffers => ServerContent is { } server && (server & ~ContentExtras.Weather) != OwnContent;

    /// <summary>
    /// Takes a Challenge's profile and rules; false when the join stops here: the client refused with <see cref="RejectReason.RulesUnreadable"/> (review F2/F4) when the rules blob cannot be read
    /// by this build or holds a rule this build does not apply yet (<see cref="RuleSet.Validate"/>; never a config mismatch, so the Musou join retry never acts on it), or, for a client that
    /// follows profiles (host rules M2), a config mismatch when the server plays another Classic PvP profile (<see cref="SwitchProfileTo"/> set when it joins again on it).
    /// </summary>
    bool TakeChallengeRules(Challenge c)
    {
        ServerContent = c.Content;
        if (!RuleSetCodec.TryDecode(c.RulesBlob, out var rules, out string error) || !rules.Validate(out error))
        {
            Status = ClientStatus.Rejected; RejectedBecause = RejectReason.RulesUnreadable;
            RejectDetail = error;
            return false;
        }
        _config = RuleSet.Apply(_baseConfig, rules);
        ResetTuning();   // tuning-panel (protocol 101): a new Challenge starts with no live tuning set (GameClient.Tune.cs)
        RulesReceived = true;
        if (_options.FollowServerProfile && ProfileDiffers)
        {
            // Host rules M2: the server plays another profile. Stop before the Hello (the server would refuse it) and say which profile to join again with; a build that cannot play it is refused at once, so nothing loops.
            switch (ProfileFollow.Decide(c.Content, OwnContent, ContentExtras.Compiled, _options.ProfileSwitchesSoFar))
            {
                case ProfileFollowDecision.Switch:
                    SwitchProfileTo = c.Content;
                    Status = ClientStatus.Rejected; RejectedBecause = RejectReason.ConfigMismatch; RejectDetail = $"the server plays the {ContentProfiles.Name(c.Content)} profile; joining again on it";
                    return false;
                case ProfileFollowDecision.Refuse:
                    Status = ClientStatus.Rejected; RejectedBecause = RejectReason.ConfigMismatch;
                    RejectDetail = _options.ProfileSwitchesSoFar >= ProfileFollow.MaxSwitches ? $"the server plays the {ContentProfiles.Name(c.Content)} profile; {ProfileFollow.MaxSwitches} switches in a row did not reach the match" : null;
                    return false;
                // Join: Musou Mode and Warfront are never followed; the Hello goes on and the server's own refusal (or the Musou join retry) speaks
            }
        }
        return true;
    }

    /// <summary>
    /// Host rules M2: the content profile this join stopped for (<see cref="ClientOptions.FollowServerProfile"/>): the server's, which the client's owner joins again with (a new client on that
    /// profile); null when the join did not stop for a profile.
    /// </summary>
    public ContentExtras? SwitchProfileTo { get; private set; }

    /// <summary>
    /// Host rules review F1 (client side): a Challenge-kind packet with this client's nonce that does not parse comes from a server of another protocol (its Challenge layout
    /// differs): refused as <see cref="RejectReason.ProtocolMismatch"/> at once instead of waiting for the connect timeout.
    /// </summary>
    void RefuseUnreadableChallenge(ReadOnlySpan<byte> packet)
    {
        if (Status != ClientStatus.Connecting || Protocol.PeekChallengeNonce(packet) != _nonce) return;
        Status = ClientStatus.Rejected; RejectedBecause = RejectReason.ProtocolMismatch;
        RejectDetail = "the server's join answer is from another protocol";
    }
}
