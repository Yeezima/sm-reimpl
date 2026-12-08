namespace SmContent;

/// <summary>
/// A reward the HUD shows on a reward line (ui/hud-2): its experience, the HUD movie's icon frame, and the name's locale id (with an English fallback for an install without the file).
/// <paramref name="DescriptionId"/> (headshot medal, 2026-11-07): the data's <c>display_description</c> locale id shown under the line (0: none); the text comes only from the install.
/// </summary>
public sealed record RewardSpec(string Key, string Name, int NameId, string Frame, int Experience, int DescriptionId = 0);

/// <summary>One reward earned: <see cref="Spec"/> and, for a kill streak, the streak's length.</summary>
public sealed record RewardEarned(RewardSpec Spec, int Count = 0);

/// <summary>
/// The rewards of <c>xp_settings_pvp/rewards</c> (global attribute data) that a client can know from what is on the wire (ui/hud-2): the kill's own reward line, headshot, double to mega kill,
/// killstreak, revenge, avenger, grudge and victory in death; since the fidelity close-out (2026-12-08) also the round win (the match's winner) and the assist (the own scoreboard row's count). Values (experience, icon frame, name id) and criteria are the data's; the rest of the table (captures, savior, variety,
/// long shot, death from below and above, reinforcement, flag rewards) needs what the client does not receive (who damaged whom, who captured, distances, hit zones of others'
/// shots) and is not reproduced. The kill line's 50 is not in the table: measured on the reference footage.
/// </summary>
public static class RewardTable
{
    /// <summary><c>xp_settings_pvp/multi_kill_interval</c>: kills this close together (seconds) make a double, triple, quad or mega kill.</summary>
    public const double MultiKillInterval = 2.0;

    /// <summary>The avenger's window (<c>avenger</c>: <c>reward_criteria</c> 5 with <c>less_than_or_equal_to</c>: seconds since the opponent killed a teammate; the unit is <b>interpretation</b>).</summary>
    public const double AvengerWindow = 5.0;

    /// <summary>The grudge's kill count (<c>reward_criteria</c> 5, <c>equal_to</c>): the fifth kill of the same opponent in a round.</summary>
    public const int GrudgeKills = 5;

    public static readonly RewardSpec Kill = new("kill", "Kill", 121089, "mp_bonus_kill", 50);
    public static readonly RewardSpec Headshot = new("headshot", "Headshot", 105720, "mp_bonus_headshot", 35);
    /// <summary>
    /// A headshot kill's one line (owner, 2026-10-30): the headshot's icon and name instead of the plain kill line, with the experience of both (the data grants the kill's 50 and the headshot's 35;
    /// the owner, 2026-11-07: "+50 points" for the headshot, <see cref="SmSim.ScoreRules.HeadshotScore"/>: one line of 100) and the data's description (105721) under it. The server says which
    /// kill was a headshot (protocol 64).
    /// </summary>
    public static readonly RewardSpec HeadshotKill = new("headshot kill", "Headshot", 105720, "mp_bonus_headshot", SmSim.ScoreRules.KillScore + SmSim.ScoreRules.HeadshotScore, DescriptionId: 105721);
    public static readonly RewardSpec DoubleKill = new("double kill", "Double Kill", 105730, "player_track_doublekill", 100);
    public static readonly RewardSpec TripleKill = new("triple kill", "Triple Kill", 105731, "mp_bonus_multikill", 300);
    public static readonly RewardSpec QuadKill = new("quad kill", "Quad Kill", 105732, "player_track_quadkill", 400);
    public static readonly RewardSpec MegaKill = new("mega kill", "Mega Kill", 105733, "player_track_megakill", 500);
    public static readonly RewardSpec Revenge = new("revenge", "Revenge", 105734, "player_track_revenge", 50);
    public static readonly RewardSpec Avenger = new("avenger", "Avenger", 105717, "mp_bonus_avenger", 25);
    public static readonly RewardSpec Grudge = new("grudge", "Grudge", 105719, "player_track_grudge", 25);
    public static readonly RewardSpec VictoryInDeath = new("victory in death", "Victory In Death", 121087, "mp_bonus_victory_in_death", 50);
    public static readonly RewardSpec MaxKillstreak = new("killmax", "Max Killstreak", 105729, "player_track_kill_max", 500);
    public static readonly RewardSpec KillstreakCap = new("killstreak cap", "Max Killstreak", 105729, "player_track_kill_max", 50);

    /// <summary>
    /// Fidelity close-out (2026-12-08): the round win (<c>rewards/round win</c>: "Defeat the opposing team in a multiplayer game", <c>won_round</c>, 250 bonus experience, icon frame
    /// <c>mp_bonus_won_round</c>, name 121379, description 121380). Shown on the winners' reward line when the match ends; it is not added to the scoreboard's score (that stays the server's).
    /// </summary>
    public static readonly RewardSpec RoundWin = new("round win", "Round Win", 121379, "mp_bonus_won_round", 250, DescriptionId: 121380);

    /// <summary>
    /// Fidelity close-out (2026-12-08): an assist's line. The table has no assist reward entry: <c>xp_settings_pvp/assists</c> pays <c>experience_percentage</c> 25 / 50 / 75 at
    /// <c>damage_ratio</c> 0.25 / 0.5 / 0.75; the server counts assists at the lowest ratio only (<see cref="SmSim.ScoreRules.AssistShare"/>), so the line pays the first tier: 25 % of the kill
    /// line's 50, rounded up to 13 (<see cref="AssistExperience"/>; the base of the percentage is <b>interpretation</b>). The name is locale 121090 "Assist" (beside 121089 "Kill"); the icon frame
    /// <c>mp_bonus_assist</c> is a guess (a movie without it draws the skull).
    /// </summary>
    public static readonly RewardSpec Assist = new("assist", "Assist", 121090, "mp_bonus_assist", AssistExperience);

    /// <summary><c>xp_settings_pvp/assists</c>' first tier (<c>experience_percentage</c> 25) of the kill line's 50: 12.5, rounded up (ours).</summary>
    public const int AssistExperience = 13;

    /// <summary>
    /// Fidelity close-out review (2026-12-08): the round win and assist lines come from the PvP table (<c>xp_settings_pvp</c>), so they show only in Classic PvP (Annihilation, Seize Ground):
    /// never in Musou Mode or Warfront (<see cref="SmSim.ContentExtras.Musou"/>, which Warfront's profile carries too).
    /// </summary>
    public static bool ClassicPvpLines(SmSim.ContentExtras extras) => !extras.HasFlag(SmSim.ContentExtras.Musou);

    /// <summary>Whether the viewer gets the round win line when the match ends: a victory, with a side (a free-for-all has no winning team), in Classic PvP (<see cref="ClassicPvpLines"/>).</summary>
    public static bool RoundWinShown(SmSim.MatchResult result, SmSim.Team own, SmSim.ContentExtras extras) =>
        result == SmSim.MatchResult.Victory && own != SmSim.Team.None && ClassicPvpLines(extras);

    /// <summary>
    /// Experience of the kill streak's steps <c>killstreak x3</c> .. <c>x9</c> (50, 75, ... 200); the line shows the displayed entry's name "Killstreak" (<c>killstreak</c> is the only streak
    /// entry shown; <b>interpretation</b>: the step's own experience, the data's <c>cumulative</c> display type read as "per step").
    /// </summary>
    public static RewardSpec KillstreakStep(int n) => new("killstreak x" + n, "Killstreak", 121375, "mp_bonus_killstreak_" + n, 50 + 25 * (n - 3));

    /// <summary>Every spec the tracker can earn, the streak steps 3 to 9 included (for tests and for warming the names).</summary>
    public static IReadOnlyList<RewardSpec> All { get; } = BuildAll();

    static IReadOnlyList<RewardSpec> BuildAll()
    {
        var l = new List<RewardSpec> { Kill, Headshot, HeadshotKill, DoubleKill, TripleKill, QuadKill, MegaKill, Revenge, Avenger, Grudge, VictoryInDeath, MaxKillstreak, KillstreakCap, RoundWin, Assist };
        for (int n = 3; n <= 9; n++) l.Add(KillstreakStep(n));
        return l;
    }
}

/// <summary>
/// Works out the reward lines of the own player's kills from the kill feed (ui/hud-2; pure rules, the HUD feeds it). Everything it needs is on the wire: who killed whom (every client
/// sees every death), the own player's death, and (for the headshot) the own hit reports. The rules are the data's descriptions of <c>xp_settings_pvp/rewards</c>
/// (<see cref="RewardTable"/>): the order the lines are listed in and the streak's reset are ours.
/// </summary>
public sealed class RewardTracker
{
    string? _lastKiller;
    readonly Dictionary<string, double> _teamLossBy = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> _killsOf = new(StringComparer.Ordinal);
    int _streak, _multi;
    double _lastKillAt = double.NegativeInfinity;

    /// <summary>The own kill streak: kills in a row since the last death.</summary>
    public int Streak => _streak;

    /// <summary>A new round or match: counts of grudges and streaks start afresh.</summary>
    public void Reset()
    {
        _lastKiller = null; _teamLossBy.Clear(); _killsOf.Clear(); _streak = 0; _multi = 0; _lastKillAt = double.NegativeInfinity;
    }

    /// <summary>The own player died (killed by <paramref name="killer"/>, null when unknown): the streak ends and the killer is the one to take revenge on.</summary>
    public void OwnDied(string? killer)
    {
        _streak = 0; _multi = 0;
        _lastKiller = string.IsNullOrEmpty(killer) ? null : killer;
    }

    /// <summary>An opponent killed a teammate (not the own player) at <paramref name="now"/>: killing that opponent soon after earns the avenger.</summary>
    public void TeammateKilledBy(string killer, double now)
    {
        if (!string.IsNullOrEmpty(killer)) _teamLossBy[killer] = now;
    }

    /// <summary>Someone died (any side): a killer who died before the own player could take revenge is no longer owed.</summary>
    public void Died(string victim)
    {
        if (_lastKiller == victim) _lastKiller = null;
    }

    /// <summary>
    /// The own player killed <paramref name="victim"/> at <paramref name="now"/>: the lines to show, the kill's own first. <paramref name="headshot"/>: the killing hit was on the head;
    /// <paramref name="ownAlive"/>: false for a kill made after the own death (a thrown grenade or a blast: victory in death).
    /// </summary>
    public IReadOnlyList<RewardEarned> OwnKill(string victim, double now, bool headshot, bool ownAlive)
    {
        var list = new List<RewardEarned> { new(headshot ? RewardTable.HeadshotKill : RewardTable.Kill) };
        if (_lastKiller == victim) { list.Add(new(RewardTable.Revenge)); _lastKiller = null; }
        if (_teamLossBy.TryGetValue(victim, out double at) && now - at <= RewardTable.AvengerWindow && now >= at) { list.Add(new(RewardTable.Avenger)); _teamLossBy.Remove(victim); }
        _killsOf[victim] = _killsOf.GetValueOrDefault(victim) + 1;
        if (_killsOf[victim] == RewardTable.GrudgeKills) list.Add(new(RewardTable.Grudge));
        if (!ownAlive) list.Add(new(RewardTable.VictoryInDeath));
        _multi = now - _lastKillAt <= RewardTable.MultiKillInterval ? _multi + 1 : 1;
        _lastKillAt = now;
        switch (_multi)
        {
            case 2: list.Add(new(RewardTable.DoubleKill)); break;
            case 3: list.Add(new(RewardTable.TripleKill)); break;
            case 4: list.Add(new(RewardTable.QuadKill)); break;
            case 5: list.Add(new(RewardTable.MegaKill)); break;
        }
        if (ownAlive) _streak++;
        if (_streak is >= 3 and <= 9) list.Add(new(RewardTable.KillstreakStep(_streak), _streak));
        else if (_streak == 10) list.Add(new(RewardTable.MaxKillstreak, _streak));
        else if (_streak > 10) list.Add(new(RewardTable.KillstreakCap, _streak));
        Died(victim);
        return list;
    }
}

/// <summary>
/// Fidelity close-out (2026-12-08): the own assists seen on the scoreboard (protocol 64 carries each player's assist count, about once a second). <see cref="Observe"/> says how many
/// assists were added since the last look, for the reward line; the first look and any drop (a new round, a reconnect) only set the baseline. Lines come only while <c>counting</c>
/// (the match is in play or just ended), so a late join never shows the assists made before it.
/// </summary>
public sealed class AssistWatch
{
    int _last = -1;

    /// <summary>The new assists in <paramref name="assists"/> (the own row's count; null when the row is not known) since the last call.</summary>
    public int Observe(int? assists, bool counting)
    {
        if (assists is not { } now) return 0;
        int before = _last;
        _last = now;
        if (before < 0 || now <= before || !counting) return 0;
        return Math.Min(now - before, 4);   // at most the four lines the HUD keeps
    }

    /// <summary>Forgets the baseline (a new connection).</summary>
    public void Reset() => _last = -1;
}
