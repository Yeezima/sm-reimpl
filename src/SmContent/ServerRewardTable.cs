using SmSim;

namespace SmContent;

/// <summary>
/// W4b fidelity close-out (protocol 98; the owner's picks of 2026-12-08): the reward lines of the rewards only the server decides (<see cref="RewardKind"/>; the server's <c>RewardEvents</c>
/// message names them). Experience, icon frame, name and description ids are the install's <c>xp_settings_pvp/rewards</c> entries (Verified-local, <c>smtool baf-dump data/packages/global.oppc
/// --under extensions/multiplayer_settings/xp_settings_pvp --locale</c>); the HUD draws them in the existing reward-line style (<see cref="RewardSpec"/>, as the kill lines). None of them is added to
/// the scoreboard's score (how SM1 summed that score is not in the data: changes-from-original "Player score").
/// </summary>
public static class ServerRewardTable
{
    public static readonly RewardSpec Capture = new("cap", "Point Capture", 105743, "mp_bonus_capping", 200, DescriptionId: 121381);
    public static readonly RewardSpec Uncapture = new("uncap", "Point Uncapture", 105744, "mp_bonus_uncapping", 50, DescriptionId: 121382);
    public static readonly RewardSpec Savior = new("savior", "Savior", 105735, "player_track_saviour", 50, DescriptionId: 121301);
    public static readonly RewardSpec Reinforcement = new("reinforcement", "Reinforcement", 121088, "mp_bonus_reinforcement", 50, DescriptionId: 121305);
    public static readonly RewardSpec DeathFromAbove = new("death from above", "Death From Above", 121347, "player_track_deathfromabove", 35, DescriptionId: 121346);
    public static readonly RewardSpec LongShot = new("long shot", "Long Shot", 121086, "mp_bonus_longshot", 25, DescriptionId: 121303);

    /// <summary>The reward line of a server reward, or null for a kind this build does not know.</summary>
    public static RewardSpec? For(RewardKind kind) => kind switch
    {
        RewardKind.Capture => Capture,
        RewardKind.Uncapture => Uncapture,
        RewardKind.Savior => Savior,
        RewardKind.Reinforcement => Reinforcement,
        RewardKind.DeathFromAbove => DeathFromAbove,
        RewardKind.LongShot => LongShot,
        _ => null,
    };

    /// <summary>Every server reward's line (tests, warming the names).</summary>
    public static IReadOnlyList<RewardSpec> All { get; } = [Capture, Uncapture, Savior, Reinforcement, DeathFromAbove, LongShot];
}
