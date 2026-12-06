using SmNet;
using SmSim;

namespace SmBots;

/// <summary>
/// Bot rollback 2026-12-06 (owner: "Make all bots in both modes fight in melee like they did before the bot overhaul. Also make sure their melee works with the latest animation
/// cancel matrix"; he saw "Combos stall or break"). The melee decision is the one from before the overhaul (unchanged in ClassicBotBrain.cs); what broke the combos is the 12-05 cancel
/// default (<c>config/cancel-table.json</c>), which lets Fire, Aim and Switch end a melee attack from 0.3 s into it, where the old rules let Fire end it only from the attack's
/// <see cref="MeleeStep.RangedAt"/> and Aim and Switch not at all. A target that stepped just past <see cref="BotMeleeDistance"/> during a swing sent the bot into its gunfight,
/// whose trigger then cut the string short. Two input-timing rules (test script, **ours**, not the original AI; Classic PvP strategy only, so the Warfront retainers are untouched):
/// <list type="bullet">
/// <item>Combo keep: while an attack is under way (or a press is held or buffered) the bot stays in its melee branch out to <see cref="BotMeleeDistance"/> +
/// <see cref="BotComboKeep"/> m, so the string goes on.</item>
/// <item>Cancel hold: where the cancel table plays (<see cref="CancelGate.Active"/>), the gunfight's Fire, Aim and Switch are held back until the attack in progress reaches its
/// <see cref="MeleeStep.RangedAt"/>: the bot's trigger ends a swing no earlier than it did before the 12-05 default. The table itself is unchanged (a human still cuts at 0.3 s).</item>
/// </list>
/// <c>--bot-old-combo</c> turns both off.
/// </summary>
public sealed partial class ClassicBotBrain
{
    /// <summary>Metres beyond <see cref="BotMeleeDistance"/> within which a melee attack under way keeps the bot in its melee branch (ours, an estimate: about one lunge step).</summary>
    internal const float BotComboKeep = 1.5f;

    bool? _botOldCombo;
    /// <summary><c>--bot-old-combo</c> (restore switch): neither the combo keep nor the cancel hold (the melee input timing before the rollback).</summary>
    bool BotOldCombo => _botOldCombo ??= CmdFlag("bot-old-combo");

    /// <summary>Test read: the gunfight buttons the cancel hold took off (ticks).</summary>
    internal int MeleeCancelHolds { get; private set; }

    int _botComboThirds, _botComboFinishers, _botComboEarlyEnds, _botComboPrevStep;
    bool _botComboPrevHeavy;
    float _botComboPrevTime;

    /// <summary>
    /// Per input tick (the "tactics:" line's measurements): light attacks that reached the string's third step, and melee attacks that ended before their clip's end (cut by a shot, a
    /// roll, a hit or a new string; read from the predicted state).
    /// </summary>
    void BotNoteCombo(PlayerState me)
    {
        if (_config is not { } c) return;
        if (me.MeleeStep == 3 && !me.MeleeHeavy && (_botComboPrevStep != 3 || _botComboPrevHeavy)) _botComboThirds++;
        // Bot rollback R2a: the string's heavy finisher after the second light attack (X X Y, the brain's choice for a class with three heavies) also completes a string.
        if (me.MeleeHeavy && me.MeleeStep > 0 && !_botComboPrevHeavy && _botComboPrevStep == 2) _botComboFinishers++;
        if (_botComboPrevStep > 0 && me.MeleeStep == 0)
        {
            var list = _botComboPrevHeavy ? Loadouts.MeleeHeavy(c, me) : Loadouts.Melee(c, me);
            if (_botComboPrevStep <= list.Count && _botComboPrevTime + 2f * c.TickSeconds < list[_botComboPrevStep - 1].Duration) _botComboEarlyEnds++;
        }
        (_botComboPrevStep, _botComboPrevHeavy, _botComboPrevTime) = (me.MeleeStep, me.MeleeHeavy, me.MeleeTime);
    }

    /// <summary>The "tactics:" line's melee string part.</summary>
    string BotComboLog => $"combos: third steps {_botComboThirds}, X X Y finishers {_botComboFinishers}, attacks ended early {_botComboEarlyEnds}, cancel holds {MeleeCancelHolds}";

    /// <summary>Whether the combo keep applies: a Classic PvP bot with a melee attack under way (or a press held or buffered) and the target within the keep distance.</summary>
    bool BotComboKept(PlayerState me, bool meleeActive, float horizontalSquared) =>
        meleeActive && _strategy is ClassicBotStrategy && !BotOldCombo && horizontalSquared <= (BotMeleeDistance + BotComboKeep) * (BotMeleeDistance + BotComboKeep);

    /// <summary>
    /// The gunfight's weapon buttons with Fire, Aim and Switch taken off while a melee attack is under way and before its <see cref="MeleeStep.RangedAt"/>, where the cancel table plays
    /// and the strategy is the Classic one; else <paramref name="buttons"/> unchanged.
    /// </summary>
    InputButtons BotMeleeCancelHold(PlayerState me, InputButtons buttons)
    {
        const InputButtons cuts = InputButtons.Fire | InputButtons.Aim | InputButtons.Switch;
        if ((buttons & cuts) == 0 || _config is not { } c || _strategy is not ClassicBotStrategy || BotOldCombo || !CancelGate.Active(c)) return buttons;
        if (Combat.MeleeStepOf(c, me) is not { } step || step.InPlace || me.MeleeTime >= step.RangedAt) return buttons;
        MeleeCancelHolds++;
        return buttons & ~cuts;
    }
}
