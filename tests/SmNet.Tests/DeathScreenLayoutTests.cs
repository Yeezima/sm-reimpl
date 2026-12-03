using SmClient.Looks;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// Death screen redesign M1/M3 (plan revision 2, section 8): <see cref="DeathScreenLayout"/> keeps every piece apart at every listed window size and with every combination of lines.
/// Widths come from an estimate wider than the menu face (Oswald at 84 %: capitals about 0.42 of the size; the estimate takes 0.5), so a layout that passes here has room in the game.
/// </summary>
public class DeathScreenLayoutTests
{
    /// <summary>
    /// A width estimate about 10 % wider than the menu face (Oswald drawn at 84 % width: capitals average about 0.41 of the size): wide capitals 0.58, other capitals and digits 0.46,
    /// lower case 0.40, a space 0.22 of the size. The in-engine check (<c>--ui-selftest</c>) measures the real face.
    /// </summary>
    internal static float Estimate(string text, int level)
    {
        float w = 0f;
        foreach (char c in text)
            w += c == ' ' ? 0.22f : c is 'W' or 'M' or 'w' or 'm' ? 0.58f : char.IsUpper(c) || char.IsDigit(c) ? 0.46f : 0.40f;
        return w * level;
    }

    static readonly (int W, int H)[] Sizes = [(1280, 720), (1920, 1080), (2560, 1440), (2560, 1080), (3440, 1440), (1920, 1200), (1440, 1080)];

    static DeathCard Killer(string name, bool ally = false, bool m4 = false, bool headshot = true, bool slain = false) =>
        new DeathCard(ally ? DeathCardKind.Ally : DeathCardKind.Killer, ally ? DeathCardRules.SlainByAlly : DeathCardRules.SlainBy, name, "CHAOS RAPTOR", Team.Chaos, 3, "HEAVY BOLTER", "heavy_bolter", headshot, 7)
        {
            Vitals = m4 || slain ? new DeathCardVitals(0f, 100f, slain ? 0f : 62f, 100f, !slain) : null,
            Perks = m4 || slain ? [new DeathCardPerk("POWER SWORDSMAN'S ZEAL", ""), new DeathCardPerk(DeathCardRules.NoPerk, "") { Empty = true }] : [],
            DistanceMetres = m4 && !slain ? 23f : null,
        };

    static IEnumerable<(string Name, DeathScreenInputs Input)> Cases()
    {
        var cards = new (string, DeathCard?, float?)[]
        {
            ("killer", Killer("Kasthrax"), null),
            ("killer-long", Killer("XxGRIMDARK WARMASTER OF THE EYExX"), null),
            ("killer-wide", Killer(new string('W', 32)), null),
            ("ally", Killer("Brother Castor", ally: true, headshot: false), null),
            ("killer-m4", Killer("XxGRIMDARK WARMASTER OF THE EYExX", m4: true), null),
            ("killer-slain", Killer("XxGRIMDARK WARMASTER OF THE EYExX", slain: true), null),
            ("ally-m4", Killer("Brother Castor", ally: true, m4: true), null),
            ("own-hand", new DeathCard(DeathCardKind.OwnHand, DeathCardRules.OwnHand, "", "", Team.None, 1, "FRAG GRENADE", "frag", false, 1), null),
            ("fall", new DeathCard(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 1), null),
            ("unknown", DeathCardRules.Unknown(), null),
            ("no-panel", null, null),
            ("custom", null, 298f),
        };
        var hintSets = new (string, DeathHint[])[]
        {
            ("none", []),
            ("keys1", [new("ESC", "CHANGE LOADOUT")]),
            ("keys2", [new("ESC", "CHANGE LOADOUT"), new("X", "SPAWN AT", "SPAWN ROOM")]),
            ("pad2", [new("START", "CHANGE LOADOUT"), new("D-PAD", "SPAWN AT", "CAPTURE POINT B")]),
            ("homer", [new("START", "CHANGE LOADOUT"), new("D-PAD", "SPAWN AT", "XXGRIMDARK WARMASTER OF THE EYEXX (TELEPORT HOMER)")]),
            ("loading", [new("", "LOADING YOUR LOADOUTS..."), new("", "SPAWN AT", "POINT A")]),
        };
        var errors = new[] { "", "YOUR EMBLEM WAS REFUSED; THE BADGE SHOWS INSTEAD", "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE" };
        foreach (var (cn, card, custom) in cards)
            foreach (var (hn, hints) in hintSets)
                foreach (var error in errors)
                    foreach (bool countdown in new[] { true, false })
                        yield return ($"{cn}/{hn}/err{error.Length}/{(countdown ? "count" : "nocount")}", new DeathScreenInputs
                        {
                            Title = DeathCardRules.Title, Countdown = countdown ? "RESPAWN IN 3" : "", Card = card, Hints = hints, Error = error, CustomBodyHeight = custom,
                        });
    }

    static bool InPanel(DeathItemKind k) => k is not (DeathItemKind.Title or DeathItemKind.Countdown);

    [Fact]
    public void Nothing_overlaps_and_everything_stays_inside_at_every_size_and_line_combination()
    {
        var failures = new List<string>();
        int layouts = 0;
        foreach (var (w, h) in Sizes)
        {
            var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
            float textScale = DeathScreenLayout.TextScale(w, h), hudScale = h / 1080f;
            foreach (var (name, input) in Cases())
            {
                layouts++;
                var r = DeathScreenLayout.Compute(vw, vh, input, Estimate);
                string tag = $"{w}x{h} {name}";
                void Fail(string what) { if (failures.Count < 40) failures.Add($"{tag}: {what}"); }
                // Every piece inside the window; every text a table size, none under Small 18 nor under 12 window pixels.
                foreach (var i in r.Items)
                {
                    if (!i.Box.Inside(r.Virtual)) Fail($"{i.Kind} {i.Box} outside the window");
                    if (i.Text.Length > 0)
                    {
                        if (!DeathScreenLayout.Levels.Contains(i.Level)) Fail($"{i.Kind} '{i.Text}' level {i.Level} is not a UiType size");
                        if (i.Level * textScale < 12f - 1e-3f) Fail($"{i.Kind} drawn at {i.Level * textScale:F1} px");
                    }
                }
                // The zones: title, countdown, rewards, panel, and the HUD's bar, feed and score box, at least 8 apart.
                var zones = new List<(string, DeathBox)> { ("rewards", r.Rewards), ("vitals bar", r.VitalsBar), ("feed", r.Feed), ("score box", r.ScoreBox) };
                foreach (var t in r.Items.Where(i => !InPanel(i.Kind))) zones.Add((t.Kind.ToString(), t.Box));
                if (!r.Panel.IsEmpty) zones.Add(("panel", r.Panel));
                for (int a = 0; a < zones.Count; a++)
                {
                    if (!zones[a].Item2.Inside(r.Virtual)) Fail($"{zones[a].Item1} {zones[a].Item2} outside the window");
                    // The HUD's own zones (rewards, bar, feed, score box: the first four) against each other are not the death screen's.
                    for (int b = Math.Max(a + 1, 4); b < zones.Count; b++)
                        if (zones[a].Item2.Near(zones[b].Item2, 8f - 1e-3f)) Fail($"{zones[a].Item1} {zones[a].Item2} within 8 of {zones[b].Item1} {zones[b].Item2}");
                }
                // The centre: only the title, countdown and rewards; the centre box (cx +/- 200, 540..760) empty; nothing in the centre column below 500.
                float cx = vw / 2f;
                var column = new DeathBox(cx - DeathScreenLayout.CentreHalf, 500f, cx + DeathScreenLayout.CentreHalf, vh);
                foreach (var i in r.Items)
                {
                    if (i.Box.Near(r.CentreBox)) Fail($"{i.Kind} in the centre box");
                    if (i.Box.Near(column)) Fail($"{i.Kind} {i.Box} in the centre column below 500");
                }
                if (!r.Panel.IsEmpty)
                {
                    if (r.Panel.Near(column) || r.Panel.Near(r.CentreBox)) Fail("the panel reaches the centre column");
                    // At least 100 above the score box at 16:9 and wider, 24 at any size; a place too long for its line (a Teleport Homer carrier's long name) takes its own lines and may use the 24.
                    float scoreGap = r.ScoreBox.Y0 - r.Panel.Y1;
                    bool longPlace = r.Of(DeathItemKind.HintValue).Count() > input.Hints.Count(h => h.Value.Length > 0);
                    if (scoreGap < (vw / vh >= 16f / 9f - 0.01f && !longPlace ? 100f : 24f)) Fail($"panel bottom {r.Panel.Y1:F0} only {scoreGap:F0} above the score box");
                    if (Math.Abs(r.Panel.X0 - Math.Max(24f, cx - 864f)) > 0.01f || Math.Abs(r.Panel.W - 408f) > 0.01f) Fail($"panel {r.Panel} not at max(24, cx-864), 408 wide");
                }
                // Inside the panel: within the ring and the padding, and no two pieces share area.
                var inner = r.Items.Where(i => InPanel(i.Kind)).ToList();
                foreach (var i in inner) if (!i.Box.Inside(r.PanelInterior)) Fail($"{i.Kind} '{i.Text}' {i.Box} outside the panel's interior {r.PanelInterior}");
                for (int a = 0; a < inner.Count; a++)
                    for (int b = a + 1; b < inner.Count; b++)
                        if (inner[a].Box.Near(inner[b].Box)) Fail($"{inner[a].Kind} '{inner[a].Text}' {inner[a].Box} overlaps {inner[b].Kind} '{inner[b].Text}' {inner[b].Box}");
                // The error: one message, at most two lines, never cut.
                if (input.Error.Length > 0)
                {
                    var lines = r.Of(DeathItemKind.ErrorLine).Select(i => i.Text).ToList();
                    if (lines.Count is < 1 or > 2 || string.Join(" ", lines) != input.Error) Fail($"error lines {lines.Count}: '{string.Join(" | ", lines)}'");
                }
            }
        }
        Assert.True(layouts > 0);
        Assert.True(failures.Count == 0, $"{failures.Count} problems in {layouts} layouts:\n" + string.Join("\n", failures));
    }

    [Fact]
    public void The_full_panel_is_408_by_478_and_the_worst_case_408_by_532()
    {
        DeathHint[] hints = [new("START", "CHANGE LOADOUT"), new("D-PAD", "SPAWN AT", "CAPTURE POINT B")];
        var full = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs { Title = "SLAIN", Countdown = "RESPAWN IN 3", Card = Killer("XxGRIMDARK WARMASTER OF THE EYExX", m4: true), Hints = hints }, Estimate);
        Assert.Equal(new DeathBox(96f, 200f, 504f, 678f), full.Panel);
        var worst = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs
        {
            Title = "SLAIN", Countdown = "RESPAWN IN 3", Card = Killer("XxGRIMDARK WARMASTER OF THE EYExX", m4: true), Hints = hints,
            Error = "RAPTOR IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE",
        }, Estimate);
        Assert.Equal(2, worst.Of(DeathItemKind.ErrorLine).Count());
        Assert.Equal(new DeathBox(96f, 200f, 504f, 732f), worst.Panel);
        // The compact fall panel (408 x 180) and the centre: title and countdown only.
        var fall = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs { Title = "SLAIN", Countdown = "RESPAWN IN 3", Card = new DeathCard(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 1), Hints = hints }, Estimate);
        Assert.Equal(180f, fall.Panel.H, 3);
        Assert.Equal(new DeathBox(760f, 205f, 1160f, 250f), fall.Of(DeathItemKind.Title).Single().Box);
    }

    [Fact]
    public void Before_protocol_96_the_card_has_no_vitals_perk_or_distance_rows()
    {
        var r = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs { Title = "SLAIN", Card = Killer("Kasthrax"), Hints = [new("ESC", "CHANGE LOADOUT")] }, Estimate);
        foreach (var kind in new[] { DeathItemKind.VitalsLabel, DeathItemKind.VitalsMeter, DeathItemKind.VitalsNumber, DeathItemKind.PerkIcon, DeathItemKind.PerkName, DeathItemKind.Distance })
            Assert.Empty(r.Of(kind));
        Assert.Single(r.Of(DeathItemKind.HeadshotTag));
        Assert.Equal("HEAVY BOLTER", r.Of(DeathItemKind.WeaponName).Single().Text);
        Assert.True(r.Panel.H < 478f);
    }

    [Fact]
    public void With_KillInfo_the_card_has_two_meters_with_numbers_two_perk_rows_and_the_distance()
    {
        var r = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs { Title = "SLAIN", Card = Killer("Kasthrax", m4: true), Hints = [new("ESC", "CHANGE LOADOUT")] }, Estimate);
        Assert.Equal(["ARMOUR", "HEALTH"], r.Of(DeathItemKind.VitalsLabel).Select(i => i.Text));
        Assert.Equal(["0", "62"], r.Of(DeathItemKind.VitalsNumber).Select(i => i.Text));
        var meters = r.Of(DeathItemKind.VitalsMeter).ToList();
        Assert.Equal(2, meters.Count);
        Assert.All(meters, m => Assert.Equal((200f, 2f * DeathScreenLayout.MeterHalf), (m.Box.W, m.Box.H)));
        Assert.Equal([0, 1], r.Of(DeathItemKind.PerkIcon).Select(i => i.Index));
        Assert.Equal(["POWER SWORDSMAN'S ZEAL", "NO PERK"], r.Of(DeathItemKind.PerkName).Select(i => i.Text));
        Assert.Equal("23 M", r.Of(DeathItemKind.Distance).Single().Text);
        Assert.Empty(r.Of(DeathItemKind.KillerSlain));
        // Meters and numbers sit on their label's row, apart.
        foreach (var row in new[] { 0, 1 })
        {
            var meter = meters[row].Box; var number = r.Of(DeathItemKind.VitalsNumber).ElementAt(row).Box; var label = r.Of(DeathItemKind.VitalsLabel).ElementAt(row).Box;
            Assert.True(label.X1 + 8f <= meter.X0 && meter.X1 + 8f <= number.X0, $"row {row}: {label} {meter} {number}");
        }
    }

    [Fact]
    public void A_slain_killer_gives_one_killer_slain_row_and_no_meters_numbers_or_distance()
    {
        var r = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs { Title = "SLAIN", Card = Killer("Kasthrax", slain: true), Hints = [new("ESC", "CHANGE LOADOUT")] }, Estimate);
        Assert.Equal("KILLER SLAIN", r.Of(DeathItemKind.KillerSlain).Single().Text);
        foreach (var kind in new[] { DeathItemKind.VitalsLabel, DeathItemKind.VitalsMeter, DeathItemKind.VitalsNumber, DeathItemKind.Distance }) Assert.Empty(r.Of(kind));
        Assert.Equal(2, r.Of(DeathItemKind.PerkName).Count());
        var full = DeathScreenLayout.Compute(1920f, 1080f, new DeathScreenInputs { Title = "SLAIN", Card = Killer("Kasthrax", m4: true), Hints = [new("ESC", "CHANGE LOADOUT")] }, Estimate);
        Assert.True(r.Panel.H < full.Panel.H);
    }

    [Fact]
    public void Long_names_step_down_then_wrap_and_never_take_an_ellipsis()
    {
        float width = DeathScreenLayout.PanelWidth - 2 * DeathScreenLayout.SidePad - DeathScreenLayout.EmblemSize - 14f;
        var (shortLevel, shortLines) = DeathScreenLayout.FitName("Kasthrax", width, Estimate);
        Assert.Equal(DeathScreenLayout.Value, shortLevel);
        Assert.Equal(["Kasthrax"], shortLines);
        var (level, lines) = DeathScreenLayout.FitName("XxGRIMDARK WARMASTER OF THE EYExX", width, Estimate);
        Assert.Equal(DeathScreenLayout.Caption, level);
        Assert.Equal(2, lines.Count);
        Assert.Equal("XxGRIMDARK WARMASTER OF THE EYExX", string.Join(" ", lines));
        var (wl, wide) = DeathScreenLayout.FitName(new string('W', 32), width, Estimate);   // 32 wide capitals: two lines at Caption
        Assert.Equal(DeathScreenLayout.Caption, wl);
        Assert.Equal(new string('W', 32), string.Concat(wide));
        Assert.All(lines.Concat(wide), l => Assert.DoesNotContain("...", l));
    }

    [Fact]
    public void The_late_error_stands_alone_at_the_old_place_clear_of_the_living_rewards()
    {
        foreach (var (w, h) in Sizes)
        {
            var (vw, _) = DeathScreenLayout.VirtualSize(w, h);
            var items = DeathScreenLayout.LateError(vw, "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE", Estimate);
            Assert.InRange(items.Count, 1, 2);
            var aliveRewards = new DeathBox(vw / 2f - 300f, 195f, vw / 2f + 300f, 420f);   // the reward lines and banner while alive (y 222 + 44 a line, the banner at most 410)
            Assert.All(items, i => { Assert.False(i.Box.Near(aliveRewards, 8f)); Assert.True(i.Box.Inside(new DeathBox(0f, 0f, vw, 1080f))); Assert.Equal(DeathScreenLayout.Small, i.Level); });
        }
        Assert.Empty(DeathScreenLayout.LateError(1920f, "", Estimate));
    }

    [Fact]
    public void Every_loadout_error_fits_two_lines_of_the_panel()
    {
        var classes = new[] { "Tactical Marine", "Assault Marine", "Devastator", "Chaos Marine", "Raptor", "Havoc", "Ork Boy" };
        var sides = new[] { "Space Marines", "Chaos", "Orks", null };
        var ack = new SetupAck(1, LoadoutChoice.Default, SetupFlags.Pending, 3);
        var messages = new List<string> { PickerRules.DeathScreenError(true, 4, null, true) };
        foreach (var sent in classes) foreach (var got in classes) foreach (var side in sides)
            if (sent != got) messages.Add(PickerRules.DeathScreenError(false, 0, ack, true, got, sent, side));
        messages.Add(PickerRules.DeathScreenError(false, 0, ack with { Flags = SetupFlags.Pending | SetupFlags.Defaulted }, true));
        messages.Add(PickerRules.DeathScreenError(false, 0, ack with { Flags = SetupFlags.Pending | SetupFlags.EmblemRejected }, true));
        foreach (var m in messages)
        {
            Assert.NotEqual("", m);
            Assert.True(DeathScreenLayout.Wrap(m, DeathScreenLayout.ErrorWidth, DeathScreenLayout.Small, int.MaxValue, Estimate).Count <= 2, $"'{m}' needs more than two lines");
        }
    }

    [Theory]
    [InlineData(1280, 720, 4f / 6f)]
    [InlineData(1920, 1080, 1f)]
    [InlineData(2560, 1440, 8f / 6f)]
    [InlineData(2560, 1080, 1f)]
    [InlineData(1440, 1080, 4f / 6f)]
    public void The_text_scale_is_the_menus_snapped_sixths(int w, int h, float scale) => Assert.Equal(scale, DeathScreenLayout.TextScale(w, h), 4);
}
