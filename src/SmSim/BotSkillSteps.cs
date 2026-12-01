namespace SmSim;

/// <summary>
/// The Classic PvP bots' skill steps (the owner, 2026-12-01, decision 2026-12-01-hud-crosshair-zoom-bots, "Bot names (Chaos) and skill steps"; **ours**, every value an estimate):
/// five steps, step 1 today's bot. A kill, a point capture or a point defend moves a bot one step up (to at most <see cref="Max"/>); ANY death puts it back to step 1
/// (<c>SmBots.BotLoadoutMemory</c> keeps the step). This table is the per-step deltas only; the brain applies the accuracy and reaction ones today
/// (<c>ClassicBotBrain.BotAim.cs</c>), the cover and sound ones are for the fireteam milestones. Difficulty (<c>--bot-damage-scale</c>) scales on top, unchanged.
/// </summary>
public static class BotSkillSteps
{
    /// <summary>The lowest step (today's bot) and the highest.</summary>
    public const int Min = 1, Max = 5;

    /// <summary>
    /// Accuracy bonus per step, as a fraction (the owner: "about +6 % accuracy" a step, "step 5 about +25 %"): 0, 0.06, 0.12, 0.19, 0.25. Applied as the aim error divided by
    /// (1 + bonus) (<see cref="ErrorScale"/>; an interpretation: the hit-rate change it gives is to be measured).
    /// </summary>
    public static readonly IReadOnlyList<float> AccuracyBonus = [0f, 0.06f, 0.12f, 0.19f, 0.25f];

    /// <summary>Seconds taken off the reaction delays per step (the owner: "about 40 ms faster" a step, "about 160 ms" at step 5): 0, 0.04, 0.08, 0.12, 0.16.</summary>
    public static readonly IReadOnlyList<float> ReactionFaster = [0f, 0.04f, 0.08f, 0.12f, 0.16f];

    /// <summary>The weight on the cover score per step ("better cover choice"; ours): 1, 1.1, 1.2, 1.3, 1.4. Not applied yet (the fireteam milestones).</summary>
    public static readonly IReadOnlyList<float> CoverWeight = [1f, 1.1f, 1.2f, 1.3f, 1.4f];

    /// <summary>The factor on the sound-awareness range per step ("a wider sound-awareness range"; ours): 1, 1.1, 1.2, 1.35, 1.5. Not applied yet (the awareness milestone).</summary>
    public static readonly IReadOnlyList<float> SoundRange = [1f, 1.1f, 1.2f, 1.35f, 1.5f];

    /// <summary>The factor on the delay before reacting to a flank or side surprise per step ("a quicker flank reaction"; ours): 1, 0.9, 0.8, 0.7, 0.6. Not applied yet.</summary>
    public static readonly IReadOnlyList<float> FlankDelay = [1f, 0.9f, 0.8f, 0.7f, 0.6f];

    /// <summary>A step kept within <see cref="Min"/>..<see cref="Max"/>.</summary>
    public static int Clamp(int step) => Math.Clamp(step, Min, Max);

    static float At(IReadOnlyList<float> table, int step) => table[Clamp(step) - Min];

    /// <summary>The factor on the bot's aim error at <paramref name="step"/>: 1 / (1 + <see cref="AccuracyBonus"/>); 1 at step 1.</summary>
    public static float ErrorScale(int step) => 1f / (1f + At(AccuracyBonus, step));

    /// <summary>Seconds off the reaction delays at <paramref name="step"/> (<see cref="ReactionFaster"/>); 0 at step 1.</summary>
    public static float ReactionShift(int step) => At(ReactionFaster, step);

    /// <summary>The cover-score weight at <paramref name="step"/>.</summary>
    public static float Cover(int step) => At(CoverWeight, step);

    /// <summary>The sound-awareness range factor at <paramref name="step"/>.</summary>
    public static float Sound(int step) => At(SoundRange, step);

    /// <summary>The flank-reaction delay factor at <paramref name="step"/>.</summary>
    public static float Flank(int step) => At(FlankDelay, step);
}
