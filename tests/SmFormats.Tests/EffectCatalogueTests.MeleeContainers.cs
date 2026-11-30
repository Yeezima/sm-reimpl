using SmContent;
using SmFormats.Baf;

namespace SmFormats.Tests;

/// <summary>
/// hit-signatures treatment A: the melee hit containers are a lookup of their own (<see cref="EffectCatalogue.MeleeHitContainers"/>), resolved per path like the weapons', and stay out of the
/// per-match <see cref="EffectCatalogue.Containers"/> (whose effects every match compiles). Synthetic files shaped like the install's.
/// </summary>
public partial class EffectCatalogueTests
{
    const string SwordContainer = "material_effect_container\\weapon_hits\\space_marines\\melee_weapons\\test_sword";
    const string ChaosSwordContainer = "material_effect_container\\weapon_hits\\chaos\\melee_weapons\\test_sword";

    /// <summary>A melee wargear file: a light strike whose primary target hit names <paramref name="container"/>, a secondary target with the fist container.</summary>
    static byte[] Sword(string container = SwordContainer) => SyntheticBafWriter.Build(
        ("common_data", new (string, object)[] { ("slot", "melee") }),
        ("ability_data", new (string, object)[] { ("ability_definitions", new (string, object)[]
        {
            ("ability_melee_x1", new (string, object)[]
            {
                ("primary_target_actions", new (string, object)[] { ("hit_fx", new (string, object)[] { ("actions", new (string, object)[] { ("trigger_material_effect", Material(container)) }) }) }),
                ("secondary_target_actions", new (string, object)[] { ("hit_fx", new (string, object)[] { ("actions", new (string, object)[] { ("trigger_material_effect", Material(container + "_fist")) }) }) }),
            }),
        }) }));

    /// <summary>A melee container: an armour entry (ceramite_armour) and the broken-armour entry, effect names prefixed.</summary>
    static byte[] SwordHits(string prefix = "") => SyntheticBafWriter.Build(
        ("sfx", new (string, object)[] { ("$ref", "action_commands\\post_sound_event"), ("start_event_name", "play_test_sword_hit"), ("trigger_point", "hitpoint") }),
        ("fx", new (string, object)[]
        {
            ("ceramite_armour", new (string, object)[] { ("default", new (string, object)[] { ("play_fx", PlayFx(prefix + "test_sword_ceramite", 1f)) }) }),
            ("broken_ceramite", new (string, object)[] { ("default", new (string, object)[] { ("play_fx", PlayFx(prefix + "test_sword_blood", 1f)) }) }),
        }));

    static Dictionary<string, IReadOnlyList<BafDocument>> SwordContainers() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["test_sword"] = [BafDocument.Read(SwordHits()), BafDocument.Read(SwordHits("chaos_"))],
        ["test_sword_fist"] = [BafDocument.Read(SwordHits("fist_"))],
    };

    [Fact]
    public void Melee_hit_containers_are_read_per_path_and_resolve_the_armour_entry()
    {
        var notes = new List<string>();
        var tables = EffectCatalogue.MeleeHitContainers(
            new Dictionary<string, BafDocument> { ["test_sword"] = BafDocument.Read(Sword()), ["csm_test_sword"] = BafDocument.Read(Sword(ChaosSwordContainer)) },
            SwordContainers(), notes);
        Assert.Equal(4, tables.Count);   // the Marines' and the Chaos path, and each file's secondary target fist
        Assert.Empty(notes);
        var catalogue = Catalogue();
        Assert.Equal(["test_sword_ceramite"], catalogue.ResolveMelee(tables, SwordContainer, armourUp: true).Select(p => p.Name));
        Assert.Equal(["chaos_test_sword_ceramite"], catalogue.ResolveMelee(tables, ChaosSwordContainer, armourUp: true).Select(p => p.Name));   // the chaos path takes the chaos_ file
        Assert.Equal(["test_sword_blood"], catalogue.ResolveMelee(tables, SwordContainer, armourUp: false).Select(p => p.Name));
        Assert.Empty(catalogue.ResolveMelee(tables, "material_effect_container\\nowhere", true));
    }

    [Fact]
    public void Melee_hit_containers_stay_out_of_the_per_match_containers()
    {
        // The weapons' catalogue keeps only the ranged and thrown containers: adding the melee ones there would compile their effects in every match.
        var catalogue = Catalogue();
        Assert.False(catalogue.Containers.ContainsKey(SwordContainer));
        Assert.Empty(catalogue.Resolve(new FxMaterialTrigger(SwordContainer, ""), SmSim.ShotHit.Body, 0, true));
        var notes = new List<string>();
        var missing = EffectCatalogue.MeleeHitContainers(new Dictionary<string, BafDocument> { ["test_sword"] = BafDocument.Read(Sword()) },
            new Dictionary<string, IReadOnlyList<BafDocument>>(), notes);
        Assert.Empty(missing);
        Assert.Equal(2, notes.Count);   // both paths named, neither found
    }
}
