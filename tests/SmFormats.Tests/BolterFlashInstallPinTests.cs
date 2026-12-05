using SmContent;

namespace SmFormats.Tests;

/// <summary>
/// b4-bolter-flash review S3: on the player's install, the four loyalist bolt weapons name the flashes the yellow-flash rule replaces (client/Extras/BolterFlash/BolterFlashRules.cs), the bolter plays
/// <c>bolter_muzzle</c> at the 0.8 the sizes are taken from, and the Chaos counterparts name their own <c>chaos_*</c> flashes (so the loyalist-only rule never reaches them). Names and numbers only.
/// Skipped without an install (never in CI).
/// </summary>
public class BolterFlashInstallPinTests
{
    static readonly Lazy<string?> Game = new(() => GameInstall.TryLocate()?.Dir);
    static readonly Lazy<EffectCatalogue?> Catalogue = new(() => Game.Value is { } dir ? EffectCatalogue.Load(dir) : null);

    public sealed class InstallTheoryAttribute : TheoryAttribute
    {
        public InstallTheoryAttribute()
        {
            if (Game.Value is null) Skip = "Space Marine install not found (the pin needs the player's install; never in CI)";
        }
    }

    public sealed class InstallFactAttribute : FactAttribute
    {
        public InstallFactAttribute()
        {
            if (Game.Value is null) Skip = "Space Marine install not found (the pin needs the player's install; never in CI)";
        }
    }

    static IReadOnlyList<FxPlay> Fire(string wargear) =>
        Catalogue.Value!.Weapons.TryGetValue(wargear, out var w) ? w.Fire : throw new Xunit.Sdk.XunitException($"{wargear} is not in the effect catalogue");

    [InstallTheory]
    [InlineData("sm_mp_ranged_bolter", "bolter_muzzle", 0.8f)]
    [InlineData("sm_mp_ranged_bolter_gold", "bolter_muzzle", 0.8f)]
    [InlineData("sm_mp_pistol_bolter_gold", "bolter_muzzle", 0.8f)]
    [InlineData("sm_mp_pistol_bolt_pistol", "bolt_pistol_muzzle", 1.5f)]
    [InlineData("sm_mp_ranged_sniper_rifle", "stalker_pattern_bolter_muzzle", 0.4f)]
    [InlineData("sm_mp_exotic_heavy_bolter", "heavy_bolter_muzzle", 1f)]
    public void The_loyalist_files_name_the_flashes_the_rule_replaces(string wargear, string muzzle, float scale)
    {
        var play = Assert.Single(Fire(wargear), p => p.Name.EndsWith("_muzzle", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(muzzle, play.Name);
        Assert.Equal(scale, play.Scale, 3);
    }

    [InstallTheory]
    [InlineData("csm_mp_ranged_bolter", "chaos_bolter_muzzle")]
    [InlineData("csm_mp_pistol_bolt_pistol", "chaos_bolter_muzzle")]
    [InlineData("csm_mp_ranged_sniper_rifle", "chaos_stalker_muzzle")]
    [InlineData("csm_mp_exotic_heavy_bolter", "chaos_heavy_bolter_muzzle")]
    public void The_chaos_counterparts_name_their_own_chaos_flashes(string wargear, string muzzle)
    {
        var play = Assert.Single(Fire(wargear), p => p.Name.EndsWith("_muzzle", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(muzzle, play.Name);
        Assert.StartsWith("chaos_", play.Name);
    }
}
