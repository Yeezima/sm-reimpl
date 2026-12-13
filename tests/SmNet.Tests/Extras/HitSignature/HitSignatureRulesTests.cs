using SmClient.Extras.HitSignature;
using SmContent;
using SmSim;

namespace SmNet.Tests.Extras.HitSignature;

/// <summary>hit-signatures, added content: the Classic Extended gate, the crunch sets, the contact flash and the defaults until the owner's pick.</summary>
public class HitSignatureRulesTests
{
    [Fact]
    public void The_gate_is_Classic_Extended_only()
    {
        Assert.False(HitSignatureRules.On(ContentExtras.None));
        Assert.True(HitSignatureRules.On(ContentExtras.All));
        Assert.False(HitSignatureRules.On(ContentExtras.Musou));
        Assert.False(HitSignatureRules.On(ContentExtras.Musou | ContentExtras.Gore));
        Assert.False(HitSignatureRules.On(ContentProfiles.WarfrontProfile));
        Assert.False(HitSignatureRules.On(ContentExtras.Orks));
        Assert.True(HitSignatureRules.On(ContentExtras.Gore));
    }

    [Fact]
    public void Crunch_sets_hold_their_values_and_stay_in_a_safe_range()
    {
        var off = HitSignatureRules.Crunch("off", false)!.Value;
        Assert.True(off.IsOff);
        Assert.True(off.Shape.IsNone);
        Assert.Null(off.Layer);
        Assert.Null(HitSignatureRules.Crunch("a9", false));
        Assert.Equal(new VoiceOffset(1f, -150f, 25f, TailDb: -24f, TailHold: 0.06f, TailFade: 0.10f), HitSignatureRules.Crunch("a1", false)!.Value.Shape);
        Assert.Equal(-200f, HitSignatureRules.Crunch("a1", true)!.Value.Shape.PitchCents);
        Assert.Equal(new VoiceOffset(2f, -350f, 35f, TailDb: -30f, TailHold: 0.04f, TailFade: 0.07f), HitSignatureRules.Crunch("a2", false)!.Value.Shape);
        Assert.Equal(new VoiceOffset(3f, -500f, 30f, TailDb: -24f, TailHold: 0.08f, TailFade: 0.12f), HitSignatureRules.Crunch("a3", true)!.Value.Shape);
        foreach (var name in HitSignatureRules.CrunchNames)
            foreach (bool melee in new[] { false, true })
            {
                var set = HitSignatureRules.Crunch(name, melee)!.Value;
                Assert.Equal(name, set.Name);
                Assert.InRange(set.Shape.GainDb, -3f, 6f);   // a guard against a typo that would blast the mix
                Assert.InRange(set.Shape.PitchCents, -600f, 0f);
                Assert.InRange(set.LayerOffset.GainDb, -12f, 6f);
                if (name.StartsWith('b'))
                {
                    Assert.NotNull(set.Layer);
                    Assert.False(set.OriginalSwitched);   // the weapon's own clang is replaced, its common layers kept
                }
                else Assert.True(set.OriginalSwitched);
            }
    }

    [Fact]
    public void The_flash_keeps_its_screen_size_and_lasts_a_tenth_of_a_second()
    {
        const float fov = 70f;
        float at10 = HitSignatureRules.FlashWorldRadius(10f, fov), at30 = HitSignatureRules.FlashWorldRadius(30f, fov);
        Assert.Equal(0.015f * 2f * 10f * MathF.Tan(35f * MathF.PI / 180f), at10, 4);
        Assert.Equal(HitSignatureRules.FlashMaxRadius, at30);   // clamped
        Assert.Equal(HitSignatureRules.FlashMinRadius, HitSignatureRules.FlashWorldRadius(2f, fov));
        // On screen at 30 m within 20 % of 10 m (the acceptance line): the clamp costs a little at 30 m.
        Assert.InRange(at30 / 30f / (at10 / 10f), 0.8f, 1.0001f);
        Assert.Equal(0.10f, HitSignatureRules.FlashSeconds, 5);
        Assert.Equal(((byte)255, (byte)235, (byte)180), HitSignatureRules.FlashColour(HitStruck.Armour, 0));
        Assert.Equal(((byte)255, (byte)40, (byte)24), HitSignatureRules.FlashColour(HitStruck.Flesh, 0));
        Assert.Equal(((byte)255, (byte)235, (byte)180), HitSignatureRules.FlashColour(HitStruck.Breaking, 0.02));
        Assert.Equal(((byte)255, (byte)40, (byte)24), HitSignatureRules.FlashColour(HitStruck.Breaking, 0.08));
    }

    [Fact]
    public void The_pooled_flash_fades_as_the_tween_did()
    {
        // Review F3: the pool drives the fade per frame from these rules (no tween, no per-hit material).
        Assert.Equal(1f, HitSignatureRules.FlashAlpha(0));
        Assert.Equal(1f, HitSignatureRules.FlashAlpha(0.05));
        Assert.Equal(0.5f, HitSignatureRules.FlashAlpha(0.075), 3);
        Assert.Equal(0f, HitSignatureRules.FlashAlpha(0.10));
        Assert.Equal(0f, HitSignatureRules.FlashAlpha(-0.01));
        // The colour blends from the start colour to the end colour over the fade: the breaking hit white-gold, a fifth of the way, red.
        Assert.Equal(((byte)255, (byte)235, (byte)180), HitSignatureRules.FlashColourBlend(HitStruck.Breaking, 0.02));
        Assert.Equal(((byte)255, (byte)196, (byte)149), HitSignatureRules.FlashColourBlend(HitStruck.Breaking, 0.06));
        Assert.Equal(((byte)255, (byte)40, (byte)24), HitSignatureRules.FlashColourBlend(HitStruck.Breaking, 0.10));
        Assert.Equal(((byte)255, (byte)235, (byte)180), HitSignatureRules.FlashColourBlend(HitStruck.Armour, 0.09));
        Assert.Equal(((byte)255, (byte)40, (byte)24), HitSignatureRules.FlashColourBlend(HitStruck.Flesh, 0.0));
        Assert.Equal(8, HitSignatureRules.FlashPoolSize);
    }

    [Fact]
    public void An_unknown_armour_crunch_name_plays_off_as_the_start_line_says()
    {
        // Review finding 4 (2026-12-02): an unknown --armour-crunch name played the default (a2) while the start line said off.
        Assert.Equal("off", HitSignatureRules.CrunchFor("a9", old: false));
        Assert.Equal("off", HitSignatureRules.CrunchFor("crunchy", false));
        Assert.Equal(HitSignatureRules.DefaultCrunch, HitSignatureRules.CrunchFor(null, false));   // no flag: the owner's pick
        Assert.Equal(HitSignatureRules.DefaultCrunch, HitSignatureRules.CrunchFor("  ", false));
        Assert.Equal("b1", HitSignatureRules.CrunchFor(" B1 ", false));                          // any case, trimmed
        Assert.Equal("off", HitSignatureRules.CrunchFor("a1", old: true));                         // --old-armour-crunch wins
        foreach (var name in HitSignatureRules.CrunchNames) Assert.Equal(name, HitSignatureRules.CrunchFor(name, false));
    }

    [Fact]
    public void The_chainsword_first_strike_borrows_the_next_steps_contact()
    {
        // Owner 2026-12-02 (Classic Extended): the first combo step's hit container has no armour spark entry, so it borrows the next step's.
        const string Contact = "hitsig_contact_chainsword_mp_ceramite_armor";
        string? Chainsword(bool heavy, int step) => !heavy && step >= 2 ? Contact : null;
        Assert.Equal(Contact, HitSignatureRules.BorrowContact(false, 1, Chainsword));
        Assert.Equal(Contact, HitSignatureRules.BorrowContact(false, 0, Chainsword));   // step 0: unknown, read as the first light strike (steps are 1-based)
        Assert.Equal(Contact, HitSignatureRules.BorrowContact(true, 3, Chainsword));    // a heavy strike with none in its chain takes the light chain's
        // The nearest later step wins; none within reach: none.
        Assert.Equal("s3", HitSignatureRules.BorrowContact(false, 1, (h, s) => s >= 3 ? $"s{s}" : null));
        Assert.Null(HitSignatureRules.BorrowContact(false, 1, (h, s) => null));
        Assert.Null(HitSignatureRules.BorrowContact(false, 1, (h, s) => s > 1 + HitSignatureRules.BorrowSteps ? "far" : null));
    }

    [Fact]
    public void A_borrow_looked_up_before_the_contact_effects_are_built_is_not_kept()
    {
        // Fix 6 (QA 2026-12-02): the chainsword's first strike logged "borrowed contact ... step 1: none" for the whole match. The lookup ran before the melee contact effects'
        // spark-only derivatives were built, found no step's contact, and that "none" was kept. The real step numbering: PlayerState.MeleeStep is 1-based, step 1 is the first light
        // strike, mapped to its ability by the chainsword's own combo map. Synthetic hit containers: the first strike's has no armour entry, the later ones one each.
        const string Wargear = "sm_mp_melee_chainsword", Source = "synthetic_ceramite_armour", Contact = "hitsig_contact_" + Source;
        var map = MpClasses.MeleeMapFor(Wargear)!;
        Assert.Equal("ability_melee_x1", map.AbilityOf(false, 1));
        Assert.Equal("ability_melee_x2", map.AbilityOf(false, 2));
        var armourEntry = new Dictionary<string, string?> { ["ability_melee_x1"] = null, ["ability_melee_x2"] = Source, ["ability_melee_x3"] = Source, ["ability_melee_x4"] = Source };
        bool built = false;   // the derivatives are in the effect player only once built (NetworkView.HitContactBuild)
        string? StepSystem(bool heavy, int step) =>
            built && armourEntry.GetValueOrDefault(map.AbilityOf(heavy, step)) is { } source ? "hitsig_contact_" + source : null;
        Assert.Null(StepSystem(false, 1));

        var borrowed = new HitSignatureRules.BorrowedContacts();
        // The first strike lands before the derivatives are built: none for now, and not kept.
        Assert.Null(borrowed.Get(Wargear, false, 1, ready: false, StepSystem, out bool computed));
        Assert.True(computed);
        Assert.Equal(0, borrowed.Count);
        // Built: the next first strike borrows the second step's contact, and keeps it.
        built = true;
        Assert.Equal(Contact, borrowed.Get(Wargear, false, 1, ready: true, StepSystem, out computed));
        Assert.True(computed);
        Assert.Equal(Contact, borrowed.Get(Wargear, false, 1, ready: true, StepSystem, out computed));
        Assert.False(computed);
        // A found contact is kept even when looked up before everything is ready; a "none" computed with everything ready is kept as well.
        Assert.Equal(Contact, borrowed.Get(Wargear, true, 1, ready: false, StepSystem, out _));
        Assert.Null(borrowed.Get("synthetic_no_contact", false, 1, ready: true, (_, _) => null, out computed));
        Assert.True(computed);
        Assert.Null(borrowed.Get("synthetic_no_contact", false, 1, ready: true, (_, _) => "late", out computed));
        Assert.False(computed);
        Assert.Equal(3, borrowed.Count);
    }

    [Fact]
    public void Defaults_after_the_owners_pick()
    {
        // The owner's pick from the clips (2026-12-02) gave Classic Extended B and crunch a2, the core (Faithful) A; the owner (2026-12-06) made the old look (treatment off)
        // the default in Faithful, Extended and Warfront and kept crunch a2. --hit-signature a|b select the treatments; --old-armour-crunch gives crunch off.
        Assert.True(HitStruckRules.DefaultOn);
        Assert.Equal("off", HitStruckRules.DefaultTreatment);
        Assert.Equal("off", HitSignatureRules.DefaultTreatment);
        Assert.Equal("a2", HitSignatureRules.DefaultCrunch);
        Assert.Contains(HitSignatureRules.DefaultCrunch, HitSignatureRules.CrunchNames);
        Assert.Equal(-12f, HitSignatureRules.BreakTickDb);
        Assert.Equal("play_armor_break", HitSignatureRules.BreakEvent);
    }

    [Fact]
    public void The_a_crunch_shapes_the_clang_only_and_b_and_off_are_unchanged()
    {
        // sounds-bubble-1213 A2: the weapon's common layers unshaped (original's switched case off), its armour case posted again as the layer with the shape.
        var a2 = HitSignatureRules.Crunch("a2", melee: false)!.Value;
        var clang = HitSignatureRules.ClangOnly(a2, "play_bolter_hits", old: false);
        Assert.True(clang.Shape.IsNone);
        Assert.Equal("play_bolter_hits", clang.Layer);
        Assert.Equal(a2.Shape, clang.LayerOffset);
        Assert.False(clang.OriginalSwitched);
        Assert.Equal(a2, HitSignatureRules.ClangOnly(a2, "play_bolter_hits", old: true));   // --old-crunch-whole-hit
        foreach (var name in new[] { "off", "b1", "b2" })
        {
            var set = HitSignatureRules.Crunch(name, melee: true)!.Value;
            Assert.Equal(set, HitSignatureRules.ClangOnly(set, "play_bolter_hits", old: false));
        }
        foreach (var name in new[] { "a1", "a3" }) Assert.Equal("x", HitSignatureRules.ClangOnly(HitSignatureRules.Crunch(name, melee: true)!.Value, "x", old: false).Layer);
    }
}
