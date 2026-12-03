using System.IO;
using System.Linq;
using SmClient.Customizer.Model;
using Xunit;

namespace SmFormats.Tests;

/// <summary>crosshair-1201: the crosshair customizer's settings (defaults, ranges, saving, weapon types, greyed rows, share code, scope modes, drawn shapes). Engine-free.</summary>
public sealed class CrosshairSettingsTests
{
    [Fact]
    public void A_fresh_install_shows_the_original_crosshair_and_saves_nothing_new()
    {
        var o = GameOptions.Default;
        Assert.Equal(CrosshairStyle.Original, o.Crosshair.Main.Style);
        Assert.Null(o.CrosshairSaved);
        Assert.Null(o.Write()["crosshair"]);
        Assert.True(CrosshairOptions.Default.SameAsMain(CrosshairWeaponType.Pistols));
        var main = o.Crosshair.Main;
        Assert.Equal(CrosshairHitMarker.Original, main.HitMarker);
        Assert.Equal(CrosshairScoped.Hidden, main.Scoped);
        Assert.Equal(CrosshairTint.Red, main.Tint);
        Assert.False(main.FollowSpread);
        Assert.Empty(CrosshairGeometry.Build(main, 960, 540, 1f));   // Original: the HUD draws the game's own reticle
    }

    [Fact]
    public void Style_defaults_are_the_mockups_green_cross_10_2_4_1_dot_4_and_red_dot_5()
    {
        var cross = new CrosshairLook().WithStyle(CrosshairStyle.Cross);
        Assert.Equal((CrosshairLook.Green, 10, 2, 4, true, 1), (cross.Colour, cross.Size, cross.Thickness, cross.Gap, cross.Outline, cross.OutlineThickness));
        Assert.Equal(4, new CrosshairLook().WithStyle(CrosshairStyle.Dot).Size);
        var red = new CrosshairLook().WithStyle(CrosshairStyle.RedDot);
        Assert.Equal((CrosshairLook.RedDotRed, 5), (red.Colour, red.Size));
        Assert.Equal(10, new CrosshairLook().WithStyle(CrosshairStyle.Dot).WithStyle(CrosshairStyle.Cross).Size);   // an untouched look follows the style
        var mine = cross with { Size = 22 };
        Assert.Equal(22, mine.WithStyle(CrosshairStyle.Dot).Size);   // a changed look keeps its values
        var hit = cross with { HitMarker = CrosshairHitMarker.Off, Scoped = CrosshairScoped.OverScope };
        Assert.Equal((CrosshairHitMarker.Off, CrosshairScoped.OverScope), (hit.WithStyle(CrosshairStyle.Dot).HitMarker, hit.WithStyle(CrosshairStyle.Dot).Scoped));
    }

    [Fact]
    public void Values_are_clamped_to_the_mockups_ranges()
    {
        var wild = new CrosshairLook(CrosshairStyle.Cross, Opacity: 0f, Size: 99, Thickness: 0, Gap: -4, Rotation: 200, Top: 77, Bottom: -1, OutlineThickness: 9, OutlineOpacity: 4f,
            DotSize: 0, DotOpacity: float.NaN, HitSize: 333, Tint: (CrosshairTint)42, Scoped: (CrosshairScoped)9).Clamped();
        Assert.Equal(0.1f, wild.Opacity);
        Assert.Equal(40, wild.Size);
        Assert.Equal(1, wild.Thickness);
        Assert.Equal(0, wild.Gap);
        Assert.Equal(90, wild.Rotation);
        Assert.Equal((40, 0), (wild.Top, wild.Bottom));
        Assert.Equal(3, wild.OutlineThickness);
        Assert.Equal(1f, wild.OutlineOpacity);
        Assert.Equal(1, wild.DotSize);
        Assert.Equal(1f, wild.DotOpacity);
        Assert.Equal(200, wild.HitSize);
        Assert.Equal(CrosshairTint.Red, wild.Tint);
        Assert.Equal(CrosshairScoped.Hidden, wild.Scoped);
        Assert.Equal(50, (new CrosshairLook() with { HitSize = 12 }).Clamped().HitSize);
    }

    [Fact]
    public void Crosshair_settings_save_in_frontend_json_and_read_back()
    {
        string dir = Directory.CreateTempSubdirectory("sm-crosshair").FullName;
        try
        {
            var main = new CrosshairLook(CrosshairStyle.TStyle, 0x00E5FFFF, 0.85f, 14, 1, 3, 45, true, 4, 16, 9, 9, true, 2, 0xFFFFFFFF, 0.7f, true, null, 3, 0.9f, true,
                CrosshairTint.Custom, 0x11223344, CrosshairHitMarker.Colour, 0xFFE600FF, 150, CrosshairScoped.ScopeCentre);
            var xh = new CrosshairOptions(main, Heavies: new CrosshairLook(CrosshairStyle.RedDot, Size: 8));
            var s = FrontEndSettings.Default with { Options = GameOptions.Default.WithCrosshair(xh) };
            Assert.Null(s.Save(dir));
            var back = FrontEndSettings.Load(dir).Options.Crosshair;
            Assert.Equal(xh, back);
            Assert.Null(back.Pistols);
            Assert.Null(GameOptions.Default.WithCrosshair(CrosshairOptions.Default).CrosshairSaved);   // back at the defaults: nothing saved
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData("mp_sm_bolt_pistol", null, CrosshairWeaponType.Pistols)]
    [InlineData("mp_csm_plasma_pistol", null, CrosshairWeaponType.Pistols)]
    [InlineData("mp_sm_pistol_bolter", null, CrosshairWeaponType.Pistols)]          // True Grit: a bolter in the pistol slot
    [InlineData("mp_sm_pistol_bolter_gold", null, CrosshairWeaponType.Pistols)]
    [InlineData("mp_sm_bolter", null, CrosshairWeaponType.Rifles)]
    [InlineData("mp_sm_storm_bolter", null, CrosshairWeaponType.Rifles)]
    [InlineData("mp_sm_sniper_rifle", null, CrosshairWeaponType.Rifles)]
    [InlineData("mp_sm_plasma_gun", null, CrosshairWeaponType.Rifles)]
    [InlineData("mp_sm_melta_gun", null, CrosshairWeaponType.Rifles)]
    [InlineData("mp_sm_vengeance_launcher", "grenade_launcher", CrosshairWeaponType.Rifles)]
    [InlineData("mp_sm_heavy_bolter", null, CrosshairWeaponType.Heavies)]
    [InlineData("mp_sm_las_cannon", null, CrosshairWeaponType.Heavies)]
    [InlineData("mp_csm_plasma_cannon", null, CrosshairWeaponType.Heavies)]
    [InlineData("musou_sm_autocannon", null, CrosshairWeaponType.Heavies)]
    [InlineData("", null, CrosshairWeaponType.All)]
    [InlineData("mp_sm_chainsword", null, CrosshairWeaponType.All)]
    public void Weapons_map_to_the_owners_types(string wargear, string? uiType, CrosshairWeaponType expected) => Assert.Equal(expected, CrosshairWeapons.TypeOf(wargear, uiType));

    [Fact]
    public void Each_type_uses_the_main_crosshair_until_same_as_main_is_off()
    {
        var cross = new CrosshairLook().WithStyle(CrosshairStyle.Cross);
        var o = new CrosshairOptions(cross);
        Assert.Equal(cross, CrosshairWeapons.Hip(o, "mp_sm_bolt_pistol"));
        Assert.Equal(cross, CrosshairWeapons.Hip(o, "mp_sm_bolter"));
        o = o.WithSameAsMain(CrosshairWeaponType.Pistols, false);
        Assert.Equal(cross, o.Pistols);   // starts as a copy of the main one
        var dot = new CrosshairLook().WithStyle(CrosshairStyle.Dot);
        o = o.With(CrosshairWeaponType.Pistols, dot);
        Assert.Equal(dot, CrosshairWeapons.Hip(o, "mp_sm_bolt_pistol"));
        Assert.Equal(cross, CrosshairWeapons.Hip(o, "mp_sm_bolter"));
        Assert.Null(o.WithSameAsMain(CrosshairWeaponType.Pistols, true).Pistols);
        Assert.Same(o, o.WithSameAsMain(CrosshairWeaponType.All, false));
    }

    [Fact]
    public void The_lascannon_keeps_no_hip_crosshair_unless_heavies_has_its_own_custom_style()
    {
        var cross = new CrosshairLook().WithStyle(CrosshairStyle.Cross);
        Assert.Null(CrosshairWeapons.Hip(CrosshairOptions.Default, "mp_sm_las_cannon"));
        Assert.Null(CrosshairWeapons.Hip(new CrosshairOptions(cross), "mp_sm_las_cannon"));               // main custom, Heavies same as main: none
        Assert.Null(CrosshairWeapons.Hip(new CrosshairOptions(cross, Heavies: new CrosshairLook()), "mp_sm_las_cannon"));   // Heavies on Original: none (as before)
        var dot = new CrosshairLook().WithStyle(CrosshairStyle.Dot);
        Assert.Equal(dot, CrosshairWeapons.Hip(new CrosshairOptions(cross, Heavies: dot), "mp_sm_las_cannon"));
        Assert.Equal(cross, CrosshairWeapons.Scoped(new CrosshairOptions(cross), "mp_sm_las_cannon"));     // the scope follows the type's look
    }

    [Fact]
    public void Scope_modes_hide_the_scope_centre_only_for_scope_centre_and_never_for_original()
    {
        var cross = new CrosshairLook().WithStyle(CrosshairStyle.Cross);
        Assert.Equal((false, false), CrosshairScope.Mode(cross));                                            // HIDDEN, the default
        Assert.Equal((true, true), CrosshairScope.Mode(cross with { Scoped = CrosshairScoped.ScopeCentre }));
        Assert.Equal((false, true), CrosshairScope.Mode(cross with { Scoped = CrosshairScoped.OverScope }));
        Assert.Equal((false, false), CrosshairScope.Mode(new CrosshairLook(Scoped: CrosshairScoped.ScopeCentre)));   // Original: the scope as it is
    }

    [Fact]
    public void Rows_grey_by_style_as_in_the_mockups_table()
    {
        static bool[] Row(CrosshairLook l) => System.Enum.GetValues<CrosshairRow>().Select(r => CrosshairRows.Live(r, l, CrosshairWeaponType.All, true)).ToArray();
        string Live(CrosshairLook l) => string.Join(",", System.Enum.GetValues<CrosshairRow>().Where((_, i) => Row(l)[i]));
        // Mockup r2 sheet 01f, the switches off (per-arm, centre dot) and outline on.
        Assert.Equal("WeaponType,Style,Opacity,HitMarker,HitMarkerSize", Live(new CrosshairLook()));
        Assert.Equal("WeaponType,Style,Colour,Opacity,Size,Outline,OutlineThickness,OutlineColour,OutlineOpacity,EnemyTint,HitMarker,HitMarkerSize,WhileScoped", Live(CrosshairLook.DefaultsFor(CrosshairStyle.Dot)));
        Assert.Equal("WeaponType,Style,Colour,Opacity,Size,Thickness,Gap,Rotation,PerArm,Outline,OutlineThickness,OutlineColour,OutlineOpacity,CentreDot,FollowSpread,EnemyTint,HitMarker,HitMarkerSize,WhileScoped", Live(CrosshairLook.DefaultsFor(CrosshairStyle.Cross)));
        Assert.Equal(Live(CrosshairLook.DefaultsFor(CrosshairStyle.Cross)), Live(CrosshairLook.DefaultsFor(CrosshairStyle.TStyle)));
        Assert.Equal("WeaponType,Style,Colour,Opacity,Size,EnemyTint,HitMarker,HitMarkerSize,WhileScoped", Live(CrosshairLook.DefaultsFor(CrosshairStyle.RedDot)));
        // The switches: per-arm rests SIZE and wakes the arms (T-style has no top arm); centre dot wakes its rows; outline off rests its rows; hit marker off rests its size.
        var perArm = CrosshairLook.DefaultsFor(CrosshairStyle.Cross) with { PerArm = true, CentreDot = true, Outline = false };
        Assert.Contains("TopArm", Live(perArm)); Assert.False(CrosshairRows.Live(CrosshairRow.Size, perArm, CrosshairWeaponType.All, true)); Assert.Contains("DotOpacity", Live(perArm)); Assert.DoesNotContain("OutlineColour", Live(perArm));
        Assert.DoesNotContain("TopArm", Live(perArm with { Style = CrosshairStyle.TStyle })); Assert.Contains("BottomArm", Live(perArm with { Style = CrosshairStyle.TStyle }));
        Assert.DoesNotContain("HitMarkerSize", Live(new CrosshairLook(HitMarker: CrosshairHitMarker.Off)));
        // Weapon types: SAME AS MAIN is live on Pistols / Rifles / Heavies only; while it is on, the rows under it rest.
        var cross = CrosshairLook.DefaultsFor(CrosshairStyle.Cross);
        Assert.False(CrosshairRows.Live(CrosshairRow.SameAsMain, cross, CrosshairWeaponType.All, true));
        Assert.True(CrosshairRows.Live(CrosshairRow.SameAsMain, cross, CrosshairWeaponType.Rifles, true));
        Assert.False(CrosshairRows.Live(CrosshairRow.Style, cross, CrosshairWeaponType.Rifles, true));
        Assert.True(CrosshairRows.Live(CrosshairRow.Style, cross, CrosshairWeaponType.Rifles, false));
        Assert.True(CrosshairRows.Live(CrosshairRow.WeaponType, cross, CrosshairWeaponType.Heavies, true));
    }

    [Fact]
    public void Share_code_round_trips_every_value_of_the_main_crosshair()
    {
        var look = new CrosshairLook(CrosshairStyle.Cross, 0x78FF3CE6, 0.6f, 9, 3, 5, 45, true, 0, 12, 0, 12, true, 3, 0xFF00E6FF, 0.5f, true, 0xFF2418FF, 7, 0.4f, true,
            CrosshairTint.Custom, 0x10203040, CrosshairHitMarker.Colour, 0x00E5FF80, 170, CrosshairScoped.OverScope);
        string code = CrosshairShareCode.Encode(look);
        Assert.StartsWith("SMXH-1-", code);
        Assert.True(CrosshairShareCode.TryDecode(code, out var back, out var error));
        Assert.Null(error);
        Assert.Equal(look, back);
        Assert.True(CrosshairShareCode.TryDecode("  " + code.ToLowerInvariant()[..7] + code[7..] + " ", out var spaced, out _));   // spaces and the prefix's case do not matter
        Assert.Equal(look, spaced);
        Assert.True(CrosshairShareCode.TryDecode(CrosshairShareCode.Encode(new CrosshairLook()), out var original, out _));
        Assert.Equal(new CrosshairLook(), original);
        Assert.True(CrosshairShareCode.TryDecode(CrosshairShareCode.Encode(look with { DotColour = null }), out var asLines, out _));
        Assert.Null(asLines!.DotColour);
    }

    [Fact]
    public void A_bad_or_newer_share_code_is_refused_with_its_reason()
    {
        string code = CrosshairShareCode.Encode(new CrosshairLook().WithStyle(CrosshairStyle.Cross));
        Assert.False(CrosshairShareCode.TryDecode("hello", out var look, out var why)); Assert.Null(look); Assert.Equal(CrosshairShareCode.NotACode, why);
        Assert.False(CrosshairShareCode.TryDecode(null, out _, out why)); Assert.Equal(CrosshairShareCode.NotACode, why);
        Assert.False(CrosshairShareCode.TryDecode("SMXH-2-" + code[7..], out _, out why)); Assert.Equal(CrosshairShareCode.Newer, why);
        char flip = code[12] == 'A' ? 'B' : 'A';
        Assert.False(CrosshairShareCode.TryDecode(code[..12] + flip + code[13..], out _, out why)); Assert.Equal(CrosshairShareCode.Damaged, why);
        Assert.False(CrosshairShareCode.TryDecode(code[..^4], out _, out why)); Assert.Equal(CrosshairShareCode.Damaged, why);
        Assert.False(CrosshairShareCode.TryDecode("SMXH-1-!!!!", out _, out why)); Assert.Equal(CrosshairShareCode.Damaged, why);
    }

    [Fact]
    public void Cross_shapes_sit_on_whole_pixels_symmetric_and_scale_with_the_window_height()
    {
        var cross = CrosshairLook.DefaultsFor(CrosshairStyle.Cross) with { Outline = false };   // 10 / 2 / 4
        var p = CrosshairGeometry.Build(cross, 960f, 540f, 1f);
        Assert.Equal(4, p.Count);
        Assert.All(p, x => { Assert.Equal(CrosshairPrimKind.Rect, x.Kind); Assert.Equal(x.A, System.MathF.Round(x.A)); Assert.Equal(x.B, System.MathF.Round(x.B)); });
        var right = p.Single(x => x.A > 960f); var left = p.Single(x => x.A + x.C < 960f);
        Assert.Equal((10f, 2f), (right.C, right.D));
        Assert.Equal(right.A - 960f, 960f - (left.A + left.C));   // the gaps on both sides are equal
        Assert.Equal(1f + 4f, right.A - 960f);                     // half the thickness, then the gap
        var big = CrosshairGeometry.Build(cross, 1280f, 720f, 1440f / 1080f);   // 1440p: a third bigger, still whole pixels
        Assert.Equal((13f, 3f), (big.Max(x => x.C), big.Min(x => System.MathF.Min(x.C, x.D))));
        Assert.All(big, x => Assert.Equal(x.A, System.MathF.Round(x.A * 2f) / 2f));
        var odd = CrosshairGeometry.Build(cross with { Thickness = 3 }, 960f, 540f, 1f);
        Assert.All(odd, x => Assert.Equal(x.A, System.MathF.Round(x.A)));   // an odd thickness centred on a pixel's centre still has whole-pixel edges
    }

    [Fact]
    public void T_style_has_no_top_arm_per_arm_lengths_apply_and_spread_opens_only_lines()
    {
        var cross = CrosshairLook.DefaultsFor(CrosshairStyle.Cross) with { Outline = false };
        Assert.Equal(3, CrosshairGeometry.Build(cross with { Style = CrosshairStyle.TStyle }, 960, 540, 1f).Count);
        Assert.DoesNotContain(CrosshairGeometry.Build(cross with { Style = CrosshairStyle.TStyle }, 960, 540, 1f), x => x.B + x.D <= 540f - 1f);
        var chevron = cross with { PerArm = true, Top = 0, Left = 0, Bottom = 12, Right = 12, Gap = 0 };
        Assert.Equal(2, CrosshairGeometry.Build(chevron, 960, 540, 1f).Count);
        var closed = CrosshairGeometry.Build(cross with { FollowSpread = true }, 960, 540, 1f);
        var open = CrosshairGeometry.Build(cross with { FollowSpread = true }, 960, 540, 1f, spreadUnits: 6f);
        Assert.Equal(6f, open.Max(x => x.A) - closed.Max(x => x.A));
        Assert.Equal(CrosshairGeometry.Build(cross, 960, 540, 1f), CrosshairGeometry.Build(cross, 960, 540, 1f, spreadUnits: 6f));   // off: the spread changes nothing
        var dot = CrosshairLook.DefaultsFor(CrosshairStyle.Dot) with { FollowSpread = true };
        Assert.Equal(CrosshairGeometry.Build(dot, 960, 540, 1f), CrosshairGeometry.Build(dot, 960, 540, 1f, spreadUnits: 30f));   // the Dot never moves
        Assert.Equal(CrosshairPrimKind.Poly, CrosshairGeometry.Build(cross with { Rotation = 45 }, 960, 540, 1f)[0].Kind);
        Assert.All(CrosshairGeometry.Build(cross with { Rotation = 90 }, 960, 540, 1f), x => Assert.Equal(CrosshairPrimKind.Rect, x.Kind));
    }

    [Fact]
    public void Enemy_tint_colours_the_lines_and_dot_but_not_the_outline_and_off_changes_nothing()
    {
        var cross = CrosshairLook.DefaultsFor(CrosshairStyle.Cross) with { CentreDot = true };
        var tinted = CrosshairGeometry.Build(cross, 960, 540, 1f, enemy: true);
        Assert.Contains(tinted, x => x.Colour == CrosshairLook.TintRed);
        Assert.Contains(tinted, x => x.Colour == ColourValue.Black);   // outline stays
        Assert.DoesNotContain(tinted, x => x.Colour == CrosshairLook.Green);
        var off = cross with { Tint = CrosshairTint.Off };
        Assert.Equal(CrosshairGeometry.Build(off, 960, 540, 1f), CrosshairGeometry.Build(off, 960, 540, 1f, enemy: true));
        var half = CrosshairGeometry.Build(cross with { Opacity = 0.5f, Outline = false }, 960, 540, 1f);
        Assert.All(half, x => Assert.Equal(128, ColourValue.A(x.Colour)));
    }
}
