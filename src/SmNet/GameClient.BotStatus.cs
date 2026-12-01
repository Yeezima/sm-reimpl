namespace SmNet;

/// <summary>
/// Protocol 96 (the Classic bot overhaul M0): a test bot's preset key and skill step to the server (<see cref="BotStatus"/>). The caller hands its current status every frame; a change goes
/// out at once with the next revision, and the same status again once a second (<see cref="BotStatusRepeat"/>), so a lost datagram costs at most a second.
/// </summary>
public sealed partial class GameClient
{
    /// <summary>How often an unchanged bot status is sent again.</summary>
    public static readonly TimeSpan BotStatusRepeat = TimeSpan.FromSeconds(1);

    ushort _botStatusRevision;
    (string Key, byte Step, byte Flags)? _botStatusSent;
    TimeSpan _botStatusSentAt = TimeSpan.MinValue;

    /// <summary>The bot status last sent (null: none yet).</summary>
    public (string Key, byte Step, byte Flags)? BotStatusSent => _botStatusSent;

    /// <summary>
    /// Offers this bot's current status (<paramref name="key"/>: its preset key, "" none; <paramref name="step"/>: its skill step 1..5, 0 none; <paramref name="lookNow"/>: show the pending Setup look at once). Sends it when it changed or a second has passed;
    /// true when a datagram went out. Nothing is sent unless connected as a bot player (<see cref="ClientOptions.Bot"/>), or for a key the wire cannot carry.
    /// </summary>
    public bool SendBotStatus(string key, int step, bool lookNow = false)
    {
        if (Status != ClientStatus.Connected || _options.Observer || !_options.Bot || !BotStatus.ValidKey(key) || step is < 0 or > Protocol.MaxSkillStep) return false;
        var status = (key, (byte)step, lookNow ? BotStatus.LookNow : (byte)0);
        var now = _clock.Now;
        if (_botStatusSent == status && now - _botStatusSentAt < BotStatusRepeat) return false;
        if (_botStatusSent != status) _botStatusRevision++;
        _botStatusSent = status; _botStatusSentAt = now;
        _transport.Send(Protocol.Write(new BotStatus(_session, _botStatusRevision, (byte)step, key, status.Item3)));
        return true;
    }

    /// <summary>
    /// The options this client joined with (read-only): a bot's preset change re-sends its loadout with the appearances of its Hello (<see cref="ChangeSetup"/> needs them).
    /// </summary>
    public ClientOptions JoinOptions => _options;
}
