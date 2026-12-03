using System;
using System.Collections.Generic;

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

    /// <summary>The reward zone (the HUD's reward lines and banner while dead) for a window; it does not depend on the screen's contents, so the HUD can place its lines before the first draw.</summary>
    public static DeathBox RewardsZone(float virtualW, float virtualH)
    {
        float u = UnitFor(virtualW), cx = virtualW / 2f, cy = virtualH / 2f;
        float X(float dx) => cx + (dx - DesignW / 2f) * u;
        float Y(float dy) => cy + (dy - DesignH / 2f) * u;
        return new DeathBox(X(DesignW / 2f - RewardsHalf), Y(RewardsTop), X(DesignW / 2f + RewardsHalf), Y(RewardsBottom));
    }

    public static ClassicDeathLayoutResult Compute(float virtualW, float virtualH, ClassicDeathInputs input, DeathScreenLayout.Measure measure)
    {
        float u = UnitFor(virtualW), cx = virtualW / 2f, cy = virtualH / 2f;
        var r = new ClassicDeathLayoutResult { Virtual = new DeathBox(0f, 0f, virtualW, virtualH), Unit = u };
        r.VitalsBar = new DeathBox(cx - 300f, 122f, cx + 270f, 162f);
        r.Feed = new DeathBox(MathF.Max(cx + DeathScreenLayout.CentreHalf + 8f, virtualW - 187f - 420f), 100f, virtualW - 20f, 230f);
        r.ScoreBox = new DeathBox(80f, 845f, 600f, 970f);
        // Design to window: about the centre, by the unit.
        float X(float dx) => cx + (dx - DesignW / 2f) * u;
        float Y(float dy) => cy + (dy - DesignH / 2f) * u;
        DeathBox B(float x0, float y0, float x1, float y1) => new(X(x0), Y(y0), X(x1), Y(y1));
        r.Rewards = RewardsZone(virtualW, virtualH);

        if (input.List is { } list) r.List = SpawnList(r, list, input, measure, u, X, Y, B);
        if (input.Card is { } card) r.Card = KillerCard(r, card, measure, u, B);
        if (input.Armory.Length > 0) r.ArmoryZone = Armory(r, input, measure, u, B);
        return r;
    }

    static DeathBox SpawnList(ClassicDeathLayoutResult r, SpawnListModel list, ClassicDeathInputs input, DeathScreenLayout.Measure measure, float u, Func<float, float> X, Func<float, float> Y,
        Func<float, float, float, float, DeathBox> B)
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
        float room = ListFloor - errH / u - FirstTop - firstH - band;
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
