using System;
using System.Collections.Generic;
using SmClient.Customizer.Model;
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
    /// <summary>The death cursor's hint under the spawn list (owner 2026-12-05): the toggle key's cap ("SPACE") and what it does now ("ORBIT CAMERA" / "SHOW CURSOR").</summary>
    HintKey, HintText,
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
    /// <summary>The death cursor's hint under the spawn list (owner 2026-12-05): the toggle key's cap and its words; either empty: none (<see cref="DeathCursor"/>).</summary>
    public string HintKey { get; init; } = "";
    public string Hint { get; init; } = "";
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
    /// <summary>The box the HUD's reward lines take while dead and how many it draws (<see cref="ClassicDeathLayout.RewardsAt"/>).</summary>
    public DeathBox RewardLines;
    public int RewardLinesMax;
    /// <summary>How far both groups were lifted because the spawn list, already at its smallest, still reached under its floor (aligned places only; <see cref="ClassicDeathLayout.Frame"/>).</summary>
    public float Lift;
    /// <summary>The HUD the zones were placed from (at the asked HUD scale, as the HUD draws them).</summary>
    public DeathHud Hud;

    public IEnumerable<ClassicItem> Of(ClassicItemKind kind) { foreach (var i in Items) if (i.Kind == kind) yield return i; }
}

/// <summary>
/// The HUD the Classic death screen shares the screen with (batch 4 review S2): the asked HUD scale and the drawn placements of the parts it keeps clear of or places (<see cref="HudLayout.Place"/>:
/// the global scale times each part's own, moved parts where they were dropped), and whether the kill feed and the score panel are switched on. The HUD draws at the asked scale even when the death
/// screen itself is drawn smaller (<see cref="ClassicDeathLayout.FitScale"/>), so the zones come from here, never from the death screen's drawn scale.
/// </summary>
/// <para><see cref="OldPositions"/>: <c>--old-death-positions</c>, the original's places for the spawn list and the killer card (before the owner's alignment of 2026-12-05).</para>
public readonly record struct DeathHud(float Scale, HudPlacement Vitals, HudPlacement Feed, HudPlacement MatchBar, HudPlacement ScoreBox, HudPlacement Prompts, bool FeedShown, bool ScoreShown,
    bool OldPositions = false)
{
    /// <summary>The HUD of a settings set on a window of <paramref name="virtualW"/> x <paramref name="virtualH"/> virtual units.</summary>
    public static DeathHud At(float virtualW, float virtualH, HudSettings s, bool oldPositions = false)
    {
        HudPlacement P(HudPart part) => HudLayout.Place(part, s.Part(part), s.PartScale(part), virtualW, virtualH, s.FeedLines);   // exactly as Hud.PlacementOf
        return new DeathHud(ClassicDeathLayout.SafeScale(s.Scale), P(HudPart.Vitals), P(HudPart.KillFeed), P(HudPart.MatchBar), P(HudPart.ScoreBox), P(HudPart.Prompts),
            s.PartShown(HudPart.KillFeed), s.PartShown(HudPart.MatchBar), oldPositions);
    }

    /// <summary>The default HUD (every part in its own place and size, every element on) at a global HUD scale.</summary>
    public static DeathHud Default(float virtualW, float virtualH, float hudScale = 1f, bool oldPositions = false) =>
        At(virtualW, virtualH, HudSettings.Default with { Scale = ClassicDeathLayout.SafeScale(hudScale) }, oldPositions);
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
    /// The reward lines' model (batch 4 re-review SF1; ours): up to <see cref="RewardLinesKept"/> lines (the HUD keeps four), the first baseline <see cref="FirstLineDrop"/> under the zone's top,
    /// <see cref="RewardLinePitch"/> apart (the plain lines' 38, Hud.DrawEvents; the larger of the two real pitches: the movie's 32.65 stage pixels x 1.5 x its reward scale 0.7 is about 34.3), each reaching <see cref="RewardLineAbove"/> over and
    /// <see cref="RewardLineBelow"/> under its baseline and <see cref="RewardsMinHalf"/> each side of its centre (the widest realistic line; a kill line is about 89), all times the lines' drawn scale.
    /// </summary>
    public const float FirstLineDrop = 26f, RewardLinePitch = 38f, RewardLineAbove = 28f, RewardLineBelow = 14f;
    public const int RewardLinesKept = 4;

    /// <summary>Where the HUD's reward lines go while dead: the reward zone, the lines' centre line, how many lines are drawn (<see cref="RewardLinesKept"/> or fewer) and the box they take.</summary>
    public readonly record struct RewardsPlace(DeathBox Zone, float LinesCentre, int MaxLines, DeathBox Lines);

    /// <summary>How far left of the ARMORY button's design box its widest word and key cap may reach (design units: LOADING... widens it, START's cap and its gap).</summary>
    public const float ArmoryReserve = 160f;

    /// <summary>A design box (1920 x 1080 units) on a window.</summary>
    static DeathBox Box(float virtualW, float virtualH, float x0, float y0, float x1, float y1)
    {
        var (a, b) = Design(virtualW, virtualH, x0, y0);
        var (c, d) = Design(virtualW, virtualH, x1, y1);
        return new DeathBox(a, b, c, d);
    }

    /// <summary>The box <paramref name="n"/> reward lines take, centred on <paramref name="centre"/>, under a zone top, at the lines' scale (nowhere for none).</summary>
    public static DeathBox RewardLinesBox(float centre, float top, float sp, int n) => n <= 0 ? Nowhere :
        new(centre - RewardsMinHalf * sp, top + (FirstLineDrop - RewardLineAbove) * sp, centre + RewardsMinHalf * sp, top + (FirstLineDrop + RewardLinePitch * (n - 1) + RewardLineBelow) * sp);

    /// <summary>
    /// The reward zone (the HUD's reward lines and banner while dead) and the lines' place for a window, the death screen's drawn HUD scale and the HUD (<see cref="DeathHud"/>); it does not depend
    /// on the screen's contents, so the HUD can place its lines before the first draw. The HUD draws its reward lines in the Prompts part's frame (Hud.DrawEvents inside
    /// <c>BeginPart(HudPart.Prompts)</c>), so they are scaled by that part's drawn scale (the global scale times its own) about the part's anchor: the zone is that many times taller and wider (batch 4
    /// review S1), centred where the frame puts the screen's centre line, and <see cref="HudRewardValues"/> turns it into the values the HUD draws with. At a drawn scale over 100 % it moves down by
    /// as much as the scaled card grows below its design bottom. Where the score panel shares the lines' band (four lines' worth), the zone gives up the panel's side, keeping 8 clear, and reaches
    /// further from the panel when what is left is narrower than the widest line; the lines centre in it (re-review SF1: the HUD shifts them). They are capped at as many as stay 8 clear of the
    /// panel and inside the window; when the shifted lines would leave the window they stay centred, capped above the panel (ours).
    /// </summary>
    public static RewardsPlace RewardsAt(float virtualW, float virtualH, float hudScale, DeathHud hud)
    {
        float u = UnitFor(virtualW), cy = virtualH / 2f, k = SafeScale(hudScale), sp = hud.Prompts.Scale;
        float Y(float dy) => cy + (dy - DesignH / 2f) * u;
        float centre0 = hud.Prompts.MapX(virtualW / 2f), half = RewardsHalf * u * sp, top = Y(RewardsTop);
        // The original's places: over 100 % the zone moves down by as much as the scaled card grows below its design bottom.
        if (k > 1f && hud.OldPositions) top += MathF.Max(0f, CardBottomAt(virtualW, virtualH, k, hud) - Y(CardBottom));
        var (_, _, score) = Zones(virtualW, virtualH, hud);
        float lineHalf = RewardsMinHalf * sp;
        bool original = sp == 1f && k <= 1f && centre0 == virtualW / 2f;   // the original's zone (100 %: unchanged)
        // The aligned places (owner 2026-12-05): the card's item rows come down beside the zone (its third tile 30 lower than the original's at 100 %), so the zone stays where it was and gives up
        // the card's side, 8 clear of the tiles' left edge, wherever the card reaches its band; where that leaves too little beside the score panel it moves down under the card instead, keeping the
        // original's 20 between them (ours; the lines keep their place and count wherever they can).
        float cardBottom = hud.OldPositions ? 0f : CardBottomAt(virtualW, virtualH, k, hud);
        float tilesLeft = 0f;
        if (!hud.OldPositions) { var f = Frame(virtualW, virtualH, k, hud); tilesLeft = f.CardAx + (Design(virtualW, virtualH, ItemLeft, 0f).X - f.CardAx) * k; }
        bool CardBeside(DeathBox z) => !hud.OldPositions && cardBottom + 8f > z.Y0 && z.X1 > tilesLeft - 8.5f;
        (DeathBox Zone, float Centre) Place(float t)
        {
            var z = new DeathBox(centre0 - half, t, centre0 + half, t + (RewardsBottom - RewardsTop) * u * sp);
            if (CardBeside(z)) z = new DeathBox(z.X0, z.Y0, MathF.Max(z.X0 + 1f, tilesLeft - 8.5f), z.Y1);
            float c = centre0;
            float bandBottom = MathF.Max(z.Y1, RewardLinesBox(centre0, t, sp, RewardLinesKept).Y1);
            if (!original && score.Y0 - 8f < bandBottom && score.Y1 + 8f > z.Y0)
            {
                float x0 = z.X0, x1 = z.X1;
                if ((score.X0 + score.X1) / 2f <= centre0)
                {
                    x0 = MathF.Max(x0, score.X1 + 8.5f);
                    x1 = MathF.Max(x1, x0 + 2f * lineHalf);   // too narrow beside the panel: the zone reaches further from it (the screen's pieces keep 8 clear of the lines: Fits)
                }
                else
                {
                    x1 = MathF.Min(x1, score.X0 - 8.5f);
                    x0 = MathF.Min(x0, x1 - 2f * lineHalf);
                }
                c = (x0 + x1) / 2f;
                z = new DeathBox(x0, z.Y0, x1, z.Y1);
            }
            return (z, c);
        }
        var (zone, centre) = Place(top);
        if (CardBeside(zone)) { top = MathF.Max(top, cardBottom + (RewardsTop - CardBottom) * u); (zone, centre) = Place(top); }
        // The ARMORY button's reserve at the drawn scale (its widest word, LOADING..., and its widest key cap, START, both to its left): lines low on a narrow window stop above it.
        var (aax, aay) = ArmoryAnchor(virtualW, virtualH);
        var armory = ScaleAbout(Box(virtualW, virtualH, ArmoryRight - ArmoryW - ArmoryReserve, ArmoryBottom - ArmoryH, ArmoryRight, ArmoryBottom), aax, aay, k);
        int Lines(float c)
        {
            int n = RewardLinesKept;
            for (; n > 0; n--)
            {
                var b = RewardLinesBox(c, top, sp, n);
                if (b.Y1 <= virtualH && b.X0 >= 0f && b.X1 <= virtualW && !b.Near(score, 8f) && !b.Near(armory, 8f)) break;
            }
            return n;
        }
        int lines = Lines(centre);
        if (lines == 0 && centre != centre0 && Lines(centre0) > 0)
        {
            // Beside the panel would leave the window: centred, capped above the panel.
            centre = centre0;
            lines = Lines(centre0);
            zone = new DeathBox(centre0 - half, zone.Y0, CardBeside(new DeathBox(0f, zone.Y0, centre0 + half, zone.Y1)) ? MathF.Max(centre0 - half + 1f, tilesLeft - 8.5f) : centre0 + half, zone.Y1);
        }
        return new RewardsPlace(zone, centre, lines, RewardLinesBox(centre, top, sp, lines));
    }

    /// <summary>The reward zone for a window, the drawn scale and the HUD (<see cref="RewardsAt"/>).</summary>
    public static DeathBox RewardsZone(float virtualW, float virtualH, float hudScale, DeathHud hud) => RewardsAt(virtualW, virtualH, hudScale, hud).Zone;

    /// <summary>The reward zone with the default HUD at a HUD scale (asked and drawn the same).</summary>
    public static DeathBox RewardsZone(float virtualW, float virtualH, float hudScale = 1f) => RewardsZone(virtualW, virtualH, hudScale, DeathHud.Default(virtualW, virtualH, hudScale));

    /// <summary>
    /// The values the HUD draws its reward lines with while dead (Hud.Data's DeadRewardTop, DeadMovieRewardShift, DeadBannerLowest, DeadRewardDx and DeadRewardLines), in the Prompts part's frame:
    /// the zone's top and bottom taken back through the part's placement, so that once the HUD scales them (about the part's anchor) the first line sits 26 under the zone's top and the banner 4 over
    /// its bottom, each at the lines' drawn scale; the shift that puts the lines' centre where <see cref="RewardsAt"/> centred them; and how many lines it draws. At the defaults the zone's own
    /// numbers, no shift and four lines (as before).
    /// </summary>
    public static (float Top, float MovieShift, float BannerLowest, float Dx, int MaxLines) HudRewardValues(RewardsPlace place, HudPlacement prompts, float virtualW)
    {
        float s = prompts.Scale > 0f && float.IsFinite(prompts.Scale) ? prompts.Scale : 1f;
        float Back(float y) => prompts.Default.Y + (y - prompts.Box.Y) / s;
        float top = Back(place.Zone.Y0);
        return (top + FirstLineDrop, top - 310f + 96f, Back(place.Zone.Y1) - 4f, (place.LinesCentre - prompts.MapX(virtualW / 2f)) / s, place.MaxLines);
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

    /// <summary>
    /// The owner's alignment (2026-12-05: "line up the top of the spawn selection element and the right side killer info element ... move both elements down on the screen to be centered
    /// vertically"): the card's span (the banner's top to the third item tile's bottom, 420) and the shared top that centres it in the design (330: the card 30 lower, the spawn list's first row 140
    /// lower, its timer with it). <c>--old-death-positions</c> (<see cref="DeathHud.OldPositions"/>) keeps the original's places.
    /// </summary>
    public const float CardSpan = CardBottom - BannerTop, AlignedTop = DesignH / 2f - CardSpan / 2f, ListShift = AlignedTop - FirstTop, CardShift = AlignedTop - BannerTop;

    /// <summary>
    /// How the spawn list and the killer card are placed at a drawn scale: each group's anchor (window units), its design shift (design units added to every y of the group) and the window move
    /// after scaling (before the vitals drop). Original places: the list about its top-left corner (the timer's top), the card about its top-right, no shift. Aligned (owner 2026-12-05): both about
    /// the shared top (the list's first row and the card's banner), shifted there, then moved so that the card's scaled span is centred on the window's middle; the tops stay level at every scale.
    /// </summary>
    public readonly record struct GroupFrame(float ListAx, float ListAy, float CardAx, float CardAy, float ListDy, float CardDy, float Centre);

    public static GroupFrame Frame(float virtualW, float virtualH, float k, DeathHud hud)
    {
        if (hud.OldPositions)
        {
            var (lx, ly) = ListAnchor(virtualW, virtualH);
            var (cx, cy) = CardAnchor(virtualW, virtualH);
            return new GroupFrame(lx, ly, cx, cy, 0f, 0f, 0f);
        }
        var (ax, ay) = Design(virtualW, virtualH, ListLeft, AlignedTop);
        var (bx, _) = Design(virtualW, virtualH, CardRight, AlignedTop);
        return new GroupFrame(ax, ay, bx, ay, ListShift, CardShift, CardSpan * UnitFor(virtualW) * (1f - k) / 2f);
    }

    /// <summary>The card's lowest point on the window at a drawn scale (its design bottom scaled about its anchor, moved as the frame and the vitals drop move it).</summary>
    public static float CardBottomAt(float virtualW, float virtualH, float k, DeathHud hud)
    {
        var f = Frame(virtualW, virtualH, k, hud);
        float bottom = Design(virtualW, virtualH, 0f, CardBottom + f.CardDy).Y;
        float y = f.CardAy + (bottom - f.CardAy) * k;
        return hud.OldPositions ? y : y + f.Centre + ListDrop(virtualW, virtualH, k, hud);
    }

    /// <summary>The top both groups share on the window (the list's first row and the card's banner; aligned places only).</summary>
    public static float SharedTop(float virtualW, float virtualH, float k, DeathHud hud)
    {
        var f = Frame(virtualW, virtualH, k, hud);
        return f.CardAy + f.Centre + (hud.OldPositions ? 0f : ListDrop(virtualW, virtualH, k, hud));
    }
    /// <summary>The reward zone's narrowest half width (design units) when it moves down beside the scaled score box.</summary>
    public const float RewardsMinHalf = 100f;

    /// <summary>A design point (1920 x 1080 units) on a window: about the centre, by the unit.</summary>
    static (float X, float Y) Design(float virtualW, float virtualH, float dx, float dy)
    {
        float u = UnitFor(virtualW);
        return (virtualW / 2f + (dx - DesignW / 2f) * u, virtualH / 2f + (dy - DesignH / 2f) * u);
    }

    /// <summary>A box scaled by <paramref name="k"/> about (<paramref name="ax"/>, <paramref name="ay"/>).</summary>
    public static DeathBox ScaleAbout(DeathBox b, float ax, float ay, float k) =>
        k == 1f ? b : new DeathBox(ax + (b.X0 - ax) * k, ay + (b.Y0 - ay) * k, ax + (b.X1 - ax) * k, ay + (b.Y1 - ay) * k);

    /// <summary>Far off the screen: a switched-off part's zone.</summary>
    static readonly DeathBox Nowhere = new(-1e6f, -1e6f, -1e6f + 1f, -1e6f + 1f);

    /// <summary>A box of a part's default drawing where the HUD draws it (its placement).</summary>
    static DeathBox Map(HudPlacement p, DeathBox b) => new(p.MapX(b.X0), p.MapY(b.Y0), p.MapX(b.X1), p.MapY(b.Y1));

    /// <summary>
    /// The HUD's zones where the HUD draws them (batch 4 review S2: its own placements at the asked scale, moved and per-part-scaled parts included): the vitals bar in the vitals' placement, the kill
    /// feed in the feed's, the score panel (the team bars in the match bar's placement and the time and limit in the score box's: Hud.Fidelity draws them in those two frames). A switched-off feed or
    /// score panel has no zone.
    /// </summary>
    static (DeathBox Vitals, DeathBox Feed, DeathBox Score) Zones(float virtualW, float virtualH, DeathHud hud)
    {
        float cx = virtualW / 2f;
        var vitals = Map(hud.Vitals, new DeathBox(cx - 300f, 122f, cx + 270f, 162f));
        var feed = hud.FeedShown ? Map(hud.Feed, new DeathBox(MathF.Max(cx + DeathScreenLayout.CentreHalf + 8f, virtualW - 187f - 420f), 100f, virtualW - 20f, 230f)) : Nowhere;
        var score = Nowhere;
        if (hud.ScoreShown)
        {
            var bars = Map(hud.MatchBar, new DeathBox(80f, 845f, 600f, 970f));
            var b = hud.ScoreBox.Box;
            var clock = new DeathBox(b.X, b.Y, b.Right, b.Bottom);
            score = new DeathBox(MathF.Min(bars.X0, clock.X0), MathF.Min(bars.Y0, clock.Y0), MathF.Max(bars.X1, clock.X1), MathF.Max(bars.Y1, clock.Y1));
        }
        return (vitals, feed, score);
    }

    /// <summary>
    /// Lays the screen out with the default HUD at <paramref name="hudScale"/> (the Options' HUD scale; 1: the original's layout, unchanged). With <paramref name="fit"/> the screen's scale backs off
    /// toward 100 % as far as the window needs (<see cref="FitScale"/>); without, the screen is drawn at the asked scale.
    /// </summary>
    public static ClassicDeathLayoutResult Compute(float virtualW, float virtualH, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float hudScale = 1f, bool fit = true,
        bool oldPositions = false)
    {
        var hud = DeathHud.Default(virtualW, virtualH, hudScale, oldPositions);
        return Compute(virtualW, virtualH, input, measure, hud, fit ? null : hud.Scale);
    }

    /// <summary>
    /// Lays the screen out beside a HUD (<see cref="DeathHud"/>: its zones at the asked scale, where the HUD draws them). <paramref name="drawn"/>: the scale the screen's groups are drawn at (the
    /// caller fitted it already); null: fitted here (<see cref="FitScale"/>).
    /// </summary>
    public static ClassicDeathLayoutResult Compute(float virtualW, float virtualH, ClassicDeathInputs input, DeathScreenLayout.Measure measure, DeathHud hud, float? drawn)
    {
        float k = drawn is { } d ? SafeScale(d) : FitScale(virtualW, virtualH, hud, measure);
        var r = ComputeAt(virtualW, virtualH, input, measure, k, hud);
        r.HudScaleWanted = hud.Scale;
        return r;
    }

    /// <summary>
    /// The HUD scale the screen is drawn at for a wanted one (beside the default HUD): the wanted scale when the fullest screens (<see cref="FitProbes"/>: the original's 14 rows with long names, a
    /// long killer name with every row, a two-line error, the widest keys) fit at it (every piece inside the window, the three groups 8 apart and every piece 8 clear of the HUD's zones, which stay at
    /// the ASKED scale where the HUD draws them, of the reward zone and of the reward lines, which lose no line to the screen's growth); else the nearest that fits, stepping toward 100 % (the
    /// fallback when nothing over 100 % fits). It depends on the window and the HUD settings only, never on what this death shows, so the screen never changes size within a death. Ours.
    /// </summary>
    public static float FitScale(float virtualW, float virtualH, float hudScale, DeathScreenLayout.Measure measure, bool oldPositions = false) =>
        FitScale(virtualW, virtualH, DeathHud.Default(virtualW, virtualH, hudScale, oldPositions), measure);

    /// <summary>
    /// The drawn scale beside a HUD: the screen's groups back off toward 100 % while the HUD's zones (vitals bar, kill feed, score panel) and the reward lines stay where the HUD draws them, at the
    /// asked scale (batch 4 review S2); the same fit rule as <see cref="FitScale(float, float, float, DeathScreenLayout.Measure)"/>.
    /// </summary>
    public static float FitScale(float virtualW, float virtualH, DeathHud hud, DeathScreenLayout.Measure measure)
    {
        float wanted = hud.Scale;
        if (wanted == 1f) return 1f;
        float dir = wanted > 1f ? -1f : 1f;
        int steps = (int)MathF.Ceiling(MathF.Abs(wanted - 1f) / FitStep);
        var probes = FitProbes();
        for (int i = 0; i < steps; i++)
        {
            float k = wanted + dir * i * FitStep;
            bool all = true;
            foreach (var probe in probes) if (!Fits(ComputeAt(virtualW, virtualH, probe, measure, k, hud))) { all = false; break; }
            if (all) return k;
        }
        return 1f;
    }

    /// <summary>Whether a laid-out screen fits: every piece inside the window, no words in the centre, the groups 8 apart, every piece 8 clear of the HUD's zones, the reward zone (which stays
    /// inside the window) and the reward lines (which keep 8 clear of the score panel and lose no line to the screen's growth: <see cref="RewardsClearOfScore"/>).</summary>
    public static bool Fits(ClassicDeathLayoutResult r)
    {
        var centre = CentreBox(r.Virtual.W);
        foreach (var i in r.Items)
        {
            if (i.Text.Length > 0 && i.Box.Near(centre) && !CentreExempt(r, i)) return false;
            if (!i.Box.Inside(r.Virtual)) return false;
            if (i.Box.Near(r.VitalsBar, 8f) || i.Box.Near(r.Feed, 8f) || i.Box.Near(r.ScoreBox, 8f) || i.Box.Near(r.Rewards, 8f) || i.Box.Near(r.RewardLines, 8f)) return false;
        }
        if (!r.Rewards.Inside(r.Virtual)) return false;
        // The reward lines against the score panel (re-review SF1): RewardsAt already shifts or caps them clear of it; over 100 % the screen's growth (the zone moving down beside the panel) may
        // not cost a line the HUD draws at 100 %.
        if (!RewardsClearOfScore(r)) return false;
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

    /// <summary>
    /// The spawn-list row under a point (virtual units, as the layout's boxes: scaled and moved), or -1 (owner 2026-12-05: the rows take a click). The bar's own box, so the gaps between rows,
    /// the timers, the rule and the pick key's cap pick nothing.
    /// </summary>
    /// <summary>
    /// The hover outline's line width and gap outside the bar in pixels (owner 2026-12-05, round 4): 2 design units each at the drawn scale, rounded to whole pixels (at least 1), the same as the
    /// view draws them; shrunk only when <paramref name="freeRoom"/> (the pixels to the nearer neighbouring row less 1, or infinity with none) is smaller than their sum, so the approved look holds at
    /// every window height at the normal row gap and only a tight gap (<see cref="MinGap"/>) shrinks it. Under 2 pixels free: a 1-pixel line just inside the bar (gap -1).
    /// </summary>
    public static (float Width, float Gap) HoverFrame(float scale, float freeRoom)
    {
        float w = MathF.Max(1f, MathF.Round(2f * scale)), gap = MathF.Max(1f, MathF.Round(2f * scale));
        if (gap + w <= freeRoom) return (w, gap);
        if (freeRoom < 2f) return (1f, -1f);
        w = MathF.Max(1f, MathF.Floor(freeRoom / 2f));
        return (w, MathF.Max(0f, freeRoom - w));
    }

    public static int RowAt(ClassicDeathLayoutResult r, float x, float y)
    {
        foreach (var i in r.Items)
            if (i.Kind == ClassicItemKind.Row && x >= i.Box.X0 && x < i.Box.X1 && y >= i.Box.Y0 && y < i.Box.Y1) return i.Index;
        return -1;
    }

    /// <summary>The group a piece belongs to: 0 the spawn list, 1 the killer card, 2 the ARMORY button.</summary>
    public static int GroupOf(ClassicItemKind kind) => kind switch
    {
        ClassicItemKind.HomeTimer or ClassicItemKind.PointTimer or ClassicItemKind.Rule or ClassicItemKind.Row or ClassicItemKind.RowMarker or ClassicItemKind.RowText or ClassicItemKind.PickKey
            or ClassicItemKind.ErrorLine or ClassicItemKind.HintKey or ClassicItemKind.HintText => 0,
        ClassicItemKind.Armory or ClassicItemKind.ArmoryText or ClassicItemKind.ArmoryKey => 2,
        _ => 1,
    };

    /// <summary>
    /// The one piece allowed into the empty centre (owner's alignment, 2026-12-05): with the aligned places the list's first row stands level with the card's banner, so on a window narrower than
    /// 16:10 the pick key's cap beside the picked row (a key, not words) can reach the centre's edge at 100 % or less; the owner's layout stands there. Over 100 % nothing enters (the fit backs off).
    /// </summary>
    public static bool CentreExempt(ClassicDeathLayoutResult r, ClassicItem i) => i.Kind == ClassicItemKind.PickKey && r.HudScale <= 1f && !r.Hud.OldPositions;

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
            List = list, Card = card, PickKey = "E", ArmoryKey = "START", Armory = "LOADING...", HintKey = "SPACE", Hint = DeathCursor.ShowCursorWords,
            Error = "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE",
        };
    }

    /// <summary>
    /// The layout at a given drawn scale beside a HUD (no fitting): laid out at 100 %, the list's floor moved so the scaled list still ends above the reward zone, then each group scaled toward its
    /// anchor. The zones are the HUD's (at the asked scale), never the drawn scale's.
    /// </summary>
    static ClassicDeathLayoutResult ComputeAt(float virtualW, float virtualH, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float k, DeathHud hud)
    {
        float u = UnitFor(virtualW), cx = virtualW / 2f, cy = virtualH / 2f;
        var r = new ClassicDeathLayoutResult { Virtual = new DeathBox(0f, 0f, virtualW, virtualH), Unit = u, HudScale = k, HudScaleWanted = hud.Scale, Hud = hud };
        (r.VitalsBar, r.Feed, r.ScoreBox) = Zones(virtualW, virtualH, hud);
        // Design to window: about the centre, by the unit.
        float X(float dx) => cx + (dx - DesignW / 2f) * u;
        float Y(float dy) => cy + (dy - DesignH / 2f) * u;
        DeathBox B(float x0, float y0, float x1, float y1) => new(X(x0), Y(y0), X(x1), Y(y1));
        var place = RewardsAt(virtualW, virtualH, k, hud);
        (r.Rewards, r.RewardLines, r.RewardLinesMax) = (place.Zone, place.Lines, place.MaxLines);

        var f = Frame(virtualW, virtualH, k, hud);
        float down = ListDrop(virtualW, virtualH, k, hud), move = f.Centre + down;   // the aligned places move both groups (the tops stay level); the original's only the list
        if (input.List is { } list)
        {
            // HUD scale: the list's floor (design units, in the list's own shifted frame) such that the list, scaled toward its anchor and moved, still ends at the original's floor.
            float floor = ListFloor;
            if (k != 1f || move != 0f)
            {
                float floorWindow = f.ListAy + (Y(ListFloor) - move - f.ListAy) / k;
                floor = (floorWindow - cy) / u + DesignH / 2f;
            }
            floor -= f.ListDy;
            float Yl(float dy) => Y(dy + f.ListDy);
            DeathBox Bl(float x0, float y0, float x1, float y1) => B(x0, y0 + f.ListDy, x1, y1 + f.ListDy);
            int from = r.Items.Count;
            r.List = ScaleGroup(r, from, SpawnList(r, list, input, measure, u, X, Yl, Bl, floor), f.ListAx, f.ListAy, k, move);
            if (!hud.OldPositions && r.List.Y1 > Y(ListFloor) + 0.01f)
            {
                // The rows are at their smallest and the list still reaches under its floor (many rows and an error on a narrow window): both groups rise together, the tops level, as far as the
                // timer may (8 under the vitals bar where it stands over the list, else inside the window). Ours.
                var vb = r.VitalsBar;
                float ceiling = vb.X1 + 8f > r.List.X0 && vb.X0 - 8f < r.List.X1 ? vb.Y1 + 8f : 0f;
                r.Lift = Math.Clamp(r.List.Y1 - Y(ListFloor), 0f, MathF.Max(0f, r.List.Y0 - ceiling));
                if (r.Lift > 0f)
                {
                    for (int i = from; i < r.Items.Count; i++) { var b = r.Items[i].Box; r.Items[i] = r.Items[i] with { Box = new DeathBox(b.X0, b.Y0 - r.Lift, b.X1, b.Y1 - r.Lift) }; }
                    r.List = new DeathBox(r.List.X0, r.List.Y0 - r.Lift, r.List.X1, r.List.Y1 - r.Lift);
                }
            }
        }
        if (input.Card is { } card)
        {
            DeathBox Bc(float x0, float y0, float x1, float y1) => B(x0, y0 + f.CardDy, x1, y1 + f.CardDy);
            int from = r.Items.Count;
            r.Card = ScaleGroup(r, from, KillerCard(r, card, measure, u, Bc), f.CardAx, f.CardAy, k, hud.OldPositions ? 0f : move - r.Lift);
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
    /// The reward lines against the score panel where the screen's scale decides it (re-review SF1): the lines always keep 8 clear of the panel (<see cref="RewardsAt"/> shifts or caps them); over
    /// 100 % the screen's growth (moving the zone down beside the panel) may not cost a line the HUD draws at 100 %.
    /// </summary>
    public static bool RewardsClearOfScore(ClassicDeathLayoutResult r) =>
        !r.RewardLines.Near(r.ScoreBox, 8f) && (r.HudScale <= 1f || r.RewardLinesMax >= RewardsAt(r.Virtual.W, r.Virtual.H, 1f, r.Hud).MaxLines);

    /// <summary>The half width (design units) of the column the list's timers stand in, centred over the first row (wider than "00:00" at its largest size).</summary>
    public const float TimerHalf = 90f;

    /// <summary>The room (design units) right of the first row the drop keeps for its pick key's cap.</summary>
    public const float KeyRoom = KeyGap + 60f;

    /// <summary>
    /// How far the spawn list moves down (window units) to keep its timer and its first row (with the pick key's cap) 8 under the HUD's vitals bar where the HUD draws it (at the asked scale, moved
    /// or part-scaled: <see cref="DeathHud"/>), each only where the bar comes within 8 of its column at the drawn scale; 0 when the bar stands below the first row or clear of both (at 100 % the bar
    /// ends right of the timer and above the first row: the original's place). Ours.
    /// </summary>
    public static float ListDrop(float virtualW, float virtualH, float k, DeathHud hud)
    {
        var (vitals, _, _) = Zones(virtualW, virtualH, hud);
        var f = Frame(virtualW, virtualH, k, hud);
        float lax = f.ListAx, lay = f.ListAy, sh = f.Centre;
        float Sx(float dx) => lax + (Design(virtualW, virtualH, dx, 0f).X - lax) * k;
        float Sy(float dy) => lay + (Design(virtualW, virtualH, 0f, dy + f.ListDy).Y - lay) * k + sh;
        if (vitals.Y0 >= Sy(FirstTop + FirstH)) return 0f;
        bool Over(float x0, float x1) => vitals.X1 + 8f > x0 && vitals.X0 - 8f < x1;
        float drop = 0f;
        // The timer's top as SpawnList places it (its line may be taller than the design's band on a narrow window).
        float u = UnitFor(virtualW), timerTop = Design(virtualW, virtualH, 0f, FirstTop + f.ListDy).Y - 5f * u - MathF.Max(TimerH * u, DeathScreenLayout.LineHeight(LevelAt(Label, u)));
        if (Over(Sx(ListLeft + FirstW / 2f - TimerHalf), Sx(ListLeft + FirstW / 2f + TimerHalf))) drop = MathF.Max(drop, vitals.Y1 + 8f - (lay + (timerTop - lay) * k + sh));
        if (Over(Sx(ListLeft), Sx(ListLeft + FirstW + KeyRoom))) drop = MathF.Max(drop, vitals.Y1 + 8f - Sy(FirstTop));
        return drop;
    }

    /// <summary>The drop beside the default HUD at a HUD scale (asked and drawn the same).</summary>
    public static float ListDrop(float virtualW, float virtualH, float k) => ListDrop(virtualW, virtualH, k, DeathHud.Default(virtualW, virtualH, k));

    static DeathBox SpawnList(ClassicDeathLayoutResult r, SpawnListModel list, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float u, Func<float, float> X, Func<float, float> Y,
        Func<float, float, float, float, DeathBox> B, float listFloor)
    {
        int timerLevel = LevelAt(Label, u), rowLevel = LevelAt(Caption, u), small = Small;
        int n = list.Rows.Count, top = list.TopCount, points = n - top;
        // The error under the list (measured in window units: its width is the first row's).
        float errW = FirstW * u;
        var errLines = input.Error.Length > 0 ? DeathScreenLayout.Wrap(input.Error, errW, small, 2, measure) : new List<string>();
        float errH = errLines.Count > 0 ? ErrorGap + errLines.Count * DeathScreenLayout.LineHeight(small) : 0f;
        bool hint = input.HintKey.Length > 0 && input.Hint.Length > 0;
        if (hint) errH += ErrorGap + MathF.Max(KeyH * u, DeathScreenLayout.LineHeight(small));   // the death cursor's hint under the list and its error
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
        if (hint)
        {
            // The death cursor's hint (owner 2026-12-05): the key's cap at the list's left edge, its words beside it, under the list and its error (hint style B, as the pick key).
            float hy = outline.Y1 + ErrorGap, lh = DeathScreenLayout.LineHeight(small), hh = MathF.Max(KeyH * u, lh), kh = KeyH * u;
            float kw = MathF.Max(KeyMin * u, measure(input.HintKey, small) + 2f * KeyPad * u), kx = X(ListLeft), cyH = hy + hh / 2f;
            var cap = new DeathBox(kx, cyH - kh / 2f, kx + kw, cyH + kh / 2f);
            r.Items.Add(new(ClassicItemKind.HintKey, cap, input.HintKey, small));
            float tx = cap.X1 + KeyGap * u;
            var words = new DeathBox(tx, cyH - lh / 2f, MathF.Min(X(ListLeft + FirstW), tx + measure(input.Hint, small)), cyH + lh / 2f);
            r.Items.Add(new(ClassicItemKind.HintText, words, input.Hint, small));
            Grow(cap); Grow(words);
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
