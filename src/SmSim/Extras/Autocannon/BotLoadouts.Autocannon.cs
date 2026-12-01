namespace SmSim;

/// <summary>
/// The bot presets' added-content part (docs/added-content.md): the one implementation of <see cref="ExtrasPresets"/>. The autocannon (<see cref="ContentExtras.Autocannon"/>, Classic PvP's
/// extended profile): the owner's "Mobile fire support" preset of 2026-12-01, named Outrider (Chaos: Hellfire), with its look (decision 2026-12-02-bot-chapters-armour). Its weapon is the one autocannon appended to both the Devastator's and the
/// Havoc's heavy weapons (<c>sm_mp_exotic_auto_cannon</c>, <c>SmContent.Extras.Autocannon.ClassicAutocannon</c>), so the one stem names it for both sides. Without the flag nothing is added;
/// with the flag but no autocannon in the config the preset does not resolve and the legal-only draw skips it.
/// </summary>
public static partial class BotLoadouts
{
    /// <summary>The Outrider: autocannon, Iron Halo, Artificer Armour, frag grenades (the owner, 2026-12-01; Extended only).</summary>
    public static readonly BotPreset Outrider = new("heavy", "outrider", "autocannon, Iron Halo, Artificer Armour, frag grenades",
        "exotic_auto_cannon", null, null, null, "mp_perk_iron_halo", "mp_perk_shield_regen_delay", "eq_frag_grenade")
    {
        ChaosName = "Hellfire",
        // decision 2026-12-02-bot-chapters-armour: Storm Lords and White Scars (mobile fire support); Word Bearers and The Purge in Spiked Armor
        Look = new(["sm_storm_lords", "sm_white_scars"], null), ChaosLook = new(["csm_word_bearers", "csm_the_purge"], "spiked_havok_3"),
    };

    static partial void ExtrasPresets(SimConfig c, List<BotPreset> presets)
    {
        if (c.Extras.HasFlag(ContentExtras.Autocannon)) presets.Add(Outrider);
    }
}
