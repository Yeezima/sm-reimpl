using SmClient.Looks;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01: copy the original layout): <see cref="ClassicDeathLayout"/> keeps the spawn list, the killer card and the ARMORY button apart, inside the window
/// and clear of the HUD's zones at every listed size and with every combination of rows, cards and errors; at 1920 x 1080 the pieces sit where the original's do; nothing is in the centre.
/// Widths come from <see cref="DeathScreenLayoutTests.Estimate"/> (wider than the menu face).
/// </summary>
public class ClassicDeathLayoutTests(ITestOutputHelper output)
{
    static readonly (int W, int H)[] Sizes = [(1280, 720), (1600, 900), (1920, 1080), (2560, 1440), (1024, 768), (2560, 1080), (3440, 1440), (1920, 1200), (1280, 1024)];

    /// <summary>The Options' HUD scale at its ends and default (75-125 %).</summary>
    static readonly float[] HudScales = [0.75f, 1f, 1.25f];

    static ControlPointView P(Team owner) => new(owner, owner, 1f, false);

    static SpawnListModel List(int homers, int points, int held, int pickedIndex, float left = 2f, float overtime = 0f)
    {
        var options = new List<SpawnChoice> { SpawnChoice.SpawnRoom };
        var pts = new List<ControlPointView>();
        for (int i = 0; i < points; i++) { pts.Add(P(i < held ? Team.SpaceMarines : i % 2 == 0 ? Team.Chaos : Team.None)); if (i < held) options.Add(new SpawnChoice(SpawnChoiceKind.ControlPoint, i)); }
        for (int i = 0; i < homers; i++) options.Add(new SpawnChoice(SpawnChoiceKind.Homer, 10 + i));
        var picked = pickedIndex >= 0 && pickedIndex < options.Count ? options[pickedIndex] : SpawnChoice.SpawnRoom;
        return SpawnListRules.Build(options, points > 0, pts, id => id % 2 == 0 ? "XxGRIMDARK WARMASTER OF THE EYExX" : "Brother Castor", picked, left, overtime, 5f);
    }

    static DeathCard Killer(string name, bool info = true, bool slain = false, bool equipment = true)
    {
        var card = new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, name, "CHAOS RAPTOR", Team.Chaos, 3, "HEAVY BOLTER", "heavy_bolter", false, 7);
        if (!info) return card;
        card = DeathCardRules.WithKillInfo(card, 7, 3, slain ? 0f : 62f, 140f, 100f, 200f, !slain, 23f, ("Power Swordsman's Zeal of the Long Name", "zeal"), null);
        return equipment ? DeathCardRules.WithEquipment(card, ("Frag Grenades", "frag")) : card;
    }

    static IEnumerable<(string Name, ClassicDeathInputs Input)> Cases()
    {
        var lists = new (string, SpawnListModel?)[]
        {
            ("annihilation", List(0, 0, 0, 0)),
            ("homers2", List(2, 0, 0, 1)),
            ("seize4", List(0, 4, 2, 2)),
            ("seize5-homers3", List(3, 5, 3, 4)),
            ("worst", List(7, 6, 6, 9)),   // 14 rows, the original's maximum
            ("none", null),
        };
        var cards = new (string, DeathCard?)[]
        {
            ("killer", Killer("Kasthrax")), ("killer-long", Killer("XxGRIMDARK WARMASTER OF THE EYExX")), ("killer-wide", Killer(new string('W', 32))),
            ("killer-slain", Killer("Kasthrax", slain: true)), ("no-info", Killer("Kasthrax", info: false)), ("no-equipment", Killer("Kasthrax", equipment: false)),
            ("ally", new DeathCard(DeathCardKind.Ally, DeathCardRules.SlainByAlly, "Brother Castor", "TACTICAL MARINE", Team.SpaceMarines, 3, "BOLTER", "bolter", false, 1)),
            ("own-hand", new DeathCard(DeathCardKind.OwnHand, DeathCardRules.OwnHand, "", "", Team.None, 1, "FRAG GRENADE", "frag", false, 1)),
            ("fall", new DeathCard(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 1)),
            ("unknown", DeathCardRules.Unknown()), ("none", null),
        };
        var errors = new[] { "", "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE" };
        foreach (var (ln, list) in lists)
            foreach (var (cn, card) in cards)
                foreach (var err in errors)
                    foreach (var (key, armory) in new[] { ("E", "ESC"), ("B", "START"), ("", "") })
                        yield return ($"{ln}/{cn}/{(err.Length > 0 ? "error" : "-")}/{key}", new ClassicDeathInputs { List = list, Card = card, Error = err, PickKey = key, ArmoryKey = armory, Armory = armory.Length > 0 ? ClassicDeathLayout.ArmoryWord : "LOADING..." });
    }

    static bool IsText(ClassicItem i) => i.Text.Length > 0;

    [Fact]
    public void Nothing_overlaps_and_everything_is_inside_the_window_and_clear_of_the_HUD_at_every_size()
    {
        int layouts = 0;
        var problems = new List<string>();
        foreach (var (w, h) in Sizes)
        foreach (float wanted in HudScales)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            float k = ClassicDeathLayout.FitScale(vw, vh, wanted, DeathScreenLayoutTests.Estimate);
            foreach (var (name, input) in Cases())
            {
                var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, k, fit: false);
                layouts++;
                void Problem(string what) { if (problems.Count < 20) problems.Add($"{w}x{h} HUD {wanted:P0} (drawn {k:P0}) {name}: {what}"); }
                foreach (var i in r.Items) if (!i.Box.Inside(r.Virtual)) Problem($"{i.Kind} '{i.Text}' {i.Box} outside the window");
                // Within a group no two pieces share area, except a picture or text drawn on its own plate (a row's text and marker on its bar, the banner's words on it, an item's tile, ARMORY's words).
                bool OnPlate(ClassicItem a, ClassicItem b) =>
                    (a.Kind == ClassicItemKind.Row && b.Kind is ClassicItemKind.RowText or ClassicItemKind.RowMarker && b.Index == a.Index)
                    || (a.Kind == ClassicItemKind.Banner && b.Kind == ClassicItemKind.BannerText)
                    || (a.Kind == ClassicItemKind.Armory && b.Kind == ClassicItemKind.ArmoryText);
                for (int a = 0; a < r.Items.Count; a++)
                    for (int b = a + 1; b < r.Items.Count; b++)
                    {
                        var x = r.Items[a]; var y = r.Items[b];
                        if (OnPlate(x, y) || OnPlate(y, x)) continue;
                        if (x.Kind == ClassicItemKind.Rule && y.Kind == ClassicItemKind.Rule) continue;
                        if (x.Box.Near(y.Box)) Problem($"{x.Kind}#{x.Index} '{x.Text}' {x.Box} overlaps {y.Kind}#{y.Index} '{y.Text}' {y.Box}");
                    }
                // Text on a plate stays inside it.
                foreach (var t in r.Of(ClassicItemKind.RowText)) foreach (var bar in r.Of(ClassicItemKind.Row)) if (bar.Index == t.Index && !t.Box.Inside(bar.Box, 0.5f)) Problem($"row text '{t.Text}' {t.Box} leaves its bar {bar.Box}");
                foreach (var t in r.Of(ClassicItemKind.BannerText)) foreach (var bn in r.Of(ClassicItemKind.Banner)) if (!t.Box.Inside(bn.Box, 0.5f)) Problem($"banner text {t.Box} leaves the banner {bn.Box}");
                foreach (var t in r.Of(ClassicItemKind.ArmoryText)) foreach (var bn in r.Of(ClassicItemKind.Armory)) if (!t.Box.Inside(bn.Box, 0.5f)) Problem($"ARMORY text {t.Box} leaves its button {bn.Box}");
                // The three groups apart; every piece clear of the HUD's zones and the reward zone by 8.
                // At 100 % the groups' outlines; at another HUD scale piece by piece across groups (ClassicDeathLayout.GroupsApart).
                if (!ClassicDeathLayout.GroupsApart(r)) Problem($"groups too near: list {r.List} card {r.Card} armory {r.ArmoryZone}");
                foreach (var i in r.Items)
                    foreach (var (zn, zone) in new[] { ("vitals bar", r.VitalsBar), ("kill feed", r.Feed), ("score box", r.ScoreBox), ("reward zone", r.Rewards) })
                        if (i.Box.Near(zone, 8f)) Problem($"{i.Kind}#{i.Index} '{i.Text}' {i.Box} too near the {zn} {zone}");
                if (r.Rewards.Near(r.ScoreBox) || !r.Rewards.Inside(r.Virtual)) Problem($"reward zone {r.Rewards} meets the score box or leaves the window");
                // Text sizes: table levels; never under 12 window pixels where the match's text scale is at least 2/3 (1280 x 720 and up at 16:9). A 1024 x 768 window runs the table at
                // half scale (9 px Small, as every menu and HUD text there): the size table's own floor, reported, not a failure.
                float textScale = DeathScreenLayout.TextScale(w, h);
                // HUD scale: the text is drawn at its level times the HUD scale; under 100 % the floor goes down with it (the owner's own choice, as every HUD text).
                foreach (var i in r.Items.Where(IsText))
                    if (!DeathScreenLayout.Levels.Contains(i.Level) || (textScale >= 0.66f && i.Level * textScale * k < 11.99f * MathF.Min(1f, k))) Problem($"{i.Kind} at level {i.Level} ({i.Level * textScale * k:F1} px)");
                if (input.Error.Length > 0 && input.List is not null && r.Of(ClassicItemKind.ErrorLine).Count() is var lines && (lines == 0 || lines > 2)) Problem($"the error takes {lines} lines");
            }
        }
        output.WriteLine($"{layouts} layouts at {Sizes.Length} sizes");
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void No_text_is_drawn_in_the_centre_of_the_screen()
    {
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            var centre = new DeathBox(vw / 2f - 100f, 380f, vw / 2f + 100f, 700f);   // the original's empty centre (the banner's faded end may reach toward it on a narrow window; no words)
            Assert.Equal(centre, ClassicDeathLayout.CentreBox(vw));
            foreach (float wanted in HudScales)
            {
                float k = ClassicDeathLayout.FitScale(vw, vh, wanted, DeathScreenLayoutTests.Estimate);
                foreach (var (name, input) in Cases())
                {
                    var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, k, fit: false);
                    foreach (var i in r.Items.Where(IsText)) Assert.False(i.Box.Near(centre), $"{w}x{h} HUD {k:P0} {name}: {i.Kind} '{i.Text}' {i.Box} in the centre {centre}");
                }
            }
        }
    }

    [Fact]
    public void At_1920_by_1080_the_pieces_sit_where_the_original_puts_them()
    {
        var input = new ClassicDeathInputs { List = List(0, 4, 2, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        var r = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate);
        Assert.Equal(1f, r.Unit);
        var first = r.Of(ClassicItemKind.Row).First(i => i.Index == 0).Box;
        output.WriteLine($"first row {first}, list {r.List}, card {r.Card}, armory {r.ArmoryZone}");
        // The original (stage 1280 x 720, times 1.5): the list at about 10 % from the left, the first row about 30 % of the width and 4 % of the height, rows 45 apart.
        Assert.InRange(first.X0 / 1920f, 0.09f, 0.115f);
        Assert.InRange(first.W / 1920f, 0.28f, 0.33f);
        Assert.InRange(first.H / 1080f, 0.035f, 0.045f);
        var timer = r.Of(ClassicItemKind.HomeTimer).Single().Box;
        Assert.True(timer.Y1 <= first.Y0 && timer.Y0 / 1080f is > 0.11f and < 0.15f, $"the timer {timer} sits above the first row {first}");
        Assert.InRange((timer.X0 + timer.X1) / 2f, first.X0 + first.W * 0.4f, first.X0 + first.W * 0.6f);   // centred above it
        var rows = r.Of(ClassicItemKind.Row).Skip(1).Select(i => i.Box.Y0).ToList();
        for (int k = 1; k < rows.Count; k++) Assert.Equal(45f, rows[k] - rows[k - 1], 0.01f);
        // The point timer breaks the rule between the first row and the points.
        var pt = r.Of(ClassicItemKind.PointTimer).Single().Box;
        Assert.True(pt.Y0 >= first.Y1 && pt.Y1 <= rows[0], $"point timer {pt}");
        Assert.Equal(2, r.Of(ClassicItemKind.Rule).Count());
        // The card: the banner's centre near 76 % of the width and its top near 28 %; item tiles from 63 % of the width.
        var banner = r.Of(ClassicItemKind.Banner).Single().Box;
        Assert.InRange((banner.X0 + banner.X1) / 2f / 1920f, 0.74f, 0.78f);
        Assert.InRange(banner.Y0 / 1080f, 0.26f, 0.3f);
        var tiles = r.Of(ClassicItemKind.ItemTile).Select(i => i.Box).ToList();
        Assert.Equal(3, tiles.Count);
        Assert.InRange(tiles[0].X0 / 1920f, 0.62f, 0.64f);
        // The ARMORY button at the bottom right.
        var armory = r.Of(ClassicItemKind.Armory).Single().Box;
        Assert.True(armory.X1 > 1800f && armory.Y1 > 1000f, $"{armory}");
        // The pick key sits just right of the picked bar.
        var key = r.Of(ClassicItemKind.PickKey).Single().Box;
        Assert.InRange(key.X0 - first.X1, 4f, 20f);
    }

    [Fact]
    public void Narrower_than_16_by_9_the_design_shrinks_and_every_text_drops_one_level()
    {
        var input = new ClassicDeathInputs { List = List(0, 4, 2, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        var (vw, vh) = DeathScreenLayout.VirtualSize(1024, 768);
        var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate);
        Assert.Equal(0.75f, r.Unit, 0.001f);
        Assert.Equal(DeathScreenLayout.Value, r.Of(ClassicItemKind.HomeTimer).Single().Level);   // Label 36 at 16:9
        Assert.Equal(DeathScreenLayout.Caption, r.Of(ClassicItemKind.BannerText).Single().Level);   // Value 30 at 16:9
        var wide = ClassicDeathLayout.Compute(2560f * 1080f / 1080f, 1080f, input, DeathScreenLayoutTests.Estimate);
        Assert.Equal(1f, wide.Unit);
        // At 21:9 the columns keep their distance from the centre.
        float cx = 1280f;
        Assert.Equal(1920f / 2f - ClassicDeathLayout.ListLeft, cx - wide.Of(ClassicItemKind.Row).First().Box.X0, 0.01f);
    }

    [Fact]
    public void The_card_lists_equipment_then_both_perks_and_an_empty_slot_says_so()
    {
        var card = new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax", "CHAOS RAPTOR", Team.Chaos, 3, "BOLTER", "bolter", false, 7);
        Assert.Empty(DeathCardRules.Items(card));   // no KillInfo yet: no item rows (never placeholders)
        var full = DeathCardRules.WithEquipment(DeathCardRules.WithKillInfo(card, 7, 3, 50f, 0f, 100f, 100f, true, 9f, ("Iron Halo", "iron_halo"), ("Bolter Drill", "drill")), ("Frag Grenades", "frag"));
        Assert.Equal(["FRAG GRENADES", "IRON HALO", "BOLTER DRILL"], DeathCardRules.Items(full).Select(i => i.Name));
        Assert.Equal(["frag", "iron_halo", "drill"], DeathCardRules.Items(full).Select(i => i.Picture));
        // 255 on the wire (the view resolves it to null): an empty slot, said in words.
        var empty = DeathCardRules.WithEquipment(DeathCardRules.WithKillInfo(card, 7, 3, 50f, 0f, 100f, 100f, true, 9f, null, null), null);
        Assert.Equal([DeathCardRules.NoEquipment, DeathCardRules.NoPerk, DeathCardRules.NoPerk], DeathCardRules.Items(empty).Select(i => i.Name));
        Assert.All(DeathCardRules.Items(empty), i => Assert.True(i.Empty));
        // KillInfo without the equipment applied (an older message): the two perks alone.
        Assert.Equal(2, DeathCardRules.Items(DeathCardRules.WithKillInfo(card, 7, 3, 50f, 0f, 100f, 100f, true, 9f, null, null)).Count);
        // A compact panel takes no equipment and lists nothing.
        var fall = new DeathCard(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 1);
        Assert.Same(fall, DeathCardRules.WithEquipment(fall, ("Frag Grenades", "frag")));
        Assert.Empty(DeathCardRules.Items(fall));
        Assert.Empty(DeathCardRules.Items(null));
    }

    [Theory]
    [InlineData(DeathCardKind.Fall, DeathCardRules.Fell)]
    [InlineData(DeathCardKind.OwnHand, DeathCardRules.OwnHand)]
    [InlineData(DeathCardKind.Ally, DeathCardRules.SlainByAlly)]
    [InlineData(DeathCardKind.Unknown, DeathCardRules.Slain)]
    public void Without_an_enemy_killer_the_banner_carries_the_wording_and_there_are_no_vitals_or_items(DeathCardKind kind, string words)
    {
        var card = new DeathCard(kind, words, kind == DeathCardKind.Ally ? "Brother Castor" : "", "", Team.SpaceMarines, kind == DeathCardKind.Ally ? 3 : 0, "BOLTER", "bolter", false, 1)
        {
            Vitals = new DeathCardVitals(10f, 100f, 50f, 100f, true), Perks = [new DeathCardPerk("IRON HALO", "")],
        };
        var r = ClassicDeathLayout.Compute(1920f, 1080f, new ClassicDeathInputs { Card = card }, DeathScreenLayoutTests.Estimate);
        Assert.Equal(words, r.Of(ClassicItemKind.BannerText).Single().Text);
        Assert.Empty(r.Of(ClassicItemKind.VitalsMeter));
        Assert.Empty(r.Of(ClassicItemKind.ItemTile));
        Assert.Empty(r.Of(ClassicItemKind.KillerSlain));
    }

    [Fact]
    public void A_killer_card_shows_the_name_the_two_meters_with_numbers_and_no_level_or_distance()
    {
        var card = DeathCardRules.WithEquipment(DeathCardRules.WithKillInfo(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax", "CHAOS RAPTOR", Team.Chaos, 3, "BOLTER", "bolter", false, 7),
            7, 3, 61.2f, 140f, 100f, 200f, true, 23f, ("Iron Halo", ""), null), ("Frag Grenades", ""));
        var r = ClassicDeathLayout.Compute(1920f, 1080f, new ClassicDeathInputs { Card = card }, DeathScreenLayoutTests.Estimate);
        Assert.Equal("Kasthrax", r.Of(ClassicItemKind.BannerText).Single().Text);
        Assert.Equal(["140", "62"], r.Of(ClassicItemKind.VitalsNumber).Select(i => i.Text));
        Assert.Equal(2, r.Of(ClassicItemKind.VitalsMeter).Count());
        Assert.DoesNotContain(r.Items, i => i.Text.Contains("LEVEL") || i.Text.EndsWith(" M"));
        Assert.Equal(3, r.Of(ClassicItemKind.ItemTile).Count());
        var slain = DeathCardRules.WithKillInfo(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "Kasthrax", "", Team.Chaos, 3, "", "", false, 8), 8, 3, 0f, 0f, 100f, 100f, false, 0f, null, null);
        var rs = ClassicDeathLayout.Compute(1920f, 1080f, new ClassicDeathInputs { Card = slain }, DeathScreenLayoutTests.Estimate);
        Assert.Equal(DeathCardRules.KillerSlain, rs.Of(ClassicItemKind.KillerSlain).Single().Text);
        Assert.Empty(rs.Of(ClassicItemKind.VitalsMeter));
    }

    /// <summary>M3b review fix: a row's words wider than its bar are cut at the bar (never an ellipsis), as the banner's; the item carries the cut text the view draws.</summary>
    [Fact]
    public void An_over_wide_row_label_is_cut_to_its_bar()
    {
        string wide = new('W', 80);
        var options = new List<SpawnChoice> { SpawnChoice.SpawnRoom, new(SpawnChoiceKind.Homer, 12) };
        var list = SpawnListRules.Build(options, false, [], id => wide, SpawnChoice.SpawnRoom, 2f, 0f, 5f);
        foreach (var (w, h) in Sizes)
        {
            var r = ClassicDeathLayout.Compute(w * 1080f / h, 1080f, new ClassicDeathInputs { List = list }, DeathScreenLayoutTests.Estimate);
            var text = r.Of(ClassicItemKind.RowText).Single(t => t.Index == 1);
            var bar = r.Of(ClassicItemKind.Row).Single(b => b.Index == 1);
            Assert.True(text.Text.Length is > 1 and < 80, $"{w} x {h}: '{text.Text}' not cut");
            Assert.StartsWith(text.Text, wide);
            Assert.DoesNotContain("...", text.Text);
            Assert.True(DeathScreenLayoutTests.Estimate(text.Text, text.Level) <= bar.Box.X1 - 12f * r.Unit - text.Box.X0 + 0.01f, $"{w} x {h}: '{text.Text}' still wider than its bar");
            Assert.Equal(SpawnListRules.DefaultLabel, r.Of(ClassicItemKind.RowText).Single(t => t.Index == 0).Text);   // a label that fits is untouched
        }
    }

    /// <summary>Owner 2026-12-03 ("hide both"): the HUD hides its centre message and point markers while the Classic screen is in use and the player is dead, or while the demo's screen is up.</summary>
    [Fact]
    public void The_HUD_hides_its_centre_message_only_while_the_Classic_screen_is_in_use_and_the_player_is_dead()
    {
        Assert.True(ClassicDeathLayout.HudCentreHidden(newScreen: true, dead: true, ended: false, demo: false));
        Assert.False(ClassicDeathLayout.HudCentreHidden(newScreen: true, dead: false, ended: false, demo: false));   // back at the respawn
        Assert.False(ClassicDeathLayout.HudCentreHidden(newScreen: false, dead: true, ended: false, demo: false));   // --old-death-screen, Musou Mode, Warfront
        Assert.False(ClassicDeathLayout.HudCentreHidden(newScreen: true, dead: true, ended: true, demo: false));     // the match's end has its own screens
        Assert.True(ClassicDeathLayout.HudCentreHidden(newScreen: false, dead: false, ended: false, demo: true));     // --death-screen-demo
    }

    // ---- batch 4: the death screen follows the HUD scale (owner 2026-12-01 "HUD options"; follow-up card 2026-12-04) ----

    [Fact]
    public void At_the_default_HUD_scale_the_layout_is_the_original_one()
    {
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            Assert.Equal(1f, ClassicDeathLayout.FitScale(vw, vh, 1f, DeathScreenLayoutTests.Estimate));
            foreach (var (name, input) in Cases().Take(60))
            {
                var a = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate);
                var b = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, 1f);
                Assert.Equal(1f, a.HudScale);
                Assert.Equal(a.Items, b.Items);
                Assert.Equal((a.List, a.Card, a.ArmoryZone, a.Rewards), (b.List, b.Card, b.ArmoryZone, b.Rewards));
            }
            Assert.Equal(ClassicDeathLayout.RewardsZone(vw, vh), ClassicDeathLayout.RewardsZone(vw, vh, 1f));
            Assert.Equal(ClassicDeathLayout.RewardsZone(vw, vh), ClassicDeathLayout.RewardsZone(vw, vh, 0.75f));   // smaller: the zone stays
        }
    }

    [Fact]
    public void The_screen_scales_with_the_HUD_scale_and_backs_off_only_as_far_as_the_window_needs()
    {
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            float small = ClassicDeathLayout.FitScale(vw, vh, 0.75f, DeathScreenLayoutTests.Estimate), large = ClassicDeathLayout.FitScale(vw, vh, 1.25f, DeathScreenLayoutTests.Estimate);
            output.WriteLine($"{w}x{h}: HUD 75 % drawn {small:P0}, HUD 125 % drawn {large:P0}");
            Assert.Equal(0.75f, small, 0.001f);   // smaller always fits
            Assert.InRange(large, 1.05f, 1.25f);   // larger: as far as fits (the original's layout already fills a 16:9 window)
            Assert.All(ClassicDeathLayout.FitProbes(), p => Assert.True(ClassicDeathLayout.Fits(ClassicDeathLayout.Compute(vw, vh, p, DeathScreenLayoutTests.Estimate, large, fit: false))));
            if (large < 1.25f)
                Assert.Contains(ClassicDeathLayout.FitProbes(), p => !ClassicDeathLayout.Fits(ClassicDeathLayout.Compute(vw, vh, p, DeathScreenLayoutTests.Estimate, large + ClassicDeathLayout.FitStep, fit: false)));
        }
        // Not a number, zero or negative: 100 %; beyond the range: clamped.
        Assert.Equal(1f, ClassicDeathLayout.SafeScale(float.NaN));
        Assert.Equal(1f, ClassicDeathLayout.SafeScale(0f));
        Assert.Equal(ClassicDeathLayout.MaxHudScale, ClassicDeathLayout.SafeScale(9f));
    }

    [Theory]
    [InlineData(0.75f)]
    [InlineData(1.25f)]
    public void Each_group_scales_about_its_outer_corner(float wanted)
    {
        var input = new ClassicDeathInputs { List = List(0, 4, 2, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        var at1 = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate);
        var r = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate, wanted);
        float k = r.HudScale;
        Assert.Equal(wanted, r.HudScaleWanted);
        DeathBox One(ClassicDeathLayoutResult x, ClassicItemKind kind) => x.Of(kind).First().Box;
        // The banner: its right end and top stay (the card's top-right corner), its width scales.
        var b1 = One(at1, ClassicItemKind.Banner); var b = One(r, ClassicItemKind.Banner);
        Assert.Equal(b1.W * k, b.W, 0.01f);
        Assert.Equal(b1.H * k, b.H, 0.01f);
        Assert.Equal(b1.Y0, b.Y0, 0.01f);
        Assert.Equal(b1.X1, b.X1, 0.01f);   // the banner ends at the card's right edge
        // The first row: its left edge stays; at most it moves down under a larger vitals bar.
        var f1 = One(at1, ClassicItemKind.Row); var f = One(r, ClassicItemKind.Row);
        Assert.Equal(f1.X0, f.X0, 0.01f);
        Assert.Equal(f1.W * k, f.W, 0.01f);
        if (k < 1f) Assert.True(f.Y0 < f1.Y0);
        // The ARMORY button: its bottom-right corner stays.
        var a1 = One(at1, ClassicItemKind.Armory); var a = One(r, ClassicItemKind.Armory);
        Assert.Equal((a1.X1, a1.Y1), (a.X1, a.Y1));
        Assert.Equal(a1.H * k, a.H, 0.01f);
    }
}
