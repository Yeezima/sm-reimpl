using SmSim;

namespace SmBots;

/// <summary>
/// Batch 4 cancel round 5 (lead 47, 2026-12-06): the bot lets go of a locked trigger. Under Classic's move fire (<see cref="SimConfig.MoveFireNoEvadeShot"/>) a trigger held through a roll,
/// heavy hop or Ork side hop stays locked until it is let go (<see cref="MoveFire.TriggerLocked"/>), and a full-auto bot holds Fire steadily (<c>BotWeaponButtons</c>). A fight, post, cover
/// or push move ORs those buttons with the nav jump, so the bot can roll with Fire held and would stay silent afterwards. Test script behaviour (ours), not the original AI.
/// </summary>
public sealed partial class ClassicBotBrain
{
    /// <summary>Ticks on which the bot let go of a locked trigger (test aid; read by tests).</summary>
    internal int TriggerReleases { get; private set; }

    /// <summary>
    /// The host's final input with Fire dropped for one tick once the move is over while the trigger is locked, so the next tick's Fire is a fresh press and shots resume. Inside the
    /// move the trigger is left held (no shot leaves there anyway). Only where the lock exists: <see cref="MoveFire.TriggerLocked"/> is false outside Classic's move fire, so Musou Mode's and
    /// Warfront's bots (and <c>--old-move-fire-evades</c>) are untouched.
    /// </summary>
    internal PlayerInput BotReleaseLockedTrigger(PlayerInput input)
    {
        if ((input.Buttons & InputButtons.Fire) == 0 || _config is not { } c) return input;
        var me = _world.Predicted;
        if (!me.Alive || me.EvadeTicks > 0 || !MoveFire.TriggerLocked(me, c)) return input;
        TriggerReleases++;
        return input with { Buttons = input.Buttons & ~InputButtons.Fire };
    }
}
