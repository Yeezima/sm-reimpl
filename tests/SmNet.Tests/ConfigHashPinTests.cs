using SmContent;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// The match configs of the player's install, by config hash, for the faithful and the extended profiles (W0, Musou's arsenal base, docs/new-weapons-design.md section 8: the lead's
/// "Classic and the faithful build byte-for-byte unchanged"). Goldens captured on main 61c152b7, before W0's hooks; a Musou-only change must never move them. Core folder, so it also runs
/// in <c>faithful-build.cmd</c> (the extended profile only where added content is compiled).
/// <para>
/// An install fact: the real match configs come from the player's install, so it is skipped without one (never in CI). The same pins without the install, as plain facts that run in CI,
/// are <c>MusouIsolationTests</c>' (a synthetic config and the default config, faithful and extended, captured before any Musou hook) and <c>ContentProfileTests</c>' (a synthetic golden
/// config); this test adds the install's own configs, which only a machine with the install can build. Musou's own hash moves with every Musou rules version, so it is not pinned here;
/// <c>ArsenalBaseTests</c> (SmFormats.Tests) checks that <c>Arsenal.Append</c> returns a Musou config itself while every arsenal entry is a stub.
/// </para>
/// </summary>
public class ConfigHashPinTests(ITestOutputHelper output)
{
    /// <summary>The faithful profile's match config (Annihilation and Seize Ground, no added content), captured on main 61c152b7.</summary>
    const ulong FaithfulHash = 0x5D3B52F8BFB6D099UL;   // sprint-ramp-1213: the sprint ramp (rebased on barrel 45392852, BarrelShots.Version 5; RestoredFaithfulHash below holds the previous line, which the restore switch gives; 0x61791E27E6EFDE4EUL on barrel 708d7ec6); recaptured with death screen M3b (2026-12-01: the spawn-list timers, a point 5 s longer, hashed in the Classic profiles; 0x7C6D16FC36F573EAUL before); earlier: recaptured with sim/hammer-180 (2026-11-25: the thunder hammer's and the maul's Dir 180 strikes, light 4 to 7, their turn strikes at the clips' own motion; 0xAD337E7E63CC8698UL before); earlier: recaptured with sim/stab-key-only (2026-11-23: the sword's F + F finisher is the stomp again, the stab its own strike, the cancel table's stab section; 0xD289435C8262FCEFUL before); earlier: recaptured with the owner's cancel default (2026-11-19; again 2026-11-23, the 11-23 export) (the shipped cancel table's hash joins every Classic config hash; Musou's does not) (0x373BFF6EB6DBB857UL before); earlier: recaptured with classic-stab-on-t (2026-11-17: MeleeStep.Stab on the sword's stab finisher; 0x40E5ADF50CD19EBDUL before); earlier: sim/sword-ff-stab (2026-11-14): the Classic power sword's F + F finisher is the X,F thrust at Furious Charge damage (0x5277E16C8E7F6260 before); barrel-shots-1213 recapture (was 0x644FFDAF86591B3E); barrel-shots-1213 measured-table recapture (was 0x2666EE00B536B483)

    /// <summary>
    /// The extended profile's (the Ork, gore, the loyalist barks and, since claude/autocannon-pass of 2026-11-11, Classic PvP's autocannon; the playtest default): recaptured with the autocannon's flag and
    /// its weapon appended to the Devastator's and the Havoc's lists (0x2AAB9E068C454594 before, captured on main 61c152b7). A ship with it needs the VM's Classic server updated.
    /// Recaptured with claude/autocannon-pass-2 (2026-11-11): the Classic autocannon's clip of 120 (the owner's "120 clip size", 400 before) and the drops' amount for it (the heavy bolter's)
    /// (0x7556F708CE2FD9A2 before).
    /// Recaptured with claude/autocannon-accuracy (2026-11-14): the Classic autocannon's scatter is the Stalker's (0x479768E19E322CCA before).
    /// </summary>
    const ulong ExtendedHash = 0x6EA2C4B4C3AEE1C3UL;   // fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0xEB9FA2B7AB6AC592. Smoke v2, 9 m cloud (equipment v5), previously 0x713FCFFEE2D5FC3D. stims-1213 T5: the overshield (added-equipment block v4) (was 0x38AC5BBBCABBD23DUL); stims-1213 merge of main 1bdfa854: the sprint ramp on the added equipment (0x9E26624F8275B675UL on main, 0x5ACD0027FD436837UL on the branch before); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0x88D68F5D072E003AUL); stims-1213 T2: the added equipment (three items in every marine and Chaos equipment list, drops, its hash block; 0x683BF03207684FB3UL before); stims-1213 merged with barrel-shots-1213: Classic Extended stims 10 s / 12 s on top of barrel shots (0x83D67141AD3C6B05UL before; with --old-stim-lifetime the Extended config still hashes 0x83D67141AD3C6B05UL); plasma-vent-1206: the vent-anywhere-1206 line (0x2AFC1DCF6653D578UL before); recaptured on test/merge-batch-4 with the Extended bolter on top of cancel 12-05 (0xADE5CB4C950EA934UL before); recaptured with move fire on top of death screen M3b (test/merge-batch-1203, 2026-12-03: FirstShot.Version 2; 0x797AB54E9200E370UL before); recaptured with death screen M3b (2026-12-01: the spawn-list timers; 0xA338E3FD8DDD8130UL before); earlier: recaptured with first shot (player feel item 1, 2026-11-30: the FirstShot flag and its hash block; 0xC2F0ADF3FBB90720UL before); recaptured with the execution cues' crossover rows (2026-11-27: ExecutionRules.Version 5, ExecutionRows.DataVersion 3; 0x20280DD523DCB96DUL before); recaptured with executions X4b (2026-11-26: ExecutionRules.Version 4, ExecutionChoice.RulesVersion 3; 0x5468003C5990A7B9UL before); earlier: recaptured at the series-37 integration (2026-11-25: sim/hammer-180 gave 0x789B769536191C15UL and executions X1-X4 gave 0x14958A774371F1FCUL, each from 0xE68D320C1848BBD4UL); earlier: recaptured with executions X4 (rules version 3), before that with executions X3 (2026-11-25: rules version 2, the choice's rules version 2, the Classic slide cap and the rows' wire order; 0xD90E88DB764CA355UL before); earlier: recaptured with executions X1 (2026-11-25: the Executions flag and its hash block; 0xE68D320C1848BBD4UL before); earlier: recaptured with sim/stab-key-only (2026-11-23; 0x13BC162F035A3D07UL before); earlier: recaptured with the owner's cancel default (2026-11-19; again 2026-11-23, the 11-23 export) (the shipped cancel table's hash joins every Classic config hash; Musou's does not) (0xC5456B1648DE53E7UL before); earlier: recaptured with classic-stab-on-t (2026-11-17; 0x25C0E0FF4304DC7EUL before); earlier: sim/sword-ff-stab (2026-11-14) (0x4470226340FFAB58 before); barrel-shots-1213 recapture (was 0x0A54E2DDC36028CD); barrel-shots-1213 measured-table recapture (was 0x7A25AFCF98F08C00)

    /// <summary>sprint-ramp-1213 (review N1): the same configs with the sprint ramp's restore switch (<c>SimConfig.SprintRamp</c> null, as <c>--old-sprint-ramp</c> or <c>SM_OLD_SPRINT_RAMP=1</c> load them): the pins before the ramp.</summary>
    const ulong RestoredFaithfulHash = 0x6C91BA8D0C54EF31UL, RestoredExtendedHash = 0xC7C4B36EFD840252UL;   // fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0xF2175C95A171D0EF. Smoke v2, 9 m cloud (equipment v5), previously 0x5ACD0027FD436837. stims-1213 T5: the overshield (added-equipment block v4) (was 0x38AC5BBBCABBD23DUL); stims-1213 merge of main 1bdfa854: the added equipment (rules v3) without the ramp (0x83D67141AD3C6B05UL on main); barrel-shots-1213 45392852 (BarrelShots.Version 5)

    static readonly Lazy<string?> Game = new(() => GameInstall.TryLocate()?.Dir);

    [ContentProfileTests.InstallFact]
    public void The_faithful_and_extended_match_configs_hash_as_before()
    {
        string game = Game.Value!;
        // launcher-off (owner 2026-12-21, temporary): the pins below are the configs with the restore switch --vengeance-launcher (vengeanceLauncher: true), byte for byte as before;
        // the default (the launcher out of the classes' lists) hashes as LauncherOff* (The_launcher_off_match_configs_hash_apart_from_the_restore_switch).
        var faithfulConfig = GameplayTuning.LoadForMatch(game, ContentExtras.None, vengeanceLauncher: true).Config;
        ulong faithful = faithfulConfig.Hash();
        Assert.Equal(RestoredFaithfulHash, (faithfulConfig with { SprintRamp = null }).Hash());   // the restore switch hashes as before the ramp
        output.WriteLine($"faithful 0x{faithful:X16}UL");
        ulong? extended = null;
        if (ContentExtras.Compiled)
        {
            Assert.True(ContentProfiles.TryParse(ContentProfiles.Extended, out var flags, out _));
            var extendedConfig = GameplayTuning.LoadForMatch(game, flags, vengeanceLauncher: true).Config;
            extended = extendedConfig.Hash();
            Assert.Equal(RestoredExtendedHash, (extendedConfig with { SprintRamp = null }).Hash());
            output.WriteLine($"extended 0x{extended:X16}UL");
        }
        Assert.Equal(FaithfulHash, faithful);
        if (extended is { } e) Assert.Equal(ExtendedHash, e);
    }

    /// <summary>launcher-off (owner 2026-12-21, temporary; <see cref="VengeanceLauncher"/>): the default match configs, the Vengeance Launcher and its perks out of the classes' lists.</summary>
    const ulong LauncherOffFaithfulHash = 0x3DB42E868E8F23ADUL, LauncherOffExtendedHash = 0x6752A05659684208UL;   // captured 2026-12-21 on 8cb8cac8 + launcher-off (restored: FaithfulHash, ExtendedHash). Warfront 0x903FDEFC7BE17898 -> 0x3FFEB9E7C1A2B7F4, Musou 0xC22D8D60F2190846 -> 0x4B3EC52D3C01B5DA (not pinned)

    [ContentProfileTests.InstallFact]
    public void The_launcher_off_match_configs_hash_apart_from_the_restore_switch()
    {
        // Every profile's hash moves with the switch (Classic Faithful and Extended pinned; Warfront and Musou checked apart): server and clients need the same switch.
        // The protocol is unchanged. The data's Tactical offers the launcher on both sides; with the switch off no class does.
        string game = Game.Value!;
        var faithful = GameplayTuning.LoadForMatch(game, ContentExtras.None).Config;
        Assert.True(VengeanceLauncher.Hidden(faithful));
        Assert.True(VengeanceLauncher.Offered(GameplayTuning.LoadForMatch(game, ContentExtras.None, vengeanceLauncher: true).Config));
        output.WriteLine($"faithful launcher off 0x{faithful.Hash():X16}UL");
        ulong? extended = null;
        if (ContentExtras.Compiled)
        {
            Assert.True(ContentProfiles.TryParse(ContentProfiles.Extended, out var flags, out _));
            var e = GameplayTuning.LoadForMatch(game, flags).Config;
            Assert.True(VengeanceLauncher.Hidden(e));
            extended = e.Hash();
            output.WriteLine($"extended launcher off 0x{extended:X16}UL");
            foreach (var name in new[] { "warfront", "musou" })
            {
                Assert.True(ContentProfiles.TryParse(name, out var profile, out _), name);
                var off = GameplayTuning.LoadForMatch(game, profile).Config;
                var on = GameplayTuning.LoadForMatch(game, profile, vengeanceLauncher: true).Config;
                Assert.True(VengeanceLauncher.Hidden(off), name);
                Assert.True(VengeanceLauncher.Offered(on), name);
                Assert.NotEqual(on.Hash(), off.Hash());
                output.WriteLine($"{name}: launcher on 0x{on.Hash():X16}UL, off 0x{off.Hash():X16}UL");
            }
        }
        Assert.Equal(LauncherOffFaithfulHash, faithful.Hash());
        if (extended is { } x) Assert.Equal(LauncherOffExtendedHash, x);
    }
}
