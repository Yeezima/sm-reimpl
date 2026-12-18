using SmContent.Extras.AddedEquipment;
using SmContent.Extras.Autocannon;
using SmContent.Extras.BolterPerks;
using SmContent.Extras.LongerStims;
using SmContent.Extras.Musou;
using SmContent.Extras.Musou.Arsenal;
using SmSim;
using SmSim.Extras.AddedEquipment;
using SmSim.Extras.Musou;

namespace SmContent;

/// <summary>
/// The match tuning's added-content load (docs/added-content.md): the one implementation of <see cref="ExtrasLoad"/>, a dispatcher that reads each added
/// content's own tuning only under its own flag. The Ork is gated in <see cref="LoadForMatch"/> itself; gore and the loyalist barks read nothing here, so
/// the extended profile loads as before Musou existed. Musou: its tuning (<see cref="MusouTuning"/>) on <see cref="SimConfig.MusouRules"/>, and its classes
/// without a default primary (<see cref="MusouLoadout.Prepare"/>: the players spawn with the pistol alone), after its arsenal's items (<see cref="Arsenal.Append"/>). Classic PvP's autocannon
/// (<see cref="ContentExtras.Autocannon"/>, in the extended profile; never with Musou): <see cref="ClassicAutocannon.Append"/>. The Extended profile's standard bolter (<see cref="ExtendedBolter"/>,
/// b4 2026-12-05): after the autocannon, before executions. Classic Extended's longer stims (<see cref="ClassicStims"/>, stims-1213): after the bolter, before executions. Classic Extended's added equipment (<see cref="AddedEquipmentItems"/>,
/// stims-1213 T2: smoke grenade, stealth field, overshield): after the stims (the self-use items borrow the stim's use), before executions.
/// </summary>
public sealed partial record GameplayTuning
{
    // b4 SF1: a perk's values line on an Extended page describes the Extended bolter (the weapons alone; the class lists are the data's either way).
    static partial void ExtrasPerkText(ref SimConfig config, ContentExtras content, bool oldBolterPerks, bool oldStimLifetime)
    {
        if (ExtendedBolter.Applies(content) && !oldBolterPerks) config = ExtendedBolter.Apply(config, []);
        if (ClassicStims.Applies(content) && !oldStimLifetime) config = ClassicStims.Apply(config, null);   // stims-1213: Master-Crafted Wargear's line on an Extended page says 10 s → 12 s
    }

    static partial void ExtrasLoad(ref SimConfig config, string gameDir, List<string> notes)
    {
        if (config.Extras.HasFlag(ContentExtras.Musou))
        {
            // The Librarian's restore switches (LibrarianVariant, SM_LIBRARIAN_OLD): read here, on the server and the clients alike, so a class change stays in the config hash.
            var librarian = LibrarianVariant.Parse(Environment.GetEnvironmentVariable(LibrarianVariant.EnvironmentVariable));
            if (librarian.Any) notes.Add($"musou: the Librarian's restore switches {librarian} ({LibrarianVariant.EnvironmentVariable})");
            config = Arsenal.Append(config, gameDir, notes);   // Musou's arsenal (docs/new-weapons-design.md, W0): its items before Prepare, so the Musou lists see them; the stubs add nothing
            config = DreadnoughtWeapons.Append(config, gameDir, notes);   // the Dreadnought's cannon and melta (D3, D4): after the arsenal (his cannon is the autocannon's numbers, the 2026-11-15 buff) and before Prepare, which gives him them
            config = MusouLoadout.Prepare(config with { MusouRules = MusouTuning.Load(gameDir, notes), LibrarianVariant = librarian });
        }
        else if (config.Extras.HasFlag(ContentExtras.Autocannon)) config = ClassicAutocannon.Append(config, gameDir, notes);   // Classic PvP's autocannon (owner 2026-11-11); Musou is never combined with it
        if (ExtendedBolter.Applies(config.Extras))   // the Extended bolter (b4, owner 2026-12-05): Bolter Targeter's scatter, Kraken Bolts' penetration and +20 % vs armour built in, the perks stacking on top
        {
            if (config.OldBolterPerks) notes.Add($"{ExtendedBolter.Who}: OLD (--old-bolter-perks, restore switch; clients need it too): the data's bolter and bolter perks");
            else config = ExtendedBolter.Apply(config, notes);
        }
        if (ClassicStims.Applies(config.Extras))   // stims-1213 (owner 2026-12-13): Classic Extended's stims last 5 s longer (10 s, Master-Crafted 12 s); Musou and Warfront keep the data's (their x3 multiplies 5 s)
        {
            if (config.OldStimLifetime) notes.Add($"{ClassicStims.Who}: OLD (--old-stim-lifetime, restore switch; clients need it too): the data's 5 s / 7 s stims");
            else config = ClassicStims.Apply(config, notes);
        }
        if (AddedEquipmentRules.On(config.Extras)) config = AddedEquipmentItems.Append(config, notes);   // stims-1213 T2 (owner 2026-12-13): the smoke grenade, stealth field and overshield in every Space Marine and Chaos class's equipment slot, Classic Extended only
        if (config.Extras.HasFlag(ContentExtras.Executions)) ExecutionsLoad(ref config, gameDir, notes);   // EXECUTIONS-HOOK: executions X2/X3 (the catalogue on the config), after every other load so it sees the final classes and weapons
    }

    /// <summary>Executions (docs/added-content.md section 13): the catalogue and its tuning on the match config, implemented in <c>Extras/Executions/</c> (X2, X3); only under the executions flag.</summary>
    static partial void ExecutionsLoad(ref SimConfig config, string gameDir, List<string> notes);
}
