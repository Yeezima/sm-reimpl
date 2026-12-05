using System;
using System.Collections.Generic;
using SmNet;
using SmSim;

namespace SmClient.Looks;

/// <summary>What a laid-out piece of the Classic (original-layout) death screen is; the view draws each kind in its own look.</summary>
public enum ClassicItemKind
{
    /// <summary>The spawn room's timer above the list ("00:02"); <see cref="ClassicItem.Index"/> -1.</summary>
    HomeTimer,
    /// <summary>The control points' timer, breaking the rule above their rows.</summary>
    PointTimer,
    /// <summary>A piece of the thin rule left or right of the point timer.</summary>
    Rule,
    /// <summary>A spawn-list row's bar (<see cref="ClassicItem.Index"/> = the row).</summary>
    Row,
    /// <summary>The small downward triangle at a row's left (rows that are not picked).</summary>
    RowMarker,
    RowText,
    /// <summary>The key cap beside the picked row (the Use key, E by default).</summary>
    PickKey,
    ErrorLine,
    /// <summary>The killer card's red banner and the words on it (the killer's name, or the no-killer wording).</summary>
    Banner, BannerText,
    /// <summary>The armour (Index 0) and health (Index 1) icons, painted meters and numbers under the banner (protocol 96).</summary>
    VitalsIcon, VitalsMeter, VitalsNumber,
    /// <summary>The vitals line of a killer slain at or before the kill tick.</summary>
    KillerSlain,
    /// <summary>An item row's bevelled tile and name (Index 0.. in the card's item order: equipment, perk 1, perk 2).</summary>
    ItemTile, ItemText,
    /// <summary>The ARMORY button (bottom right), its words, and the loadout key's cap beside it.</summary>
    Armory, ArmoryText, ArmoryKey,
}

/// <summary>One laid-out piece: where (HUD virtual units, 1080 high), what text (empty for pictures and lines), at which <c>UiType</c> level (0 for pictures), and which row or item.</summary>
public readonly record struct ClassicItem(ClassicItemKind Kind, DeathBox Box, string Text = "", int Level = 0, int Index = 0);

/// <summary>What the Classic death screen shows this frame (everything but the positions).</summary>
public sealed record ClassicDeathInputs
{
    /// <summary>The spawn list (null: none).</summary>
    public SpawnListModel? List { get; init; }
    /// <summary>The key cap beside the picked row (the Use binding: "E"; a controller's "B"); empty: none.</summary>
    public string PickKey { get; init; } = "E";
    /// <summary>The killer card (null: none, <c>--no-killer-panel</c>).</summary>
    public DeathCard? Card { get; init; }
    /// <summary>The one loadout error (light red, under the spawn list, at most two lines); empty: none.</summary>
    public string Error { get; init; } = "";
    /// <summary>The ARMORY button's words (empty: no button); its key cap (the loadout key, "ESC" / "START"; empty: none).</summary>
    public string Armory { get; init; } = ClassicDeathLayout.ArmoryWord;
    public string ArmoryKey { get; init; } = "";
}

/// <summary>The Classic death screen laid out: the items, and the zones it shares the screen with.</summary>
public sealed class ClassicDeathLayoutResult
{
    public DeathBox Virtual;
    /// <summary>The design's scale on this window (1 at 16:9 and wider; the width over 1920 when narrower, every text one <c>UiType</c> level down).</summary>
    public float Unit = 1f;
    /// <summary>
    /// The HUD scale the screen is drawn at (owner 2026-12-01: the HUD scale covers the death screen): the wanted scale, or the nearest to it toward 100 % at which the screen still fits this window clear
    /// of the HUD (<see cref="ClassicDeathLayout.FitScale"/>). Every box is already scaled; the view draws each text at its level's size times this.
    /// </summary>
    public float HudScale = 1f;
    /// <summary>The HUD scale asked for (the Options' HUD scale).</summary>
    public float HudScaleWanted = 1f;
    public readonly List<ClassicItem> Items = new();
    /// <summary>The spawn list's outline (timers, rows, key cap, error lines), the killer card's, and the ARMORY button's (with its key cap).</summary>
    public DeathBox List, Card, ArmoryZone;
    /// <summary>Zones the death screen keeps clear of: the HUD's vitals bar, kill feed and score box, and the reward zone (the HUD's reward lines and banner while dead).</summary>
    public DeathBox VitalsBar, Feed, ScoreBox, Rewards;

    public IEnumerable<ClassicItem> Of(ClassicItemKind kind) { foreach (var i in Items) if (i.Kind == kind) yield return i; }
}

/// <summary>
/// Death screen M3b (owner rounds 5 and 6 of 2026-12-01: "copy the original layout"): the Classic death screen placed by one engine-free function in the HUD's virtual units (1080 high).
/// Positions are the original's (PlayerDeathScreen.gfx on its 1280 x 720 stage, times 1.5; read from the owner's install, nothing copied): the spawn list at the left (its timer from y 140, the first
/// row 580 x 43 from x 201 and y 190, the rule and the point timer under it, the other rows 525 x 39, 45 apart), the killer card at the right (the banner centred on x 1456 from y 300, the vitals line
/// under it, three item rows of a 92 tile from x 1212, 112 apart), and the ARMORY button at the bottom right. Narrower than 16:9 the whole design shrinks about the centre by the width over 1920
/// and every text goes one size-table level down (the 75 % rule of the plan); wider, the two columns keep their distance from the centre. No centre text. Text widths come from the caller.
/// <b>Layout: after the original (positions), ours (the meters, the key caps and the ARMORY key, the narrow-window rule); kind restoration with our pieces.</b>
/// </summary>
public static class ClassicDeathLayout
{
    public const string ArmoryWord = "ARMORY";
    public const int Small = DeathScreenLayout.Small, Caption = DeathScreenLayout.Caption, Value = DeathScreenLayout.Value, Label = DeathScreenLayout.Label;

    // ---- the design, in 1920 x 1080 units ----
    public const float DesignW = 1920f, DesignH = 1080f;
    /// <summary>The spawn list: left edge, the timer's top, the first row's top, its size; the other rows' size and pitch; the rule band; the key cap.</summary>
    public const float ListLeft = 201f, TimerTop = 140f, TimerH = 45f, FirstTop = 190f, FirstW = 580f, FirstH = 43f, RowW = 525f, RowH = 39f, RowPitch = 45f, RuleBand = 45f;
    public const float RowGap = 6f, TextInset = 40f, MarkerSize = 12f, KeyGap = 12f, KeyH = 34f, KeyPad = 10f, KeyMin = 46f;
    /// <summary>The list never comes lower than this (above the reward zone; the rows close up and their text drops to Small when there are many).</summary>
    public const float ListFloor = 728f, MinRowH = 26f, MinGap = 3f, ErrorGap = 12f;
    /// <summary>The killer card: the banner's centre and size, the vitals line, the item rows.</summary>
    public const float BannerCx = 1456f, BannerTop = 300f, BannerW = 760f, BannerH = 46f, VitalsTop = 352f, VitalsH = 38f;
    public const float ItemLeft = 1212f, ItemTop = 404f, ItemPitch = 112f, ItemTile = 92f, ItemTextGap = 24f, CardRight = 1836f;
    public const float VitalsIconSize = 24f, MeterW = 150f, MeterH = 16f, VitalsGroupGap = 36f;
    /// <summary>The ARMORY button (right edge, bottom, size) and its key cap's gap.</summary>
    public const float ArmoryRight = 1860f, ArmoryBottom = 1026f, ArmoryW = 240f, ArmoryH = 48f;
    /// <summary>The reward zone while dead (the HUD's reward lines and banner), bottom centre between the columns.</summary>
    public const float RewardsHalf = 270f, RewardsTop = 740f, RewardsBottom = 838f;

    /// <summary>The design's scale for a virtual width: 1 at 1920 and wider, else the width over 1920.</summary>
    public static float UnitFor(float virtualW) => MathF.Min(1f, virtualW / DesignW);

    /// <summary>A level at a scale: itself at 1; one size-table level down when the design is shrunk (never under Small).</summary>
    public static int LevelAt(int level, float unit) => unit >= 0.999f ? level : level switch { >= Label => Value, Value => Caption, _ => Small };

    /// <summary>
    /// Owner 2026-12-03 ("hide both"): whether the HUD hides its centre message (the banner) and the point markers this frame: while the Classic screen is in use (not <c>--old-death-screen</c>, no
    /// added content's own death screen) and the own player is dead in a match that has not ended, from the death until the respawn; or while the placeholder demo's screen is up.
    /// </summary>
    public static bool HudCentreHidden(bool newScreen, bool dead, bool ended, bool demo) => demo || (newScreen && dead && !ended);

    /// <summary>
    /// The reward zone (the HUD's reward lines and banner while dead) for a window and a HUD scale (fitted: <see cref="FitScale"/>); it does not depend on the screen's contents, so the HUD can place
    /// its lines before the first draw. At a HUD scale over 100 % it moves down by as much as the scaled card grows below its design bottom, and narrows to stay 8 clear of the scaled score box
    /// (ours; the HUD's reward lines are centred and not scaled).
    /// </summary>
    public static DeathBox RewardsZone(float virtualW, float virtualH, float hudScale = 1f)
    {
        float u = UnitFor(virtualW), cx = virtualW / 2f, cy = virtualH / 2f, k = SafeScale(hudScale);
        float X(float dx) => cx + (dx - DesignW / 2f) * u;
        float Y(float dy) => cy + (dy - DesignH / 2f) * u;
        var zone = new DeathBox(X(DesignW / 2f - RewardsHalf), Y(RewardsTop), X(DesignW / 2f + RewardsHalf), Y(RewardsBottom));
        if (k <= 1f) return zone;
        var (_, cay) = CardAnchor(virtualW, virtualH);
        float down = MathF.Max(0f, cay + (Y(CardBottom) - cay) * k - Y(CardBottom));
        zone = new DeathBox(zone.X0, zone.Y0 + down, zone.X1, zone.Y1 + down);
        var (_, _, score) = Zones(virtualW, virtualH, k);
        if (zone.Near(new DeathBox(float.MinValue / 4f, score.Y0, float.MaxValue / 4f, score.Y1), 8f))
        {
            float half = MathF.Min(zone.X1 - cx, cx - (score.X1 + 8f) - 0.5f);
            zone = new DeathBox(cx - half, zone.Y0, cx + half, zone.Y1);
        }
        return zone;
    }

    // ---- the HUD scale (owner 2026-12-01, "HUD options": the HUD scale covers the death screen; batch 4 follow-up, 2026-12-04) ----
    /// <summary>The HUD scale's range (the Options slider's 75-125 %, with room for a part's own scale).</summary>
    public const float MinHudScale = 0.5f, MaxHudScale = 1.5f;
    /// <summary>The step <see cref="FitScale"/> backs off by toward 100 %.</summary>
    public const float FitStep = 0.01f;

    /// <summary>A usable HUD scale (not finite or not positive: 1; else clamped to the range).</summary>
    public static float SafeScale(float hudScale) => float.IsFinite(hudScale) && hudScale > 0f ? Math.Clamp(hudScale, MinHudScale, MaxHudScale) : 1f;

    /// <summary>
    /// The point each group scales about (ours): its own outer corner in the design, so a group grows away from the screen's nearest corner and keeps its place (at 21:9 the columns still keep their
    /// distance from the centre, as at 100 %): the spawn list about its top-left corner (the list's left edge and the timer's top), the killer card about its top-right corner (the item rows' right
    /// edge and the banner's top), the ARMORY button about its bottom-right corner.
    /// </summary>
    public static (float X, float Y) ListAnchor(float virtualW, float virtualH) => Design(virtualW, virtualH, ListLeft, TimerTop);
    public static (float X, float Y) CardAnchor(float virtualW, float virtualH) => Design(virtualW, virtualH, CardRight, BannerTop);
    public static (float X, float Y) ArmoryAnchor(float virtualW, float virtualH) => Design(virtualW, virtualH, ArmoryRight, ArmoryBottom);

    /// <summary>The card's lowest point in the design (the third item tile's bottom).</summary>
    public const float CardBottom = ItemTop + 2f * ItemPitch + ItemTile;
    /// <summary>The reward zone's narrowest half width (design units) when it moves down beside the scaled score box.</summary>
    public const float RewardsMinHalf = 180f;

    /// <summary>A design point (1920 x 1080 units) on a window: about the centre, by the unit.</summary>
    static (float X, float Y) Design(float virtualW, float virtualH, float dx, float dy)
    {
        float u = UnitFor(virtualW);
        return (virtualW / 2f + (dx - DesignW / 2f) * u, virtualH / 2f + (dy - DesignH / 2f) * u);
    }

    /// <summary>A box scaled by <paramref name="k"/> about (<paramref name="ax"/>, <paramref name="ay"/>).</summary>
    public static DeathBox ScaleAbout(DeathBox b, float ax, float ay, float k) =>
        k == 1f ? b : new DeathBox(ax + (b.X0 - ax) * k, ay + (b.Y0 - ay) * k, ax + (b.X1 - ax) * k, ay + (b.Y1 - ay) * k);

    /// <summary>The HUD's zones at a HUD scale, scaled as the HUD scales those parts (<c>HudLayout</c>: the vitals bar toward the top centre, the kill feed toward the top-right corner, the score
    /// box toward the bottom-left corner).</summary>
    static (DeathBox Vitals, DeathBox Feed, DeathBox Score) Zones(float virtualW, float virtualH, float k)
    {
        float cx = virtualW / 2f;
        var vitals = new DeathBox(cx - 300f, 122f, cx + 270f, 162f);
        var feed = new DeathBox(MathF.Max(cx + DeathScreenLayout.CentreHalf + 8f, virtualW - 187f - 420f), 100f, virtualW - 20f, 230f);
        var score = new DeathBox(80f, 845f, 600f, 970f);
        return (ScaleAbout(vitals, cx, 0f, k), ScaleAbout(feed, virtualW, 0f, k), ScaleAbout(score, 0f, virtualH, k));
    }

    /// <summary>
    /// Lays the screen out. <paramref name="hudScale"/>: the Options' HUD scale (1: the original's layout, unchanged). With <paramref name="fit"/> the scale backs off toward 100 % as far as the window
    /// needs (<see cref="FitScale"/>); without, it is used as given (the caller fitted it already).
    /// </summary>
    public static ClassicDeathLayoutResult Compute(float virtualW, float virtualH, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float hudScale = 1f, bool fit = true)
    {
        float wanted = SafeScale(hudScale);
        float k = fit && wanted != 1f ? FitScale(virtualW, virtualH, wanted, measure) : wanted;
        var r = ComputeAt(virtualW, virtualH, input, measure, k);
        r.HudScaleWanted = wanted;
        return r;
    }

    /// <summary>
    /// The HUD scale the screen is drawn at for a wanted one: the wanted scale when the fullest screen (<see cref="FitProbe"/>: the original's 14 rows with long names, a long killer name with every
    /// row, a two-line error, the widest keys) fits at it (every piece inside the window, the three groups 8 apart and every piece 8 clear of the HUD's zones at that scale and of the reward zone);
    /// else the nearest that fits, stepping toward 100 % (where it always fits). It depends on the window and the wanted scale only, never on what this death shows, so the screen never changes size
    /// within a death. Ours.
    /// </summary>
    public static float FitScale(float virtualW, float virtualH, float hudScale, DeathScreenLayout.Measure measure)
    {
        float wanted = SafeScale(hudScale);
        if (wanted == 1f) return 1f;
        float dir = wanted > 1f ? -1f : 1f;
        int steps = (int)MathF.Ceiling(MathF.Abs(wanted - 1f) / FitStep);
        var probes = FitProbes();
        for (int i = 0; i < steps; i++)
        {
            float k = wanted + dir * i * FitStep;
            bool all = true;
            foreach (var probe in probes) if (!Fits(ComputeAt(virtualW, virtualH, probe, measure, k))) { all = false; break; }
            if (all) return k;
        }
        return 1f;
    }

    /// <summary>Whether a laid-out screen fits: every piece inside the window, no words in the centre, the groups 8 apart, every piece 8 clear of the HUD's zones and the reward zone (which stays
    /// inside the window, clear of the score box and at least <see cref="RewardsMinHalf"/> wide each side).</summary>
    public static bool Fits(ClassicDeathLayoutResult r)
    {
        var centre = CentreBox(r.Virtual.W);
        foreach (var i in r.Items)
        {
            if (i.Text.Length > 0 && i.Box.Near(centre)) return false;
            if (!i.Box.Inside(r.Virtual)) return false;
            if (i.Box.Near(r.VitalsBar, 8f) || i.Box.Near(r.Feed, 8f) || i.Box.Near(r.ScoreBox, 8f) || i.Box.Near(r.Rewards, 8f)) return false;
        }
        if (!r.Rewards.Inside(r.Virtual) || r.Rewards.Near(r.ScoreBox) || r.Rewards.W < 2f * RewardsMinHalf * r.Unit - 0.01f) return false;
        return GroupsApart(r);
    }

    /// <summary>
    /// The three groups keep 8 apart: at 100 % their outlines (as before); at another HUD scale piece by piece across groups (an outline's empty corner may then reach under another group's
    /// faded banner end or beside its rows; no two pieces of different groups come within 8).
    /// </summary>
    public static bool GroupsApart(ClassicDeathLayoutResult r)
    {
        if (r.HudScale == 1f) return !r.List.Near(r.Card, 8f) && !r.List.Near(r.ArmoryZone, 8f) && !r.Card.Near(r.ArmoryZone, 8f);
        var groups = new List<DeathBox>[3] { new(), new(), new() };
        foreach (var i in r.Items) groups[GroupOf(i.Kind)].Add(i.Box);
        for (int a = 0; a < 3; a++)
            for (int b = a + 1; b < 3; b++)
                foreach (var x in groups[a]) foreach (var y in groups[b]) if (x.Near(y, 8f)) return false;
        return true;
    }

    /// <summary>The group a piece belongs to: 0 the spawn list, 1 the killer card, 2 the ARMORY button.</summary>
    public static int GroupOf(ClassicItemKind kind) => kind switch
    {
        ClassicItemKind.HomeTimer or ClassicItemKind.PointTimer or ClassicItemKind.Rule or ClassicItemKind.Row or ClassicItemKind.RowMarker or ClassicItemKind.RowText or ClassicItemKind.PickKey
            or ClassicItemKind.ErrorLine => 0,
        ClassicItemKind.Armory or ClassicItemKind.ArmoryText or ClassicItemKind.ArmoryKey => 2,
        _ => 1,
    };

    /// <summary>The original's empty centre (no words there; the banner's faded end may reach toward it on a narrow window).</summary>
    public static DeathBox CentreBox(float virtualW) => new(virtualW / 2f - 100f, 380f, virtualW / 2f + 100f, 700f);

    /// <summary>
    /// The screens <see cref="FitScale"/> checks (built once): <see cref="FitProbe"/>'s card, error and keys over four lists (the original's 14 rows; four points with two held and two carriers;
    /// five points with three held and three carriers; two carriers alone), each with every pickable row picked in turn (the pick key's cap moves with the pick), with and without the error.
    /// </summary>
    public static IReadOnlyList<ClassicDeathInputs> FitProbes() => _probes ??= BuildProbes();
    static IReadOnlyList<ClassicDeathInputs>? _probes;

    static List<ClassicDeathInputs> BuildProbes()
    {
        var full = FitProbe();
        var probes = new List<ClassicDeathInputs>();
        foreach (var (homers, points, held) in new[] { (7, 6, 6), (2, 4, 2), (3, 5, 3), (2, 0, 0) })
        {
            var options = new List<SpawnChoice> { SpawnChoice.SpawnRoom };
            var pts = new List<ControlPointView>();
            for (int i = 0; i < points; i++)
            {
                pts.Add(new ControlPointView(i < held ? Team.SpaceMarines : Team.Chaos, i < held ? Team.SpaceMarines : Team.Chaos, 1f, false));
                if (i < held) options.Add(new SpawnChoice(SpawnChoiceKind.ControlPoint, i));
            }
            for (int i = 0; i < homers; i++) options.Add(new SpawnChoice(SpawnChoiceKind.Homer, 10 + i));
            foreach (var picked in options)
            {
                var list = SpawnListRules.Build(options, points > 0, pts, _ => "XxGRIMDARK WARMASTER OF THE EYExX", picked, 2f, 0f, 5f);
                probes.Add(full with { List = list });
                probes.Add(full with { List = list, Error = "" });
            }
        }
        return probes;
    }

    static List<SpawnChoice> FitProbeOptions()
    {
        var options = new List<SpawnChoice> { SpawnChoice.SpawnRoom };
        for (int i = 0; i < 6; i++) options.Add(new SpawnChoice(SpawnChoiceKind.ControlPoint, i));
        for (int i = 0; i < 7; i++) options.Add(new SpawnChoice(SpawnChoiceKind.Homer, 10 + i));
        return options;
    }

    static List<ControlPointView> FitProbePoints()
    {
        var points = new List<ControlPointView>();
        for (int i = 0; i < 6; i++) points.Add(new ControlPointView(Team.SpaceMarines, Team.SpaceMarines, 1f, false));
        return points;
    }

    /// <summary>The fullest screen: 14 rows (seven carriers with long names, six points; the last picked), the widest killer name (32 capital W, the name limit) with vitals, equipment and two long perks, a two-line error, the default pick key (E), the widest ARMORY with START.</summary>
    public static ClassicDeathInputs FitProbe()
    {
        var options = FitProbeOptions();
        var list = SpawnListRules.Build(options, true, FitProbePoints(), _ => "XxGRIMDARK WARMASTER OF THE EYExX", options[^1], 2f, 0f, 5f);
        var card = new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, new string('W', 32), "CHAOS RAPTOR", Team.Chaos, 3, "HEAVY BOLTER", "", true, 1);
        card = DeathCardRules.WithEquipment(DeathCardRules.WithKillInfo(card, 1, 3, 62f, 140f, 100f, 200f, true, 23f, ("Power Swordsman's Zeal of the Long Name", ""), ("Power Swordsman's Zeal of the Long Name", "")), ("Frag Grenades", ""));
        return new ClassicDeathInputs
        {
            List = list, Card = card, PickKey = "E", ArmoryKey = "START", Armory = "LOADING...",
            Error = "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE",
        };
    }

    /// <summary>The layout at a given HUD scale (no fitting): laid out at 100 %, the list's floor moved so the scaled list still ends above the reward zone, then each group scaled toward its anchor.</summary>
    static ClassicDeathLayoutResult ComputeAt(float virtualW, float virtualH, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float k)
    {
        float u = UnitFor(virtualW), cx = virtualW / 2f, cy = virtualH / 2f;
        var r = new ClassicDeathLayoutResult { Virtual = new DeathBox(0f, 0f, virtualW, virtualH), Unit = u, HudScale = k, HudScaleWanted = k };
        (r.VitalsBar, r.Feed, r.ScoreBox) = Zones(virtualW, virtualH, k);
        // Design to window: about the centre, by the unit.
        float X(float dx) => cx + (dx - DesignW / 2f) * u;
        float Y(float dy) => cy + (dy - DesignH / 2f) * u;
        DeathBox B(float x0, float y0, float x1, float y1) => new(X(x0), Y(y0), X(x1), Y(y1));
        r.Rewards = RewardsZone(virtualW, virtualH, k);

        if (input.List is { } list)
        {
            // HUD scale: the list's floor (design units) such that the list, scaled toward its anchor, still ends at the original's floor.
            var (lax, lay) = ListAnchor(virtualW, virtualH);
            float down = ListDrop(virtualW, virtualH, k);
            float floorWindow = lay + (Y(ListFloor) - down - lay) / k;
            float floor = (floorWindow - cy) / u + DesignH / 2f;
            int from = r.Items.Count;
            r.List = ScaleGroup(r, from, SpawnList(r, list, input, measure, u, X, Y, B, floor), lax, lay, k, down);
        }
        if (input.Card is { } card)
        {
            var (cax, cay) = CardAnchor(virtualW, virtualH);
            int from = r.Items.Count;
            r.Card = ScaleGroup(r, from, KillerCard(r, card, measure, u, B), cax, cay, k);
        }
        if (input.Armory.Length > 0)
        {
            var (aax, aay) = ArmoryAnchor(virtualW, virtualH);
            int from = r.Items.Count;
            r.ArmoryZone = ScaleGroup(r, from, Armory(r, input, measure, u, B), aax, aay, k);
        }
        return r;
    }

    /// <summary>Scales the items added since <paramref name="from"/> and their outline toward (<paramref name="ax"/>, <paramref name="ay"/>).</summary>
    static DeathBox ScaleGroup(ClassicDeathLayoutResult r, int from, DeathBox outline, float ax, float ay, float k, float down = 0f)
    {
        if (k == 1f && down == 0f) return outline;
        DeathBox Move(DeathBox b) { var s = ScaleAbout(b, ax, ay, k); return new DeathBox(s.X0, s.Y0 + down, s.X1, s.Y1 + down); }
        for (int i = from; i < r.Items.Count; i++) r.Items[i] = r.Items[i] with { Box = Move(r.Items[i].Box) };
        return Move(outline);
    }

    /// <summary>
    /// How far the spawn list moves down at a HUD scale over 100 % (window units): as far as the scaled vitals bar grows below its 100 % bottom, plus what keeps the list's timer 8 under it
    /// (the timer sits under the bar's left end once both are scaled). 0 at 100 % and below. Ours.
    /// </summary>
    public static float ListDrop(float virtualW, float virtualH, float k)
    {
        if (k <= 1f) return 0f;
        var (vitals, _, _) = Zones(virtualW, virtualH, k);
        var (_, lay) = ListAnchor(virtualW, virtualH);
        return MathF.Max(0f, vitals.Y1 + 8f - lay);
    }

    static DeathBox SpawnList(ClassicDeathLayoutResult r, SpawnListModel list, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float u, Func<float, float> X, Func<float, float> Y,
        Func<float, float, float, float, DeathBox> B, float listFloor)
    {
        int timerLevel = LevelAt(Label, u), rowLevel = LevelAt(Caption, u), small = Small;
        int n = list.Rows.Count, top = list.TopCount, points = n - top;
        // The error under the list (measured in window units: its width is the first row's).
        float errW = FirstW * u;
        var errLines = input.Error.Length > 0 ? DeathScreenLayout.Wrap(input.Error, errW, small, 2, measure) : new List<string>();
        float errH = errLines.Count > 0 ? ErrorGap + errLines.Count * DeathScreenLayout.LineHeight(small) : 0f;
        // Rows close up when there are many (design units): the first row and the rule band keep their size (the band never less than the timer's line), the others share what is left above the
        // floor, never thinner than a Small line. Rows that still do not fit (only with many Teleport Homer carriers) are left out from the last carrier up, never the picked one (ours).
        float lineMin = (DeathScreenLayout.LineHeight(small) + 2f) / u;
        float firstH = FirstH, rowH = RowH, gap = RowGap, band = points > 0 ? MathF.Max(RuleBand, (DeathScreenLayout.LineHeight(timerLevel) + 6f) / u) : 0f;
        float room = listFloor - errH / u - FirstTop - firstH - band;
        var shown = new List<int>(n);
        for (int i = 0; i < n; i++) shown.Add(i);
        int fit = (int)MathF.Floor((room + MinGap) / (MathF.Max(MinRowH, lineMin) + MinGap));
        for (int i = n - 1; i > 0 && shown.Count - 1 > fit; i--)
            if (list.Rows[i].Kind == SpawnRowKind.Homer && !list.Rows[i].Picked) shown.Remove(i);
        int others = shown.Count - 1;
        if (others > 0 && others * (rowH + gap) > room)
        {
            float pitch = MathF.Max(MathF.Max(MinRowH, lineMin) + MinGap, room / others);
            gap = MathF.Max(MinGap, MathF.Min(RowGap, pitch * 0.12f));
            rowH = MathF.Max(MathF.Max(MinRowH, lineMin), pitch - gap);
            if (rowH + gap > pitch) gap = MathF.Max(MinGap, pitch - rowH);   // the gap gives way first
        }
        if (rowH < RowH - 0.01f || DeathScreenLayout.LineHeight(rowLevel) > rowH * u) rowLevel = small;
        // The spawn room's timer, centred above the first row.
        float listX = ListLeft, firstX1 = ListLeft + FirstW, timerCx = (listX + firstX1) / 2f;
        var outline = new DeathBox(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);
        void Grow(DeathBox b) => outline = new DeathBox(MathF.Min(outline.X0, b.X0), MathF.Min(outline.Y0, b.Y0), MathF.Max(outline.X1, b.X1), MathF.Max(outline.Y1, b.Y1));
        float tw = measure(list.HomeTimer, timerLevel);
        float tlh = MathF.Max(TimerH * u, DeathScreenLayout.LineHeight(timerLevel)), tBottom = Y(FirstTop) - 5f * u;
        var homeTimer = new DeathBox(X(timerCx) - tw / 2f, tBottom - tlh, X(timerCx) + tw / 2f, tBottom);
        r.Items.Add(new(ClassicItemKind.HomeTimer, homeTimer, list.HomeTimer, timerLevel, -1));
        Grow(homeTimer);
        float y = FirstTop;
        bool ruleDone = false;
        foreach (int i in shown)
        {
            var row = list.Rows[i];
            bool first = i == 0;
            if (!ruleDone && i >= top && points > 0)
            {
                // The rule broken by the points' timer.
                float mid = y + (band - gap) / 2f;
                float pw = measure(list.PointTimer, timerLevel), pcx = X(ListLeft + RowW / 2f);
                var pt = new DeathBox(pcx - pw / 2f, Y(mid) - DeathScreenLayout.LineHeight(timerLevel) / 2f, pcx + pw / 2f, Y(mid) + DeathScreenLayout.LineHeight(timerLevel) / 2f);
                r.Items.Add(new(ClassicItemKind.PointTimer, pt, list.PointTimer, timerLevel, -1));
                float ruleY = Y(mid), clear = 14f * u;
                r.Items.Add(new(ClassicItemKind.Rule, new DeathBox(X(ListLeft), ruleY - 0.5f, pt.X0 - clear, ruleY + 0.5f), "", 0, 0));
                r.Items.Add(new(ClassicItemKind.Rule, new DeathBox(pt.X1 + clear, ruleY - 0.5f, X(ListLeft + RowW), ruleY + 0.5f), "", 0, 1));
                Grow(pt);
                y += band;
                ruleDone = true;
            }
            float h = first ? firstH : rowH, w = first ? FirstW : RowW;
            var bar = B(ListLeft, y, ListLeft + w, y + h);
            r.Items.Add(new(ClassicItemKind.Row, bar, "", 0, i));
            Grow(bar);
            if (!row.Picked)
            {
                float m = MathF.Min(MarkerSize * u, bar.H * 0.4f), mx = bar.X0 + 16f * u, my = (bar.Y0 + bar.Y1) / 2f;
                r.Items.Add(new(ClassicItemKind.RowMarker, new DeathBox(mx, my - m / 2f, mx + m, my + m / 2f), "", 0, i));
            }
            int level = first && rowLevel == small && h >= RowH ? LevelAt(Caption, u) : rowLevel;
            float lh = DeathScreenLayout.LineHeight(level), tx = bar.X0 + TextInset * u, roomW = bar.X1 - 12f * u - tx;
            string label = row.Label;
            while (label.Length > 1 && measure(label, level) > roomW) label = label[..^1];   // review fix: cut as the banner does (never an ellipsis); the view draws the item's text
            r.Items.Add(new(ClassicItemKind.RowText, new DeathBox(tx, (bar.Y0 + bar.Y1 - lh) / 2f, MathF.Min(bar.X1 - 12f * u, tx + measure(label, level)), (bar.Y0 + bar.Y1 + lh) / 2f), label, level, i));
            if (row.Picked && input.PickKey.Length > 0)
            {
                float kh = MathF.Min(KeyH * u, bar.H), kw = MathF.Max(KeyMin * u, measure(input.PickKey, small) + 2f * KeyPad * u), kx = bar.X1 + KeyGap * u, ky = (bar.Y0 + bar.Y1 - kh) / 2f;
                var cap = new DeathBox(kx, ky, kx + kw, ky + kh);
                r.Items.Add(new(ClassicItemKind.PickKey, cap, input.PickKey, small, i));
                Grow(cap);
            }
            y += h + gap;
        }
        if (errLines.Count > 0)
        {
            float ey = outline.Y1 + ErrorGap, lh = DeathScreenLayout.LineHeight(small);
            for (int i = 0; i < errLines.Count; i++)
            {
                var b = new DeathBox(X(ListLeft), ey, MathF.Min(X(ListLeft) + errW, X(ListLeft) + measure(errLines[i], small)), ey + lh);
                r.Items.Add(new(ClassicItemKind.ErrorLine, b, errLines[i], small, i));
                Grow(b);
                ey += lh;
            }
        }
        return outline;
    }

    static DeathBox KillerCard(ClassicDeathLayoutResult r, DeathCard card, DeathScreenLayout.Measure measure, float u, Func<float, float, float, float, DeathBox> B)
    {
        // The banner: the killer's name, or the no-killer wording (a fall, the own hand, an ally, an unknown cause: the card's header).
        var banner = B(BannerCx - BannerW / 2f, BannerTop, BannerCx + BannerW / 2f, BannerTop + BannerH);
        r.Items.Add(new(ClassicItemKind.Banner, banner));
        var outline = banner;
        void Grow(DeathBox b) => outline = new DeathBox(MathF.Min(outline.X0, b.X0), MathF.Min(outline.Y0, b.Y0), MathF.Max(outline.X1, b.X1), MathF.Max(outline.Y1, b.Y1));
        bool killer = card.Kind == DeathCardKind.Killer;
        string words = killer && card.KillerName.Length > 0 ? card.KillerName : card.Header;
        float room = banner.W * 0.8f;
        int level = LevelAt(Value, u);
        while (level > Small && measure(words, level) > room) level = level == Value ? Caption : level == Label ? Value : Small;
        string shown = words;
        while (shown.Length > 1 && measure(shown, level) > room) shown = shown[..^1];   // never an ellipsis (a name past the limit is cut)
        float sw = measure(shown, level), slh = DeathScreenLayout.LineHeight(level), bcx = (banner.X0 + banner.X1) / 2f, bcy = (banner.Y0 + banner.Y1) / 2f;
        r.Items.Add(new(ClassicItemKind.BannerText, new DeathBox(bcx - sw / 2f, bcy - slh / 2f, bcx + sw / 2f, bcy + slh / 2f), shown, level));
        if (!killer) return outline;   // no killer, the own hand, an ally, an unknown cause: no vitals and no item rows
        // The vitals line (protocol 96): two groups, each an icon, a painted meter and the number, centred under the banner; KILLER SLAIN when he died first.
        var line = B(BannerCx - BannerW / 2f, VitalsTop, BannerCx + BannerW / 2f, VitalsTop + VitalsH);
        int numLevel = LevelAt(Caption, u);
        float lcy = (line.Y0 + line.Y1) / 2f;
        if (card.Vitals is { KillerAlive: false })
        {
            float w = measure(DeathCardRules.KillerSlain, numLevel), lh = DeathScreenLayout.LineHeight(numLevel);
            var b = new DeathBox(bcx - w / 2f, lcy - lh / 2f, bcx + w / 2f, lcy + lh / 2f);
            r.Items.Add(new(ClassicItemKind.KillerSlain, b, DeathCardRules.KillerSlain, numLevel));
            Grow(b);
        }
        else if (card.Vitals is { } v)
        {
            string[] numbers = [v.ArmourText, v.HealthText];
            float icon = VitalsIconSize * u, meterW = MeterW * u, meterH = MeterH * u, inner = 8f * u, numW = measure("000", numLevel), lh = DeathScreenLayout.LineHeight(numLevel);
            float group = icon + inner + meterW + inner + numW, total = 2f * group + VitalsGroupGap * u;
            float x = bcx - total / 2f;
            for (int k = 0; k < 2; k++)
            {
                var ib = new DeathBox(x, lcy - icon / 2f, x + icon, lcy + icon / 2f);
                var mb = new DeathBox(ib.X1 + inner, lcy - meterH / 2f, ib.X1 + inner + meterW, lcy + meterH / 2f);
                var nb = new DeathBox(mb.X1 + inner, lcy - lh / 2f, mb.X1 + inner + measure(numbers[k], numLevel), lcy + lh / 2f);
                r.Items.Add(new(ClassicItemKind.VitalsIcon, ib, "", 0, k));
                r.Items.Add(new(ClassicItemKind.VitalsMeter, mb, "", 0, k));
                r.Items.Add(new(ClassicItemKind.VitalsNumber, nb, numbers[k], numLevel, k));
                Grow(ib); Grow(new DeathBox(mb.X0, mb.Y0, mb.X1 + inner + numW, mb.Y1)); Grow(nb);
                x += group + VitalsGroupGap * u;
            }
        }
        // The item rows: the equipment item, perk 1, perk 2 (the original's three icon-and-name rows).
        var items = DeathCardRules.Items(card);
        int itemLevel = LevelAt(Value, u);
        for (int i = 0; i < items.Count && i < 3; i++)
        {
            float top = ItemTop + i * ItemPitch;
            var tile = B(ItemLeft, top, ItemLeft + ItemTile, top + ItemTile);
            r.Items.Add(new(ClassicItemKind.ItemTile, tile, "", 0, i));
            Grow(tile);
            float tx = tile.X1 + ItemTextGap * u, right = B(CardRight, 0f, CardRight, 0f).X0, width = right - tx;
            string name = items[i].Name;
            int lv = itemLevel;
            if (measure(name, lv) > width) lv = LevelAt(Caption, u);
            var lines = measure(name, lv) <= width ? new List<string> { name } : DeathScreenLayout.Wrap(name, width, lv, 2, measure);
            float lh = DeathScreenLayout.LineHeight(lv), ty = (tile.Y0 + tile.Y1 - lines.Count * lh) / 2f;
            foreach (var l in lines)
            {
                var b = new DeathBox(tx, ty, MathF.Min(right, tx + measure(l, lv)), ty + lh);
                r.Items.Add(new(ClassicItemKind.ItemText, b, l, lv, i));
                Grow(b);
                ty += lh;
            }
        }
        return outline;
    }

    static DeathBox Armory(ClassicDeathLayoutResult r, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float u, Func<float, float, float, float, DeathBox> B)
    {
        int level = LevelAt(Caption, u);
        var button = B(ArmoryRight - ArmoryW, ArmoryBottom - ArmoryH, ArmoryRight, ArmoryBottom);
        float tw = measure(input.Armory, level);
        if (tw > button.W - 40f * u) button = new DeathBox(button.X1 - tw - 40f * u, button.Y0, button.X1, button.Y1);   // a longer word ("LOADING...") widens it to the left
        r.Items.Add(new(ClassicItemKind.Armory, button));
        float lh = DeathScreenLayout.LineHeight(level), bcx = (button.X0 + button.X1) / 2f, bcy = (button.Y0 + button.Y1) / 2f;
        r.Items.Add(new(ClassicItemKind.ArmoryText, new DeathBox(bcx - tw / 2f, bcy - lh / 2f, bcx + tw / 2f, bcy + lh / 2f), input.Armory, level));
        var zone = button;
        if (input.ArmoryKey.Length > 0)
        {
            float kh = KeyH * u, kw = MathF.Max(KeyMin * u, measure(input.ArmoryKey, Small) + 2f * KeyPad * u), kx1 = button.X0 - KeyGap * u;
            var cap = new DeathBox(kx1 - kw, bcy - kh / 2f, kx1, bcy + kh / 2f);
            r.Items.Add(new(ClassicItemKind.ArmoryKey, cap, input.ArmoryKey, Small));
            zone = new DeathBox(cap.X0, MathF.Min(cap.Y0, button.Y0), button.X1, MathF.Max(cap.Y1, button.Y1));
        }
        return zone;
    }
}
