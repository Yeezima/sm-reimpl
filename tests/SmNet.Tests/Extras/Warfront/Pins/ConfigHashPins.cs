using System.Numerics;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests.Extras.Warfront.Pins;

/// <summary>
/// W0 pins (Warfront): the config hash of the default config and of a synthetic golden config for five content profiles, captured on the untouched baseline (commit 5428594e). The golden config is
/// a copy of <c>ContentProfileTests</c>' (do not change it: the hashes depend on every value). The two faithful (None) values equal that class's own literals.
/// </summary>
public class ConfigHashPins(ITestOutputHelper output)
{
    static readonly WeaponSpec Rifle = new("rifle", WeaponSlot.Ranged, TriggerKind.FullAuto, 20f, 0.15f, 30, 270, 0.5f, 250f, 245f, 250f, 1f, 2.5f, 1f, 0.5f, 0.5f);
    static readonly WeaponSpec Pistol = new("pistol", WeaponSlot.Ranged, TriggerKind.SemiAuto, 45f, 0.3f, 8, 64, 1.2f, 120f, 30f, 60f, 0.5f, 3f, 1f, 0.6f, 0.6f);
    static EvadeMove Move(string name, Vector2 dir) => new(name, Enumerable.Range(0, 11).Select(i => dir * (0.4f * i)).ToArray(), 1f, 0.6f, 0.6f, 0.7f, 0.7f, 1f);
    static readonly EvadeSpec Roll = new("roll", Move("F", Vector2.UnitY), Move("B", -Vector2.UnitY), Move("L", -Vector2.UnitX), Move("R", Vector2.UnitX)) { MinInterval = 0.8f };
    static ClassLoadout Class(string name, Team side, string role) =>
        new(name, 0, 1, SimConfig.PlaceholderMeleeSteps) { PrimaryChoices = [0], PistolChoices = [1], Side = side, Role = role, Evade = 0 };

    static readonly SimConfig Golden = new()
    {
        Weapons = [Rifle, Pistol],
        Classes = [Class("sm - tactical", Team.SpaceMarines, "tactical"), Class("csm - tactical", Team.Chaos, "tactical")],
        Evades = [Roll],
        HitVolumes = [HitVolume.Sphere("Head", HitZone.Head, new(0f, 0f, 1.9f), 0.2f), HitVolume.Capsule("Spine", HitZone.Body, new(0f, 0f, 0.4f), new(0f, 0f, 1.5f), 0.35f)],
        RespawnTime = 4f,
    };

    static readonly ContentExtras[] Profiles = [ContentExtras.None, ContentExtras.All, ContentExtras.Musou, ContentExtras.Orks, ContentExtras.Autocannon];

    // Captured on 5428594e and recaptured on 2026-11-19 on main 1809fa31 (main's own changes moved them; the same five values come out of this tree and of an untouched main, which is the proof that Warfront changes no Classic or Musou hash): index order None, All, Musou, Orks, Autocannon.
    // executions X1 (2026-11-25): only All moves (the Executions flag and its block; was 0xD3D3D5F4E244F644UL default, 0xE4DA81CF210372A5UL golden); None, Musou, Orks and Autocannon unchanged.
    // executions X4b (2026-11-26): only All moves again (ExecutionRules.Version 4, the choice's rules version 3; was 0x2D6F77197B9D1D0EUL default, 0x9A898BAE74506DA3UL golden).
    // executions X3 (2026-11-25): only All moves again (rules version 2, the choice's rules version 2, the Classic slide cap, the rows' wire order; was 0x3B6DD00CD4831F41UL default, 0x8F9FE72D5DA84CFAUL golden).
    // death screen M3b (2026-12-01): None, All, Orks and Autocannon move with the spawn-list timers (SpawnTimes, hashed outside Musou; default was 0x6F2F6B2B1A7A41F0UL, 0x064CA4A3C79D0A1CUL, -, 0x7D67C86AF2876E46UL, 0x78B229870916C651UL; golden 0x97D7B66E9373C943UL, 0xBFDB376C244C3DCFUL, -, 0x0FA1B3FD7ACCB8FFUL, 0x32F6578236623CB6UL); Musou unchanged.
    // first shot (player feel item 1, 2026-11-30): only All moves (the FirstShot flag and its block, FirstShot.Version 1; was 0x141DC5B87E297792UL default, 0x0986E40795B8D290UL golden); None, Musou, Orks and Autocannon unchanged.
    // move fire (player feel item 1b, 2026-12-01): only All moves (FirstShot.Version 2; recaptured on test/merge-batch-1203 on top of death screen M3b; was 0xE04C2E8BCC56FC47UL default, 0x750F7CB8350A2612UL golden); None, Musou, Orks and Autocannon unchanged.
    // the 12-05 cancel default with move fire's Classic evade rule (batch 4, 2026-12-05): None, All, Orks and Autocannon move (the Classic table's hash, and move-fire-evades-1205 under All);
    // was 0xE670FEA6CD4A06F3UL, 0x6C620D55C695AD85UL, 0xD391221D83578091UL, 0x07B1DF3FE02F5F25UL default and 0x1C9EBAAD5E4069ADUL, 0x6216EAE0DCCF1D4FUL, 0x1C88E78BE66FB8AEUL, 0xB117C0F793526570UL golden; Musou unchanged.
    // plasma-vent-1206 (2026-12-06): only All moves (the vent-anywhere-1206 line in the first-shot block; was 0x83CD3088C14AC06CUL default, 0x8802653653910AB8UL golden); None, Musou, Orks and Autocannon unchanged.
    // stims-1213 T2 (the added equipment's frame, 2026-12-14): only All moves (the added-equipment block in the hash under the Classic Extended gate; was 0x009B1D5C9042C41EUL default, 0x764990F56CB63C75UL golden); None, Musou, Orks and Autocannon unchanged.
    static readonly ulong[] DefaultHashes = [0x08270266E990517BUL, 0x3223121D2CF06FAEUL, 0x4F982DFE8D7DFB35UL, 0xA740B0D629F0764EUL, 0xE27B75E72CF69B21UL];   // melee-1221 M1: the MeleeOverhaul flag (was 0x9162B9EEB4423AA4);  fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x77897472C278D9B9. Smoke v2, 9 m cloud (equipment v5), previously 0xA4CE6C4F47AB77E3. stims-1213 T5: the overshield (added-equipment block v4) (was 0xDA759FD51AFDB2A5UL); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0xEE4282E206EB2C8EUL); sim/stab-key-only (2026-11-23): the Classic profiles move with the cancel table's stab section (was 0xAA40C2EE9AE0EE1DUL, 0x060CA7F5E6F22ADAUL, -, 0xA10EA8713099B3ACUL, 0xF191506BEDCC889AUL); Musou unchanged; barrel-shots-1213 recapture (was 0x204E87BE4E1A3A1E, 0x1EAED81BA03ADF43, 0x759E145A11654BFB, 0xECE1DF2ECE1F45C7); barrel-shots-1213 measured-table recapture (was 0x0804930E0864262E, 0xD8406585E8797285, 0x553A2E58B0DF8FE0, 0x147FE5E6EB5CF69A)
    static readonly ulong[] GoldenHashes = [0xA1AFCF941D80264EUL, 0xABCFFD2BD4FC8700UL, 0x34C7A7A7F47F1EBCUL, 0x3577D716956A2E70UL, 0x8EEECA356D687D88UL];   // melee-1221 M1: the MeleeOverhaul flag (was 0x529E63F90D3A8ECF);  fog-glow-1218 T6: the 5.85 m smoke cloud (equipment v6), previously 0x6E4E5E9C7EEA9136. Smoke v2, 9 m cloud (equipment v5), previously 0x298A1D3632016359. stims-1213 T5: the overshield (added-equipment block v4) (was 0x21962DB408AC238FUL); stims-1213 T4: the stealth field's rules (block v3; T3's value before); stims-1213 T3: the smoke grenade's sight rules in the added equipment's hash block (v2; was 0x81E9A542DEE47B45UL); sim/stab-key-only (2026-11-23; was 0x3BFCC79FC8AFA398UL, 0xE5E891D63F520B73UL, -, 0xD738DD13CE0294F0UL, 0x0150161B1A80E701UL); Musou unchanged; barrel-shots-1213 recapture (was 0xF1D0CB1B41634B5C, 0x43C1F53A5B890BDC, 0x20B776778C57AE39, 0x26156EE646B6716A); barrel-shots-1213 measured-table recapture (was 0x1B0BCB1A8C9A4B9A, 0x3FEC4E54D9092D03, 0x069E0B7B6266DA52, 0x4CF38BE9792C7E00)

    static ulong[] HashesOf(SimConfig config) => [.. Profiles.Select(p => (config with { Extras = p }).Hash())];

    [Fact]
    public void The_default_config_hashes_as_before_Warfront_for_each_profile()
    {
        var actual = HashesOf(new SimConfig());
        output.WriteLine($"default (None, All, Musou, Orks, Autocannon): {string.Join(", ", actual.Select(h => $"0x{h:X16}UL"))}");
        Assert.Equal(DefaultHashes, actual);
    }

    [Fact]
    public void The_golden_config_hashes_as_before_Warfront_for_each_profile()
    {
        var actual = HashesOf(Golden);
        output.WriteLine($"golden (None, All, Musou, Orks, Autocannon): {string.Join(", ", actual.Select(h => $"0x{h:X16}UL"))}");
        Assert.Equal(GoldenHashes, actual);
    }
}
