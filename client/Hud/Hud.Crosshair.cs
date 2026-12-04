using System;
using Godot;
using SmClient.Customizer.Model;
using SmContent;

namespace SmClient;

// crosshair-1201 (owner decisions 2026-12-01, mockup r2 approved; ours, client only): the crosshair customizer in the HUD. The Options' CROSSHAIR tab (LiveOptions.Current.Crosshair) picks, per weapon type,
// the game's own reticle (Original: only its opacity changes) or one of our styles (Dot, Cross, T-style, Red dot), drawn here in window pixels (crisp: CrosshairGeometry puts every edge on a whole pixel), with
// the enemy-under-crosshair tint, the hit marker's colour and size, and what shows while scoped. The plasma weapons' charge and heat arcs and the heavy bolter's brace clip still draw with our styles.
// Defaults: Original everywhere, so a fresh install draws exactly what it drew before. --crosshair-demo cycles the styles (screenshot aid).
public sealed partial class Hud
{
    /// <summary><c>--crosshair-demo [seconds]</c> (test aid): the main crosshair cycles Original, Dot, Cross, T-style, Red dot (each at its defaults) every few seconds (default 2).</summary>
    static readonly double CrosshairDemo = ReadCrosshairDemo();

    static double ReadCrosshairDemo()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--crosshair-demo");
        if (i < 0) return 0;
        return i + 1 < args.Length && double.TryParse(args[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) && s > 0.2 ? s : 2.0;
    }

    /// <summary><c>--crosshair &lt;share code&gt;</c> (test aid): the main crosshair from a share code instead of the saved one (bots and scripted captures, which read no saved options).</summary>
    static readonly CrosshairLook? CrosshairArg = ReadCrosshairArg();

    static CrosshairLook? ReadCrosshairArg()
    {
        var args = OS.GetCmdlineUserArgs();
        int i = Array.IndexOf(args, "--crosshair");
        if (i < 0 || i + 1 >= args.Length) return null;
        if (CrosshairShareCode.TryDecode(args[i + 1], out var look, out var why)) return look;
        GD.PrintErr("--crosshair: " + why);
        return null;
    }

    /// <summary>The crosshair options this frame: the saved ones (or <c>--crosshair</c>'s), or the demo's cycle.</summary>
    CrosshairOptions CrosshairSettingsNow()
    {
        var saved = CrosshairArg is { } arg ? new CrosshairOptions(arg) : LiveOptions.Current.Crosshair;
        if (CrosshairDemo <= 0) return saved;
        var styles = Enum.GetValues<CrosshairStyle>();
        var style = styles[(int)(_time / CrosshairDemo) % styles.Length];
        return new CrosshairOptions(CrosshairLook.DefaultsFor(style) with { Scoped = CrosshairScoped.ScopeCentre, HitMarker = saved.Main.HitMarker });
    }

    /// <summary>Whether the scope of <paramref name="wargear"/> leaves its own centre out this frame (WHILE SCOPED: SCOPE CENTRE with a custom style; the networked view tells the scope overlay).</summary>
    public bool ScopeCentreHidden(string? wargear) => CrosshairScope.Mode(CrosshairWeapons.Scoped(CrosshairSettingsNow(), wargear, wargear is { Length: > 0 } ? _art?.Art?.WeaponType(wargear) : null)).HideScopeCentre;

    /// <summary>The weapon in hand's <c>ui_data/weapon_type</c> (null when the art is not read).</summary>
    string? WeaponTypeNow => Data.HasWeapon ? _art?.Art?.WeaponType(Data.WeaponWargear) : null;

    /// <summary>The opacity the game's own reticle is drawn at (the Original style's one row; 1 elsewhere).</summary>
    float _reticleAlpha = 1f;

    /// <summary>
    /// The crosshair at the screen centre (from <see cref="DrawCentre"/>): our style for the weapon's type, or the game's reticle (<paramref name="original"/>) at the Original style's opacity; while scoped, our
    /// style only where WHILE SCOPED asks for it (the scope keeps its own reticle otherwise).
    /// </summary>
    void DrawCrosshair(Vector2 c, Action original)
    {
        var d = Data;
        var options = CrosshairSettingsNow();
        _reticleAlpha = 1f;
        if (d.Scoped)
        {
            var scoped = CrosshairWeapons.Scoped(options, d.WeaponWargear, WeaponTypeNow);
            if (CrosshairScope.Mode(scoped).DrawCustom) DrawCustomCrosshair(scoped);
            return;
        }
        var hip = CrosshairWeapons.Hip(options, d.HasWeapon ? d.WeaponWargear : "", WeaponTypeNow);
        if (hip is null)
        {
            // The Lascannon at the hip (owner, 2026-10-29), unless Heavies has a custom style: nothing; under the Original style the old path runs as before (it draws nothing either, the M44 circle with --old-hud).
            if (!CrosshairWeapons.Scoped(options, d.WeaponWargear, WeaponTypeNow).Custom) original();
            return;
        }
        if (!hip.Custom)
        {
            _reticleAlpha = hip.Opacity;
            original();
            _reticleAlpha = 1f;
            return;
        }
        if (!OldHud) DrawMovieReticle(c, extrasOnly: true);   // the plasma charge and heat arcs, the heavy bolter's brace clip
        DrawCustomCrosshair(hip);
    }

    /// <summary>Our crosshair in window pixels (the HUD's 1080-high space would put edges between pixels), centred on the screen centre where the shots go.</summary>
    void DrawCustomCrosshair(CrosshairLook look)
    {
        var d = Data;
        float k = Size.Y / RefHeight;
        var prims = CrosshairGeometry.Build(look, Size.X / 2f, Size.Y / 2f, k, float.IsFinite(d.SpreadRadius) ? d.SpreadRadius : 0f, d.AimedAtEnemy);
        if (prims.Count == 0) return;
        DrawSetTransformMatrix(Transform2D.Identity);
        foreach (var p in prims) DrawPrim(p);
        DrawSetTransformMatrix(_base * _localXf);
    }

    void DrawPrim(CrosshairPrim p)
    {
        var colour = ToColor(p.Colour);
        switch (p.Kind)
        {
            case CrosshairPrimKind.Rect: DrawRect(new Rect2(p.A, p.B, p.C, p.D), colour); break;
            case CrosshairPrimKind.Circle: DrawCircle(new Vector2(p.A, p.B), p.C, colour, true, -1f, true); break;
            case CrosshairPrimKind.Poly when p.Points is { Length: >= 6 } pts:
                var v = new Vector2[pts.Length / 2];
                for (int i = 0; i < v.Length; i++) v[i] = new Vector2(pts[2 * i], pts[2 * i + 1]);
                DrawColoredPolygon(v, colour);
                break;
        }
    }

    internal static Color ToColor(uint c) { var (r, g, b, a) = ColourValue.Floats(c); return new Color(r, g, b, a); }

    /// <summary>The look whose hit marker rows apply: the weapon type's (the Lascannon's too: its hip rule only hides the crosshair).</summary>
    CrosshairLook HitLook() => CrosshairWeapons.Scoped(CrosshairSettingsNow(), Data.HasWeapon ? Data.WeaponWargear : "", WeaponTypeNow);

    /// <summary>
    /// The hit marker for the type's look: none (Off); the game's own <c>hit_mc</c> at the chosen size (Original; the M44 ticks without the movie); or our four ticks in the chosen colour at the chosen size
    /// (Colour), a kill still red and a headshot still warm. Returns whether it handled the marker (false: the caller draws the M44 ticks as before).
    /// </summary>
    bool DrawHitMarker(Vector2 c, double since)
    {
        var look = HitLook();
        if (look.HitMarker == CrosshairHitMarker.Off) return true;
        float size = look.HitSize / 100f;
        if (look.HitMarker == CrosshairHitMarker.Original)
        {
            if (!OldHud && since >= 0.0 && since < 1.0 && DrawMovieHitMarker(c, since, size)) return true;
            return M44HitMarker(c, since, ReticleScale * size, null);
        }
        return M44HitMarker(c, since, size, ToColor(look.HitColour));
    }

    /// <summary>Four diagonal ticks around the crosshair (the M44 marker): white, red on a kill, a warm white for a head hit; <paramref name="hitColour"/> replaces the white (crosshair-1201's Colour).</summary>
    bool M44HitMarker(Vector2 c, double since, float scale, Color? hitColour)
    {
        double life = _hitKill ? 0.55 : 0.28;
        if (since < 0.0 || since >= life) return true;
        float a = (float)(1.0 - since / life);
        var hc = _hitKill ? new Color(0.95f, 0.1f, 0.08f, a) : _hitHead ? new Color(1f, 0.9f, 0.45f, a) : hitColour is { } mine ? new Color(mine.R, mine.G, mine.B, mine.A * a) : new Color(1f, 1f, 1f, a);
        float r0 = (12f + (float)since * 20f) * scale, r1 = r0 + 12f * scale;
        foreach (var dir in new[] { new Vector2(1, 1), new Vector2(-1, 1), new Vector2(1, -1), new Vector2(-1, -1) })
        {
            var n = dir.Normalized();
            // The game's look (Original) keeps the M44 widths exactly; our Colour marker's lines follow its size and are smoothed.
            bool own = hitColour is not null;
            float w = own ? MathF.Max(0.75f, scale) : 1f;
            DrawLine(c + n * r0, c + n * r1, new Color(0f, 0f, 0f, a * 0.6f), 5f * w, own);
            DrawLine(c + n * r0, c + n * r1, hc, 2.5f * w, own);
        }
        return true;
    }
}
