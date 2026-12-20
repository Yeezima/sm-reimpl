using System.Numerics;

namespace SmSim;

/// <summary>
/// W4b fidelity close-out (protocol 98; the owner's picks of 2026-12-08, items 9 and 11): the rewards of <c>xp_settings_pvp/rewards</c> that only the server can decide (who stood in a point when it
/// flipped, who damaged whom, where a respawn landed, how far a kill was). The values (experience, name, icon) are the data's (SmContent <c>ServerRewardTable</c>); the criteria the data gives as a
/// number with no unit are read as <see cref="ServerRewards"/> says, and the rules the data does not define at all are ours (spec/behavior.md "W4b: server rewards").
/// </summary>
public enum RewardKind : byte
{
    /// <summary><c>rewards/cap</c> "Point Capture" (200 base experience): a Seize Ground point captured.</summary>
    Capture = 1,
    /// <summary><c>rewards/uncap</c> "Point Uncapture" (50 base): an enemy point neutralised.</summary>
    Uncapture = 2,
    /// <summary><c>rewards/savior</c> "Savior" (50 bonus): an opponent killed who damaged a teammate within <see cref="TuneScoringConstants.SaviorWindow"/>.</summary>
    Savior = 3,
    /// <summary><c>rewards/reinforcement</c> "Reinforcement" (50 bonus): a teammate respawned at the player's Teleport Homer.</summary>
    Reinforcement = 4,
    /// <summary><c>rewards/death from above</c> "Death From Above" (35 bonus): an opponent killed by a jump-pack landing.</summary>
    DeathFromAbove = 5,
    /// <summary><c>rewards/long shot</c> "Long Shot" (25 bonus): an opponent shot dead from at least <see cref="TuneScoringConstants.LongShotDistance"/>.</summary>
    LongShot = 6,
}

/// <summary>One reward the server gave: <paramref name="Sequence"/> counts rewards in this world from 1 (the wire carries it modulo 65536 so a client drops repeats).</summary>
public readonly record struct RewardEvent(int Sequence, uint Tick, int Player, RewardKind Kind);

/// <summary>The criteria of the server's rewards (spec/behavior.md "W4b: server rewards").</summary>
public static class ServerRewards
{
    /// <summary>The highest <see cref="RewardKind"/> this protocol knows.</summary>
    public const RewardKind MaxKind = RewardKind.LongShot;

    /// <summary>Whether a byte names a reward this protocol knows.</summary>
    public static bool IsKnown(RewardKind kind) => kind is >= RewardKind.Capture and <= MaxKind;

    /// <summary>
    /// The default of the savior window: <c>rewards/savior/reward_criteria</c> 5 with <c>less_than_or_equal_to</c>, read as seconds since the opponent last damaged a teammate (interpretation, as the
    /// avenger's 5). Readers use <see cref="TuneScoringConstants.SaviorWindow"/> (tuning-panel M3d).
    /// </summary>
    public const float DefaultSaviorWindow = 5f;

    /// <summary>
    /// The default of the long-shot distance: <c>rewards/long shot/reward_criteria</c> 75 with <c>greater_than_or_equal_to</c>, read as metres between killer and victim (interpretation), measured
    /// at shot time (<see cref="KillDistance"/>). Readers use <see cref="TuneScoringConstants.LongShotDistance"/> (tuning-panel M3d).
    /// </summary>
    public const float DefaultLongShotDistance = 75f;

    /// <summary>
    /// The Long Shot's distance for a kill (batch 8, W4b review L3): the fatal hit's own shot-time distance (<see cref="HitEvent.ShotDistance"/>: a ray or cone shot along the shot with the victim
    /// rewound, as the hit itself used; a projectile from its muzzle at launch to the victim at the impact or blast), so a killer who moved, died or respawned after firing is measured where the
    /// shot left (a lingering area's later applications from the launch point, b8b). Only a hit without one falls back to the killer's and victim's positions at the end of the kill tick (as before).
    /// </summary>
    public static float KillDistance(HitEvent? fatal, Vector3 killerAtTickEnd, Vector3 victimAtTickEnd) =>
        fatal is { ShotDistance: >= 0f } h && float.IsFinite(h.ShotDistance) ? h.ShotDistance : Vector3.Distance(killerAtTickEnd, victimAtTickEnd);

    /// <summary>
    /// The rewards of a hostile kill by its cause and the killer-to-victim distance (metres), besides the savior: Death From Above for a jump-pack landing's kill (the data: "a Jump Pack ground
    /// pound"; the simulation's landing blast stands for it, interpretation), Long Shot for a weapon's kill from at least the config's long-shot distance
    /// (<see cref="TuneScoringConstants.LongShotDistance"/>; thrown items, melee, landings and perk blasts never: ours).
    /// </summary>
    public static IEnumerable<RewardKind> ForKill(SimConfig c, KillCause cause, float distance)
    {
        if (cause == KillCause.JumpPack) yield return RewardKind.DeathFromAbove;
        if (cause == KillCause.Weapon && distance >= c.Tunables.Scoring.LongShotDistance) yield return RewardKind.LongShot;
    }
}

/// <summary>The server's rewards and the per-player point counters (W4b).</summary>
public sealed partial class World
{
    /// <summary>Rewards kept for the clients (ours: as <see cref="KillMemoryTicks"/>, so each is sent with several snapshots).</summary>
    public const int RewardMemoryTicks = KillMemoryTicks;

    readonly List<RewardEvent> _recentRewards = new();
    int _rewardSequence;
    /// <summary>Per attacker, the last tick it damaged each other player in its current life (savior).</summary>
    readonly Dictionary<int, Dictionary<int, uint>> _lastDamageTick = new();

    /// <summary>The rewards of the last <see cref="RewardMemoryTicks"/> ticks, oldest first.</summary>
    public IReadOnlyList<RewardEvent> RecentRewards => _recentRewards;

    /// <summary>The sequence of the newest reward (0: none yet).</summary>
    public int LastRewardSequence => _rewardSequence;

    /// <summary>
    /// A reward for <paramref name="player"/>; none outside play (warm-up, the countdown, an ended match), for a player no longer in the world, or outside Classic PvP (<see cref="ClassicPvp"/>:
    /// Musou Mode and Warfront keep their own HUD unchanged).
    /// </summary>
    void NoteReward(int player, RewardKind kind)
    {
        if (!ClassicPvp || State != MatchState.Playing || !_players.ContainsKey(player)) return;
        _recentRewards.Add(new RewardEvent(++_rewardSequence, Tick, player, kind));
    }

    /// <summary>Start of a tick: forget old rewards.</summary>
    void ForgetOldRewards() => _recentRewards.RemoveAll(r => Tick - r.Tick >= RewardMemoryTicks);

    /// <summary>The tick's hits into the savior ledger (before the deaths are resolved): damage to another living player of any side. Classic PvP only (no reward can follow elsewhere).</summary>
    void NoteRecentDamage()
    {
        if (!ClassicPvp) return;
        foreach (var h in _hits)
        {
            float dealt = h.ShieldDamage + h.HealthDamage;
            if (h.Shooter == 0 || h.Shooter == h.Target || !(dealt > 0f) || !float.IsFinite(dealt)) continue;
            if (!_lastDamageTick.TryGetValue(h.Shooter, out var to)) _lastDamageTick[h.Shooter] = to = new Dictionary<int, uint>();
            to[h.Target] = Tick;
        }
    }

    /// <summary>
    /// The rewards and the defend of a hostile kill (<paramref name="killer"/> of <paramref name="dead"/>; called while playing, before the victim's ledger is dropped). Savior: the victim damaged a
    /// teammate of the killer (not the killer) within <see cref="TuneScoringConstants.SaviorWindow"/> and that teammate still lives at the kill (interpretation: a teammate already dead was not saved; the
    /// client's Avenger covers that kill); Death From Above: the killing hit was a jump-pack landing; Long Shot: a weapon's kill from at least
    /// <see cref="TuneScoringConstants.LongShotDistance"/> (at shot time, <see cref="ServerRewards.KillDistance"/>); a defend (ours, counted, never a reward line): Seize Ground, the killer's
    /// side holds a point that the killer or the victim stands in.
    /// </summary>
    void NoteKillRewards(KillEvent e, PlayerState dead, HitEvent? fatal)
    {
        if (!_players.TryGetValue(e.Killer, out var killer)) return;
        if (_lastDamageTick.TryGetValue(e.Victim, out var damaged))
        {
            uint window = Ticks(Config.Tunables.Scoring.SaviorWindow);
            foreach (var (target, at) in damaged)
                if (target != e.Killer && Tick - at <= window && _players.TryGetValue(target, out var mate) && mate.Alive && mate.Team == killer.Team && killer.Team != Team.None)
                {
                    NoteReward(e.Killer, RewardKind.Savior);
                    break;
                }
        }
        foreach (var kind in ServerRewards.ForKill(Config, e.Cause, ServerRewards.KillDistance(fatal, killer.Position, dead.Position))) NoteReward(e.Killer, kind);
        if (Seizing && DefendsPoint(killer, dead)) Count(e.Killer, s => s with { Defends = s.Defends + 1 });
    }

    /// <summary>A defend (ours): the killer's side holds a point the killer or the victim stands in.</summary>
    bool DefendsPoint(PlayerState killer, PlayerState victim)
    {
        if (killer.Team == Team.None) return false;
        for (int i = 0; i < _points.Length; i++)
            if (_points[i].Owner == killer.Team && (_pointSpecs[i].Contains(killer.Position) || _pointSpecs[i].Contains(victim.Position))) return true;
        return false;
    }

    /// <summary>A player died or left the world (<see cref="Remove"/>): its savior ledger ends with its life.</summary>
    void ForgetDamageBy(int player) => _lastDamageTick.Remove(player);

    /// <summary>Test aid: whether the savior ledger holds damage dealt by <paramref name="player"/>.</summary>
    internal bool SaviorLedgerHoldsForTests(int player) => _lastDamageTick.ContainsKey(player);

    /// <summary>
    /// Point <paramref name="point"/> changed hands by <paramref name="side"/> this tick (<see cref="StepCapture"/>): every living player of that side standing in it gets the reward and the counter
    /// (ours: the data names the reward, not who earns it; all of them alike).
    /// </summary>
    void CreditPoint(int point, Team side, CaptureKind kind)
    {
        foreach (var p in _players.Values.OrderBy(p => p.PlayerId))
        {
            if (!p.Alive || p.Team != side || !_pointSpecs[point].Contains(p.Position)) continue;
            if (kind == CaptureKind.Captured) { NoteReward(p.PlayerId, RewardKind.Capture); Count(p.PlayerId, s => s with { Captures = s.Captures + 1 }); }
            else { NoteReward(p.PlayerId, RewardKind.Uncapture); Count(p.PlayerId, s => s with { Uncaptures = s.Uncaptures + 1 }); }
        }
    }

    /// <summary>A teammate respawned at <paramref name="carrier"/>'s Teleport Homer (Classic PvP's spawn choice).</summary>
    void NoteReinforcement(int carrier) => NoteReward(carrier, RewardKind.Reinforcement);

    void Count(int player, Func<PlayerScore, PlayerScore> change)
    {
        if (!ClassicPvp || State != MatchState.Playing) return;
        _scores[player] = change(_scores.GetValueOrDefault(player));
    }

    /// <summary>A new round: the savior ledger starts afresh (rewards already given stay until they age out).</summary>
    void ResetRewardLedger() => _lastDamageTick.Clear();
}
