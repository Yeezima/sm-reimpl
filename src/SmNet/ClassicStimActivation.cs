using SmSim;

namespace SmNet;

/// <summary>A Classic player's own stim release observed in a full server snapshot. The item's cooldown starts on the release tick, so no new wire field is needed.</summary>
public readonly record struct ClassicStimActivation(uint Tick, int Class, int Equipment, float Lifetime)
{
    internal static ClassicStimActivation? Observe(SimConfig config, PlayerState own, uint tick, ClassicStimActivation? previous)
    {
        if (config.Extras.HasFlag(ContentExtras.Musou) || !own.Alive || own.StimLeft <= 0f
            || Loadouts.Equipment(config, own) is not { Stim: { } stim } item)
            return null;

        // A live cooldown on the full record confirms the release. Beyond the cooldown, carry only a release the server already confirmed.
        if (own.GrenadeCooldown <= 0f)
            return previous is { } known && known.Matches(own) ? known : null;

        float elapsed = MathF.Max(0f, item.Cooldown - own.GrenadeCooldown);
        uint age = (uint)MathF.Round(elapsed * config.TickRate);
        return age <= tick ? new ClassicStimActivation(tick - age, own.Class, own.Equipment, Stims.LifetimeOf(config, stim)) : null;
    }

    bool Matches(PlayerState own) => own.Alive && own.Class == Class && own.Equipment == Equipment;

    /// <summary>Present a still-active release once, for the remaining simulation time even when the drawing skipped its wind-up.</summary>
    public float RemainingFor(PlayerState own, uint tick, float tickSeconds, uint? lastShown)
    {
        if (!Matches(own) || own.StimLeft <= 0f || (lastShown is { } shown && Tick <= shown)) return 0f;
        return RemainingAt(tick, tickSeconds);
    }

    public float RemainingAt(uint tick, float tickSeconds) => MathF.Max(0f, Lifetime - (Math.Max(tick, Tick) - Tick) * tickSeconds);

    /// <summary>Cap this release's effect before drawing. An expired effect must retire even on a frame that advances its age by zero.</summary>
    public double EffectLifeBeforeDraw(uint tick, float tickSeconds, double ageAtDraw, double life)
    {
        float remaining = RemainingAt(tick, tickSeconds);
        return remaining > 0f ? Math.Min(life, ageAtDraw + remaining) : double.NegativeInfinity;
    }
}
