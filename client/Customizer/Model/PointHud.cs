using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace SmClient.Customizer.Model;

/// <summary>
/// Options, Interface, POINT ICONS (seize-point-hud-1208, owner-approved mockup v3 plate 4): which art the Seize Ground point markers use. <see cref="Auto"/> (the stored default) is NEW, except under
/// the faithful content profile (<c>--content faithful</c>, <c>ContentExtras.None</c>), where it is ORIGINAL; picking a value on the row stores it explicitly.
/// </summary>
public enum PointIconMode { Auto, Original, New }

/// <summary>A point's owner or worker as the viewer sees it.</summary>
public enum PointRel { None, Friendly, Enemy }

/// <summary>
/// The colour slots of the point HUD (plate 2). Each defaults to the HUD team colours (<see cref="HudSettings.TeamPair"/>) and can be overridden in the HUD editor: a held point's cloth and DEFEND word
/// (<see cref="HeldOurs"/>, <see cref="HeldEnemy"/>: owner 2026-12-08 item 18, "a separate color for enemy held (by default the same red as other enemy team colors)"), the side taking it (tab, bar, rim
/// and word while it blinks: <see cref="CaptureOurs"/>, <see cref="CaptureEnemy"/>) and the blink's second colour (<see cref="Flash"/>, white). <see cref="Neutral"/> is the plain white word.
/// </summary>
public enum PointSlot { None, Neutral, HeldOurs, HeldEnemy, CaptureOurs, CaptureEnemy, Flash }

/// <summary>
/// The HUD editor's capture point settings (plate 3; owner 2026-12-08 item 17: "ensure all of these things can be tweaked in the hud editor", item 18 "glow, bar, scale, position"). Every default is the
/// approved mockup v3. Saved with the HUD settings (<c>hud.json</c>, the profiles); engine-free. Units: scales and the beam's factors are fractions of the default; offsets and the inset are virtual
/// HUD units (1080 high); colours 0xRRGGBBAA where 0 means "the team colour".
/// </summary>
public sealed record PointHudSettings
{
    public const float MinScale = 0.5f, MaxScale = 1.5f, ScaleStep = 0.05f;
    public const float MinOffset = -60f, MaxOffset = 60f, MinInset = -40f, MaxInset = 120f;
    public const float MinBeam = 0.25f, MaxBeam = 2f, BeamStep = 0.05f;
    public const float MinBlink = 0.5f, MaxBlink = 2f;
    public const float MaxRowOffset = 600f;

    /// <summary>The in-world standard's size (plate 1: 124 px of 1125 at the near distance).</summary>
    public float StandardScale { get; init; } = 1f;
    /// <summary>The CAPTURE / DEFEND word's baseline above the standard's top (plate 3: -12 px).</summary>
    public float LabelOffset { get; init; } = -12f;
    /// <summary>The light beam's height, width and strength (the original's effect, <c>mp_*</c> at scale 2.5): 100 %, 100 %, 80 % (plate 3).</summary>
    public float BeamHeight { get; init; } = 1f;
    public float BeamWidth { get; init; } = 1f;
    public float BeamIntensity { get; init; } = 0.8f;
    /// <summary>The edge-pinned markers' size and an inset added to the pin margins (0: <c>ObjectiveMarkerRules</c>' own margins; default 24 px, mockup v3 plate 3, owner-approved 2026-12-08).</summary>
    public float EdgeScale { get; init; } = 1f;
    public float EdgeInset { get; init; } = 24f;
    /// <summary>The capture bar's size and its gap under the standard (plate 3: 100 %, 8 px).</summary>
    public float BarScale { get; init; } = 1f;
    public float BarOffset { get; init; } = 8f;
    /// <summary>The corner row (bottom left, over the score bars): a shift from the movie's slots, its size and whether it shows.</summary>
    public float RowX { get; init; }
    public float RowY { get; init; }
    public float RowScale { get; init; } = 1f;
    public bool RowVisible { get; init; } = true;
    /// <summary>The NEW banners' wear (rough edges, grime, specks, muted tint; owner 2026-12-08 lead 51 item 4): 100 % is the approved v3 look, 0 the clean art.</summary>
    public float Wear { get; init; } = 1f;
    /// <summary>The contested and capturing pulse's speed against the decorator movie's flash loop (1: the movie's 30 frames); the HUD editor's "Pulse speed" (was "Blink speed", lead 52 item 32).
    /// The JSON and share-code name stays <c>blinkSpeed</c>.</summary>
    public float BlinkSpeed { get; init; } = 1f;
    public uint HeldOurs { get; init; }
    public uint HeldEnemy { get; init; }
    public uint CaptureOurs { get; init; }
    public uint CaptureEnemy { get; init; }
    public uint Flash { get; init; }

    public static PointHudSettings Default { get; } = new();

    static float Snap(float v, float min, float max, float step, float fallback) => GameOptions.Snap(v, min, max, step, fallback);
    static float Clip(float v, float min, float max) => float.IsFinite(v) ? Math.Clamp(MathF.Round(v), min, max) : 0f;

    public PointHudSettings Clamped() => this with
    {
        StandardScale = Snap(StandardScale, MinScale, MaxScale, ScaleStep, 1f),
        LabelOffset = float.IsFinite(LabelOffset) ? Math.Clamp(MathF.Round(LabelOffset), MinOffset, MaxOffset) : -12f,
        BeamHeight = Snap(BeamHeight, MinBeam, MaxBeam, BeamStep, 1f),
        BeamWidth = Snap(BeamWidth, MinBeam, MaxBeam, BeamStep, 1f),
        BeamIntensity = Snap(BeamIntensity, 0f, 1f, BeamStep, 0.8f),
        EdgeScale = Snap(EdgeScale, MinScale, MaxScale, ScaleStep, 1f),
        EdgeInset = Clip(EdgeInset, MinInset, MaxInset),
        BarScale = Snap(BarScale, MinScale, MaxScale, ScaleStep, 1f),
        BarOffset = Clip(BarOffset, MinOffset, MaxOffset),
        RowX = Clip(RowX, -MaxRowOffset, MaxRowOffset),
        RowY = Clip(RowY, -MaxRowOffset, MaxRowOffset),
        RowScale = Snap(RowScale, MinScale, MaxScale, ScaleStep, 1f),
        Wear = Snap(Wear, 0f, 1f, BeamStep, 1f),
        BlinkSpeed = Snap(BlinkSpeed, MinBlink, MaxBlink, 0.1f, 1f),
    };

    /// <summary>The override of a colour slot (0: the team colour).</summary>
    public uint Override(PointSlot slot) => slot switch
    {
        PointSlot.HeldOurs => HeldOurs, PointSlot.HeldEnemy => HeldEnemy, PointSlot.CaptureOurs => CaptureOurs, PointSlot.CaptureEnemy => CaptureEnemy, PointSlot.Flash => Flash, _ => 0u,
    };

    public PointHudSettings WithOverride(PointSlot slot, uint colour) => slot switch
    {
        PointSlot.HeldOurs => this with { HeldOurs = colour }, PointSlot.HeldEnemy => this with { HeldEnemy = colour }, PointSlot.CaptureOurs => this with { CaptureOurs = colour },
        PointSlot.CaptureEnemy => this with { CaptureEnemy = colour }, PointSlot.Flash => this with { Flash = colour }, _ => this,
    };

    /// <summary>A slot's colour (0xRRGGBBAA, alpha 1): its override, else the team pair's ally or enemy colour, else white (the flash and the neutral word).</summary>
    public uint Resolve(PointSlot slot, (uint Ally, uint Enemy) pair)
    {
        uint o = Override(slot);
        if (o != 0) return o | 0xFF;
        return slot switch
        {
            PointSlot.HeldOurs or PointSlot.CaptureOurs => pair.Ally | 0xFF,
            PointSlot.HeldEnemy or PointSlot.CaptureEnemy => pair.Enemy | 0xFF,
            _ => 0xFFFFFFFF,
        };
    }

    // ---- JSON (only the values that differ from the defaults) ----

    public JsonObject? Write()
    {
        var d = Default;
        var o = new JsonObject();
        void F(string name, float v, float def) { if (v != def) o[name] = Math.Round(v, 3); }
        F("standardScale", StandardScale, d.StandardScale); F("labelOffset", LabelOffset, d.LabelOffset);
        F("beamHeight", BeamHeight, d.BeamHeight); F("beamWidth", BeamWidth, d.BeamWidth); F("beamIntensity", BeamIntensity, d.BeamIntensity);
        F("edgeScale", EdgeScale, d.EdgeScale); F("edgeInset", EdgeInset, d.EdgeInset); F("barScale", BarScale, d.BarScale); F("barOffset", BarOffset, d.BarOffset);
        F("rowX", RowX, d.RowX); F("rowY", RowY, d.RowY); F("rowScale", RowScale, d.RowScale); F("wear", Wear, d.Wear); F("blinkSpeed", BlinkSpeed, d.BlinkSpeed);
        if (!RowVisible) o["rowVisible"] = false;
        foreach (var slot in ColourSlots) if (Override(slot) is uint c and not 0) o[Camel(slot.ToString())] = TeamColours.Hex(c);
        return o.Count == 0 ? null : o;
    }

    /// <summary>
    /// The stored colour slots, in their saved and share-code order (the share code's colour bits 15-19 follow it, so it never changes). <see cref="PointSlot.Flash"/> stays here so an old
    /// <c>hud.json</c>, profile or share code with a "Blink colour" still loads and keeps it on save; nothing draws it (owner 2026-12-09, lead 52 item 32).
    /// </summary>
    public static readonly PointSlot[] ColourSlots = [PointSlot.HeldOurs, PointSlot.HeldEnemy, PointSlot.CaptureOurs, PointSlot.CaptureEnemy, PointSlot.Flash];

    /// <summary>
    /// The slots the HUD editor offers an override for, in its order. No "Blink colour" (owner 2026-12-09, lead 52 item 32: dead since the word blink went, items 21-23; the Flash value is ignored).
    /// </summary>
    public static readonly PointSlot[] EditorColourSlots = [PointSlot.HeldOurs, PointSlot.HeldEnemy, PointSlot.CaptureOurs, PointSlot.CaptureEnemy];

    static string Camel(string s) => char.ToLowerInvariant(s[0]) + s[1..];

    public static PointHudSettings Read(JsonNode? node)
    {
        if (node is not JsonObject o) return Default;
        var d = Default;
        float F(string name, float fallback) => o[name] is JsonValue v && v.TryGetValue<double>(out var x) && double.IsFinite(x) ? (float)x : fallback;
        var s = new PointHudSettings
        {
            StandardScale = F("standardScale", d.StandardScale), LabelOffset = F("labelOffset", d.LabelOffset),
            BeamHeight = F("beamHeight", d.BeamHeight), BeamWidth = F("beamWidth", d.BeamWidth), BeamIntensity = F("beamIntensity", d.BeamIntensity),
            EdgeScale = F("edgeScale", d.EdgeScale), EdgeInset = F("edgeInset", d.EdgeInset), BarScale = F("barScale", d.BarScale), BarOffset = F("barOffset", d.BarOffset),
            RowX = F("rowX", d.RowX), RowY = F("rowY", d.RowY), RowScale = F("rowScale", d.RowScale), Wear = F("wear", d.Wear), BlinkSpeed = F("blinkSpeed", d.BlinkSpeed),
            RowVisible = o["rowVisible"] is not JsonValue rv || !rv.TryGetValue<bool>(out var vis) || vis,
        };
        foreach (var slot in ColourSlots)
            if (o[Camel(slot.ToString())] is JsonValue cv && cv.TryGetValue<string>(out var hex) && TeamColours.TryParseHex(hex, out var c)) s = s.WithOverride(slot, c);
        return s.Clamped();
    }
}

/// <summary>What one point shows this frame (plate 2), as colour slots: resolved to colours with <see cref="PointHudSettings.Resolve"/>.</summary>
/// <param name="Word">"CAPTURE", or "DEFEND" on a point the viewer's side holds.</param>
/// <param name="WordColour">The word's colour; with <paramref name="Blink"/> it alternates with the flash colour.</param>
/// <param name="Blink">Whether the word blinks toward the flash colour. <see cref="PointHudRules.Look"/> sets it nowhere since b8b round 4 (owner 2026-12-09, lead 52 item 23: a point being
/// taken pulses instead); kept so the word blink of owner decision 18 can return in one line. The frame (rim) around the standard is gone in every state (round 3 contested, round 4 taken).</param>
/// <param name="Cloth">The standard's owner (None: the silver neutral standard).</param>
/// <param name="Keeper">The small tab under the crossbar: the side taking the point (None: no tab).</param>
/// <param name="BarFill">The capture bar's fill (0: hidden).</param>
/// <param name="Bar">The bar's colour slot.</param>
/// <param name="Pulse">Contested (b8b round 3, owner 2026-12-08) or one side taking the point (round 4, owner 2026-12-09): the whole marker (art, word, bar) pulses in opacity
/// (<see cref="PointHudRules.ContestPulse"/>) instead of a frame.</param>
public readonly record struct PointHudLook(string Word, PointSlot WordColour, bool Blink, PointRel Cloth, PointRel Keeper, float BarFill, PointSlot Bar, bool Pulse = false);

/// <summary>
/// The Seize Ground point HUD's rules (seize-point-hud-1208; owner decisions 2026-12-08 lead 50 items 17-18, lead 51 items 2, 4, 5; mockup v3). Engine-free.
/// <list type="bullet">
/// <item>The cloth shows who holds the point; the tab and the bar who is taking it (<see cref="Look"/>).</item>
/// <item>Being taken: the word in the taking side's colour (enemy taking: enemy colour, option A); no frame, the whole marker pulses in opacity as a contested one does (b8b round 4).</item>
/// <item>Contested: in the colour of whoever held the point, or was taking it first (a neutral point's progress side); no frame, the whole marker pulses in opacity (b8b round 3).</item>
/// <item>The bar: a neutral point's progress in the capturing side's colour; an owned point's lost hold (1 - progress) in the opposing side's colour; hidden at 0.4 % or less.</item>
/// </list>
/// </summary>
/// <summary>The held-colour overrides as a recolour of SM1's triangle art (batch 8): the art's gold takes <see cref="Ally"/> when <see cref="AllyOn"/>, its red <see cref="Enemy"/> when <see cref="EnemyOn"/>.</summary>
public readonly record struct HeldRecolour(bool AllyOn, uint Ally, bool EnemyOn, uint Enemy);

public static class PointHudRules
{
    /// <summary>
    /// The ORIGINAL corner row's recolour (batch 8, lead 51 review L5 follow-up): only the HUD editor's held-colour overrides ("Held: ours" on the gold, "Held: enemy" on the red); null when both are
    /// TEAM, so the row draws the movie's own colours exactly as before. The score panel never took the team colours' recolour, so neither does this.
    /// </summary>
    public static HeldRecolour? RowRecolour(PointHudSettings s)
    {
        uint ours = s.Override(PointSlot.HeldOurs), enemy = s.Override(PointSlot.HeldEnemy);
        return ours == 0 && enemy == 0 ? null : new HeldRecolour(ours != 0, ours, enemy != 0, enemy);
    }

    /// <summary>
    /// The contested and capturing pulse (b8b round 3, owner 2026-12-08, lead 52 items 20-22; round 4, item 23: a point one side is taking too; ours): one in-and-out every <see cref="ContestPulsePeriod"/> s, the period of the movie's capture flash loop
    /// (<c>DecoratorRules.FlashFrames</c> 30 at 30 fps, the enemy-capture blink), between full opacity and <see cref="ContestPulseFloor"/> (never gone).
    /// </summary>
    public const float ContestPulsePeriod = 1f, ContestPulseFloor = 0.35f;

    /// <summary>The contested marker's opacity factor <paramref name="seconds"/> into the HUD clock (already scaled by the blink speed): a cosine between 1 and <see cref="ContestPulseFloor"/>.</summary>
    public static float ContestPulse(double seconds) =>
        ContestPulseFloor + (1f - ContestPulseFloor) * (0.5f + 0.5f * (float)Math.Cos(2.0 * Math.PI * seconds / ContestPulsePeriod));

    /// <summary>
    /// The opacity shown for a piece of opacity <paramref name="base"/> at pulse factor <paramref name="pulse"/> (<see cref="ContestPulse"/>, 1 down to <see cref="ContestPulseFloor"/>): classic-ui-1210 M5
    /// re-review (owner ruling 2026-12-11, "never below 35 %"): from <paramref name="base"/> down to the floor itself, so the faintest shown is 35 % (a base at or under the floor stays put);
    /// <paramref name="old"/>: the product as before (<c>--old-point-pulse</c>).
    /// </summary>
    public static float PulseShown(float pulse, float @base, bool old = false)
    {
        if (old) return pulse * @base;
        if (@base <= ContestPulseFloor) return @base;
        float t = (pulse - ContestPulseFloor) / (1f - ContestPulseFloor);
        return ContestPulseFloor + (@base - ContestPulseFloor) * Math.Clamp(t, 0f, 1f);
    }

    /// <summary>
    /// A part drawn at <paramref name="share"/> of a piece's opacity <paramref name="alpha"/> (the capture bar's dark track 85 %, its rim 90 %), held at the pulse floor while the piece shows at least
    /// that much (classic-ui-1210 M5 recheck: at the pulse's low the track fell to 30 %); never above the piece; <paramref name="old"/>: the plain share (<c>--old-point-pulse</c>).
    /// </summary>
    public static float ShareFloored(float share, float alpha, bool old = false) => old ? share * alpha : MathF.Max(share * alpha, MathF.Min(alpha, ContestPulseFloor));

    /// <summary>
    /// classic-ui-1210 M5f (owner 2026-12-12: "Brighter red shaft", readable like the gold one): the factor on the enemy-held point effect's shaft colour (<c>mp_defend</c>'s key 72,14,7) that gives it
    /// the gold shaft's luminance (<c>mp_captured</c>'s 72,55,2; Rec. 709 weights: 54.8 against 25.8) at the ORIGINAL colours; ours. Under a team colour set see <see cref="RedShaftFactor"/>.
    /// </summary>
    public static readonly float RedShaftBoost = Luma(72, 55, 2) / Luma(72, 14, 7);

    /// <summary>The held shafts' colour keys in the install's data (8-bit): ours held (<c>mp_captured</c>) and enemy held (<c>mp_defend</c>).</summary>
    public static readonly (float R, float G, float B) GoldShaftKey = (72, 55, 2), RedShaftKey = (72, 14, 7);

    /// <summary>
    /// M5f review F1: the factor on the enemy-held shaft so that its drawn colour reaches the luminance of the own-held shaft's drawn colour, never under 1. A shaft's drawn colour is its key, or with
    /// a tint (the set's or the editor's held colour, RGBA as stored, null: none) the tint's hue at the key's brightest channel (the effects' recolour). At the ORIGINAL colours (no tints) this is
    /// <see cref="RedShaftBoost"/>, 2.12; where the set's enemy colour is already as bright as its ally colour it is 1.
    /// </summary>
    public static float RedShaftFactor(uint? oursTint, uint? enemyTint)
    {
        float own = Luma(Drawn(GoldShaftKey, oursTint)), enemy = Luma(Drawn(RedShaftKey, enemyTint));
        return enemy <= 0f ? 1f : MathF.Max(1f, own / enemy);
    }

    static (float R, float G, float B) Drawn((float R, float G, float B) key, uint? tint)
    {
        if (tint is not { } t) return key;
        float m = MathF.Max(key.R, MathF.Max(key.G, key.B));
        return (((t >> 24) & 0xFF) / 255f * m, ((t >> 16) & 0xFF) / 255f * m, ((t >> 8) & 0xFF) / 255f * m);
    }

    /// <summary>Rec. 709 luminance of an 8-bit colour.</summary>
    public static float Luma((float R, float G, float B) c) => Luma(c.R, c.G, c.B);

    /// <summary>
    /// classic-ui-1210 M5f (owner 2026-12-12: "Letters on triangles"; board 08 draws A, B, C just over the corner row's triangles): the letter's size and its baseline's height over the triangle's
    /// centre, as fractions of the row's box (<see cref="RowBox"/> at the row's scale; about 16 px and 14 px at 1600 x 900: the baseline just over the triangle's top, review nit; 0.5 first); ours.
    /// </summary>
    public const float RowLetterSize = 0.42f, RowLetterGap = 0.36f;

    /// <summary>
    /// classic-ui-1210 M5f (owner 2026-12-12: "slightly lower the chaos icons in the triangle capture point icons pinned"): how far the corner row's Chaos icon is moved down under NEW icons, in the
    /// score panel movie's pixels (HudText sprite 89: the Chaos frames place the star at y 11.05, the Marine emblem at 12.8, so the star now sits at the emblem's height: a few per cent of the icon); ours.
    /// </summary>
    public const float RowChaosDrop = 1.75f;

    /// <summary>Rec. 709 luminance of an 8-bit colour.</summary>
    public static float Luma(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;

    /// <summary>The bar is hidden at this fill or below (the decorator rule, <c>DecoratorRules</c> / README).</summary>
    public const float BarHidden = 0.004f;

    /// <summary>The NEW in-world standard's and word's opacity (owner 2026-12-08, lead 51 item 2: "a bit more opaque, its a touch too bold": 75 % and 80 %).</summary>
    public const float WorldMarkerAlpha = 0.75f, WorldWordAlpha = 0.8f;

    /// <summary>
    /// Near and far (plate 2 "Near / far"; ours, low confidence: the SM1 stills set no distance): up to <see cref="NearDistance"/> m the marker is full size; from <see cref="FarDistance"/> m on it is at
    /// <see cref="FarScale"/> size (plate 2's far standard: 76 of 108 px); linear between. Its opacity no longer falls with distance (<see cref="FarAlpha"/> 1; bug batch 10, owner 2026-12-09: "capture points
    /// waypoint isn't visible through cover", card "Always show through cover"; owner card 37: "Drop the far fade (Recommended)"): SM1's point decorator has <c>decorator_occlusion_distance</c> 1000
    /// (<c>domination_point_decorator</c>), read as seen through the level to 1000 m (an interpretation of the field name, medium confidence), while plate 2's far opacity (<see cref="OldFarAlpha"/> 60 %, on top of the NEW standard's 75 %) left a point beyond cover a faint ghost the wall showed through
    /// (45 % for the NEW art; the ORIGINAL triangle at 60 % and 70 % size all but vanished). <c>--old-point-fade</c> restores it.
    /// </summary>
    public const float NearDistance = 25f, FarDistance = 70f, FarAlpha = 1f, FarScale = 0.7f;

    /// <summary>Plate 2's far opacity until bug batch 10 (<c>--old-point-fade</c>).</summary>
    public const float OldFarAlpha = 0.6f;

    /// <summary>The in-world standard's art box (the 96-unit viewBox drawn this wide, virtual units at <see cref="PointHudSettings.StandardScale"/> 1): plate 1, B 124 px of 1125 (art 90 of 96 wide).</summary>
    public const float WorldBox = 124f;
    /// <summary>The edge pin's art box (plate 1: about 62 px of 1125) and the corner row's (about 40 px).</summary>
    public const float PinBox = 64f, RowBox = 42f;
    /// <summary>
    /// The word's size in the world and on a pin (font px, virtual units). classic-ui-1210 M5: 28 in the world, so the NEW standard's CAPTURE is about as wide as the standard (approved board
    /// 08-point-near: 78 px of word over an 82 px crossbar; with 44 it was 1.46 times the standard); <see cref="OldWorldWordSize"/> 44 (mockup v3 plate 1: about 34 px caps of 1125) before M5,
    /// and the ORIGINAL triangle's word still takes 0.62 of the old size.
    /// </summary>
    public const int WorldWordSize = 28, PinWordSize = 16, OldWorldWordSize = 44;
    /// <summary>The art's top (crossbar) and the cloth's lowest point in the 96-unit viewBox.</summary>
    public const float ArtTop = 7f, ArtBottom = 82f, ViewBox = 96f;

    static PointRel Opposite(PointRel r) => r switch { PointRel.Friendly => PointRel.Enemy, PointRel.Enemy => PointRel.Friendly, _ => PointRel.None };
    static PointSlot Held(PointRel r) => r switch { PointRel.Friendly => PointSlot.HeldOurs, PointRel.Enemy => PointSlot.HeldEnemy, _ => PointSlot.Neutral };
    static PointSlot Capture(PointRel r) => r switch { PointRel.Friendly => PointSlot.CaptureOurs, PointRel.Enemy => PointSlot.CaptureEnemy, _ => PointSlot.Neutral };

    /// <summary>The fill and worker of the capture bar: a neutral point's progress by its side; an owned point's lost hold by the owner's opponent.</summary>
    public static (float Fill, PointRel Worker) Bar(PointRel owner, PointRel side, float progress)
    {
        progress = Math.Clamp(float.IsFinite(progress) ? progress : 0f, 0f, 1f);
        bool neutral = owner == PointRel.None;
        float fill = neutral ? progress : 1f - progress;
        var worker = neutral ? side : Opposite(owner);
        return fill <= BarHidden || worker == PointRel.None ? (0f, PointRel.None) : (fill, worker);
    }

    /// <summary>The point's look this frame. <paramref name="working"/>: its progress moved just now (the HUD's reading of the movie's flash states).</summary>
    public static PointHudLook Look(PointRel owner, PointRel side, float progress, bool contested, bool working)
    {
        var (fill, worker) = Bar(owner, side, progress);
        string word = owner == PointRel.Friendly ? "DEFEND" : "CAPTURE";
        var bar = Capture(worker);
        if (contested)
        {
            // Keeps the colour of whoever held it or was taking it first: the owner, else the side of a neutral point's progress (none: white).
            var lead = owner != PointRel.None ? owner : side;
            var c = owner != PointRel.None ? Held(lead) : Capture(lead);
            return new PointHudLook(word, c, false, owner, worker, fill, bar, Pulse: true);   // b8b round 3 (owner 2026-12-08, lead 52 items 20-22): no box, a pulse
        }
        // b8b round 4 (owner 2026-12-09, lead 52 item 23): one side taking the point: no frame, no word blink; the whole marker pulses as a contested one does.
        if (working && worker != PointRel.None)
            return new PointHudLook(word, Capture(worker), false, owner, worker, fill, bar, Pulse: true);
        return new PointHudLook(word, owner == PointRel.Friendly ? PointSlot.HeldOurs : PointSlot.Neutral, false, owner, worker, fill, bar);
    }

    /// <summary>
    /// The ORIGINAL triangle's opacity factor this frame (b8b round 5, owner 2026-12-09, lead 52 item 23 applied to both icon sets; ours): while the look pulses (contested, or one side taking the point)
    /// the pulse <paramref name="pulseNow"/> replaces the movie's flash <paramref name="movieFlash"/>, in the world and on the edge pins, as the NEW standard does; otherwise the movie's flash as before.
    /// </summary>
    public static float MarkerOpacity(bool pulse, float pulseNow, float movieFlash) => pulse ? pulseNow : movieFlash;

    /// <summary>Near / far: the marker's opacity and size factor at <paramref name="distance"/> metres; <paramref name="oldFade"/> (<c>--old-point-fade</c>): the far opacity before bug batch 10.</summary>
    public static (float Alpha, float Scale) DistanceFade(float distance, bool oldFade = false)
    {
        float t = float.IsFinite(distance) ? Math.Clamp((distance - NearDistance) / (FarDistance - NearDistance), 0f, 1f) : 0f;
        float far = oldFade ? OldFarAlpha : FarAlpha;
        return (1f + (far - 1f) * t, 1f + (FarScale - 1f) * t);
    }

    /// <summary>
    /// Which art a mode setting draws with: <see cref="PointIconMode.Auto"/> and <see cref="PointIconMode.New"/> are NEW; under the faithful profile always ORIGINAL (lead 51 decision M2, 2026-12-08:
    /// neither the Options row, a stored value nor <c>--point-icons new</c> overrides it).
    /// </summary>
    public static bool UseNew(PointIconMode mode, bool faithful) => !faithful && mode != PointIconMode.Original;

    /// <summary>Whether a run's content profile is the faithful one (<c>--content faithful</c>: no added content), the gate of <see cref="UseNew"/>. Every caller passes the run's or match's content.</summary>
    public static bool Faithful(SmSim.ContentExtras content) => content == SmSim.ContentExtras.None;

    /// <summary>The Options row's note under the faithful profile, where the row is locked to ORIGINAL.</summary>
    public const string FaithfulNote = "Faithful content plays SM1's own triangles; NEW is not offered.";

    /// <summary>
    /// The NEW standard's layers in drawing order (the art's <c>draw-order.json</c>): the cloth (neutral, or the owner's base, cloth mask, trim mask, fold), the iron crossbar, the keeper tab of the side
    /// taking the point (fixed, then mask), the point's letter. Each entry: the layer name and the side whose colour tints it (None: drawn white). The bar is the HUD's own capture bar.
    /// Letters past E have no layer (null letter layer: the caller draws the font letter).
    /// </summary>
    public static IReadOnlyList<(string Layer, PointRel Tint, bool Keeper)> Layers(PointRel cloth, PointRel keeper, string letter)
    {
        // Review L3: built once per (cloth, keeper, letter) and kept (3 x 3 x 6 at most), so the draw allocates nothing.
        var key = (cloth, keeper, HasLetterLayer(letter) ? letter : "");
        lock (LayerCache)
        {
            if (LayerCache.TryGetValue(key, out var hit)) return hit;
            var list = new List<(string, PointRel, bool)>(9);
            if (cloth == PointRel.None) list.Add(("neutral-fixed", PointRel.None, false));
            else
            {
                string s = cloth == PointRel.Friendly ? "friendly" : "enemy";
                list.Add(($"{s}-base-fixed", PointRel.None, false)); list.Add(($"{s}-cloth-mask", cloth, false)); list.Add(($"{s}-trim-mask", cloth, false)); list.Add(($"{s}-fold-fixed", PointRel.None, false));
            }
            list.Add(("iron-fixed", PointRel.None, false));
            if (keeper != PointRel.None)
            {
                string k = keeper == PointRel.Friendly ? "friendly" : "enemy";
                list.Add(($"{k}-keeper-fixed", PointRel.None, true)); list.Add(($"{k}-keeper-mask", keeper, true));
            }
            if (key.Item3.Length > 0) list.Add(("id-" + key.Item3, PointRel.None, false));
            var built = list.ToArray();
            LayerCache[key] = built;
            return built;
        }
    }

    static readonly Dictionary<(PointRel, PointRel, string), (string Layer, PointRel Tint, bool Keeper)[]> LayerCache = new();

    /// <summary>Whether the art has an outlined letter layer for <paramref name="letter"/> (A to E).</summary>
    public static bool HasLetterLayer(string letter) => letter is "A" or "B" or "C" or "D" or "E";

    /// <summary>Every layer the art ships (the client loads these).</summary>
    public static readonly string[] AllLayers =
    [
        "neutral-fixed", "iron-fixed", "friendly-base-fixed", "friendly-cloth-mask", "friendly-trim-mask", "friendly-fold-fixed", "friendly-keeper-fixed", "friendly-keeper-mask",
        "enemy-base-fixed", "enemy-cloth-mask", "enemy-trim-mask", "enemy-fold-fixed", "enemy-keeper-fixed", "enemy-keeper-mask", "id-A", "id-B", "id-C", "id-D", "id-E",
    ];

    /// <summary>
    /// The wear's muted tint: the colour moved toward its own grey by <see cref="MutedAtFullWear"/> times <paramref name="wear"/> (owner 2026-12-08 "brighter ... pop just like the old ones": 6 %, was 18 %).
    /// RGB 0..1.
    /// </summary>
    public static (double R, double G, double B) Muted((double R, double G, double B) c, float wear)
    {
        double k = MutedAtFullWear * Math.Clamp(wear, 0f, 1f);
        double y = 0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B;
        return (c.R + (y - c.R) * k, c.G + (y - c.G) * k, c.B + (y - c.B) * k);
    }

    /// <summary>The wear's pull toward grey at full wear (ours, owner 2026-12-08: brighter).</summary>
    public const double MutedAtFullWear = 0.06;

    /// <summary>
    /// The NEW banners' tint lift (owner 2026-12-08: "make the color of all the capture point icons brighter. they should pop just like the old ones"): a coloured tint's saturation times
    /// <see cref="VividSaturation"/> and its value raised to at least <see cref="VividValue"/> (hue kept), so the team colours read like SM1's triangles (#FACC1F, #E6122C) over the dark cloth.
    /// Greys (saturation under 0.08) only get the value lift. RGB 0..1. Ours.
    /// </summary>
    public static (double R, double G, double B) Vivid((double R, double G, double B) c)
    {
        double max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
        if (max <= 1e-6) return (VividValue * 0.25, VividValue * 0.25, VividValue * 0.25);
        double sat = (max - min) / max;
        double v = Math.Max(max, Math.Min(1.0, max * 1.15));
        if (sat >= 0.08) v = Math.Max(v, VividValue);
        double s2 = sat < 0.08 ? sat : Math.Min(1.0, sat * VividSaturation);
        // Rebuild with the same hue: each channel's place between min and max kept.
        double Ch(double x) { double t = max - min < 1e-9 ? 1.0 : (x - min) / (max - min); return v * (1.0 - s2 * (1.0 - t)); }
        return (Ch(c.R), Ch(c.G), Ch(c.B));
    }

    public const double VividSaturation = 1.15, VividValue = 0.95;
}
