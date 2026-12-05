using SmClient.Customizer.Model;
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

    /// <summary>Every step of the Options' HUD scale slider (75-125 % in 5 % steps; batch 4 review S3).</summary>
    static readonly float[] HudScales = [.. Enumerable.Range(0, 11).Select(i => MathF.Round(0.75f + 0.05f * i, 2))];

    /// <summary>The layout beside the default HUD at the asked scale, the screen drawn at <paramref name="drawn"/> (batch 4 review S2: the HUD draws at the asked scale).</summary>
    static ClassicDeathLayoutResult At(float vw, float vh, ClassicDeathInputs input, float wanted, float drawn) =>
        ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, DeathHud.Default(vw, vh, wanted), drawn);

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

    /// <summary>Every combination of list, card, error and keys; with <paramref name="hint"/> the death cursor's hint as the live screen shows it (round 2 review SF2: ORBIT CAMERA with the keyboard keys, SHOW CURSOR with the pad's, none without keys).</summary>
    static IEnumerable<(string Name, ClassicDeathInputs Input)> Cases(bool hint = true)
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
                    foreach (var (key, armory, words) in new[] { ("E", "ESC", DeathCursor.OrbitWords), ("B", "START", DeathCursor.ShowCursorWords), ("", "", "") })
                        yield return ($"{ln}/{cn}/{(err.Length > 0 ? "error" : "-")}/{key}", new ClassicDeathInputs { List = list, Card = card, Error = err, PickKey = key, ArmoryKey = armory, Armory = armory.Length > 0 ? ClassicDeathLayout.ArmoryWord : "LOADING...",
                            HintKey = hint && words.Length > 0 ? DeathCursor.ToggleKey : "", Hint = hint ? words : "" });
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
                var r = At(vw, vh, input, wanted, k);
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
                if (!ClassicDeathLayout.RewardsClearOfScore(r) || !r.Rewards.Inside(r.Virtual)) Problem($"reward zone {r.Rewards} meets the score box or leaves the window");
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
                    var r = At(vw, vh, input, wanted, k);
                    // The aligned places (owner 2026-12-05) let the pick key's cap reach the centre's edge on a narrow window at 100 % or less (ClassicDeathLayout.CentreExempt); no words.
                    foreach (var i in r.Items.Where(IsText)) Assert.False(i.Box.Near(centre) && !ClassicDeathLayout.CentreExempt(r, i), $"{w}x{h} HUD {k:P0} {name}: {i.Kind} '{i.Text}' {i.Box} in the centre {centre}");
                }
            }
        }
    }

    [Fact]
    public void At_1920_by_1080_the_pieces_sit_where_the_original_puts_them()
    {
        var input = new ClassicDeathInputs { List = List(0, 4, 2, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        var r = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate, oldPositions: true);   // --old-death-positions: the original's places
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
    public void The_screen_scales_with_the_HUD_scale_and_backs_off_only_as_far_as_the_window_needs()
    {
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            float small = ClassicDeathLayout.FitScale(vw, vh, 0.75f, DeathScreenLayoutTests.Estimate), large = ClassicDeathLayout.FitScale(vw, vh, 1.25f, DeathScreenLayoutTests.Estimate);
            output.WriteLine($"{w}x{h}: HUD 75 % drawn {small:P0}, HUD 125 % drawn {large:P0}");
            Assert.Equal(0.75f, small, 0.001f);   // smaller always fits
            // Larger: as far as fits (the original's layout already fills a 16:9 window). With the aligned places (owner 2026-12-05) 4:3 and 5:4 stay at 100 %: any growth takes the pick key's cap
            // into the empty centre (ClassicDeathLayout.CentreExempt); --old-death-positions keeps 103 % and 104 %.
            Assert.InRange(large, w * 3 <= h * 4 + 1 ? 1f : 1.03f, 1.25f);
            Assert.InRange(ClassicDeathLayout.FitScale(vw, vh, 1.25f, DeathScreenLayoutTests.Estimate, oldPositions: true), 1.03f, 1.25f);
            Assert.All(ClassicDeathLayout.FitProbes(), p => Assert.True(ClassicDeathLayout.Fits(At(vw, vh, p, 1.25f, large))));
            if (large < 1.25f)
                Assert.Contains(ClassicDeathLayout.FitProbes(), p => !ClassicDeathLayout.Fits(At(vw, vh, p, 1.25f, large + ClassicDeathLayout.FitStep)));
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
        // --old-death-positions: each group about its own outer corner (the aligned places: The_list_and_card_tops_align_at_every_step_and_aspect).
        var input = new ClassicDeathInputs { List = List(0, 4, 2, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        var at1 = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate, oldPositions: true);
        var r = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate, wanted, oldPositions: true);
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
    // ---- batch 4 review fixes (S1-S3) ----

    /// <summary>Every case laid out on a window, as one hash: the outlines, the reward zone and every piece (kind, row, level, text, box to 0.01).</summary>
    static string GoldenDump(int w, int h, Func<float, float, ClassicDeathInputs, ClassicDeathLayoutResult> compute, bool hint = true)
    {
        var sb = new System.Text.StringBuilder();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        string B(DeathBox b) => string.Format(inv, "{0:F2} {1:F2} {2:F2} {3:F2}", b.X0, b.Y0, b.X1, b.Y1);
        foreach (var (name, input) in Cases(hint))
        {
            var r = compute(w * 1080f / h, 1080f, input);
            sb.Append(name).Append('|').Append(B(r.List)).Append('|').Append(B(r.Card)).Append('|').Append(B(r.ArmoryZone)).Append('|').Append(B(r.Rewards)).Append('\n');
            foreach (var i in r.Items) sb.Append(i.Kind).Append(' ').Append(i.Index).Append(' ').Append(i.Level).Append(' ').Append(i.Text).Append(' ').Append(B(i.Box)).Append('\n');
        }
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(sb.ToString())))[..16];
    }

    /// <summary>
    /// Batch 4 review S3: at the default HUD the layout is the shipped one, pinned against hashes captured from the base layout (main fa38fe2c's ClassicDeathLayout, before the HUD scale work) over
    /// every case at every listed size, not the new code against itself.
    /// </summary>
    [Fact]
    public void With_old_death_positions_the_default_HUD_layout_matches_the_base_commit()
    {
        var golden = new Dictionary<(int, int), string>
        {
            [(1280, 720)] = "AB0EB345C8BA903C", [(1600, 900)] = "AB0EB345C8BA903C", [(1920, 1080)] = "AB0EB345C8BA903C", [(2560, 1440)] = "AB0EB345C8BA903C",
            [(1024, 768)] = "0E7C8014D565F1C4", [(2560, 1080)] = "2E5FE27C08F9DB63", [(3440, 1440)] = "47705A4F19C672B7", [(1920, 1200)] = "3694CC112DA8C04D", [(1280, 1024)] = "BBA5DE66FF07C1AE",
        };
        foreach (var (w, h) in Sizes)
        {
            // The base commit had no cursor hint: its cases without it.
            Assert.Equal(golden[(w, h)], GoldenDump(w, h, (vw, vh, input) => ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, oldPositions: true), hint: false));
            Assert.Equal(golden[(w, h)], GoldenDump(w, h, (vw, vh, input) => ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, DeathHud.At(vw, vh, HudSettings.Default, oldPositions: true), null), hint: false));
        }
    }

    /// <summary>
    /// Owner 2026-12-05 (the aligned places): the layout at the default HUD is pinned against hashes captured when the alignment landed (an owner change: the base commit's hashes above now hold
    /// only for <c>--old-death-positions</c>).
    /// </summary>
    [Fact]
    public void At_the_default_HUD_scale_the_aligned_layout_matches_its_pinned_hashes()
    {
        var golden = new Dictionary<(int, int), string>
        {
            [(1280, 720)] = "4CDF51236F44130F", [(1600, 900)] = "4CDF51236F44130F", [(1920, 1080)] = "4CDF51236F44130F", [(2560, 1440)] = "4CDF51236F44130F",
            [(1024, 768)] = "B7C32ACD142B531D", [(2560, 1080)] = "5E8AFF4883FBC7D5", [(3440, 1440)] = "698D8657BF8AFEE4", [(1920, 1200)] = "8FD4D34ACC4F5130", [(1280, 1024)] = "DD4CA7304D4D294A",
        };
        var actual = new List<string>();
        foreach (var (w, h) in Sizes)
        {
            string a = GoldenDump(w, h, (vw, vh, input) => ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate));
            actual.Add($"{w}x{h} {a}");
            Assert.Equal(a, GoldenDump(w, h, (vw, vh, input) => ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, DeathHud.At(vw, vh, HudSettings.Default), null)));
        }
        output.WriteLine(string.Join("; ", actual));
        foreach (var (w, h) in Sizes) Assert.Equal(golden[(w, h)], actual.First(s => s.StartsWith($"{w}x{h} ", StringComparison.Ordinal))[($"{w}x{h} ").Length..]);
    }

    /// <summary>
    /// Round 2 review SF2: <c>--old-death-positions</c> with the death cursor's hint (the switch restores the places only; the cursor and its hint stay): every case at every size keeps its
    /// pieces apart and inside the window, the hint sits under the list (12 under its last row or error), and the layout is pinned.
    /// </summary>
    [Fact]
    public void Old_death_positions_with_the_cursor_hint_lay_out_and_are_pinned()
    {
        var golden = new Dictionary<(int, int), string>
        {
            [(1280, 720)] = "D1420B245C2E2A0A", [(1600, 900)] = "D1420B245C2E2A0A", [(1920, 1080)] = "D1420B245C2E2A0A", [(2560, 1440)] = "D1420B245C2E2A0A",
            [(1024, 768)] = "C510D881E951E5CD", [(2560, 1080)] = "DEC906C2D951C914", [(3440, 1440)] = "0673315447F89D39", [(1920, 1200)] = "652FD2BCB313DD90", [(1280, 1024)] = "901FEEF2CBCF6C28",
        };
        var actual = new List<string>();
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            foreach (var (name, input) in Cases().Where(c => c.Input.Hint.Length > 0 && c.Input.List is not null))
            {
                var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, oldPositions: true);
                var hk = r.Of(ClassicItemKind.HintKey).Single().Box;
                var ht = r.Of(ClassicItemKind.HintText).Single().Box;
                float above = r.Items.Where(i => ClassicDeathLayout.GroupOf(i.Kind) == 0 && i.Kind is not (ClassicItemKind.HintKey or ClassicItemKind.HintText)).Max(i => i.Box.Y1);
                Assert.True(MathF.Min(hk.Y0, ht.Y0) >= above + ClassicDeathLayout.ErrorGap - 0.01f, $"{w}x{h} {name}: hint {hk} {ht} under {above}");
                Assert.True(hk.Inside(r.Virtual) && ht.Inside(r.Virtual) && ht.X0 > hk.X1, $"{w}x{h} {name}");
                foreach (var i in r.Items) if (i.Kind is not (ClassicItemKind.HintKey or ClassicItemKind.HintText) && (i.Box.Near(hk) || i.Box.Near(ht))) Assert.Fail($"{w}x{h} {name}: {i.Kind} {i.Box} meets the hint");
            }
            string a = GoldenDump(w, h, (x, y, input) => ClassicDeathLayout.Compute(x, y, input, DeathScreenLayoutTests.Estimate, oldPositions: true));
            actual.Add($"{w}x{h} {a}");
        }
        output.WriteLine(string.Join("; ", actual));
        foreach (var (w, h) in Sizes) Assert.Equal(golden[(w, h)], actual.First(s => s.StartsWith($"{w}x{h} ", StringComparison.Ordinal))[($"{w}x{h} ").Length..]);
    }

    /// <summary>
    /// Owner 2026-12-05: the killer card's top (its banner's) is level with the spawn list's first row at every slider step (drawn as asked and as fitted), every listed size and HUD variant, and
    /// the pair is centred on the window's middle (the card's span, banner top to the third item tile's bottom) wherever the vitals bar does not push it down; where it does, both move.
    /// </summary>
    [Fact]
    public void The_list_and_card_tops_align_at_every_step_and_aspect()
    {
        var inputs = new[]
        {
            new ClassicDeathInputs { List = List(0, 0, 0, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" },
            new ClassicDeathInputs { List = List(7, 6, 6, 9), Card = Killer(new string('W', 32)), PickKey = "E", ArmoryKey = "ESC", Error = "AN ERROR" },
            new ClassicDeathInputs { List = List(3, 5, 3, 4), Card = DeathCardRules.Unknown(), PickKey = "", ArmoryKey = "" },
        };
        int checks = 0;
        var lifted = new List<string>();
        foreach (var (w, h) in Sizes)
            foreach (float wanted in HudScales)
                foreach (var (name, settings) in HudVariants(wanted))
                {
                    var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                    var hud = DeathHud.At(vw, vh, settings);
                    float fitted = ClassicDeathLayout.FitScale(vw, vh, hud, DeathScreenLayoutTests.Estimate);
                    foreach (float k in new[] { wanted, fitted })
                        foreach (var input in inputs)
                        {
                            var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, hud, k);
                            float row = r.Of(ClassicItemKind.Row).First(i => i.Index == 0).Box.Y0, banner = r.Of(ClassicItemKind.Banner).Single().Box.Y0;
                            string at = $"{w}x{h} HUD {wanted:P0} {name} drawn {k:P0}";
                            Assert.True(MathF.Abs(row - banner) < 0.01f, $"{at}: first row {row}, banner {banner}");
                            Assert.True(MathF.Abs(banner - (ClassicDeathLayout.SharedTop(vw, vh, k, hud) - r.Lift)) < 0.01f, $"{at}: banner {banner}");
                            float drop = ClassicDeathLayout.ListDrop(vw, vh, k, hud), centred = vh / 2f - ClassicDeathLayout.CardSpan * ClassicDeathLayout.UnitFor(vw) * k / 2f;
                            Assert.True(MathF.Abs(banner - (centred + drop - r.Lift)) < 0.01f, $"{at}: banner {banner}, centred {centred}, drop {drop}, lift {r.Lift}");
                            if (r.Lift > 0f) lifted.Add($"{w}x{h} {wanted:P0}/{k:P0} {name}: {r.Lift:F0}");
                            if (drop > 0f) Assert.True(r.Of(ClassicItemKind.HomeTimer).Single().Box.Y0 >= r.VitalsBar.Y1 + 8f - 0.01f || r.Of(ClassicItemKind.Row).First().Box.Y0 >= r.VitalsBar.Y1 + 8f - 0.01f, $"{at}: dropped but not clear");
                            checks++;
                        }
                }
        output.WriteLine($"{checks} aligned layouts; lifted (the list at its smallest still under its floor): {lifted.Count}" + (lifted.Count > 0 ? " e.g. " + string.Join("; ", lifted.Take(6)) : ""));
    }

    /// <summary>Owner 2026-12-05 at 1920 x 1080 and 100 %: the shared top at 330 (the card's 420 span centred on 540), the card 30 lower than the original's, the list (rows and timer) 140 lower.</summary>
    [Fact]
    public void At_100_percent_the_aligned_pair_is_centred_on_the_screen()
    {
        var input = new ClassicDeathInputs { List = List(0, 4, 2, 0), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        var r = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate);
        var old = ClassicDeathLayout.Compute(1920f, 1080f, input, DeathScreenLayoutTests.Estimate, oldPositions: true);
        DeathBox One(ClassicDeathLayoutResult x, ClassicItemKind kind, int index = 0) => x.Of(kind).First(i => i.Index == index).Box;
        Assert.Equal(330f, ClassicDeathLayout.AlignedTop);
        Assert.Equal(330f, One(r, ClassicItemKind.Banner).Y0, 0.01f);
        Assert.Equal(330f, One(r, ClassicItemKind.Row).Y0, 0.01f);
        Assert.Equal(750f, One(r, ClassicItemKind.ItemTile, 2).Y1, 0.01f);
        Assert.Equal(540f, (One(r, ClassicItemKind.Banner).Y0 + One(r, ClassicItemKind.ItemTile, 2).Y1) / 2f, 0.01f);
        Assert.Equal(30f, One(r, ClassicItemKind.Banner).Y0 - One(old, ClassicItemKind.Banner).Y0, 0.01f);
        Assert.Equal(140f, One(r, ClassicItemKind.Row).Y0 - One(old, ClassicItemKind.Row).Y0, 0.01f);
        Assert.Equal(140f, r.Of(ClassicItemKind.HomeTimer).Single().Box.Y0 - old.Of(ClassicItemKind.HomeTimer).Single().Box.Y0, 0.01f);
        Assert.Equal(One(old, ClassicItemKind.Banner).X0, One(r, ClassicItemKind.Banner).X0, 0.01f);   // across: unchanged
        Assert.Equal(One(old, ClassicItemKind.Row).X0, One(r, ClassicItemKind.Row).X0, 0.01f);
        Assert.Equal(old.Of(ClassicItemKind.Armory).Single().Box, r.Of(ClassicItemKind.Armory).Single().Box);   // ARMORY stays
        // The reward zone stays where it was and gives up the card's side (8 clear of the tiles); the HUD keeps all four lines.
        Assert.Equal((old.Rewards.X0, old.Rewards.Y0, old.Rewards.Y1), (r.Rewards.X0, r.Rewards.Y0, r.Rewards.Y1));
        Assert.Equal(One(r, ClassicItemKind.ItemTile, 2).X0 - 8.5f, r.Rewards.X1, 0.01f);
        Assert.Equal(4, r.RewardLinesMax);
        output.WriteLine($"list {r.List} card {r.Card} rewards {r.Rewards} ({r.RewardLinesMax} lines)");
    }

    /// <summary>Owner 2026-12-05: a click picks the row under the cursor; the hit boxes are the rows' drawn boxes (scaled and moved), so a point in row n picks n at every scale; gaps pick nothing.</summary>
    [Fact]
    public void A_point_in_a_row_picks_that_row_at_every_scale()
    {
        var input = new ClassicDeathInputs { List = List(3, 5, 3, 4), Card = Killer("Kasthrax"), PickKey = "E", ArmoryKey = "ESC" };
        int checks = 0;
        foreach (var (w, h) in Sizes)
            foreach (float k in new[] { 0.75f, 1f, 1.1f, 1.25f })
                foreach (bool oldPlaces in new[] { false, true })
                {
                    var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                    var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, DeathHud.Default(vw, vh, k, oldPlaces), k);
                    var rows = r.Of(ClassicItemKind.Row).ToList();
                    Assert.True(rows.Count >= 2);
                    foreach (var row in rows)
                    {
                        var b = row.Box;
                        foreach (var (x, y) in new[] { ((b.X0 + b.X1) / 2f, (b.Y0 + b.Y1) / 2f), (b.X0 + 0.5f, b.Y0 + 0.5f), (b.X1 - 0.5f, b.Y1 - 0.5f) })
                            Assert.Equal(row.Index, ClassicDeathLayout.RowAt(r, x, y));
                        Assert.Equal(-1, ClassicDeathLayout.RowAt(r, b.X0 - 1f, (b.Y0 + b.Y1) / 2f));
                        checks++;
                    }
                    for (int i = 1; i < rows.Count; i++)
                        if (rows[i].Box.Y0 - rows[i - 1].Box.Y1 > 1f) Assert.Equal(-1, ClassicDeathLayout.RowAt(r, rows[i].Box.X0 + 5f, (rows[i - 1].Box.Y1 + rows[i].Box.Y0) / 2f));
                    foreach (var t in r.Of(ClassicItemKind.HomeTimer)) Assert.Equal(-1, ClassicDeathLayout.RowAt(r, (t.Box.X0 + t.Box.X1) / 2f, (t.Box.Y0 + t.Box.Y1) / 2f));
                }
        output.WriteLine($"{checks} rows hit");
    }

    /// <summary>Some HUD layouts beside the default: a larger and a smaller prompts part, a larger vitals bar, a moved prompts part, the score panel and the feed switched off.</summary>
    static IEnumerable<(string Name, HudSettings Hud)> HudVariants(float scale)
    {
        var s = HudSettings.Default with { Scale = scale };
        yield return ("default", s);
        yield return ("prompts 150 %", s.WithPartScale(HudPart.Prompts, 1.5f));
        yield return ("prompts 50 %", s.WithPartScale(HudPart.Prompts, 0.5f));
        yield return ("vitals 150 %", s.WithPartScale(HudPart.Vitals, 1.5f));
        yield return ("prompts moved down", s.WithPart(HudPart.Prompts, new HudPartLayout(1f, true, 0.5f, 0f, 0f, 400f)));
        yield return ("no score, no feed", s.WithShown(HudElement.ScoreBox, false).WithShown(HudElement.KillFeed, false));
    }

    /// <summary>
    /// Batch 4 review S1: the HUD draws its reward lines inside the Prompts part's frame (Hud.DrawEvents in BeginPart(HudPart.Prompts)), so the values the death screen sends are mapped through
    /// HudLayout.Place(HudPart.Prompts, ...) here, as the HUD does: the first line lands 26 (times the lines' scale) under the zone's top, the banner's lowest place 4 (times it) over its bottom,
    /// the movie lines' anchor on the zone's top, all inside the zone and the window, at every slider step and HUD variant; and every piece of the screen stays 8 clear of that zone.
    /// </summary>
    [Fact]
    public void The_reward_lines_land_in_the_reward_zone_where_the_HUD_draws_them()
    {
        int checkedZones = 0;
        foreach (var (w, h) in Sizes)
            foreach (float wanted in HudScales)
                foreach (var (name, settings) in HudVariants(wanted))
                {
                    var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                    var hud = DeathHud.At(vw, vh, settings);
                    var prompts = HudLayout.Place(HudPart.Prompts, settings.Part(HudPart.Prompts), settings.PartScale(HudPart.Prompts), vw, vh, settings.FeedLines);
                    Assert.Equal(prompts, hud.Prompts);
                    float k = ClassicDeathLayout.FitScale(vw, vh, hud, DeathScreenLayoutTests.Estimate);
                    var place = ClassicDeathLayout.RewardsAt(vw, vh, k, hud);
                    var zone = place.Zone;
                    var (top, shift, lowest, dx, lines) = ClassicDeathLayout.HudRewardValues(place, prompts, vw);
                    Assert.Equal(place.MaxLines, lines);
                    float sp = prompts.Scale;
                    string at = $"{w}x{h} HUD {wanted:P0} {name} (drawn {k:P0}) zone {zone}";
                    Assert.True(MathF.Abs(prompts.MapY(top) - (zone.Y0 + 26f * sp)) < 0.01f, $"{at}: first line at {prompts.MapY(top)}");
                    Assert.True(MathF.Abs(prompts.MapY(lowest) - (zone.Y1 - 4f * sp)) < 0.01f, $"{at}: banner lowest at {prompts.MapY(lowest)}");
                    Assert.True(MathF.Abs(prompts.MapY(310f - 96f + shift) - zone.Y0) < 0.01f, $"{at}: movie lines' anchor at {prompts.MapY(310f - 96f + shift)}");
                    Assert.True(MathF.Abs(prompts.MapX(vw / 2f + dx) - place.LinesCentre) < 0.01f, $"{at}: the lines' centre {prompts.MapX(vw / 2f + dx)} is not where they were placed ({place.LinesCentre})");
                    Assert.True(zone.Inside(new DeathBox(0f, 0f, vw, vh)), $"{at}: the zone leaves the window");
                    Assert.True(zone.H >= (ClassicDeathLayout.RewardsBottom - ClassicDeathLayout.RewardsTop) * ClassicDeathLayout.UnitFor(vw) * sp - 0.01f, $"{at}: the zone is not sized for the lines' scale");
                    if (wanted != 1f || name != "default")
                        foreach (var probe in ClassicDeathLayout.FitProbes().Take(6))
                        {
                            var r = ClassicDeathLayout.Compute(vw, vh, probe, DeathScreenLayoutTests.Estimate, hud, k);
                            Assert.Equal(zone, r.Rewards);
                            if (k != 1f) foreach (var i in r.Items) Assert.False(i.Box.Near(zone, 8f), $"{at}: {i.Kind} {i.Box} too near the reward zone");
                        }
                    checkedZones++;
                }
        output.WriteLine($"{checkedZones} reward zones checked");
        // At the defaults the values are the zone's own numbers (as before the review fix).
        var p0 = ClassicDeathLayout.RewardsAt(1920f, 1080f, 1f, DeathHud.Default(1920f, 1080f));
        var z = p0.Zone;
        Assert.Equal((z.Y0 + 26f, z.Y0 - 310f + 96f, z.Y1 - 4f, 0f, 4), ClassicDeathLayout.HudRewardValues(p0, DeathHud.Default(1920f, 1080f).Prompts, 1920f));
    }

    /// <summary>
    /// Batch 4 review S2: the zones are where the HUD draws its parts, at the asked scale (the HUD never backs off), while the screen's groups are drawn at the fitted scale: the vitals bar maps through
    /// HudLayout.Place(HudPart.Vitals, ...) at the asked scale, and the list's timer keeps 8 from it at 125 % on 16:9 and 16:10 (the review's 3-unit gap and 17 x 15 overlap).
    /// </summary>
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(1920, 1200)]
    [InlineData(2560, 1080)]
    [InlineData(1280, 1024)]
    public void The_HUD_zones_stay_at_the_asked_scale_while_the_screen_backs_off(int w, int h)
    {
        var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
        var hud = DeathHud.Default(vw, vh, 1.25f);
        float k = ClassicDeathLayout.FitScale(vw, vh, hud, DeathScreenLayoutTests.Estimate);
        var vitals = HudLayout.Place(HudPart.Vitals, HudPartLayout.Default, 1.25f, vw, vh);
        foreach (var probe in ClassicDeathLayout.FitProbes())
        {
            var r = ClassicDeathLayout.Compute(vw, vh, probe, DeathScreenLayoutTests.Estimate, hud, k);
            Assert.Equal(new DeathBox(vitals.MapX(vw / 2f - 300f), vitals.MapY(122f), vitals.MapX(vw / 2f + 270f), vitals.MapY(162f)), r.VitalsBar);
            Assert.Equal(1.25f, r.HudScaleWanted);
            Assert.True(ClassicDeathLayout.Fits(r));
            foreach (var t in r.Of(ClassicItemKind.HomeTimer)) Assert.False(t.Box.Near(r.VitalsBar, 8f), $"{w}x{h} drawn {k:P0}: timer {t.Box} within 8 of the vitals bar {r.VitalsBar}");
        }
        output.WriteLine($"{w}x{h}: HUD 125 % drawn {k:P0}");
    }

    /// <summary>Batch 4 review S3: at every slider step, with the HUD's parts moved, resized or switched off, the fullest screens fit at the drawn scale (never larger than asked, exactly as asked at or under 100 %).</summary>
    [Fact]
    public void Every_slider_step_fits_beside_every_HUD_variant()
    {
        foreach (var (w, h) in Sizes)
            foreach (float wanted in HudScales)
                foreach (var (name, settings) in HudVariants(wanted))
                {
                    var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                    var hud = DeathHud.At(vw, vh, settings);
                    float k = ClassicDeathLayout.FitScale(vw, vh, hud, DeathScreenLayoutTests.Estimate);
                    if (wanted <= 1f) Assert.True(MathF.Abs(wanted - k) < 0.001f, $"{w}x{h} HUD {wanted:P0} {name}: drawn {k:P0}");
                    else Assert.InRange(k, 1f, wanted);
                    if (k == 1f && wanted >= 1f) continue;   // 100 %: the original layout (the HUD's own moves are the player's)
                    foreach (var probe in ClassicDeathLayout.FitProbes())
                        Assert.True(ClassicDeathLayout.Fits(ClassicDeathLayout.Compute(vw, vh, probe, DeathScreenLayoutTests.Estimate, hud, k)), $"{w}x{h} HUD {wanted:P0} {name} drawn {k:P0}");
                }
        foreach (var (w, h) in new[] { (1920, 1080), (1920, 1200), (2560, 1080), (1024, 768), (1280, 1024) })
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            output.WriteLine($"{w}x{h}: " + string.Join(", ", HudScales.Select(s => $"{s:P0}->{ClassicDeathLayout.FitScale(vw, vh, s, DeathScreenLayoutTests.Estimate):P0}")));
        }
    }

    /// <summary>Review nit N2: what one fit costs (the view fits once per window size and HUD settings; reported, with a generous ceiling).</summary>
    [Fact]
    public void Fitting_a_scale_is_cheap_enough_to_do_once_per_window_size()
    {
        ClassicDeathLayout.FitScale(1920f, 1080f, 1.25f, DeathScreenLayoutTests.Estimate);   // warm-up (probes built once)
        var sw = System.Diagnostics.Stopwatch.StartNew();
        float k = ClassicDeathLayout.FitScale(1920f, 1080f, 1.25f, DeathScreenLayoutTests.Estimate);
        sw.Stop();
        output.WriteLine($"FitScale 1920x1080 HUD 125 % -> {k:P0} in {sw.Elapsed.TotalMilliseconds:F1} ms ({ClassicDeathLayout.FitProbes().Count} probes)");
        Assert.True(sw.Elapsed.TotalMilliseconds < 2000, $"{sw.Elapsed.TotalMilliseconds} ms");
    }

    /// <summary>
    /// Batch 4 re-review SF1: the reward lines the HUD draws while dead (as many as it keeps, the widest realistic line each, at their drawn scale) keep 8 clear of the score panel, the window's
    /// edges and the screen's pieces at every slider step, every listed size and HUD variant: beside the panel when it reaches the centre (16:10, 4:3 and 5:4 at a large HUD), or capped above it.
    /// The drawn extent is rebuilt here from the values the HUD gets (taken back through HudLayout.Place(HudPart.Prompts, ...)), not from the layout's own box.
    /// </summary>
    [Fact]
    public void The_drawn_reward_lines_keep_clear_of_the_score_clock()
    {
        var capped = new List<string>();
        foreach (var (w, h) in Sizes)
            foreach (float wanted in HudScales)
                foreach (var (name, settings) in HudVariants(wanted))
                {
                    var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                    var hud = DeathHud.At(vw, vh, settings);
                    var prompts = HudLayout.Place(HudPart.Prompts, settings.Part(HudPart.Prompts), settings.PartScale(HudPart.Prompts), vw, vh, settings.FeedLines);
                    float k = ClassicDeathLayout.FitScale(vw, vh, hud, DeathScreenLayoutTests.Estimate);
                    var place = ClassicDeathLayout.RewardsAt(vw, vh, k, hud);
                    var (top, _, _, dx, lines) = ClassicDeathLayout.HudRewardValues(place, prompts, vw);
                    float sp = prompts.Scale, half = ClassicDeathLayout.RewardsMinHalf * sp;
                    // The HUD's drawing of `lines` lines: baselines from `top`, RewardLinePitch apart (the plain lines' 38, the larger of the two real pitches; the movie's is about 34.3), centred on the shifted centre line.
                    float cx = prompts.MapX(vw / 2f + dx);
                    var drawn = lines == 0 ? (DeathBox?)null : new DeathBox(cx - half, prompts.MapY(top - ClassicDeathLayout.RewardLineAbove), cx + half,
                        prompts.MapY(top + ClassicDeathLayout.RewardLinePitch * (lines - 1) + ClassicDeathLayout.RewardLineBelow));
                    var score = ClassicDeathLayout.Compute(vw, vh, new ClassicDeathInputs(), DeathScreenLayoutTests.Estimate, hud, k).ScoreBox;
                    string at = $"{w}x{h} HUD {wanted:P0} {name} (drawn {k:P0}, {lines} lines)";
                    if (drawn is { } d)
                    {
                        Assert.False(d.Near(score, 8f), $"{at}: lines {d} reach the score panel {score}");
                        Assert.True(d.Inside(new DeathBox(0f, 0f, vw, vh)), $"{at}: lines {d} leave the window");
                        if (k != 1f || wanted != 1f)
                            foreach (var probe in ClassicDeathLayout.FitProbes().Take(8))
                                foreach (var i in ClassicDeathLayout.Compute(vw, vh, probe, DeathScreenLayoutTests.Estimate, hud, k).Items)
                                    Assert.False(i.Box.Near(d, 8f), $"{at}: {i.Kind} {i.Box} meets the lines {d}");
                    }
                    if (lines < ClassicDeathLayout.RewardLinesKept && name == "default") capped.Add($"{at}");
                    if (name == "default") Assert.True(lines >= 2, $"{at}: fewer than two reward lines");
                }
        output.WriteLine(capped.Count == 0 ? "every default-HUD case draws all four lines" : "capped: " + string.Join("; ", capped));
    }

    [Theory]
    [InlineData(1061, 2f, 2f)]   // 1920 x 1061 (a windowed 1080p desktop): scale 0.982, still 2 out and 2 wide (round 4: the cap was 3.93 there)
    [InlineData(1080, 2f, 2f)]
    [InlineData(1440, 3f, 3f)]
    public void The_hover_outline_keeps_its_size_at_the_normal_gap_and_shrinks_only_at_a_tight_one(int height, float width, float gap)
    {
        float scale = height / 1080f;
        float normalRoom = MathF.Floor(ClassicDeathLayout.RowGap * scale) - 1f;
        Assert.Equal((width, gap), ClassicDeathLayout.HoverFrame(scale, normalRoom));
        Assert.Equal((width, gap), ClassicDeathLayout.HoverFrame(scale, float.PositiveInfinity));   // no neighbour (one row)
        // The minimum gap: the frame fits in the room left (never reaching the neighbour), down to a 1-pixel line on the bar's edge.
        float tightRoom = MathF.Floor(ClassicDeathLayout.MinGap * scale) - 1f;
        var (w, g) = ClassicDeathLayout.HoverFrame(scale, tightRoom);
        Assert.True(w >= 1f && (g < 0f || w + g <= tightRoom), $"{height}: {w} + {g} in {tightRoom}");
    }
}
