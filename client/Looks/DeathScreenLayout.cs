using System;
using System.Collections.Generic;

namespace SmClient.Looks;

/// <summary>A rectangle in the HUD's virtual units (1080 high; x0, y0 the top left, x1, y1 the bottom right).</summary>
public readonly record struct DeathBox(float X0, float Y0, float X1, float Y1)
{
    public float W => X1 - X0;
    public float H => Y1 - Y0;
    public bool IsEmpty => W <= 0f || H <= 0f;

    /// <summary>Whether the two boxes come closer than <paramref name="gap"/> (0: they share area).</summary>
    public bool Near(DeathBox o, float gap = 0f) => !IsEmpty && !o.IsEmpty && X0 < o.X1 + gap && o.X0 < X1 + gap && Y0 < o.Y1 + gap && o.Y0 < Y1 + gap;

    public bool Inside(DeathBox outer, float slack = 0.01f) => X0 >= outer.X0 - slack && Y0 >= outer.Y0 - slack && X1 <= outer.X1 + slack && Y1 <= outer.Y1 + slack;

    public override string ToString() => FormattableString.Invariant($"({X0:F0},{Y0:F0})-({X1:F0},{Y1:F0})");
}

/// <summary>What a laid-out piece of the death screen is (the view draws each kind in its own look).</summary>
public enum DeathItemKind
{
    Title, Countdown,
    /// <summary>The panel's first line: SLAIN BY / SLAIN BY AN ALLY (dim caption).</summary>
    Header,
    /// <summary>A compact panel's own title: FELL FROM THE BATTLEFIELD, BY YOUR OWN HAND, SLAIN.</summary>
    CompactTitle,
    Emblem, NameLine, SideIcon, SideClass, Divider,
    WeaponIcon, WeaponName, Distance, HeadshotTag,
    /// <summary>M4 (protocol 96, <c>KillInfo</c>): the armour and health rows; laid out only when the card carries them.</summary>
    VitalsLabel, VitalsMeter, VitalsNumber,
    /// <summary>M4: the killer's perks; laid out only when the card carries them.</summary>
    PerkIcon, PerkName,
    KeyCap, HintAction, HintValue, ErrorLine,
    /// <summary>An added screen's own body (added content's panel; the core draws only the frame round it).</summary>
    CustomBody,
    /// <summary>M4: the vitals row when the killer died at or before the kill tick: KILLER SLAIN (no meters or numbers).</summary>
    KillerSlain,
}

/// <summary>One laid-out piece: where, what text (empty for pictures and lines), and at which <c>UiType</c> level (0 for pictures and lines).</summary>
public readonly record struct DeathItem(DeathItemKind Kind, DeathBox Box, string Text = "", int Level = 0, int Index = 0);

/// <summary>A footer line of the panel: an optional key cap ("ESC", "START"), the action ("CHANGE LOADOUT", "SPAWN AT") and an optional value in the kit's value colour ("SPAWN ROOM").</summary>
public readonly record struct DeathHint(string Key, string Action, string Value = "");

/// <summary>What the death screen shows this frame (everything but the positions).</summary>
public sealed record DeathScreenInputs
{
    /// <summary>The centre title (SLAIN); empty: none.</summary>
    public string Title { get; init; } = "";
    /// <summary>The centre countdown (RESPAWN IN 3); empty: none.</summary>
    public string Countdown { get; init; } = "";
    /// <summary>The panel's card (null: no panel at all, e.g. <c>--no-killer-panel</c> without footer lines).</summary>
    public DeathCard? Card { get; init; }
    /// <summary>Footer lines (0 to 2).</summary>
    public IReadOnlyList<DeathHint> Hints { get; init; } = [];
    /// <summary>The one loadout error line (empty: none), wrapped to at most two lines.</summary>
    public string Error { get; init; } = "";
    /// <summary>
    /// Added content's own panel body: its height in virtual units (null: the Classic card). The core lays out the frame, the title and the footer round it; the body's rows are the feature's own.
    /// </summary>
    public float? CustomBodyHeight { get; init; }
}

/// <summary>The death screen laid out: the items, the panel's frame, and the fixed zones it keeps clear of.</summary>
public sealed class DeathScreenLayoutResult
{
    public DeathBox Virtual;
    public readonly List<DeathItem> Items = new();
    /// <summary>The painted frame's outer rectangle (empty: no panel).</summary>
    public DeathBox Panel;
    /// <summary>Where the panel's rows may go (inside the painted ring and the side padding).</summary>
    public DeathBox PanelInterior;
    /// <summary>Zone F: the reward lines and the banner while dead.</summary>
    public DeathBox Rewards;
    /// <summary>Zones the death screen does not own and must keep clear of (A the vitals bar, H the kill feed, I the score box) and the centre box kept empty.</summary>
    public DeathBox VitalsBar, Feed, ScoreBox, CentreBox;

    public IEnumerable<DeathItem> Of(DeathItemKind kind) { foreach (var i in Items) if (i.Kind == kind) yield return i; }
}

/// <summary>
/// Death screen redesign M1 (lead 43, owner-approved plan revision 2, 2026-12-01): every piece of the Classic death screen placed by one engine-free function in the HUD's virtual units
/// (1080 high; 1920 wide at 16:9, 2560 at 21:9), so nothing overlaps at any window size. Before it the "KILLED" line was drawn in virtual units and the loadout hint in raw window pixels, and
/// they collided at any height but 1080. The centre holds only the title and the countdown; the panel sits centre-left (x = max(24, cx-864), 408 wide, from y 200) with the killer card on top and
/// the footer (key-cap hints, then one light-red error line) at its bottom. Sizes are <c>UiType</c> levels (the plan's 75 % scale: title 36, name 30, countdown / weapon 24, the rest 18).
/// Text widths come from the caller (<see cref="Measure"/>: the view measures with the menu face, tests with an estimate). <b>Layout: ours (plan section 3); kind ours.</b>
/// </summary>
public static class DeathScreenLayout
{
    /// <summary>Measures a text's width in virtual units at a <c>UiType</c> level.</summary>
    public delegate float Measure(string text, int level);

    // UiType's table (client/Customizer/UiType.cs), repeated here because that file needs the engine.
    public const int Small = 18, Caption = 24, Value = 30, Label = 36;
    public static readonly int[] Levels = [Small, Caption, Value, Label];

    public const float PanelWidth = 408f, PanelTop = 200f, PanelLeftMin = 24f, PanelLeftFromCentre = 864f;
    public const float SidePad = 30f, TopPad = 16f, BottomPad = 18f;
    /// <summary>The painted <c>frame-options</c> ring drawn at 0.47 (ConceptArt.OptionsRing 26 / 24 / 26 / 24 texture pixels).</summary>
    public const float RingScale = 0.47f, RingSide = 26f * RingScale, RingTopBottom = 24f * RingScale;
    public const float EmblemSize = 72f, IdentityHeight = 84f, SectionDivider = 12f, CardTail = 10f;
    public const float WeaponIcon = 48f, WeaponBlock = 60f, VitalsRow = 34f, PerkRow = 36f, PerkIcon = 30f;
    /// <summary>M4: half the height of a painted vitals meter (the armoury's <c>arm-meter-track</c>, 124 x 22 art pixels, drawn 200 x 16).</summary>
    public const float MeterHalf = 8f;
    public const float CompactTitleBlock = 58f;
    public const float HintRow = 36f, KeyCapHeight = 28f, KeyCapPad = 10f, KeyCapMin = 46f, FooterTop = 12f, FooterEnd = 4f, ErrorGap = 8f;
    public const float CentreHalf = 200f;
    public static readonly DeathBox TitleZone = new(-CentreHalf, 205f, CentreHalf, 250f), CountdownZone = new(-CentreHalf, 258f, CentreHalf, 294f);
    /// <summary>The late error (after the respawn, no panel up): centred at the old hint's place, at most two lines.</summary>
    public const float LateErrorTop = 440f, ErrorWidth = 348f;

    /// <summary>The line height of a level (Oswald's box at the level, rounded up).</summary>
    public static float LineHeight(int level) => MathF.Ceiling(level * 1.25f);

    /// <summary>
    /// The factor the size table is multiplied by in a match (<c>UiType.TextScale</c>): the window's scale against 1920 x 1080 in whole sixths, never under a half. A level drawn is
    /// <c>level * TextScale</c> window pixels.
    /// </summary>
    public static float TextScale(float windowW, float windowH)
    {
        float raw = MathF.Min(windowW / 1920f, windowH / 1080f);
        float snapped = raw <= 0f ? 1f : MathF.Max(3f, MathF.Round(raw * 6f)) / 6f;
        return MathF.Max(0.5f, snapped);
    }

    /// <summary>The HUD's virtual size for a window (1080 high, the width in proportion).</summary>
    public static (float W, float H) VirtualSize(float windowW, float windowH) => windowH <= 0f ? (1920f, 1080f) : (windowW * 1080f / windowH, 1080f);

    public static DeathScreenLayoutResult Compute(float virtualW, float virtualH, DeathScreenInputs input, Measure measure)
    {
        var r = new DeathScreenLayoutResult { Virtual = new DeathBox(0f, 0f, virtualW, virtualH) };
        float cx = virtualW / 2f;
        r.VitalsBar = new DeathBox(cx - 300f, 122f, cx + 270f, 162f);
        r.Feed = new DeathBox(MathF.Max(cx + CentreHalf + 8f, virtualW - 187f - 420f), 100f, virtualW - 20f, 230f);
        r.ScoreBox = new DeathBox(80f, 845f, 600f, 970f);
        r.CentreBox = new DeathBox(cx - CentreHalf, 540f, cx + CentreHalf, 760f);
        float rewardHalf = virtualW < 1500f ? 270f : 300f;
        r.Rewards = new DeathBox(cx - rewardHalf, 310f, cx + rewardHalf, 500f);

        if (input.Title.Length > 0) r.Items.Add(new(DeathItemKind.Title, Shift(TitleZone, cx), input.Title, Label));
        if (input.Countdown.Length > 0) r.Items.Add(new(DeathItemKind.Countdown, Shift(CountdownZone, cx), input.Countdown, Caption));

        bool footer = input.Hints.Count > 0 || input.Error.Length > 0;
        if (input.Card is null && input.CustomBodyHeight is null && !footer) return r;

        float x0 = MathF.Max(PanelLeftMin, cx - PanelLeftFromCentre), x1 = x0 + PanelWidth;
        float xi0 = x0 + SidePad, xi1 = x1 - SidePad;
        float y = PanelTop + TopPad;
        if (input.CustomBodyHeight is { } body)
        {
            r.Items.Add(new(DeathItemKind.CustomBody, new DeathBox(xi0, y, xi1, y + body)));
            y += body;
        }
        else if (input.Card is { } card) y = card.Compact ? CompactCard(r, card, xi0, xi1, y, measure) : KillerCard(r, card, xi0, xi1, y, measure);

        if (footer) y = Footer(r, input, xi0, xi1, y, measure);
        float bottom = y + BottomPad;
        r.Panel = new DeathBox(x0, PanelTop, x1, bottom);
        r.PanelInterior = new DeathBox(xi0, PanelTop + RingTopBottom, xi1, bottom - RingTopBottom);
        return r;
    }

    /// <summary>A late loadout error (after the respawn, no panel up): centred at the old hint's place, Small, at most two lines of <see cref="ErrorWidth"/>.</summary>
    public static List<DeathItem> LateError(float virtualW, string error, Measure measure)
    {
        var items = new List<DeathItem>();
        if (error.Length == 0) return items;
        float cx = virtualW / 2f, y = LateErrorTop;
        var lines = Wrap(error, ErrorWidth, Small, 2, measure);
        for (int i = 0; i < lines.Count; i++)
        {
            float w = MathF.Min(ErrorWidth, measure(lines[i], Small));
            items.Add(new(DeathItemKind.ErrorLine, new DeathBox(cx - w / 2f, y, cx + w / 2f, y + LineHeight(Small)), lines[i], Small, i));
            y += LineHeight(Small);
        }
        return items;
    }

    static DeathBox Shift(DeathBox b, float cx) => new(b.X0 + cx, b.Y0, b.X1 + cx, b.Y1);

    static float KillerCard(DeathScreenLayoutResult r, DeathCard card, float xi0, float xi1, float y, Measure measure)
    {
        // Header: SLAIN BY / SLAIN BY AN ALLY (dim caption).
        float lh = LineHeight(Small);
        r.Items.Add(new(DeathItemKind.Header, TextBox(xi0, y, card.Header, Small, xi1, measure), card.Header, Small));
        y += lh + 3f;
        // Identity: the emblem, the name (Value, one line; else Caption, one or two lines), the side and class.
        float nameX = xi0 + EmblemSize + 14f;
        var (nameLevel, nameLines) = FitName(card.KillerName, xi1 - nameX, measure);
        float nameH = nameLines.Count * LineHeight(nameLevel);
        bool side = card.SideClass.Length > 0;
        float blockH = nameH + (side ? 1f + lh : 0f);
        r.Items.Add(new(DeathItemKind.Emblem, new DeathBox(xi0, y + (IdentityHeight - EmblemSize) / 2f, xi0 + EmblemSize, y + (IdentityHeight + EmblemSize) / 2f)));
        float ty = y + MathF.Max(0f, (IdentityHeight - blockH) / 2f);
        for (int i = 0; i < nameLines.Count; i++)
        {
            r.Items.Add(new(DeathItemKind.NameLine, TextBox(nameX, ty, nameLines[i], nameLevel, xi1, measure), nameLines[i], nameLevel, i));
            ty += LineHeight(nameLevel);
        }
        if (side)
        {
            ty += 1f;
            const float icon = 20f;
            r.Items.Add(new(DeathItemKind.SideIcon, new DeathBox(nameX, ty + (lh - icon) / 2f, nameX + icon, ty + (lh + icon) / 2f)));
            r.Items.Add(new(DeathItemKind.SideClass, TextBox(nameX + icon + 6f, ty, card.SideClass, Small, xi1, measure), card.SideClass, Small));
        }
        y += MathF.Max(IdentityHeight, blockH);
        // M4 rows (protocol 96, KillInfo): the killer's armour and health at the kill. Laid out only when the card carries them; never placeholders.
        if (card.Vitals is { KillerAlive: false })
        {
            y = Divider(r, xi0, xi1, y);
            float cy = y + VitalsRow / 2f, ch = LineHeight(Caption);
            r.Items.Add(new(DeathItemKind.KillerSlain, TextBox(xi0, cy - ch / 2f, DeathCardRules.KillerSlain, Caption, xi1, measure), DeathCardRules.KillerSlain, Caption));
            y += VitalsRow;
        }
        else if (card.Vitals is { } vitals)
        {
            y = Divider(r, xi0, xi1, y);
            for (int row = 0; row < 2; row++)
            {
                string label = row == 0 ? "ARMOUR" : "HEALTH";
                string number = row == 0 ? vitals.ArmourText : vitals.HealthText;
                float cy = y + VitalsRow / 2f;
                r.Items.Add(new(DeathItemKind.VitalsLabel, TextBox(xi0, cy - lh / 2f, label, Small, xi1, measure), label, Small, row));
                r.Items.Add(new(DeathItemKind.VitalsMeter, new DeathBox(xi0 + 70f, cy - MeterHalf, xi0 + 270f, cy + MeterHalf), "", 0, row));
                float nw = measure(number, Caption);
                r.Items.Add(new(DeathItemKind.VitalsNumber, new DeathBox(xi1 - nw, cy - LineHeight(Caption) / 2f, xi1, cy + LineHeight(Caption) / 2f), number, Caption, row));
                y += VitalsRow;
            }
        }
        y = WeaponSection(r, card, xi0, xi1, y, measure);
        // M4 rows: the killer's perks (icon and name each). Laid out only when the card carries them.
        if (card.Perks.Count > 0)
        {
            y = Divider(r, xi0, xi1, y);
            for (int i = 0; i < card.Perks.Count; i++)
            {
                float cy = y + PerkRow / 2f;
                r.Items.Add(new(DeathItemKind.PerkIcon, new DeathBox(xi0, cy - PerkIcon / 2f, xi0 + PerkIcon, cy + PerkIcon / 2f), "", 0, i));
                r.Items.Add(new(DeathItemKind.PerkName, TextBox(xi0 + PerkIcon + 14f, cy - lh / 2f, card.Perks[i].Name, Small, xi1, measure), card.Perks[i].Name, Small, i));
                y += PerkRow;
            }
        }
        return y + CardTail;
    }

    static float CompactCard(DeathScreenLayoutResult r, DeathCard card, float xi0, float xi1, float y, Measure measure)
    {
        int level = measure(card.Header, Value) <= xi1 - xi0 ? Value : Caption;
        float th = LineHeight(level);
        r.Items.Add(new(DeathItemKind.CompactTitle, TextBox(xi0, y + (CompactTitleBlock - th) / 2f - 4f, card.Header, level, xi1, measure), card.Header, level));
        y += CompactTitleBlock;
        return WeaponSection(r, card, xi0, xi1, y, measure);
    }

    /// <summary>The killing blow: the feed's weapon picture, the weapon's name (Caption; Small when long), then the distance (M4) and the HEADSHOT tag.</summary>
    static float WeaponSection(DeathScreenLayoutResult r, DeathCard card, float xi0, float xi1, float y, Measure measure)
    {
        if (card.Weapon.Length == 0) return y;
        y = Divider(r, xi0, xi1, y);
        float tx = xi0 + WeaponIcon + 14f, width = xi1 - tx;
        int level = measure(card.Weapon, Caption) <= width ? Caption : Small;
        var lines = Wrap(card.Weapon, width, level, 2, measure);
        string distance = card.DistanceText;
        bool sub = distance.Length > 0 || card.Headshot;
        float lh = LineHeight(level), sh = LineHeight(Small);
        float textH = lines.Count * lh + (sub ? sh : 0f);
        float block = MathF.Max(WeaponBlock, textH + 4f);
        r.Items.Add(new(DeathItemKind.WeaponIcon, new DeathBox(xi0, y + (block - WeaponIcon) / 2f, xi0 + WeaponIcon, y + (block + WeaponIcon) / 2f)));
        float ty = y + (block - textH) / 2f;
        for (int i = 0; i < lines.Count; i++)
        {
            r.Items.Add(new(DeathItemKind.WeaponName, TextBox(tx, ty, lines[i], level, xi1, measure), lines[i], level, i));
            ty += lh;
        }
        if (sub)
        {
            float sx = tx;
            if (distance.Length > 0)   // M4: the exact distance from KillInfo; never an estimate
            {
                var b = TextBox(sx, ty, distance, Small, xi1, measure);
                r.Items.Add(new(DeathItemKind.Distance, b, distance, Small));
                sx = b.X1 + 14f;
            }
            if (card.Headshot) r.Items.Add(new(DeathItemKind.HeadshotTag, TextBox(sx, ty, DeathCardRules.HeadshotTag, Small, xi1, measure), DeathCardRules.HeadshotTag, Small));
        }
        return y + block;
    }

    static float Divider(DeathScreenLayoutResult r, float xi0, float xi1, float y)
    {
        r.Items.Add(new(DeathItemKind.Divider, new DeathBox(xi0, y + SectionDivider / 2f - 0.5f, xi1, y + SectionDivider / 2f + 0.5f)));
        return y + SectionDivider;
    }

    static float Footer(DeathScreenLayoutResult r, DeathScreenInputs input, float xi0, float xi1, float y, Measure measure)
    {
        bool anyAbove = input.Card is not null || input.CustomBodyHeight is not null;
        if (anyAbove) r.Items.Add(new(DeathItemKind.Divider, new DeathBox(xi0, y + FooterTop / 2f - 0.5f, xi1, y + FooterTop / 2f + 0.5f), "", 0, 1));
        y += anyAbove ? FooterTop : 0f;
        float lh = LineHeight(Small);
        for (int i = 0; i < input.Hints.Count && i < 2; i++)
        {
            var h = input.Hints[i];
            float x = xi0;
            if (h.Key.Length > 0)
            {
                float capW = MathF.Max(KeyCapMin, measure(h.Key, Small) + 2f * KeyCapPad);
                r.Items.Add(new(DeathItemKind.KeyCap, new DeathBox(x, y + (HintRow - KeyCapHeight) / 2f, x + capW, y + (HintRow + KeyCapHeight) / 2f), h.Key, Small, i));
                x += capW + 12f;
            }
            float ty = y + (HintRow - lh) / 2f;
            var action = TextBox(x, ty, h.Action, Small, xi1, measure);
            r.Items.Add(new(DeathItemKind.HintAction, action, h.Action, Small, i));
            float rowH = HintRow;
            if (h.Value.Length > 0)
            {
                float vx = action.X1 + 12f, vw = measure(h.Value, Small);
                if (vx + vw <= xi1) r.Items.Add(new(DeathItemKind.HintValue, TextBox(vx, ty, h.Value, Small, xi1, measure), h.Value, Small, i));
                else
                {
                    // A long place (a Teleport Homer carrier's name) takes its own line under the action.
                    var lines = Wrap(h.Value, xi1 - x, Small, 2, measure);
                    float vy = ty + lh;
                    foreach (var line in lines) { r.Items.Add(new(DeathItemKind.HintValue, TextBox(x, vy, line, Small, xi1, measure), line, Small, i)); vy += lh; }
                    rowH = vy - y + (HintRow - lh) / 2f;
                }
            }
            y += rowH;
        }
        if (input.Error.Length > 0)
        {
            y += ErrorGap;
            var lines = Wrap(input.Error, xi1 - xi0, Small, 2, measure);
            for (int i = 0; i < lines.Count; i++) { r.Items.Add(new(DeathItemKind.ErrorLine, TextBox(xi0, y, lines[i], Small, xi1, measure), lines[i], Small, i)); y += lh; }
        }
        return y + FooterEnd;
    }

    /// <summary>A text's box from its left edge and top: as wide as the text (never past <paramref name="right"/>), one line high.</summary>
    static DeathBox TextBox(float x, float top, string text, int level, float right, Measure measure) =>
        new(x, top, MathF.Min(right, x + measure(text, level)), top + LineHeight(level));

    /// <summary>
    /// A killer's name in the identity column: one line at Value 30; else one line at Caption 24; else up to two lines at Caption 24; else two at Small 18 (never an ellipsis; a name longer
    /// than that is cut at the second line's end, which the 32-character name limit never reaches).
    /// </summary>
    public static (int Level, List<string> Lines) FitName(string name, float width, Measure measure)
    {
        if (measure(name, Value) <= width) return (Value, [name]);
        if (measure(name, Caption) <= width) return (Caption, [name]);
        var two = Wrap(name, width, Caption, int.MaxValue, measure);
        if (two.Count <= 2) return (Caption, two);
        return (Small, Wrap(name, width, Small, 2, measure));
    }

    /// <summary>
    /// Word wrap at <paramref name="width"/>; a word longer than a line is broken by characters. More than <paramref name="maxLines"/> lines: the last kept line is cut to fit (no ellipsis).
    /// </summary>
    public static List<string> Wrap(string text, float width, int level, int maxLines, Measure measure)
    {
        var lines = new List<string>();
        string line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string tried = line.Length == 0 ? word : line + " " + word;
            if (measure(tried, level) <= width) { line = tried; continue; }
            if (line.Length > 0) { lines.Add(line); line = ""; }
            string rest = word;
            while (measure(rest, level) > width && rest.Length > 1)
            {
                int n = rest.Length - 1;
                while (n > 1 && measure(rest[..n], level) > width) n--;
                lines.Add(rest[..n]);
                rest = rest[n..];
            }
            line = rest;
        }
        if (line.Length > 0) lines.Add(line);
        if (lines.Count > maxLines)
        {
            lines.RemoveRange(maxLines, lines.Count - maxLines);
            string last = lines[^1];
            while (last.Length > 1 && measure(last, level) > width) last = last[..^1];
            lines[^1] = last;
        }
        return lines;
    }
}
