using System;
using System.Collections.Generic;
using System.Text.Json.Nodes;
using SmContent;

namespace SmClient.Customizer.Model;

/// <summary>crosshair-1201: the crosshair's styles. <see cref="Original"/> is the game's own reticle (the default: a fresh install looks as before); <see cref="TStyle"/> is the Cross without its top arm; <see cref="RedDot"/> a dot with a glow and no ring.</summary>
public enum CrosshairStyle { Original, Dot, Cross, TStyle, RedDot }

/// <summary>The weapon types that can have their own crosshair (owner, mockup r1 answers: melee dropped). <see cref="All"/> is the main crosshair.</summary>
public enum CrosshairWeaponType { All, Pistols, Rifles, Heavies }

/// <summary>What a custom crosshair does while the Stalker or Lascannon scope is up: hidden (the default), drawn in the scope's centre in place of the scope's own centre, or drawn over the whole scope.</summary>
public enum CrosshairScoped { Hidden, ScopeCentre, OverScope }

/// <summary>The colour a custom crosshair turns with an enemy under it.</summary>
public enum CrosshairTint { Off, Red, Orange, Yellow, Magenta, Cyan, Custom }

/// <summary>The hit marker: the game's own (<see cref="Original"/>), four ticks in a colour of the player's, or none.</summary>
public enum CrosshairHitMarker { Original, Colour, Off }

/// <summary>
/// crosshair-1201 (owner decisions 2026-12-01, mockup r2 approved; ours, client only: no simulation, network or config-hash meaning): one crosshair's look. Lengths are pixels at 1080p, scaled by the window's height
/// (the HUD scale and the FOV reticle scale do not apply). Colours are <c>0xRRGGBBAA</c> (<see cref="ColourValue"/>). <see cref="DotColour"/> null is "AS LINES". The defaults are the mockup's: the Original style
/// (so nothing changes until the player picks a style), with a green Cross 10 / 2 / 4, outline 1 ready for when a custom style is picked.
/// </summary>
public sealed record CrosshairLook(
    CrosshairStyle Style = CrosshairStyle.Original,
    uint Colour = CrosshairLook.Green, float Opacity = 1f,
    int Size = 10, int Thickness = 2, int Gap = 4, int Rotation = 0,
    bool PerArm = false, int Top = 10, int Bottom = 10, int Left = 10, int Right = 10,
    bool Outline = true, int OutlineThickness = 1, uint OutlineColour = ColourValue.Black, float OutlineOpacity = 1f,
    bool CentreDot = false, uint? DotColour = null, int DotSize = 2, float DotOpacity = 1f,
    bool FollowSpread = false,
    CrosshairTint Tint = CrosshairTint.Red, uint TintColour = CrosshairLook.TintRed,
    CrosshairHitMarker HitMarker = CrosshairHitMarker.Original, uint HitColour = ColourValue.White, int HitSize = 100,
    CrosshairScoped Scoped = CrosshairScoped.Hidden)
{
    public const uint Green = 0x00FF00FF, RedDotRed = 0xFF2418FF, TintRed = 0xFF2418FF;

    // Ranges (mockup report, accepted by the lead): size 1-40, thickness 1-10, gap 0-30, outline 1-3, opacity 10-100 %, rotation 0-90 degrees, arms 0-40, dot 1-10, hit marker 50-200 %.
    public const int MinSize = 1, MaxSize = 40, MinThickness = 1, MaxThickness = 10, MinGap = 0, MaxGap = 30, MaxRotation = 90, MinArm = 0, MaxArm = 40,
        MinOutline = 1, MaxOutline = 3, MinDot = 1, MaxDot = 10, MinHitSize = 50, MaxHitSize = 200, HitSizeStep = 10;
    public const float MinOpacity = 0.1f, OpacityStep = 0.05f;

    /// <summary>The look a style starts from (mockup r2 sheet 04): Original and Cross the green Cross 10 / 2 / 4 with a 1 outline; Dot green 4; T-style as Cross; Red dot red 5 with its glow.</summary>
    public static CrosshairLook DefaultsFor(CrosshairStyle style) => style switch
    {
        CrosshairStyle.Dot => new CrosshairLook(CrosshairStyle.Dot, Size: 4),
        CrosshairStyle.RedDot => new CrosshairLook(CrosshairStyle.RedDot, Colour: RedDotRed, Size: 5),
        _ => new CrosshairLook(style),
    };

    /// <summary>
    /// The look after the STYLE row moved to <paramref name="style"/>: a look still at its old style's defaults takes the new style's (so Dot starts at 4 and Red dot red); one the player changed keeps
    /// its values under the new style.
    /// </summary>
    public CrosshairLook WithStyle(CrosshairStyle style)
    {
        if (style == Style) return this;
        var d = new CrosshairLook();
        // The rows every style shares (enemy tint, hit marker, while scoped) are left out of the comparison and carry over either way.
        bool untouched = this with { Tint = d.Tint, TintColour = d.TintColour, HitMarker = d.HitMarker, HitColour = d.HitColour, HitSize = d.HitSize, Scoped = d.Scoped } == DefaultsFor(Style);
        var next = untouched ? DefaultsFor(style) : this with { Style = style };
        return next with { Tint = Tint, TintColour = TintColour, HitMarker = HitMarker, HitColour = HitColour, HitSize = HitSize, Scoped = Scoped };
    }

    /// <summary>The look with every value in its range (a damaged file, a hand edit, a pasted code).</summary>
    public CrosshairLook Clamped() => this with
    {
        Style = Enum.IsDefined(Style) ? Style : CrosshairStyle.Original,
        Opacity = Pct(Opacity), Size = Math.Clamp(Size, MinSize, MaxSize), Thickness = Math.Clamp(Thickness, MinThickness, MaxThickness), Gap = Math.Clamp(Gap, MinGap, MaxGap),
        Rotation = Math.Clamp(Rotation, 0, MaxRotation),
        Top = Math.Clamp(Top, MinArm, MaxArm), Bottom = Math.Clamp(Bottom, MinArm, MaxArm), Left = Math.Clamp(Left, MinArm, MaxArm), Right = Math.Clamp(Right, MinArm, MaxArm),
        OutlineThickness = Math.Clamp(OutlineThickness, MinOutline, MaxOutline), OutlineOpacity = Pct(OutlineOpacity),
        DotSize = Math.Clamp(DotSize, MinDot, MaxDot), DotOpacity = Pct(DotOpacity),
        Tint = Enum.IsDefined(Tint) ? Tint : CrosshairTint.Red,
        HitMarker = Enum.IsDefined(HitMarker) ? HitMarker : CrosshairHitMarker.Original,
        HitSize = Math.Clamp((int)MathF.Round(HitSize / (float)HitSizeStep) * HitSizeStep, MinHitSize, MaxHitSize),
        Scoped = Enum.IsDefined(Scoped) ? Scoped : CrosshairScoped.Hidden,
    };

    static float Pct(float v) => GameOptions.Snap(v, MinOpacity, 1f, OpacityStep, 1f);

    /// <summary>Whether the look draws one of our styles (not the game's own reticle).</summary>
    public bool Custom => Style != CrosshairStyle.Original;

    /// <summary>The tint's colour (null: Off).</summary>
    public uint? TintValue => Tint switch
    {
        CrosshairTint.Off => null, CrosshairTint.Red => TintRed, CrosshairTint.Orange => 0xFF8A00FF, CrosshairTint.Yellow => 0xFFE600FF, CrosshairTint.Magenta => 0xFF00E6FF, CrosshairTint.Cyan => 0x00E5FFFF,
        _ => TintColour,
    };

    // ---- frontend.json ----

    public JsonObject Write() => new()
    {
        ["style"] = Style.ToString(), ["colour"] = Hex(Colour), ["opacity"] = Math.Round(Opacity, 3),
        ["size"] = Size, ["thickness"] = Thickness, ["gap"] = Gap, ["rotation"] = Rotation,
        ["perArm"] = PerArm, ["top"] = Top, ["bottom"] = Bottom, ["left"] = Left, ["right"] = Right,
        ["outline"] = Outline, ["outlineThickness"] = OutlineThickness, ["outlineColour"] = Hex(OutlineColour), ["outlineOpacity"] = Math.Round(OutlineOpacity, 3),
        ["centreDot"] = CentreDot, ["dotColour"] = DotColour is { } d ? Hex(d) : "lines", ["dotSize"] = DotSize, ["dotOpacity"] = Math.Round(DotOpacity, 3),
        ["followSpread"] = FollowSpread, ["tint"] = Tint.ToString(), ["tintColour"] = Hex(TintColour),
        ["hitMarker"] = HitMarker.ToString(), ["hitColour"] = Hex(HitColour), ["hitSize"] = HitSize, ["scoped"] = Scoped.ToString(),
    };

    static string Hex(uint c) => ColourValue.Hex(c)[1..];

    /// <summary>Reads <see cref="Write"/>'s object; a missing or wrong value is its default.</summary>
    public static CrosshairLook Read(JsonNode? node)
    {
        var d = new CrosshairLook();
        if (node is not JsonObject o) return d;
        float F(string n, float fb) => o[n] is JsonValue v && v.TryGetValue<double>(out var x) && double.IsFinite(x) ? (float)x : fb;
        int I(string n, int fb) => o[n] is JsonValue v && v.TryGetValue<int>(out var x) ? x : fb;
        bool B(string n, bool fb) => o[n] is JsonValue v && v.TryGetValue<bool>(out var x) ? x : fb;
        uint C(string n, uint fb) => o[n] is JsonValue v && v.TryGetValue<string>(out var s) && ColourValue.TryParseHex(s, out var c) ? c : fb;
        T E<T>(string n, T fb) where T : struct, Enum => o[n] is JsonValue v && v.TryGetValue<string>(out var s) && Enum.TryParse<T>(s, true, out var e) && Enum.IsDefined(e) ? e : fb;
        uint? dot = o["dotColour"] is JsonValue dv && dv.TryGetValue<string>(out var ds) && ColourValue.TryParseHex(ds, out var dc) ? dc : null;
        return new CrosshairLook(E("style", d.Style), C("colour", d.Colour), F("opacity", d.Opacity), I("size", d.Size), I("thickness", d.Thickness), I("gap", d.Gap), I("rotation", d.Rotation),
            B("perArm", d.PerArm), I("top", d.Top), I("bottom", d.Bottom), I("left", d.Left), I("right", d.Right),
            B("outline", d.Outline), I("outlineThickness", d.OutlineThickness), C("outlineColour", d.OutlineColour), F("outlineOpacity", d.OutlineOpacity),
            B("centreDot", d.CentreDot), dot, I("dotSize", d.DotSize), F("dotOpacity", d.DotOpacity), B("followSpread", d.FollowSpread),
            E("tint", d.Tint), C("tintColour", d.TintColour), E("hitMarker", d.HitMarker), C("hitColour", d.HitColour), I("hitSize", d.HitSize), E("scoped", d.Scoped)).Clamped();
    }
}

/// <summary>
/// crosshair-1201: the crosshair settings of the Options menu's CROSSHAIR tab: the main crosshair and, for each weapon type, either "same as main" (null) or a look of its own. Saved in <c>frontend.json</c> under
/// <c>"options"</c> / <c>"crosshair"</c> (absent while everything is at its default). Engine-free.
/// </summary>
public sealed record CrosshairOptions(CrosshairLook Main, CrosshairLook? Pistols = null, CrosshairLook? Rifles = null, CrosshairLook? Heavies = null)
{
    public static CrosshairOptions Default { get; } = new(new CrosshairLook());

    /// <summary>The look a weapon type uses (its own, or the main one when it is "same as main").</summary>
    public CrosshairLook For(CrosshairWeaponType type) => Own(type) ?? Main;

    /// <summary>A type's own look, or null when it uses the main one (always null for <see cref="CrosshairWeaponType.All"/>, which is the main one).</summary>
    public CrosshairLook? Own(CrosshairWeaponType type) => type switch { CrosshairWeaponType.Pistols => Pistols, CrosshairWeaponType.Rifles => Rifles, CrosshairWeaponType.Heavies => Heavies, _ => null };

    public bool SameAsMain(CrosshairWeaponType type) => type == CrosshairWeaponType.All || Own(type) is null;

    /// <summary>The options with <paramref name="type"/>'s look replaced (the main one for <see cref="CrosshairWeaponType.All"/>).</summary>
    public CrosshairOptions With(CrosshairWeaponType type, CrosshairLook look) => type switch
    {
        CrosshairWeaponType.Pistols => this with { Pistols = look }, CrosshairWeaponType.Rifles => this with { Rifles = look }, CrosshairWeaponType.Heavies => this with { Heavies = look },
        _ => this with { Main = look },
    };

    /// <summary>"Same as main" switched: on drops the type's own look; off gives it a copy of the main one to edit.</summary>
    public CrosshairOptions WithSameAsMain(CrosshairWeaponType type, bool same) => type == CrosshairWeaponType.All ? this : type switch
    {
        CrosshairWeaponType.Pistols => this with { Pistols = same ? null : Pistols ?? Main },
        CrosshairWeaponType.Rifles => this with { Rifles = same ? null : Rifles ?? Main },
        _ => this with { Heavies = same ? null : Heavies ?? Main },
    };

    public CrosshairOptions Clamped() => new(Main.Clamped(), Pistols?.Clamped(), Rifles?.Clamped(), Heavies?.Clamped());

    public JsonObject Write()
    {
        var o = new JsonObject { ["main"] = Main.Write() };
        if (Pistols is { } p) o["pistols"] = p.Write();
        if (Rifles is { } r) o["rifles"] = r.Write();
        if (Heavies is { } h) o["heavies"] = h.Write();
        return o;
    }

    public static CrosshairOptions Read(JsonNode? node)
    {
        if (node is not JsonObject o) return Default;
        CrosshairLook? Opt(string n) => o[n] is JsonObject x ? CrosshairLook.Read(x) : null;
        return new CrosshairOptions(CrosshairLook.Read(o["main"]), Opt("pistols"), Opt("rifles"), Opt("heavies"));
    }
}

/// <summary>crosshair-1201: which weapon type a weapon is (owner, mockup r1 answers) and which crosshair it shows. Engine-free.</summary>
public static class CrosshairWeapons
{
    /// <summary>
    /// The type of the weapon in hand by its wargear file and <c>ui_data/weapon_type</c> (the name decides when the type is missing): Pistols are the bolt pistol, the plasma pistol and the True Grit bolter
    /// (a bolter in the pistol slot); Rifles the bolter, storm bolter, Stalker, plasma gun, melta and launcher; Heavies the heavy bolter, lascannon, plasma cannon and autocannon (and the Chaos twins of each).
    /// <see cref="CrosshairWeaponType.All"/> (the main crosshair) for no weapon or one the list does not name.
    /// </summary>
    public static CrosshairWeaponType TypeOf(string? wargear, string? weaponType = null)
    {
        if (string.IsNullOrEmpty(wargear)) return CrosshairWeaponType.All;
        if (SmSim.Loadouts.IsPistolBolterName(wargear)) return CrosshairWeaponType.Pistols;
        if (wargear.Contains("autocannon", StringComparison.OrdinalIgnoreCase)) return CrosshairWeaponType.Heavies;
        string type = (weaponType is { Length: > 0 } ? weaponType : HudRules.TypeFromName(wargear)).ToLowerInvariant();
        return type switch
        {
            "bolt_pistol" or "plasma_pistol" => CrosshairWeaponType.Pistols,
            "bolter" or "storm_bolter" or "stalker" or "sniper_rifle" or "plasma_gun" or "melta" or "grenade_launcher" => CrosshairWeaponType.Rifles,
            "heavy_bolter" or "laz_cannon" or "lascannon" or "plasma_cannon" or "autocannon" => CrosshairWeaponType.Heavies,
            _ => CrosshairWeaponType.All,
        };
    }

    /// <summary>
    /// The crosshair shown at the hip for the weapon in hand (null: none). The Lascannon keeps no hip crosshair (owner, 2026-10-29) unless Heavies has a custom style of its own (owner, mockup r1 answers);
    /// everything else shows its type's look (the main one when the type is "same as main"), the Original style included (the game's own reticle).
    /// </summary>
    public static CrosshairLook? Hip(CrosshairOptions options, string? wargear, string? weaponType = null)
    {
        if (ScopeArt.KindOf(wargear) == ScopeKind.Lascannon) return options.Heavies is { Custom: true } heavy ? heavy : null;
        return options.For(TypeOf(wargear, weaponType));
    }

    /// <summary>The look used while scoped (the type's look; the Lascannon's hip rule does not apply to its scope).</summary>
    public static CrosshairLook Scoped(CrosshairOptions options, string? wargear, string? weaponType = null) => options.For(TypeOf(wargear, weaponType));
}

/// <summary>crosshair-1201: what the scope shows for a crosshair look (mockup r1 image 04; the lead's scope-centre definitions). Engine-free.</summary>
public static class CrosshairScope
{
    /// <summary>
    /// For a scoped look: whether the scope's own centre is left out (SCOPE CENTRE: the Stalker's white ring-dot and spread ticks, keeping its inner circle; the Lascannon's white centre diamond, keeping
    /// its four ticks) and whether the custom crosshair is drawn (SCOPE CENTRE and OVER SCOPE). The Original style, and HIDDEN, show the scope as it is and no crosshair.
    /// </summary>
    public static (bool HideScopeCentre, bool DrawCustom) Mode(CrosshairLook look)
    {
        if (!look.Custom) return (false, false);
        return look.Scoped switch { CrosshairScoped.ScopeCentre => (true, true), CrosshairScoped.OverScope => (false, true), _ => (false, false) };
    }
}

/// <summary>The rows of the CROSSHAIR tab, in their order on the page (mockup r2, rows 1 to 27).</summary>
public enum CrosshairRow
{
    WeaponType, SameAsMain, Style, Colour, Opacity, Size, Thickness, Gap, Rotation, PerArm, TopArm, BottomArm, LeftArm, RightArm,
    Outline, OutlineThickness, OutlineColour, OutlineOpacity, CentreDot, DotColour, DotSize, DotOpacity, FollowSpread, EnemyTint, HitMarker, HitMarkerSize, WhileScoped,
}

/// <summary>
/// crosshair-1201: which rows are live (mockup r2 sheet 01f, "crosshair rows by style"): a row that does nothing for the chosen style stays in place, greyed and not focusable; a row that needs a switch is
/// live only while the switch is on. Engine-free (the tab and the tests read it).
/// </summary>
public static class CrosshairRows
{
    public static bool Live(CrosshairRow row, CrosshairLook look, CrosshairWeaponType type, bool sameAsMain)
    {
        if (row == CrosshairRow.WeaponType) return true;
        if (row == CrosshairRow.SameAsMain) return type != CrosshairWeaponType.All;
        if (type != CrosshairWeaponType.All && sameAsMain) return false;   // the type shows the main crosshair: its rows rest until SAME AS MAIN is off
        var s = look.Style;
        bool lines = s is CrosshairStyle.Cross or CrosshairStyle.TStyle, outlined = lines || s == CrosshairStyle.Dot;
        return row switch
        {
            CrosshairRow.Style or CrosshairRow.Opacity or CrosshairRow.HitMarker => true,
            CrosshairRow.HitMarkerSize => look.HitMarker != CrosshairHitMarker.Off,
            CrosshairRow.Colour or CrosshairRow.EnemyTint or CrosshairRow.WhileScoped => look.Custom,
            CrosshairRow.Size => s is CrosshairStyle.Dot or CrosshairStyle.RedDot || (lines && !look.PerArm),
            CrosshairRow.Thickness or CrosshairRow.Gap or CrosshairRow.Rotation or CrosshairRow.PerArm or CrosshairRow.CentreDot or CrosshairRow.FollowSpread => lines,
            CrosshairRow.TopArm => s == CrosshairStyle.Cross && look.PerArm,
            CrosshairRow.BottomArm or CrosshairRow.LeftArm or CrosshairRow.RightArm => lines && look.PerArm,
            CrosshairRow.Outline => outlined,
            CrosshairRow.OutlineThickness or CrosshairRow.OutlineColour or CrosshairRow.OutlineOpacity => outlined && look.Outline,
            CrosshairRow.DotColour or CrosshairRow.DotSize or CrosshairRow.DotOpacity => lines && look.CentreDot,
            _ => false,
        };
    }
}
