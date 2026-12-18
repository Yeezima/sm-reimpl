using SmSim;

namespace SmContent.Extras.LongerStims;

/// <summary>
/// Classic PvP Extended's longer combat stims (stims-1213, lead 57, 2026-12-13; <b>deliberate change</b>, the owner's balance request). The owner, verbatim: "make player combat stims last 5 seconds
/// longer", and on the modes card "for classic pvp only. in warfront mode they last much longer and also regenerate.."; plan card: "Classic Extended only".
/// <list type="bullet">
/// <item><see cref="Applies"/>: the Extended profile (every flag of <see cref="ContentExtrasInfo.All"/>; the weather bit either way), as the Extended bolter. Faithful (the data's 5 s / 7 s), Musou Mode and
/// Warfront (Musou's x3 still multiplies the data's 5 s: 15 s, Master-Crafted 21 s, unchanged) and a partial <c>--content</c> list keep the data's lifetimes.</item>
/// <item><see cref="Apply"/>: every stim's <see cref="StimSpec.Lifetime"/> (the base item and each perk variant) + <see cref="ExtraSeconds"/>: 10 s, Master-Crafted 12 s. Applied at the load, so
/// <c>Stims.LifetimeOf</c>, the reconcile's <c>Stims.Carry</c> (tail <c>Lifetime − Cooldown</c>: 4 s, 6 s), the HUD, the bots and others' stim look all read the new value; the cooldown (6 s),
/// count and multipliers stay the data's. The lifetime is in the config hash, so the Extended hash moves; the faithful one does not.</item>
/// </list>
/// Restore switch: <see cref="SimConfig.OldStimLifetime"/> (<c>--old-stim-lifetime</c> on the server and every client, given to <c>GameplayTuning.LoadForMatch</c>): the data's lifetimes.
/// </summary>
public static class ClassicStims
{
    /// <summary>Seconds added to every stim's lifetime in Classic PvP Extended (the owner's "5 seconds longer"; ours as a value: the owner's request, no original evidence).</summary>
    public const float ExtraSeconds = 5f;

    /// <summary>The name in notes and logs.</summary>
    public const string Who = "classic stims";

    /// <summary>Whether the longer stims play under <paramref name="extras"/>: the Extended profile (weather either way), never Musou or Warfront.</summary>
    public static bool Applies(ContentExtras extras) =>
        ContentProfiles.ClassicPvp(extras) && (extras & ~ContentExtras.Weather) == (ContentExtras.All & ~ContentExtras.Weather);

    /// <summary>The config with every stim (and each of its perk variants) lasting <see cref="ExtraSeconds"/> longer; items without a stim unchanged.</summary>
    public static SimConfig Apply(SimConfig config, List<string>? notes)
    {
        int changed = 0;
        var thrown = config.Thrown.Select(t =>
        {
            if (t.Stim is null && t.Variants.All(v => v.Spec.Stim is null)) return t;
            changed++;
            return Longer(t) with { Variants = [.. t.Variants.Select(v => v with { Spec = Longer(v.Spec) })] };
        }).ToList();
        if (changed == 0) { notes?.Add($"{Who}: no stim in the config; nothing changed"); return config; }
        notes?.Add($"{Who}: every stim lasts {ExtraSeconds:0} s longer (the data's 5 s / 7 s: 10 s / 12 s; Classic Extended, owner 2026-12-13; --old-stim-lifetime restores)");
        return config with { Thrown = thrown };
    }

    static ThrownSpec Longer(ThrownSpec t) => t.Stim is { } stim ? t with { Stim = stim with { Lifetime = stim.Lifetime + ExtraSeconds } } : t;
}
