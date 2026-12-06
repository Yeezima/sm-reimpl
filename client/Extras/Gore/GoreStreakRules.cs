using System;
using System.Linq;
using System.Numerics;
using SmSim;

namespace SmClient.ImpactRules;

/// <summary>
/// gore-streak (added content: gore; owner 2026-11-25, decisions/2026-11-25-gore-reference-sequence.md in the coordination repository): the engine-free rules of the blood streak every
/// health hit plays in Warfront and in Classic PvP with the Extended profile's gore. One streak is a few thin ribbons on a tilted plane through the wound (ribbon rebuild, owner card
/// 2026-11-26): frame 0 a small swipe, short on the entry side and long on the exit side; the bands expand and spread outward on that plane through frames 1 and 2; their outer parts
/// begin fading at frame 3 and grow again while fading at frame 4; from frame 6 each band breaks into patches and blobs and fades until it is gone at <see cref="LifeSeconds"/>.
/// <list type="bullet">
/// <item><see cref="Keys"/> and <see cref="Sample"/>: the per-frame table (an interpretation of the owner's reference frames, provisional; spec/behavior.md "Gore streak"). The shader
/// of <c>GoreStreakView</c> carries the same table and band layouts (generated from them); <see cref="BandOf"/>, <see cref="RibbonPoint"/> and <see cref="TexelAt"/> mirror its vertex and
/// fragment math for the tests.</item>
/// <item><see cref="Draws"/>, <see cref="Excluded"/>: who draws it (Warfront, and Classic with <see cref="ContentExtras.Gore"/>; never Faithful or Musou alone) and what never does
/// (plasma, melta and any other cone weapon such as a flamer).</item>
/// <item><see cref="WeightOf"/>, <see cref="Scale"/>, <see cref="LengthScale"/>: same shape, scaled by weapon (owner card answer), heavy weapons wider rather than longer, bigger on a kill.</item>
/// <item><see cref="Plane"/>, <see cref="CameraBias"/>, <see cref="ExplosionAxis"/>: the plane the streak lies on (along the attack's path, never axis-aligned).</item>
/// <item><see cref="FilamentTexels"/>: the spray texture the bands are drawn with (soft flow streaks, jagged noise, tear blotches, grain; made in code at startup; nothing is copied from
/// any footage).</item>
/// <item><see cref="Composite"/>: the colour: a translucent red mixed over the ground, times the level's light (owner 2026-11-26: translucent and pinkish tones allowed; never white or additive).</item>
/// </list>
/// Every scale, size and budget here is ours (spec kind "ours"); the per-frame table and the band layouts are kind "interpretation", confidence "provisional".
/// </summary>
public static class GoreStreakRules
{
    /// <summary>The command-line switch that restores repair 4's ribbons in Classic (and no streak in Warfront).</summary>
    public const string OldLookFlag = "old-gore-streak";
    /// <summary>The command-line switch that turns the streak off (Classic then draws no blood spray; Warfront keeps its Ork blood).</summary>
    public const string OffFlag = "no-gore-streak";

    /// <summary>
    /// The streak in Classic PvP Extended on or off (owner 2026-12-06, temporary: "temporarily remove gore and executions from classic pvp mode"; cards "Classic Extended only", gore "Streaks only"):
    /// false, so Classic draws no streak and its health hits keep the original red (<see cref="ClassicBloodSpray"/>); Warfront unchanged; the rest of the gore flag (the armour crunch, the headshot
    /// decal) stays. <b>True restores the Classic streak of before</b> (the one line to change back). Test switch <see cref="ClassicFlag"/> (client only).
    /// </summary>
    public const bool ClassicOn = false;
    /// <summary>The command-line switch that turns the Classic streak back on for testing (client only; no wire or hash).</summary>
    public const string ClassicFlag = "classic-gore-streak";

    /// <summary>One row of the per-frame table (lengths and widths in victim body heights H; fan in degrees; shares 0..1).</summary>
    /// <param name="T">Seconds after contact.</param>
    /// <param name="Exit">Reach of the main band ahead of the wound (H).</param>
    /// <param name="Entry">Reach of the entry band behind the wound (H).</param>
    /// <param name="Fan">The upper band's angle from the exit axis (degrees; the other bands take their <see cref="BandShape.Angle"/> share of it).</param>
    /// <param name="Width">Half width of a band's soft spray body at its widest (H; the body thins out toward that edge, which the lumps and the jagged noise move in and out).</param>
    /// <param name="Fill">Share of a band the large jagged tears keep (1 whole; the tear threshold is 1 - Fill).</param>
    /// <param name="Opacity">Opacity of a band (the blood is translucent: the ground shows through it).</param>
    /// <param name="Grit">How jagged the tears' edges are (0 smooth, 1 most): it grows as the spray fades.</param>
    /// <param name="Branches">1 one swipe; 2 the side bands fully grown.</param>
    /// <param name="Outer">How much the outer part of every band has faded (0 none).</param>
    /// <param name="Root">How whole the first part of every band is held (1 frames 0-4: one mass leaving the wound; 0 once it breaks up).</param>
    /// <param name="Haze">How soft the body has gone (gore round 4: 0 a soft band with a ragged edge; 1 a thin haze that fades out from its middle).</param>
    /// <param name="Depth">How much of the deeper red shows in the dense streaks of the body (1 early; it falls as the spray thins to a paler, translucent haze).</param>
    public readonly record struct Key(float T, float Exit, float Entry, float Fan, float Width, float Fill, float Opacity, float Grit, float Branches, float Outer, float Root, float Haze, float Depth);

    /// <summary>
    /// The per-frame table (interpretation of reference frames 0..10, provisional; design state/design-gore-streak-1125.md, the ribbon rebuild and repair round 3), set so the drawn
    /// streak's measured exit and entry reach, fan, fill and area per body height follow the reference's measured curves from the scoring tools (exit about 1.25 H at frame 0 rising to
    /// about 2 H and held through frame 9; area about 0.07 H^2 at frame 0, 0.25 to 0.37 H^2 in frames 1 to 5 peaking at 2, dipping at 3, regrowing at 4, then falling to about
    /// 0.006 H^2 at frame 10; half-fan about 5 degrees at frame 0, 23 to 31 in frames 2 to 8). The blood hangs in place (the reach creeps a little, it never travels); the entry band
    /// lasts to frame 8 and is gone at frame 9. Tunable: the shader is generated from this table.
    /// </summary>
    public static readonly Key[] Keys =
    [
        //   T      Exit   Entry  Fan   Width   Fill   Opac   Grit   Br    Outer  Root   Haze   Depth
        new(0.00f, 1.40f, 0.50f,  3f, 0.030f, 1.00f, 0.85f, 0.00f, 1.0f, 0.00f, 1.00f, 0.00f, 1.00f),
        new(0.05f, 1.63f, 0.80f,  6f, 0.060f, 0.90f, 0.80f, 0.10f, 1.5f, 0.00f, 1.00f, 0.10f, 1.00f),
        new(0.10f, 1.89f, 0.88f, 15f, 0.061f, 0.86f, 0.78f, 0.15f, 2.0f, 0.00f, 0.95f, 0.20f, 0.95f),
        new(0.18f, 1.94f, 0.90f, 15f, 0.061f, 0.76f, 0.66f, 0.25f, 2.0f, 0.55f, 0.80f, 0.30f, 0.85f),
        new(0.27f, 2.11f, 0.95f, 19f, 0.073f, 0.74f, 0.62f, 0.30f, 2.0f, 0.20f, 0.60f, 0.45f, 0.80f),
        new(0.37f, 2.22f, 1.02f, 19f, 0.077f, 0.64f, 0.56f, 0.38f, 2.0f, 0.12f, 0.35f, 0.55f, 0.72f),
        new(0.48f, 2.34f, 1.07f, 18f, 0.088f, 0.52f, 0.42f, 0.45f, 2.0f, 0.06f, 0.00f, 0.65f, 0.62f),
        new(0.60f, 2.41f, 1.00f, 18f, 0.091f, 0.42f, 0.36f, 0.52f, 2.0f, 0.04f, 0.00f, 0.75f, 0.55f),
        new(0.72f, 2.48f, 0.95f, 17f, 0.094f, 0.34f, 0.30f, 0.58f, 2.0f, 0.04f, 0.00f, 0.85f, 0.48f),
        new(0.85f, 2.50f, 0.13f, 16f, 0.094f, 0.30f, 0.28f, 0.62f, 2.0f, 0.08f, 0.00f, 0.95f, 0.42f),
        new(0.98f, 2.50f, 0.07f, 13f, 0.094f, 0.11f, 0.22f, 0.65f, 2.0f, 0.70f, 0.00f, 1.00f, 0.38f),
    ];

    /// <summary>A streak's whole life (s): after the last key it fades to nothing by this age (ours).</summary>
    public const float LifeSeconds = 1.1f;

    /// <summary>The table at <paramref name="age"/> s, linear between keys; before contact and after <see cref="LifeSeconds"/> nothing shows (zero opacity and fill).</summary>
    public static Key Sample(float age)
    {
        if (!(age >= 0f) || age >= LifeSeconds) return Keys[0] with { T = age, Fill = 0f, Opacity = 0f };
        var last = Keys[^1];
        if (age >= last.T)
        {
            float k = 1f - (age - last.T) / (LifeSeconds - last.T);
            return last with { T = age, Fill = last.Fill * k, Opacity = last.Opacity * k };
        }
        int i = 0;
        while (i < Keys.Length - 2 && age >= Keys[i + 1].T) i++;
        var a = Keys[i]; var b = Keys[i + 1];
        float u = (age - a.T) / (b.T - a.T);
        return new Key(age, L(a.Exit, b.Exit, u), L(a.Entry, b.Entry, u), L(a.Fan, b.Fan, u), L(a.Width, b.Width, u), L(a.Fill, b.Fill, u), L(a.Opacity, b.Opacity, u),
            L(a.Grit, b.Grit, u), L(a.Branches, b.Branches, u), L(a.Outer, b.Outer, u), L(a.Root, b.Root, u), L(a.Haze, b.Haze, u), L(a.Depth, b.Depth, u));
        static float L(float x, float y, float t) => x + (y - x) * t;
    }

    // ---- who draws it ----

    /// <summary>
    /// Whether a match draws the streak (owner card 2026-11-25: "warfront and extended, off for faithful"; Musou Mode is archived): Warfront always, Classic PvP only with
    /// <see cref="ContentExtras.Gore"/> (the Extended profile), never Faithful or Musou alone; never with <paramref name="oldLook"/> (<c>--old-gore-streak</c>) or <paramref name="off"/>
    /// (<c>--no-gore-streak</c>).
    /// </summary>
    /// Classic also needs <paramref name="classic"/> (<see cref="ClassicOn"/> or <c>--classic-gore-streak</c>; owner 2026-12-06: off for now).
    public static bool Draws(ContentExtras extras, bool oldLook, bool off = false, bool classic = ClassicOn)
    {
        if (oldLook || off) return false;
        if (extras.HasFlag(ContentExtras.Warfront)) return true;
        return classic && !extras.HasFlag(ContentExtras.Musou) && extras.HasFlag(ContentExtras.Gore);
    }

    /// <summary>
    /// Whether Classic PvP keeps the Extended blood spray in its hit look (<c>ClassicHitDirRules.DirLook.BloodSpray</c>, which replaces the original red health-hit fan): only while the Classic streak
    /// is on (<paramref name="classic"/>) or repair 4's ribbons are asked for (<paramref name="oldLook"/>, <c>--old-gore-streak</c>). Otherwise (the default since 2026-12-06) the spray is taken out,
    /// so a Classic Extended health hit plays the original red as in Faithful, not nothing; the headshot decal and the melee sparks stay.
    /// </summary>
    public static bool ClassicBloodSpray(bool oldLook, bool classic = ClassicOn) => classic || oldLook;

    /// <summary>
    /// Whether a hit by <paramref name="wargear"/> (its data name, null when not known) of <paramref name="delivery"/> plays no streak (owner 2026-11-25: "except for plasma and melta
    /// damage"; card answer "Flamers: no"): any plasma weapon (its name holds "plasma"), and every cone weapon (the melta; a flamer if one is ever added), plus a name holding "melta" or
    /// "flamer" when the delivery is not known.
    /// </summary>
    public static bool Excluded(string? wargear, DeliveryKind? delivery = null)
    {
        if (delivery == DeliveryKind.Cone) return true;
        if (string.IsNullOrEmpty(wargear)) return false;
        return wargear.Contains("plasma", StringComparison.OrdinalIgnoreCase)
            || wargear.Contains("melta", StringComparison.OrdinalIgnoreCase)
            || wargear.Contains("flamer", StringComparison.OrdinalIgnoreCase);
    }

    // ---- size ----

    /// <summary>What drew the streak: the plane rule and the default weight follow it.</summary>
    public enum Source { Sweep, Thrust, Gunfire, Explosion, Charge }
    /// <summary>The weapon's weight class (same shape, scaled; owner card "Same shape, scaled by weapon").</summary>
    public enum Weight { Light, Normal, Heavy }

    /// <summary>The scale of each weight (ours): light 0.75, normal 1, heavy 1.35.</summary>
    public const float LightScale = 0.75f, NormalScale = 1f, HeavyScale = 1.35f;
    /// <summary>
    /// A killing hit's extra scale and the largest scale (ours; owner: "bigger on death"; lead 41 for the ribbons: at most 1.5 in all; gore round 4: 1.25, the gate-4 kill drew about 2.2
    /// times the reference's area at 1.4).
    /// </summary>
    public const float LethalScale = 1.25f, MaxScale = 1.5f;
    /// <summary>
    /// How much of a streak's scale goes into its length (ribbon rebuild, lead 41: a heavy weapon's spray grows in width and area, its length scale capped at <see cref="LengthCap"/>, so a
    /// lascannon's frame 0 stays within about 1.3 H and frames 2 to 8 within about 2 H; a kill's at <see cref="LethalLengthCap"/>, the same layout bigger); the width takes the whole scale.
    /// </summary>
    public const float LengthCap = 1.1f, LethalLengthCap = 1.2f;

    /// <summary>A streak's scale: its weight's, times <see cref="LethalScale"/> on a kill, at most <see cref="MaxScale"/>.</summary>
    public static float Scale(Weight w, bool lethal)
    {
        float s = w switch { Weight.Light => LightScale, Weight.Heavy => HeavyScale, _ => NormalScale };
        return MathF.Min(MaxScale, lethal ? s * LethalScale : s);
    }
    /// <summary>The share of <paramref name="scale"/> its length takes (<see cref="LengthCap"/>, a kill's <see cref="LethalLengthCap"/>).</summary>
    public static float LengthScale(float scale, bool lethal) => MathF.Min(scale, lethal ? LethalLengthCap : LengthCap);
    /// <summary>
    /// A hit's weight (ours): explosions and charges heavy; gunfire heavy for the lascannon, heavy bolter, autocannon and missiles, light for pistols, else normal; melee heavy for a
    /// heavy or charged step and for hammers, mauls and power axes (a chain axe is the Chaos chainsword: normal), light for the knife and a light first step, else normal.
    /// </summary>
    public static Weight WeightOf(Source source, string? wargear, bool heavy = false, int step = 0)
    {
        if (source is Source.Explosion or Source.Charge) return Weight.Heavy;
        string w = wargear ?? "";
        bool Has(string s) => w.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (source == Source.Gunfire)
        {
            if (Has("lascannon") || Has("las_cannon") || Has("heavy_bolter") || Has("heavybolter") || Has("autocannon") || Has("missile") || Has("rocket") || Has("sniper")) return Weight.Heavy;   // sniper rifles heavy: lead 41 decision (ours, provisional)
            if (Has("pistol")) return Weight.Light;
            return Weight.Normal;
        }
        if (heavy || Has("hammer") || Has("maul") || (Has("axe") && !Has("chain_axe") && !Has("chainaxe"))) return Weight.Heavy;
        if (Has("knife") || step == 1) return Weight.Light;
        return Weight.Normal;
    }

    /// <summary>Classic PvP's body height for the streak's lengths (m; ours: a Space Marine about 2 m tall).</summary>
    public const float ClassicBodyHeight = 2f;

    // ---- the plane ----

    /// <summary>One streak to draw (Godot world, Y up): the wound, the exit axis and the plane's normal (unit, perpendicular), the body height, scale, seed, how aged it starts, the bend and whether it killed.</summary>
    /// <param name="PreAge">Seconds it starts already aged (negative: it waits that long, a tracer in flight).</param>
    /// <param name="Bend">The melee arc's curvature (-0.4..0.4; 0 straight).</param>
    /// <param name="Heavy">A heavy weapon's hit: the fourth (lower) band, as a kill.</param>
    /// <param name="WidthShare">The width share for the source and the plane's facing (<see cref="WidthShareOf"/>).</param>
    /// <param name="UnitCap">The largest metres per table unit (<see cref="MaxUnitMetres"/>, Warfront <see cref="WarfrontUnitMetres"/>).</param>
    public readonly record struct Streak(Vector3 Origin, Vector3 Axis, Vector3 Normal, float BodyHeight, float Scale, int Seed, float PreAge, float Bend, bool Lethal, bool Heavy = false, float WidthShare = 1f, float EntryShare = 1f, float UnitCap = MaxUnitMetres, float FanShare = 1f)
    {
        /// <summary>The length's share of the scale (<see cref="LengthScale"/>).</summary>
        public float LenScale => LengthScale(Scale, Lethal);
        /// <summary>The metres per table unit (H x the length scale, at most <see cref="UnitCap"/>).</summary>
        public float Unit => MathF.Min(BodyHeight * LenScale, UnitCap);
        /// <summary>The bands' width multiplier in table units: the width share times the scale's part beyond the length's (a heavy hit wider, not longer).</summary>
        public float WidthMul => WidthShare * Scale / MathF.Max(LenScale, 1e-3f);
        /// <summary>Whether it draws the fourth (lower) band.</summary>
        public bool Fourth => Lethal || Heavy;
        /// <summary>The plane's second axis (across the exit axis, in the plane).</summary>
        public Vector3 Across => Vector3.Normalize(Vector3.Cross(Normal, Axis));
    }

    /// <summary>
    /// The width share of a streak whose plane faces the camera by <paramref name="facing"/> (|normal . toward camera|, 0..1): full width when oblique, down to <see cref="MinFacingWidth"/>
    /// face-on (ours: a face-on band shows its whole width, an oblique one less).
    /// </summary>
    public static float FacingWidth(float facing) => Math.Clamp(1.25f - 0.75f * Math.Clamp(facing, 0f, 1f), MinFacingWidth, 1f);
    /// <summary>A streak's width share for its <paramref name="source"/> and plane facing (ours, from the captures): a sweep's oblique swing plane keeps <see cref="SweepWidth"/>, the others the facing share.</summary>
    public static float WidthShareOf(Source source, float facing, bool heavy = false) => source switch
    {
        Source.Sweep => SweepWidth,
        Source.Explosion => FacingWidth(facing) * ExplosionWidth,
        Source.Gunfire when heavy => FacingWidth(facing) * HeavyGunfireWidth,
        _ => FacingWidth(facing),
    };
    public const float HeavyGunfireWidth = 0.65f, ExplosionWidth = 0.8f, SweepWidth = 1f, MinFacingWidth = 1f;
    /// <summary>
    /// The fan's share for a source (gore round 4, ours: the gate-4 captures measured an explosion's frame 1 half-fan about 29 deg against the reference's 17, and gunfire's frames 2 to
    /// 5 a few degrees wide): an explosion <see cref="ExplosionFan"/>, gunfire <see cref="GunfireFan"/>, a melee hit the whole fan.
    /// </summary>
    public static float FanShareOf(Source source) => source switch { Source.Explosion => ExplosionFan, Source.Gunfire => GunfireFan, _ => 1f };
    public const float ExplosionFan = 0.7f, GunfireFan = 0.85f;
    /// <summary>The entry band's share for a source (ours).</summary>
    public static float EntryShareOf(Source source) => source switch { Source.Explosion => 0.8f, _ => 1f };
    /// <summary>A seeded hash in [0, 1) (stable across platforms).</summary>
    public static float Hash01(int seed, int salt)
    {
        uint h = unchecked((uint)seed * 0x9E3779B1u ^ (uint)salt * 0x85EBCA77u);
        h ^= h >> 15; h = unchecked(h * 0x2C1B3C6Du); h ^= h >> 12; h = unchecked(h * 0x297A2D39u); h ^= h >> 15;
        return (h & 0xFFFFFF) / 16777216f;
    }

    /// <summary>The seed as the shader receives it (instance custom data .y).</summary>
    public static float ShaderSeed(int seed) => (seed % 9973) * 0.001f + 0.5f;
    /// <summary>The shader's per-streak jitter hash (<c>h01</c>: fract(sin(seed x 12.9898 + salt x 78.233) x 43758.5453) of <see cref="ShaderSeed"/>); a GPU's sin differs in the last bits, so it matches in range, not bit for bit.</summary>
    public static float ShaderHash(int seed, float salt)
    {
        double v = Math.Sin(ShaderSeed(seed) * 12.9898 + salt * 78.233) * 43758.5453;
        return (float)(v - Math.Floor(v));
    }

    /// <summary>The largest seeded roll of the plane round the exit axis for a thrust, a shot or an explosion (degrees; ours).</summary>
    public const float RollDegrees = 40f;
    /// <summary>An explosion's streak leaves the victim lifted this far above the level (degrees; ours).</summary>
    public const float ExplosionLiftDegrees = 15f;
    /// <summary>How much the view's direction pulls the plane's normal toward the camera (ours), and the smallest |normal . toward camera| it keeps (the streak never seen edge-on).</summary>
    public const float CameraPull = 2f, MinFacing = 0.75f;

    /// <summary>A unit vector perpendicular to <paramref name="axis"/> (the "up-most" one: in the vertical plane through the axis; any when the axis is vertical).</summary>
    static Vector3 Perp(Vector3 axis, Vector3 up)
    {
        var p = up - axis * Vector3.Dot(up, axis);
        if (p.LengthSquared() < 1e-6f) { p = Vector3.UnitX - axis * Vector3.Dot(Vector3.UnitX, axis); if (p.LengthSquared() < 1e-6f) p = Vector3.UnitZ - axis * Vector3.Dot(Vector3.UnitZ, axis); }
        return Vector3.Normalize(p);
    }

    /// <summary><paramref name="v"/> turned round the unit <paramref name="axis"/> by <paramref name="radians"/>.</summary>
    public static Vector3 Rotate(Vector3 v, Vector3 axis, float radians) => Vector3.Transform(v, Quaternion.CreateFromAxisAngle(axis, radians));

    /// <summary>
    /// The plane's normal for a streak along unit <paramref name="axis"/>: a melee sweep's swing plane from the weapon's tangents before and after the contact
    /// (<paramref name="before"/>, <paramref name="after"/>; their cross), else the plane through the axis and the vertical (cross(axis, up)); a thrust, a shot, a charge and an
    /// explosion take that vertical-plane normal rolled round the axis by a seeded angle up to <see cref="RollDegrees"/>, so no two lie alike and none is axis-aligned. Always
    /// perpendicular to the axis.
    /// </summary>
    public static Vector3 Plane(Source source, Vector3 axis, Vector3 up, int seed, Vector3? before = null, Vector3? after = null)
    {
        axis = Vector3.Normalize(axis);
        var side = Vector3.Cross(axis, up);
        Vector3 n = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.Normalize(Vector3.Cross(axis, Perp(axis, up)));
        if (source == Source.Sweep && before is { } b && after is { } a)
        {
            var c = Vector3.Cross(b, a);
            var cp = c - axis * Vector3.Dot(c, axis);
            if (c.LengthSquared() > 1e-8f && cp.LengthSquared() > 0.04f * c.LengthSquared()) return Vector3.Normalize(cp);
        }
        if (source == Source.Sweep) return n;
        float roll = (Hash01(seed, 11) * 2f - 1f) * RollDegrees * MathF.PI / 180f;
        // at least a third of the roll either way (no plane exactly through the vertical)
        if (MathF.Abs(roll) < RollDegrees * MathF.PI / 540f) roll = MathF.CopySign(RollDegrees * MathF.PI / 540f, roll == 0f ? 1f : roll);
        return Vector3.Normalize(Rotate(n, axis, roll));
    }

    /// <summary>
    /// An explosion's exit axis: from the blast centre <paramref name="blast"/> out through the victim's chest <paramref name="chest"/> (its level part), lifted
    /// <see cref="ExplosionLiftDegrees"/>; a seeded level direction when the blast is under him.
    /// </summary>
    public static Vector3 ExplosionAxis(Vector3 chest, Vector3 blast, Vector3 up, int seed)
    {
        var d = chest - blast;
        d -= up * Vector3.Dot(d, up);
        if (d.LengthSquared() < 1e-4f)
        {
            var any = Perp(up, Vector3.UnitX);
            d = Rotate(any, up, Hash01(seed, 5) * MathF.Tau);
        }
        d = Vector3.Normalize(d);
        float lift = ExplosionLiftDegrees * MathF.PI / 180f;
        return Vector3.Normalize(d * MathF.Cos(lift) + up * MathF.Sin(lift));
    }

    /// <summary>
    /// The normal turned toward the camera round the exit axis (it stays perpendicular to the axis, so the streak still runs along the attack): pulled by <see cref="CameraPull"/> of
    /// the view direction's part across the axis, then turned further until |normal . toward camera| is at least <see cref="MinFacing"/> (unless the camera looks straight down the axis).
    /// </summary>
    public static Vector3 CameraBias(Vector3 normal, Vector3 axis, Vector3 toCamera)
    {
        axis = Vector3.Normalize(axis);
        if (toCamera.LengthSquared() < 1e-8f) return normal;
        var tc = Vector3.Normalize(toCamera);
        var v = tc - axis * Vector3.Dot(tc, axis);
        if (v.LengthSquared() < 1e-6f) return normal;
        v = Vector3.Normalize(v);
        var n = normal - axis * Vector3.Dot(normal, axis);
        n = n.LengthSquared() < 1e-8f ? v : Vector3.Normalize(n);
        if (Vector3.Dot(n, v) < 0f) n = -n;
        n = Vector3.Normalize(n + CameraPull * v);
        // the most facing a normal perpendicular to the axis can have is |v . tc|
        float reach = MathF.Abs(Vector3.Dot(v, tc));
        float want = MathF.Min(MinFacing, reach * 0.999f);
        for (int i = 0; i < 16 && MathF.Abs(Vector3.Dot(n, tc)) < want; i++) n = Vector3.Normalize(n + 0.25f * v);
        return n;
    }

    // ---- the ribbons (mirrored by the shader) ----

    /// <summary>
    /// The ribbons of one streak (ribbon rebuild, owner card 2026-11-26; repair round 3: a bundle): every streak is a few overlapping tilted strips on its plane, each its own mesh
    /// instance with its own length, angle, width, root and timing, leaving the wound as a near-parallel bundle that opens into a fan: the main band on the attack axis (the longest), a
    /// middle and a low-middle band beside it, an upper band (the fan's top), the entry band behind the wound (short), and on a heavy or killing hit a lower band. Never one filled slab.
    /// </summary>
    public enum Band { Main = 0, Upper = 1, Entry = 2, Lower = 3, Mid = 4, LowMid = 5 }
    /// <summary>The ribbons a streak can have (the lower one only on a heavy or killing hit).</summary>
    public const int MaxBranches = 6;

    /// <summary>
    /// One band's layout (ours, from the reference's look; kind "interpretation"): its angle from the exit axis (a share of the key's <see cref="Key.Fan"/>; for the entry band degrees
    /// past 180), its reach (a share of the key's exit reach, or of the entry reach), its half width (a share of the key's width), where it leaves the axis (a share of the exit reach),
    /// how far across the axis its root sits (H: the bundle's thickness at the wound), the seeded jitter of its angle (degrees) and reach (share), how much of the melee arc's bend it
    /// takes, and how early it grows (0 with the side bands; 1 already in frame 0).
    /// </summary>
    public readonly record struct BandShape(float Angle, float Reach, float Width, float Root, float Across, float AngleJitter, float ReachJitter, float Bend, float Early = 0f);

    /// <summary>The bands' layouts, in <see cref="Band"/> order.</summary>
    public static readonly BandShape[] Bands =
    [
        new(-0.30f, 1.00f, 1.00f, 0.00f,  0.000f, 1.0f, 0.05f, 0.30f, 1f),   // main
        new( 1.00f, 0.58f, 0.80f, 0.05f,  0.155f, 1.5f, 0.06f, 0.20f),       // upper
        new( 0.50f, 1.00f, 1.30f, 0.00f,  0.000f, 1.5f, 0.08f, 0.15f, 1f),   // entry
        new(-1.00f, 0.60f, 0.75f, 0.08f, -0.135f, 1.5f, 0.06f, 0.20f),       // lower (heavy and killing hits)
        new( 0.45f, 0.90f, 0.85f, 0.02f,  0.080f, 1.5f, 0.06f, 0.25f),       // middle
        new(-0.70f, 0.48f, 0.80f, 0.03f, -0.085f, 1.5f, 0.06f, 0.25f),       // low-middle
    ];

    /// <summary>One band at one age: its angle (radians from the exit axis), reach and half width (table units), where it leaves the axis (along, across; table units), its opacity share and its bend.</summary>
    public readonly record struct BandAt(float Angle, float Length, float HalfWidth, float Root, float Alpha, float Bend, float Across = 0f, float Phase = 0f);

    /// <summary>How far the side bands have grown at key <paramref name="k"/> (0 at frame 0: one swipe; 1 from frame 2).</summary>
    public static float Grow(Key k) => Math.Clamp(k.Branches - 1f, 0f, 1f);

    /// <summary>
    /// Band <paramref name="band"/> of a streak at key <paramref name="k"/> (the vertex stage's math): its angle with the seeded jitter, its length (the exit bands from the exit reach,
    /// the entry band from the entry reach times <paramref name="entryShare"/>), its half width times <paramref name="widthMul"/> (the plane's facing and the weapon's width), where it
    /// leaves the axis, its own timing (the upper band's outer half fades first from frame 3; the entry band goes after frame 8) and its share of the arc's bend.
    /// </summary>
    public static BandAt BandOf(Band band, Key k, int seed, float bend, float widthMul = 1f, float entryShare = 1f, float fanShare = 1f)
    {
        var b = Bands[(int)band];
        int i = (int)band;
        float ja = (ShaderHash(seed, 20 + i) - 0.5f) * 2f * b.AngleJitter, jr = 1f + (ShaderHash(seed, 30 + i) - 0.5f) * 2f * b.ReachJitter;
        float deg, len, w = k.Width * b.Width * widthMul, alpha = 1f;
        if (band == Band.Entry)
        {
            deg = 180f + b.Angle + ja; len = k.Entry * entryShare * jr;
            alpha = 1f - Smooth(EntryFadeFrom, EntryFadeTo, k.T);
        }
        else
        {
            float g = b.Early + (1f - b.Early) * Grow(k);
            deg = b.Angle * k.Fan * fanShare + ja; len = k.Exit * b.Reach * jr * (0.35f + 0.65f * g); w *= MathF.Sqrt(g);
            if (band == Band.Upper) alpha = 1f - UpperFade * Smooth(Keys[2].T, Keys[4].T, k.T);
            if (g <= 0f) { len = 0f; alpha = 0f; }
        }
        return new BandAt(deg * MathF.PI / 180f, len, w, b.Root * k.Exit, alpha, bend * b.Bend, b.Across * (0.3f + 0.7f * Grow(k) * Grow(k)), ShaderHash(seed, 60 + i) * MathF.Tau);   // the roots part late (gore round 4: frame 1's half-fan near the reference's 17 deg)
    }
    /// <summary>The entry band fades out between these ages (s; the reference's entry lasts to frame 8 and is gone by frame 9).</summary>
    public const float EntryFadeFrom = 0.76f, EntryFadeTo = 0.86f;

    // ---- the per-hit variation (owner 2026-11-28; mirrored by the shader) ----

    /// <summary>The command-line switch that draws the streak without the per-hit variation below (the look before 2026-11-28: every band on its designed line and reach).</summary>
    public const string OldSpreadFlag = "old-gore-spread";
    /// <summary>
    /// The per-hit variation (owner 2026-11-28: "the gore should always fly away following the direction of impact, but needs to vary in the exact position that ribbons fly to";
    /// card answers: about 15 degrees at most, never sideways or backwards; both the whole spray and each ribbon; about 20 % in length; ours otherwise). The whole spray turns rigidly
    /// about the wound by a seeded angle up to <see cref="SprayTiltDegrees"/> in a seeded direction (in its plane and out of it), and each band turns about its own root by up to
    /// <see cref="BandScatterDegrees"/> (in the plane and out of it), so the band's start stays at the wound and its far end scatters. A band's far end therefore strays at most
    /// <see cref="MaxStrayDegrees"/> from the line it took before (its designed angle in the fan; the fan itself is unchanged), and the bands that ran ahead of the wound still run ahead.
    /// </summary>
    public const float SprayTiltDegrees = 7f, BandScatterDegrees = 8f;
    /// <summary>The most a band's far end strays from its designed line (degrees): the spray's tilt plus the band's own scatter.</summary>
    public const float MaxStrayDegrees = SprayTiltDegrees + BandScatterDegrees;
    /// <summary>
    /// The length variation (owner 2026-11-28: about 20 %): a band's reach is its designed reach times 1 + <see cref="SprayLengthShare"/> x (the spray's seeded -1..1) +
    /// <see cref="BandLengthShare"/> x (the band's own -1..1), 0.8 to 1.2 with a mean of 1, so heavier and lethal hits keep their longer reach on average (on top of the bands'
    /// designed reach jitter, <see cref="BandShape.ReachJitter"/>).
    /// </summary>
    public const float SprayLengthShare = 0.1f, BandLengthShare = 0.1f;
    /// <summary>The variation's hash salts in the shader's <c>h01</c> (<see cref="ShaderHash"/>): clear of the bands' 20 to 35 and 50 to 65.</summary>
    public const float TiltSalt = 1f, TiltTurnSalt = 2f, SprayLengthSalt = 3f, BandLengthSalt = 10f, ScatterSalt = 36f, ScatterTurnSalt = 42f;

    /// <summary>A seeded turn inside a cone of <paramref name="maxDegrees"/>: (in the plane, out of it) in radians, its size uniform over the cone's disc, its direction uniform round it.</summary>
    static (float In, float Out) Cone(float maxDegrees, float hSize, float hTurn)
    {
        float r = maxDegrees * MathF.PI / 180f * MathF.Sqrt(hSize), p = MathF.Tau * hTurn;
        return (r * MathF.Cos(p), r * MathF.Sin(p));
    }

    /// <summary>The whole spray's seeded turn about the wound (radians: in its plane, out of it), up to <see cref="SprayTiltDegrees"/>; <paramref name="spread"/> 0 none (<see cref="OldSpreadFlag"/>).</summary>
    public static (float In, float Out) SprayTilt(int seed, float spread = 1f) =>
        Cone(spread * SprayTiltDegrees, ShaderHash(seed, TiltSalt), ShaderHash(seed, TiltTurnSalt));

    /// <summary>Band <paramref name="band"/>'s own seeded turn about its root (radians: in the plane, out of it), up to <see cref="BandScatterDegrees"/>.</summary>
    public static (float In, float Out) BandScatter(Band band, int seed, float spread = 1f) =>
        Cone(spread * BandScatterDegrees, ShaderHash(seed, ScatterSalt + (int)band), ShaderHash(seed, ScatterTurnSalt + (int)band));

    /// <summary>Band <paramref name="band"/>'s seeded length factor (0.8..1.2, mean 1; <see cref="SprayLengthShare"/>, <see cref="BandLengthShare"/>).</summary>
    public static float LengthVariation(Band band, int seed, float spread = 1f) =>
        1f + spread * (SprayLengthShare * (2f * ShaderHash(seed, SprayLengthSalt) - 1f) + BandLengthShare * (2f * ShaderHash(seed, BandLengthSalt + (int)band) - 1f));

    /// <summary>The band <paramref name="b"/> (<see cref="BandOf"/>) with its varied reach and in-plane angle (the vertex stage's math; its out-of-plane turn and the spray's tilt are in <see cref="VariedPoint"/>).</summary>
    public static BandAt Varied(BandAt b, Band band, int seed, float spread = 1f) =>
        b with { Length = b.Length * LengthVariation(band, seed, spread), Angle = b.Angle + BandScatter(band, seed, spread).In };

    /// <summary>
    /// The strip vertex (<paramref name="u"/>, <paramref name="v"/>) of band <paramref name="designed"/> (<see cref="BandOf"/>) with the hit's variation, in the plane frame (table units:
    /// x along the exit axis, y across, z out of the plane; the vertex shader's math): <see cref="RibbonPoint"/> of <see cref="Varied"/>, turned out of the plane about the band's root
    /// by the band's own out-of-plane scatter, then the whole spray turned about the wound by <see cref="SprayTilt"/> (in the plane, then out of it).
    /// </summary>
    public static Vector3 VariedPoint(BandAt designed, Band band, int seed, float u, float v, float spread = 1f)
    {
        var b = Varied(designed, band, seed, spread);
        var (x, y) = RibbonPoint(b, u, v);
        float bet = BandScatter(band, seed, spread).Out;
        float cs = MathF.Cos(b.Angle), sn = MathF.Sin(b.Angle);
        float a = (x - b.Root) * cs + (y - b.Across) * sn;   // along the band from its root
        x -= cs * a * (1f - MathF.Cos(bet)); y -= sn * a * (1f - MathF.Cos(bet));
        float z = a * MathF.Sin(bet);
        var (ti, to) = SprayTilt(seed, spread);
        float x1 = x * MathF.Cos(ti) - y * MathF.Sin(ti), y1 = x * MathF.Sin(ti) + y * MathF.Cos(ti);
        return new Vector3(x1 * MathF.Cos(to) - z * MathF.Sin(to), y1, x1 * MathF.Sin(to) + z * MathF.Cos(to));
    }

    /// <summary>
    /// The streak view's drawn bounds, half a side (m; ours): the one MultiMesh is never culled while any streak shows anywhere on a map (the variation's longest, most tilted band
    /// included, tested).
    /// </summary>
    public const float ViewBoundsMetres = 5000f;
    /// <summary>How much the upper band fades between frames 2 and 4 (its outer part begins fading at frame 3, ahead of the main band).</summary>
    public const float UpperFade = 0.25f;

    /// <summary>A band's width along its length (share <paramref name="u"/> of its reach): narrow where it leaves the wound, widest past the middle, then a tapered tip.</summary>
    public static float Profile(float u) => (0.7f + 0.3f * Smooth(0f, 0.5f, u)) * (1f - 0.6f * Smooth(0.82f, 1.0f, u));
    /// <summary>The strip is this much wider than the body's nominal half width: room for its lumps and jagged edge.</summary>
    public const float EdgePad = 1.6f;
    /// <summary>The strip's segments along its length (vertices = 2 x (segments + 1)).</summary>
    public const int Segments = 16;
    /// <summary>
    /// The meander (gore round 4, owner: "more spread out instead of locked into straight hard lines"): each band's middle line waves across its axis by <see cref="MeanderWidth"/> of its
    /// half width plus <see cref="MeanderLength"/> of its reach, one wave every <see cref="MeanderWave"/> table units, with a seeded phase per band; none at the root or the tip.
    /// </summary>
    public const float MeanderWidth = 0.25f, MeanderLength = 0.006f, MeanderWave = 1.4f;

    /// <summary>The meander's offset across the band (table units) at share <paramref name="u"/> of its reach (<see cref="MeanderWidth"/>).</summary>
    public static float Meander(BandAt b, float u) =>
        (MeanderWidth * b.HalfWidth + MeanderLength * b.Length) * MathF.Sin(MathF.PI * u) * MathF.Sin(MathF.Tau * u * b.Length / MeanderWave + b.Phase);

    /// <summary>
    /// The plane point (table units: x along the exit axis, y across, up-leaning) of strip vertex (<paramref name="u"/> along 0..1, <paramref name="v"/> across -1..1 of the padded
    /// width) of a band (the vertex shader's math): from its root, along its angle, bent by the arc, waved by the meander.
    /// </summary>
    public static (float X, float Y) RibbonPoint(BandAt b, float u, float v)
    {
        float cs = MathF.Cos(b.Angle), sn = MathF.Sin(b.Angle);
        float s = u * b.Length;
        float off = b.Bend * s * s / MathF.Max(b.Length, 0.05f) + Meander(b, u);
        float hw = b.HalfWidth * Profile(u) * EdgePad;
        float across = off + v * hw;
        return (b.Root + cs * s - sn * across, b.Across + sn * s + cs * across);
    }

    // ---- the spray texture (made at startup; nothing comes from footage) ----

    /// <summary>The texture's size (texels a side).</summary>
    public const int FilamentSize = 256;
    /// <summary>
    /// The texture's mapping onto the plane (gore round 4: a soft streaky spray with large jagged tears, not cells or beads). One tile spans, along a band and across it (H):
    /// the flow streaks <see cref="FlowAlongH"/> by <see cref="FlowAcrossH"/> (soft streaks about six times longer than wide, the spray's internal grain), the jagged noise
    /// <see cref="JagAlongH"/> by <see cref="JagAcrossH"/> (the ragged edge of the body and of every tear), the tear blotches <see cref="GapAlongH"/> by <see cref="GapAcrossH"/> (holes
    /// about 0.3 to 0.5 H long and a tenth of H across), and the fine grain <see cref="GrainAlongH"/> by <see cref="GrainAcrossH"/> (a small modulation of the opacity, never a hole).
    /// </summary>
    public const float FlowAlongH = 2.4f, FlowAcrossH = 0.4f, JagAlongH = 0.7f, JagAcrossH = 0.25f, GapAlongH = 4.8f, GapAcrossH = 1.4f, GrainAlongH = 0.6f, GrainAcrossH = 0.3f;

    /// <summary>
    /// The spray texture (RGBA8, <paramref name="size"/>^2, tileable, deterministic for <paramref name="seed"/>): R soft fractal noise (three octaves: 8, 16 and 32 cells a tile; the flow
    /// streaks and the jagged edges, by the mapping), G soft blotches (12 and 24 cells: the tears and the lumpy outline), B fine grain (32 and 64 cells); A 255.
    /// </summary>
    public static byte[] FilamentTexels(int size = FilamentSize, int seed = 1)
    {
        var px = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size, v = y / (float)size;
                float flow = 0.5f * Periodic(u, v, 8, 8, seed + 31) + 0.3f * Periodic(u, v, 16, 16, seed + 32) + 0.2f * Periodic(u, v, 32, 32, seed + 33);
                float blot = 0.7f * Periodic(u, v, 12, 12, seed + 14) + 0.3f * Periodic(u, v, 24, 24, seed + 15);
                float grain = 0.6f * Periodic(u, v, 32, 32, seed + 41) + 0.4f * Periodic(u, v, 64, 64, seed + 42);
                int i = (y * size + x) * 4;
                px[i] = ToByte(Smooth(0.2f, 0.8f, flow)); px[i + 1] = ToByte(Smooth(0.22f, 0.78f, blot)); px[i + 2] = ToByte(Smooth(0.15f, 0.85f, grain)); px[i + 3] = 255;
            }
        return px;
        static byte ToByte(float f) => (byte)Math.Clamp(MathF.Round(f * 255f), 0f, 255f);
    }

    /// <summary>Value noise on a lattice of <paramref name="cx"/> by <paramref name="cy"/> cells that wraps at the tile's edges.</summary>
    static float Periodic(float u, float v, int cx, int cy, int seed)
    {
        float fx = u * cx, fy = v * cy;
        int ix = (int)MathF.Floor(fx), iy = (int)MathF.Floor(fy);
        float tx = fx - ix, ty = fy - iy;
        tx = tx * tx * (3f - 2f * tx); ty = ty * ty * (3f - 2f * ty);
        float H(int a, int b) => Hash01(seed * 7919 + ((a % cx + cx) % cx) * 92821 + ((b % cy + cy) % cy) * 68917, 3);
        float a0 = H(ix, iy) + (H(ix + 1, iy) - H(ix, iy)) * tx;
        float a1 = H(ix, iy + 1) + (H(ix + 1, iy + 1) - H(ix, iy + 1)) * tx;
        return a0 + (a1 - a0) * ty;
    }

    /// <summary>The texture at (u, v) (wrapping, bilinear), each channel 0..1: flow noise, blotch, grain.</summary>
    public static (float Fil, float Blot, float Fine) TexSample(byte[] px, int size, float u, float v)
    {
        float fx = (u - MathF.Floor(u)) * size - 0.5f, fy = (v - MathF.Floor(v)) * size - 0.5f;
        int x0 = (int)MathF.Floor(fx), y0 = (int)MathF.Floor(fy);
        float tx = fx - x0, ty = fy - y0;
        float C(int ch) {
            float T(int x, int y) => px[((((y % size) + size) % size) * size + (((x % size) + size) % size)) * 4 + ch] / 255f;
            float a = T(x0, y0) + (T(x0 + 1, y0) - T(x0, y0)) * tx;
            float b = T(x0, y0 + 1) + (T(x0 + 1, y0 + 1) - T(x0, y0 + 1)) * tx;
            return a + (b - a) * ty;
        }
        return (C(0), C(1), C(2));
    }

    // ---- one texel of a band (the fragment's math) ----

    /// <summary>A band texel: its opacity (translucent, at most <see cref="AlphaMax"/>), the body's share there, whether the tears keep it (0 torn .. 1 kept), and its density (the deeper red's share).</summary>
    public readonly record struct Texel(float Alpha, float Body, float Keep, float Density);

    /// <summary>
    /// The soft body (gore round 4): full opacity out to <see cref="BodyFrom"/> of the half width (less as the key's <see cref="Key.Haze"/> grows), thinning to nothing at the edge; the
    /// edge moved in and out by the lumps (<see cref="LumpDepth"/> over about 1 / <see cref="LumpAlong"/> H) and by the jagged noise (<see cref="JagEdge"/>).
    /// </summary>
    public const float BodyFrom = 0.2f, LumpDepth = 0.35f, LumpAlong = 0.9f, JagEdge = 0.8f;
    /// <summary>
    /// The large jagged tears (owner 2026-11-26: "large jagged gaps the way the reference does"): a texel is torn where the tear blotches (and a little of the flow) fall under 1 - Fill,
    /// their edge made ragged by the jagged noise (<see cref="TearJag"/>, growing with the key's grit), over a short soft step (<see cref="TearSoft"/>).
    /// </summary>
    public const float TearJag = 0.45f, TearSoft = 0.035f;
    /// <summary>The flow streaks' share of the opacity (floor + (1 - floor) x flow) and the fine grain's (+- half of <see cref="GrainGain"/>).</summary>
    public const float FlowFloor = 0.25f, GrainGain = 0.5f;
    /// <summary>As the key's haze grows the flow's floor rises to <see cref="HazeFlowFloor"/> and the grain's share falls by <see cref="HazeGrainCut"/>: the late frames thin to an even haze, not specks.</summary>
    public const float HazeFlowFloor = 0.65f, HazeGrainCut = 0.7f;
    /// <summary>The opacity's gain and its cap (the blood is translucent: the ground always shows through a little).</summary>
    public const float AlphaGain = 1.15f, AlphaMax = 0.85f;
    /// <summary>The root (frames 0 to 4): the first <see cref="RootShare"/> of every band is kept whole by the key's root strength, so the bands leave the wound as one mass.</summary>
    public const float RootShare = 0.3f;
    /// <summary>The tip hold (frames 5 to 9): the far end of a band keeps a patch while the tears break the rest (the reference's exit holds near 2 H until frame 9).</summary>
    public const float TipHold = 0.2f;
    /// <summary>The opacity the scoring tools' red mask starts to see over the grey backdrop (about 0.08 red excess); the measure counts texels at or above it.</summary>
    public const float MaskAlpha = 0.14f;

    /// <summary>
    /// The texel at (<paramref name="u"/> along 0..1, <paramref name="v"/> across: 1 at the body's nominal edge, the meander already taken out) of band <paramref name="band"/> at key
    /// <paramref name="k"/> (the fragment shader's math): the soft body with its lumpy, jagged edge, the tapered root and tip, the outer fade, the large jagged tears against 1 - Fill
    /// (the root and the tip held), the flow streaks and the grain in the opacity, capped translucent.
    /// </summary>
    public static Texel TexelAt(Key k, BandAt b, Band band, float u, float v, int seed, byte[] tex, int size)
    {
        float s = u * b.Length;
        float av = MathF.Abs(v);
        float hwv = v * b.HalfWidth;   // across in table units
        float ou = ShaderHash(seed, 50 + (int)band), ov = ShaderHash(seed, 54 + (int)band);
        float flow = TexSample(tex, size, s / FlowAlongH + ou, hwv / FlowAcrossH + ov).Fil;
        float jag = TexSample(tex, size, s / JagAlongH + ou * 1.9f, hwv / JagAcrossH + ov * 1.3f).Fil;
        float gap = TexSample(tex, size, s / GapAlongH + ou * 3.1f, hwv / GapAcrossH + ov * 2.3f).Blot;
        float grain = TexSample(tex, size, s / GrainAlongH + ou * 1.3f, hwv / GrainAcrossH + ov * 1.7f).Fine;
        float lump = TexSample(tex, size, s * LumpAlong + ou * 2f, (v > 0f ? 0.3f : 0.7f) + ov).Blot;
        float d = av + LumpDepth * (lump - 0.5f) + JagEdge * (jag - 0.5f) * MathF.Min(av + 0.3f, 1f);
        float body = 1f - Smooth(BodyFrom * (1f - 0.7f * k.Haze), 1f, d);
        float along = Smooth(0f, 0.06f, u) * (1f - Smooth(0.72f, 1f, u + 0.15f * (gap - 0.5f)));
        float outer = 1f - k.Outer * Smooth(0.45f, 1f, u);
        float thr = 1f - k.Fill;
        float tn = 0.75f * gap + 0.25f * flow + TearJag * (0.5f + k.Grit) * (jag - 0.5f);
        float keep = Smooth(thr - TearSoft, thr + TearSoft, tn);
        float rootHeld = k.Root * (1f - Smooth(0.6f * RootShare, RootShare, u));
        float tipHeld = TipHold * (1f - k.Root) * Smooth(0.7f, 0.85f, u) * Smooth(0.35f, 0.65f, flow) * Smooth(0f, 0.1f, k.Fill);
        keep = MathF.Max(keep, MathF.Max(rootHeld, tipHeld));
        float ff = FlowFloor + (HazeFlowFloor - FlowFloor) * k.Haze;   // the late haze evener (no breaking into specks)
        float a = k.Opacity * b.Alpha * body * along * outer * keep * (ff + (1f - ff) * flow) * (1f + GrainGain * (1f - HazeGrainCut * k.Haze) * (grain - 0.5f));
        a = MathF.Min(AlphaMax, a * AlphaGain);
        float dens = Smooth(0.35f, 0.95f, flow * body) * k.Depth;
        return new Texel(a, body, keep, dens);
    }

    /// <summary>Whether a texel of opacity <paramref name="alpha"/> shows in the scoring tools' mask (<see cref="MaskAlpha"/>).</summary>
    public static bool Shows(float alpha) => alpha >= MaskAlpha;
    /// <summary>The bands a streak draws: all but the lower one, which only a heavy or killing hit (<paramref name="fourth"/>) draws.</summary>
    public static int BandCount(bool fourth) => fourth ? MaxBranches : MaxBranches - 1;
    /// <summary>Whether a streak draws band <paramref name="band"/>.</summary>
    public static bool BandOn(Band band, bool fourth) => band != Band.Lower || fourth;

    /// <summary>
    /// The streak's covered area (table units squared, face-on: the texels at or above <see cref="MaskAlpha"/>), its farthest covered reach ahead of the wound and behind it, the main
    /// band's patches (runs of shown texels along its middle), the mean opacity of the shown texels, the half-fan (half the spread between the area-weighted 5th and 95th percentile
    /// of the shown texels' angles ahead of 0.15 table units, degrees: the scoring tools' measure, face-on), the fill (area over the convex hull) and the share of shown texels at the
    /// opacity cap (fully opaque), at <paramref name="age"/>.
    /// </summary>
    public static (float Area, float ExitReach, float EntryReach, int MainPatches, float MeanAlpha, float HalfFan, float Fill, float Opaque) Measure(float age, int seed, float bend, bool fourth, byte[] tex, int size,
        float widthMul = 1f, int nu = 160, int nv = 48)
    {
        var k = Sample(age);
        float area = 0f, fwd = 0f, back = 0f, sumA = 0f; int nA = 0, patches = 0, opaque = 0;
        var angles = new System.Collections.Generic.List<(float A, float W)>();
        var pts = new System.Collections.Generic.List<(float X, float Y)>();
        if (k.Opacity <= 0f) return (0f, 0f, 0f, 0, 0f, 0f, 0f, 0f);
        for (int bi = 0; bi < MaxBranches; bi++)
        {
            var band = (Band)bi;
            if (!BandOn(band, fourth)) continue;
            var b = BandOf(band, k, seed, bend, widthMul);
            if (b.Length <= 1e-4f || b.Alpha <= 0f) continue;
            var mainLine = new bool[nu];
            for (int iu = 0; iu < nu; iu++)
            {
                float u = (iu + 0.5f) / nu;
                float hw = b.HalfWidth * Profile(u) * EdgePad;
                float dA = b.Length / nu * (2f * hw / nv);
                for (int iv = 0; iv < nv; iv++)
                {
                    float vv = -1f + (iv + 0.5f) * 2f / nv;            // across the padded strip
                    float v = vv * EdgePad;                             // 1 at the body's nominal edge
                    var t = TexelAt(k, b, band, u, v, seed, tex, size);
                    if (iv == nv / 2 && band == Band.Main) mainLine[iu] = Shows(t.Alpha);
                    if (!Shows(t.Alpha)) continue;
                    area += dA; sumA += t.Alpha; nA++;
                    if (t.Alpha >= 0.98f * AlphaMax) opaque++;
                    var (x, y) = RibbonPoint(b, u, vv);
                    if (x > fwd) fwd = x;
                    if (-x > back) back = -x;
                    if (x > 0.15f) angles.Add((MathF.Atan2(y, x) * 180f / MathF.PI, dA));
                    if ((iu + iv) % 3 == 0) pts.Add((x, y));
                }
            }
            if (band == Band.Main) patches = Patches(mainLine);
        }
        float hull = HullArea(pts);
        return (area, fwd, back, patches, nA == 0 ? 0f : sumA / nA, HalfSpread(angles), hull > 1e-6f ? MathF.Min(1f, area / hull) : 0f, nA == 0 ? 0f : opaque / (float)nA);
    }

    /// <summary>The area of the convex hull of <paramref name="pts"/> (monotone chain): the scoring tools' fill is the drawn area over it.</summary>
    static float HullArea(System.Collections.Generic.List<(float X, float Y)> pts)
    {
        if (pts.Count < 3) return 0f;
        pts.Sort((a, b) => a.X != b.X ? a.X.CompareTo(b.X) : a.Y.CompareTo(b.Y));
        var h = new (float X, float Y)[2 * pts.Count];
        int n = 0;
        static float Cross((float X, float Y) o, (float X, float Y) a, (float X, float Y) b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        for (int i = 0; i < pts.Count; i++) { while (n >= 2 && Cross(h[n - 2], h[n - 1], pts[i]) <= 0f) n--; h[n++] = pts[i]; }
        for (int i = pts.Count - 2, t = n + 1; i >= 0; i--) { while (n >= t && Cross(h[n - 2], h[n - 1], pts[i]) <= 0f) n--; h[n++] = pts[i]; }
        float s2 = 0f;
        for (int i = 0; i < n - 1; i++) s2 += h[i].X * h[i + 1].Y - h[i + 1].X * h[i].Y;
        return MathF.Abs(s2) / 2f;
    }

    /// <summary>Half the spread between the area-weighted 5th and 95th percentiles of <paramref name="angles"/>.</summary>
    static float HalfSpread(System.Collections.Generic.List<(float A, float W)> angles)
    {
        if (angles.Count < 15) return 0f;
        angles.Sort((a, b) => a.A.CompareTo(b.A));
        float total = 0f; foreach (var a in angles) total += a.W;
        float P(float q) { float acc = 0f, want = q * total; foreach (var a in angles) { acc += a.W; if (acc >= want) return a.A; } return angles[^1].A; }
        return (P(0.95f) - P(0.05f)) / 2f;
    }

    /// <summary>The patches along a band's middle line: runs of covered samples at least 3 long, gaps under 3 samples bridged.</summary>
    public static int Patches(bool[] line)
    {
        int n = 0, run = 0, gap = 99;
        bool counted = false;
        foreach (bool on in line)
        {
            if (on)
            {
                if (gap >= 3) { run = 0; counted = false; }
                gap = 0; run++;
                if (run >= 3 && !counted) { n++; counted = true; }
            }
            else gap++;
        }
        return n;
    }

    // ---- colour ----

    /// <summary>
    /// The streak's blood (gore round 4; owner 2026-11-26: "Reverse the rule about dark red only ... Allow translucent and opaque that is pink"): a translucent red mixed over whatever
    /// lies behind it (one pass, never additive), the thin spray <see cref="ThinRgb"/> (a light salmon red over a mid grey) and the dense streaks <see cref="DenseRgb"/> (a deeper red),
    /// by the texel's density; times the level's light (<see cref="LightOf"/>: its ambient light and suns), so it is as bright as the level round it and never glows on a dark map. Scene-linear albedo; the same values on both renderers (Compatibility sends them in display form, its extra display-to-linear step).
    /// </summary>
    public static readonly (float R, float G, float B) ThinRgb = (0.18f, 0.012f, 0.01f), DenseRgb = (0.07f, 0.012f, 0.011f);
    /// <summary>
    /// The light on the blood in a plainly lit level, as the colour model takes it (<see cref="LightOf"/> on the capture aid's Classic map; a dark map less). The tests check the colour
    /// at it and round it; the shader starts at it until the view has measured the level.
    /// </summary>
    public const float SceneLight = 2f;
    /// <summary>
    /// Compatibility mixes the blood over the ground in display values (Forward+ in linear light; the captures over the grey backdrop showed green over red about 0.08 lower on
    /// Compatibility): there the albedo's green and blue are moved this share of the way toward its red, so both renderers draw about the same colour over a mid grey.
    /// </summary>
    public const float CompatLift = 0.08f;
    /// <summary>Compatibility's opacity gain (its display-value mix shows a faint red less than Forward+'s linear one: the late frames' tips dropped out first there).</summary>
    public const float CompatAlphaGain = 1.15f;
    /// <summary>The share of a sun the blood takes whatever its plane's facing (the rest by the facing, taken at its mean, a half): a thin spray scatters light.</summary>
    public const float LightWrap = 0.5f;
    /// <summary>The scene light's bounds (a black map still shows the blood dimly; a blinding one never makes it glow), the ambient taken when no environment is known, and the share of a sky's energy taken as ambient (an estimate).</summary>
    public const float SceneLightMin = 0.8f, SceneLightMax = 3f, AmbientFallback = 0.4f, SkyAmbientShare = 0.6f;
    /// <summary>The scene light eases toward its measured target over about this long (s; no popping when a sun turns on or the map changes).</summary>
    public const float LightEaseSeconds = 1f;
    /// <summary>The scene light <paramref name="current"/> eased toward <paramref name="target"/> over <paramref name="dt"/> s (exponential, time constant <see cref="LightEaseSeconds"/>).</summary>
    public static float EaseLight(float current, float target, float dt) => current + (target - current) * (1f - MathF.Exp(-MathF.Max(0f, dt) / LightEaseSeconds));
    /// <summary>A linear colour's luminance (Rec. 709).</summary>
    public static float Luma(float r, float g, float b) => 0.2126f * r + 0.7152f * g + 0.0722f * b;
    /// <summary>
    /// The light on the blood (exposure-aware, gore round 4: unshaded red glowed on dark maps in the gate-4 live clips): the level's ambient light <paramref name="ambient"/> plus its suns
    /// <paramref name="sun"/> (energy x luminance) at the mean wrapped facing share, clamped to <see cref="SceneLightMin"/>..<see cref="SceneLightMax"/>; the map's local lights are left out.
    /// </summary>
    public static float LightOf(float ambient, float sun) => Math.Clamp(ambient + sun * (LightWrap + (1f - LightWrap) * 0.5f), SceneLightMin, SceneLightMax);

    /// <summary>The blood's albedo (scene linear) at <paramref name="density"/> (0 the thin spray .. 1 the dense streaks).</summary>
    public static (float R, float G, float B) Colour(float density)
    {
        float t = Math.Clamp(density, 0f, 1f);
        return (ThinRgb.R + (DenseRgb.R - ThinRgb.R) * t, ThinRgb.G + (DenseRgb.G - ThinRgb.G) * t, ThinRgb.B + (DenseRgb.B - ThinRgb.B) * t);
    }

    /// <summary>
    /// The colour on screen (display values 0..1) of a pixel showing <paramref name="under"/> (display) behind a texel of opacity <paramref name="alpha"/> and
    /// <paramref name="density"/>, lit by <paramref name="light"/> (the scene's light on it, 1 a plainly lit level): mixed in linear light (both renderers blend before the tonemapper; the
    /// model leaves the tonemapper out). The tests check it over white, grey, black and coloured grounds: always red, pink allowed, never white.
    /// </summary>
    public static (float R, float G, float B) Composite((float R, float G, float B) under, float alpha, float density, float light = 1f)
    {
        float a = Math.Clamp(alpha, 0f, 1f);
        var c = Colour(density);
        float M(float u, float b) => ToSrgb(ToLinear(u) * (1f - a) + b * light * a);
        return (M(under.R, c.R), M(under.G, c.G), M(under.B, c.B));
    }

    /// <summary>Linear to display (sRGB) for one channel (HDR values above 1 clip to 1).</summary>
    public static float ToSrgb(float l) { l = Math.Clamp(l, 0f, 1f); return l <= 0.0031308f ? 12.92f * l : 1.055f * MathF.Pow(l, 1f / 2.4f) - 0.055f; }
    /// <summary>Display (sRGB) to linear for one channel.</summary>
    public static float ToLinear(float s) { s = Math.Clamp(s, 0f, 1f); return s <= 0.04045f ? s / 12.92f : MathF.Pow((s + 0.055f) / 1.055f, 2.4f); }
    // ---- pool and budget ----

    /// <summary>The streak pool (ours): <see cref="MaxBranches"/> mesh instances a streak; the oldest streak is reused beyond it.</summary>
    public const int PoolSize = 256;
    /// <summary>The slot of the <paramref name="spawned"/>-th streak (a ring: spawn order is age order, so the slot reused is the oldest).</summary>
    public static int PoolSlot(long spawned, int pool = PoolSize) => (int)(spawned % pool);
    /// <summary>Whether a streak started at <paramref name="start"/> (s on the view's clock, pre-age applied) still shows at <paramref name="now"/>.</summary>
    public static bool Live(double start, double now) => now - start < LifeSeconds && now - start > -2.0;
    /// <summary>Whether a slot started at <paramref name="start"/> is spent at <paramref name="now"/> and is retired (its instances switched off: no replay when the shader's clock wraps).</summary>
    public static bool Spent(double start, double now) => !double.IsNegativeInfinity(start) && now - start >= LifeSeconds;

    /// <summary>
    /// One spray per burst on a victim (repair round 3, reviewer: sustained fire must not restart the streak on every hit, and a hit just after a kill must not replace the kill's): a hit
    /// on a victim whose live streak was last hit less than <see cref="MergeSeconds"/> ago joins that streak instead of starting one (<see cref="Join.Merge"/>; an aged streak is held
    /// back to <see cref="HoldAge"/>, so a burst keeps one spray at its re-expanding peak and it fades once the fire stops), unless it kills a victim whose streak did not, or is heavier
    /// (<see cref="Join.Upgrade"/>: the bigger streak takes the slot and starts over); with none showing it starts its own (<see cref="Join.New"/>); after a pause see
    /// <see cref="HoldUntilAge"/>.
    /// </summary>
    public const double MergeSeconds = 0.25;
    /// <summary>The age (s) a merged hit holds its victim's streak back to (frame 4: the spray grows again while fading).</summary>
    public const float HoldAge = 0.27f;
    /// <summary>
    /// One streak per victim at a time (gore round 4, gate-4 code finding: hits 0.25 to 1.1 s apart stacked up to four streaks on one victim): a hit after a pause on a victim whose
    /// streak still shows holds it (<see cref="Join.Merge"/>) while the streak is younger than this (s; frame 6, still one coherent spray), else replaces it in its slot
    /// (<see cref="Join.Upgrade"/>: the new hit's own direction, started over).
    /// </summary>
    public const double HoldUntilAge = 0.48;
    /// <summary>A joining hit this much bigger than the victim's streak (scale ratio) restarts it at its own, bigger size (gore round 4, as a kill does).</summary>
    public const float HeavierRatio = 1.05f;
    /// <summary>
    /// After a kill, hits on the corpse hold the kill's streak only this long after the killing hit (s; gore round 4 fix, gate-5 finding: fire into a corpse held the kill's streak at
    /// frame 4 for as long as it lasted); later hits are ignored and the kill's streak fades out.
    /// </summary>
    public const double KillHoldSeconds = 0.5;
    /// <summary>What a new hit does on its victim (<see cref="JoinOf"/>): a new streak, held into the running one, the running one replaced in its slot by this hit's, or nothing (a hit on a corpse after <see cref="KillHoldSeconds"/>).</summary>
    public enum Join { New, Merge, Upgrade, Ignore }
    /// <summary>
    /// What a hit at <paramref name="now"/> (killing: <paramref name="lethal"/>; scale <paramref name="scale"/>) does on a victim whose streak started at <paramref name="start"/>, was
    /// last hit at <paramref name="lastHit"/>, killed (<paramref name="lastLethal"/>) or not, at scale <paramref name="lastScale"/>: none showing, a new one; a kill on a streak that did
    /// not kill, or a heavier hit (<see cref="HeavierRatio"/>) on one that did not kill, takes the slot and starts over bigger; a hit within <see cref="MergeSeconds"/> of the last, or
    /// on a streak younger than <see cref="HoldUntilAge"/>, holds it; otherwise it replaces the faded streak in its slot (never a second streak on one victim). On a kill's streak
    /// (<paramref name="lastHit"/> stays the killing hit's time: the view does not move it on a merge into a kill) a hit within <see cref="KillHoldSeconds"/> of the kill holds it, a later one
    /// is ignored (it fades out).
    /// </summary>
    public static Join JoinOf(double start, double lastHit, bool lastLethal, double now, bool lethal, float lastScale = 0f, float scale = 0f)
    {
        if (!Live(start, now)) return Join.New;
        if (lastLethal) return now - lastHit < KillHoldSeconds ? Join.Merge : Join.Ignore;
        if (lethal || scale > lastScale * HeavierRatio) return Join.Upgrade;
        if (now - lastHit < MergeSeconds || now - start < HoldUntilAge) return Join.Merge;
        return Join.Upgrade;
    }
    /// <summary>A merged streak's start: held so its age at <paramref name="now"/> is at most <see cref="HoldAge"/> (a streak still waiting for its tracer keeps its start).</summary>
    public static double HoldStart(double start, double now) => now - start > HoldAge ? now - HoldAge : start;

    /// <summary>The largest metres per table unit in Classic (a lethal streak on a 2 m marine stays within it) and in Warfront (lead 41: about 2.2 m, so a big Ork's streak stays in proportion).</summary>
    public const float MaxUnitMetres = 3f, WarfrontUnitMetres = 2.2f;

    /// <summary>
    /// Warfront's budget (lead decisions, gate repair 9 and the ribbon rebuild; ours): a per-second token bucket for other players' hits (<see cref="WarfrontPerSecond"/>, burst
    /// <see cref="WarfrontBurst"/>; the token taken last, so a hit dropped for another reason costs none), at most one streak per enemy every <see cref="WarfrontEnemySeconds"/> (a killing hit
    /// always: it replaces that enemy's streak), the own hits first and nearest first but at most <see cref="WarfrontOwnPerWindow"/> every <see cref="WarfrontOwnWindow"/> and
    /// <see cref="WarfrontOwnLiveMax"/> showing, at most <see cref="WarfrontLiveMax"/> showing in all, within <see cref="WarfrontMetres"/>, none for a body under <see cref="MinBodyPixels"/>
    /// on screen.
    /// </summary>
    public const float WarfrontPerSecond = 40f, WarfrontBurst = 16f, WarfrontEnemySeconds = 0.15f;
    public const int WarfrontLiveMax = 64, WarfrontOwnLiveMax = 48, WarfrontOwnPerWindow = 7;
    public const double WarfrontOwnWindow = 0.15;
    public const float WarfrontMetres = 45f, MinBodyPixels = 12f;
    /// <summary>A streak closer to the camera than this fades out (m; ours): Classic, and Warfront (lead 41: its near hits filled the screen).</summary>
    public const float NearFadeFrom = 1.2f, NearFadeTo = 3.5f, WarfrontNearFadeFrom = 2.5f, WarfrontNearFadeTo = 6f;

    /// <summary>A token bucket (engine-free): <see cref="Take"/> spends one token when there is one; tokens refill at the rate up to the burst.</summary>
    public sealed class Bucket(float perSecond, float burst)
    {
        double _tokens = burst, _at = double.NaN;
        /// <summary>Whether a token is there at <paramref name="now"/> (refilled; not spent).</summary>
        public bool Has(double now) { Refill(now); return _tokens >= 1.0; }
        public bool Take(double now)
        {
            Refill(now);
            if (_tokens < 1.0) return false;
            _tokens -= 1.0;
            return true;
        }
        void Refill(double now)
        {
            if (double.IsNaN(_at)) _at = now;
            _tokens = Math.Min(burst, _tokens + Math.Max(0.0, now - _at) * perSecond);
            _at = now;
        }
    }

    /// <summary>Whether an enemy last streaked at <paramref name="last"/> may streak again at <paramref name="now"/>.</summary>
    public static bool EnemyReady(double last, double now) => now - last >= WarfrontEnemySeconds;

    /// <summary>
    /// One Warfront streak waiting for the frame's admission (<see cref="AdmitStreaks"/>): the own player's hit or another's, killing or not, its distance (from the camera; for an own
    /// hit with the own-hit order, from the own player's chest), its index in the caller's list; <paramref name="Reticle"/> the frame's own hit under the reticle (gore-cues),
    /// <paramref name="Deferred"/> an own melee hit waiting from an earlier frame (the cleave stagger, <see cref="Stagger{T}"/>).
    /// </summary>
    public readonly record struct StreakAsk(bool Own, bool Lethal, float Distance, int Index, bool Reticle = false, bool Deferred = false);

    // ---- gore-cues (owner 2026-11-30, decisions/2026-11-29-player-feel-batch.md "Item 6 options brief; owner go"; Warfront only, client only, a switch for each piece) ----

    /// <summary>Restore switches and the test aid of gore-cues (each does nothing outside Warfront).</summary>
    public const string OldOwnBloodTokenFlag = "old-own-blood-token", OldAllyBloodTokenFlag = "old-ally-blood-token", OldSharesFlag = "old-streak-shares",
        OldStaggerFlag = "old-cleave-stagger", StaggerArg = "cleave-stagger", OldOwnOrderFlag = "old-own-hit-order", LimitsX2Flag = "warfront-streak-limits-x2";

    /// <summary>Guaranteed shares (owner 2026-11-30): the others' non-killing streaks stop at this many showing, so the own player always has at least 64 - 48 = 16 of the total.</summary>
    public const int WarfrontOthersLiveMax = 48;

    /// <summary>Why <see cref="AdmitStreaks"/> refused an ask (<see cref="None"/>: admitted): the first failing test, in the order total, own window, own showing, others showing, bucket.</summary>
    public enum Refusal : byte { None, Total, OwnWindow, OwnLive, OthersLive, Bucket }

    /// <summary>
    /// The admission's rules: <paramref name="Shares"/> the others' share (<see cref="WarfrontOthersLiveMax"/>), <paramref name="OwnOrder"/> the own-hit order (fresh before waiting by
    /// index, the reticle's hit promoted), <paramref name="Doubled"/> the measurement aid (<see cref="LimitsX2Flag"/>: total, own showing, others showing and the own window doubled).
    /// The default is the admission of before.
    /// </summary>
    public readonly record struct AdmitRules(bool Shares, bool OwnOrder, bool Doubled = false);

    /// <summary>
    /// Cumulative admission counts for the <c>warfront cue priority:</c> log line (asks, admissions incl. kills, kills, refusals by cause; the peaks after a frame's admission).
    /// gore-cues fix 3 (lead 43, QA re-gate on 50c35f65): the <c>Own*</c> counts are the fresh own asks only, each hit counted once; the cleave stagger's waiting hits, offered again
    /// every frame until they leave, count apart in <c>Waiting*</c> (before, every offer of a waiting hit added to <c>OwnAsked</c> and its refusal to <c>OwnRefused*</c>: QA c1-s30
    /// <c>OwnRefusedTotal</c> 559 against 32 hits refused at the total).
    /// </summary>
    public sealed class AdmitCounters
    {
        public long OwnAsked, OwnAdmitted, OwnKills, OwnRefusedTotal, OwnRefusedWindow, OwnRefusedLive;
        /// <summary>gore-cues fix 3: the offers of waiting own hits (one per waiting hit per frame) and their results; <see cref="WaitingAdmitted"/> equals the stagger's Shown.</summary>
        public long WaitingOffers, WaitingAdmitted, WaitingRefusedTotal, WaitingRefusedWindow, WaitingRefusedLive;
        public long OthersAsked, OthersAdmitted, OthersKills, OthersRefusedTotal, OthersRefusedLive, OthersRefusedBucket;
        public long ReticleMarked, ReticlePromoted;
        /// <summary>gore-cues fix 2: own hits taken as killing because their enemy's death came in an earlier batch with the hit's tick (set by the caller).</summary>
        public long OwnLateKills;
        /// <summary>The highest values seen: non-killing own admissions in one window (set by the caller, which knows the window), and the showing counts after a frame's admission
        /// (<see cref="LateLivePeak"/>: the cleave stagger's late streaks still showing, gore-cues fix 2).</summary>
        public int OwnWindowPeak, LiveOwnPeak, LiveOthersPeak, LivePeak, LateLivePeak;
    }

    /// <summary>
    /// The frame's Warfront admission (finding M2, engine-free): the asks sorted own first, killing first, then nearest; a killing hit is always admitted (repair round 3: exempt from
    /// the own window, the own and total live caps and the bucket, though it counts as showing); the other own ones at most <see cref="WarfrontOwnPerWindow"/> in the current window
    /// (<paramref name="ownInWindow"/> already spent) and while fewer than <see cref="WarfrontOwnLiveMax"/> own and <see cref="WarfrontLiveMax"/> in all show (<paramref name="liveOwn"/>,
    /// <paramref name="liveAll"/>, counted up as admitted); the others under the live cap, with <see cref="AdmitRules.Shares"/> under <see cref="WarfrontOthersLiveMax"/> others showing
    /// (gore-cues), and with a token from <paramref name="bucket"/>, taken last (a refusal by another test costs no token). The admitted asks' indices go into <paramref name="admitted"/>
    /// (cleared first; no allocation a frame) in admission order.
    /// gore-cues: with <see cref="AdmitRules.OwnOrder"/>, or when a waiting ask is offered, the order is total (own, killing, fresh before waiting, distance, index); with
    /// <see cref="AdmitRules.OwnOrder"/> the first fresh own non-killing ask marked <see cref="StreakAsk.Reticle"/> at position 2 or later of that run moves to position 1 (kills, the
    /// nearest, the reticle's, the rest nearest first, then the waiting ones). <paramref name="reasons"/>, indexed by <see cref="StreakAsk.Index"/>, receives each ask's
    /// <see cref="Refusal"/>; <paramref name="counters"/> the counts.
    /// gore-cues fix 2 (lead 43, fifth rulings: the own player is never shut out more than before): a fresh own non-killing ask meets the total and the own showing cap without the
    /// cleave stagger's late streaks still showing (<paramref name="liveLate"/>, at most <paramref name="liveOwn"/>; each late one was admitted under both caps, and it never takes a
    /// fresh own hit's place), and with <see cref="AdmitRules.Shares"/> the total never refuses it while fewer than <see cref="WarfrontLiveMax"/> - <see cref="WarfrontOthersLiveMax"/>
    /// (16) of those own show (the others' killing streaks are exempt from their 48 and could squeeze the own share). A waiting ask meets every cap in full. Review L2: with
    /// <see cref="AdmitRules.Shares"/> an other's ask also meets the total without the late streaks, so each side keeps at least 16 of the 64 (a late streak shows over the total). With no waiting ask and
    /// without <see cref="AdmitRules.Shares"/> this is the admission of before.
    /// </summary>
    public static void AdmitStreaks(System.Collections.Generic.List<StreakAsk> asks, int ownInWindow, int liveOwn, int liveAll, Bucket bucket, double now, System.Collections.Generic.List<int> admitted,
        AdmitRules rules = default, Refusal[]? reasons = null, AdmitCounters? counters = null, int liveLate = 0)
    {
        bool deferred = false;
        if (!rules.OwnOrder) for (int i = 0; i < asks.Count && !deferred; i++) deferred = asks[i].Deferred;
        asks.Sort(rules.OwnOrder || deferred ? AskOrderTotal : AskOrder);
        if (rules.OwnOrder) PromoteReticle(asks, counters);
        admitted.Clear();
        int k = rules.Doubled ? 2 : 1;
        int liveMax = WarfrontLiveMax * k, ownLiveMax = WarfrontOwnLiveMax * k, othersLiveMax = WarfrontOthersLiveMax * k, perWindow = WarfrontOwnPerWindow * k;
        int liveOthers = liveAll - liveOwn;
        // follow-up polish: the late discount is capped at the own showing and at the own showing cap (merged late admissions count too), so the total is passed by at most 48
        int late = Math.Clamp(liveLate, 0, Math.Min(Math.Max(0, liveOwn), ownLiveMax)), ownReserve = liveMax - othersLiveMax;
        foreach (var a in asks)
        {
            var why = Refusal.None;
            if (!a.Lethal)
            {
                bool fresh = a.Own && !a.Deferred;
                // review L2: with the shares, an other's ask meets the total without the late streaks too, so the others keep their 16 when the own side shows 48 plus late ones
                int all = fresh || (rules.Shares && !a.Own) ? liveAll - late : liveAll, mine = fresh ? liveOwn - late : liveOwn;
                bool reserved = fresh && rules.Shares && mine < ownReserve;
                if (all >= liveMax && !reserved) why = Refusal.Total;
                else if (a.Own)
                {
                    if (ownInWindow >= perWindow) why = Refusal.OwnWindow;
                    else if (mine >= ownLiveMax) why = Refusal.OwnLive;
                }
                else if (rules.Shares && liveOthers >= othersLiveMax) why = Refusal.OthersLive;
                else if (!bucket.Take(now)) why = Refusal.Bucket;
            }
            if (reasons is not null) reasons[a.Index] = why;
            if (counters is not null) CountAsk(counters, a, why);
            if (why != Refusal.None) continue;
            if (a.Own) { ownInWindow++; liveOwn++; if (a.Deferred) late++; } else liveOthers++;
            liveAll++;
            admitted.Add(a.Index);
        }
        if (counters is not null)
        {
            counters.LateLivePeak = Math.Max(counters.LateLivePeak, late);
            counters.LiveOwnPeak = Math.Max(counters.LiveOwnPeak, liveOwn);
            counters.LiveOthersPeak = Math.Max(counters.LiveOthersPeak, liveOthers);
            counters.LivePeak = Math.Max(counters.LivePeak, liveAll);
        }
    }
    /// <summary><see cref="AdmitStreaks(System.Collections.Generic.List{StreakAsk}, int, int, int, Bucket, double, System.Collections.Generic.List{int}, AdmitRules, Refusal[], AdmitCounters)"/> into a new list (tests).</summary>
    public static System.Collections.Generic.List<int> AdmitStreaks(System.Collections.Generic.List<StreakAsk> asks, int ownInWindow, int liveOwn, int liveAll, Bucket bucket, double now)
    {
        var admitted = new System.Collections.Generic.List<int>();
        AdmitStreaks(asks, ownInWindow, liveOwn, liveAll, bucket, now, admitted);
        return admitted;
    }
    /// <summary>The order of before (own, killing, distance; equal keys keep the sort's order): used only with the own-hit order off and no waiting ask.</summary>
    static readonly Comparison<StreakAsk> AskOrder = (a, b) => a.Own != b.Own ? (a.Own ? -1 : 1) : a.Lethal != b.Lethal ? (a.Lethal ? -1 : 1) : a.Distance.CompareTo(b.Distance);
    /// <summary>gore-cues: a total order (own, killing, fresh before waiting, distance, index): equal keys never depend on the input order.</summary>
    static readonly Comparison<StreakAsk> AskOrderTotal = (a, b) =>
        a.Own != b.Own ? (a.Own ? -1 : 1)
        : a.Lethal != b.Lethal ? (a.Lethal ? -1 : 1)
        : a.Deferred != b.Deferred ? (a.Deferred ? 1 : -1)
        : a.Distance != b.Distance ? a.Distance.CompareTo(b.Distance)
        : a.Index.CompareTo(b.Index);

    /// <summary>Moves the first reticle ask of the sorted fresh own non-killing run from position 2 or later to position 1 (in place).</summary>
    static void PromoteReticle(System.Collections.Generic.List<StreakAsk> asks, AdmitCounters? counters)
    {
        int start = -1, end = -1;
        for (int i = 0; i < asks.Count; i++)
        {
            var a = asks[i];
            if (a.Own && !a.Lethal && !a.Deferred) { if (start < 0) start = i; end = i + 1; }
            else if (start >= 0) break;
        }
        if (start < 0) return;
        if (counters is not null) for (int i = start; i < end; i++) if (asks[i].Reticle) counters.ReticleMarked++;
        for (int r = start + 2; r < end; r++)
        {
            if (!asks[r].Reticle) continue;
            var moved = asks[r];
            for (int j = r; j > start + 1; j--) asks[j] = asks[j - 1];
            asks[start + 1] = moved;
            if (counters is not null) counters.ReticlePromoted++;
            return;
        }
    }

    static void CountAsk(AdmitCounters c, in StreakAsk a, Refusal why)
    {
        if (a.Own && a.Deferred)
        {
            c.WaitingOffers++;
            switch (why)
            {
                case Refusal.None: c.WaitingAdmitted++; break;
                case Refusal.Total: c.WaitingRefusedTotal++; break;
                case Refusal.OwnWindow: c.WaitingRefusedWindow++; break;
                default: c.WaitingRefusedLive++; break;
            }
        }
        else if (a.Own)
        {
            c.OwnAsked++;
            switch (why)
            {
                case Refusal.None: c.OwnAdmitted++; if (a.Lethal) c.OwnKills++; break;
                case Refusal.Total: c.OwnRefusedTotal++; break;
                case Refusal.OwnWindow: c.OwnRefusedWindow++; break;
                default: c.OwnRefusedLive++; break;
            }
        }
        else
        {
            c.OthersAsked++;
            switch (why)
            {
                case Refusal.None: c.OthersAdmitted++; if (a.Lethal) c.OthersKills++; break;
                case Refusal.Total: c.OthersRefusedTotal++; break;
                case Refusal.OthersLive: c.OthersRefusedLive++; break;
                default: c.OthersRefusedBucket++; break;
            }
        }
    }

    /// <summary>"Under the reticle" (gore-cues; ours, provisional): a chest point within this many metres of the drawn camera's centre ray, in front of the camera.</summary>
    public const float WarfrontReticleMetres = 1.0f;

    /// <summary>The distance (m) of <paramref name="point"/> from the ray from <paramref name="origin"/> along <paramref name="direction"/>; <paramref name="along"/> the distance along it; +infinity behind the origin.</summary>
    public static float ReticleMiss(Vector3 origin, Vector3 direction, Vector3 point, out float along)
    {
        var d = direction.LengthSquared() > 1e-12f ? Vector3.Normalize(direction) : -Vector3.UnitZ;
        var to = point - origin;
        along = Vector3.Dot(to, d);
        if (!(along > 0f)) return float.PositiveInfinity;
        return (to - d * along).Length();
    }

    /// <summary>The point closest to the ray within <see cref="WarfrontReticleMetres"/> (ties: the nearer along the ray, then the first); -1 for none.</summary>
    public static int PickReticle(System.Collections.Generic.IReadOnlyList<Vector3> points, Vector3 origin, Vector3 direction)
    {
        int best = -1; float bestMiss = float.PositiveInfinity, bestAlong = float.PositiveInfinity;
        for (int i = 0; i < points.Count; i++)
        {
            float miss = ReticleMiss(origin, direction, points[i], out float along);
            if (!(miss <= WarfrontReticleMetres)) continue;
            if (miss < bestMiss || miss == bestMiss && along < bestAlong) { best = i; bestMiss = miss; bestAlong = along; }
        }
        return best;
    }

    /// <summary>
    /// Whether a hit takes a token from the Musou gore budget before its blood (gore-cues, owner 2026-11-30: "P1 for your hits", "P1 for allies"). Always, except in Warfront for an
    /// own or an allied Marine's hit that plays no Ork blood (a melee hit, marker 3, or marker 0): it keeps the token for a hit that does. Fire support ("other") and Musou alone:
    /// always. <paramref name="source"/>: 0 own, 1 ally, 2 other (MusouGoreSource's values). <paramref name="oldBudget"/> (<c>--musou-old-gore-budget</c>) restores both.
    /// </summary>
    public static bool BloodTokenTaken(ContentExtras extras, bool oldOwn, bool oldAlly, bool oldBudget, int source, bool orkBloodOn, int value, int player)
    {
        if (!extras.HasFlag(ContentExtras.Warfront) || oldBudget || !orkBloodOn) return true;
        if (source == 0 ? oldOwn : source == 1 ? oldAlly : true) return true;
        return value is 1 or 2 && player != 0;
    }

    /// <summary>
    /// gore-cues fix 2: whether a hit whose death was not in its own batch still killed: an own hit (with the own-hit order, <paramref name="oldOrder"/> false) and a death of its enemy
    /// seen earlier at the hit's own tick (<paramref name="deathTick"/>; null: none remembered). The server records a kill's hit and death in one tick and never hits a dying enemy;
    /// its send window sends deaths first, so a crowded tick's killing hit can come a batch or more after the death.
    /// </summary>
    public static bool LateKill(bool own, bool oldOrder, uint? deathTick, uint hitTick) => own && !oldOrder && deathTick == hitTick;

    /// <summary>The cleave stagger's default (s) until the owner picks from the clips (lead 43 ruling, 2026-11-30): one further window.</summary>
    public const double StaggerDefaultSeconds = 0.15;
    /// <summary>The hard age limit of a waiting hit is the stagger time plus this (s; ours): one slow frame does not expire it a moment before its window opens.</summary>
    public const double StaggerGraceSeconds = 0.10;

    /// <summary>The stagger time from <c>--cleave-stagger</c>: exactly 0.15 or 0.3 (invariant culture); anything else or absent gives <see cref="StaggerDefaultSeconds"/>.</summary>
    public static double StaggerSeconds(string? arg)
    {
        if (arg is null || !double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double s)) return StaggerDefaultSeconds;
        if (Math.Abs(s - 0.15) < 1e-9) return 0.15;
        if (Math.Abs(s - 0.3) < 1e-9) return 0.3;
        return StaggerDefaultSeconds;
    }

    /// <summary>The further own windows a waiting hit may try: 1 for 0.15 s, 2 for 0.3 s.</summary>
    public static int StaggerWindows(double seconds) => (int)Math.Round(seconds / WarfrontOwnWindow);

    /// <summary>
    /// The most hits the cleave stagger holds at once (gore-cues fix 3; ours): the streak pool's size, as no more streaks can ever show at once. One entry per enemy and the hard age
    /// limit keep the queue far below it in play; 64 (before) overflowed in melee crowds (QA n2-s15: 147 hits pushed out, c1-s30: 20).
    /// </summary>
    public const int StaggerCapacity = PoolSize;

    /// <summary>
    /// Whether a fresh ask refused with <paramref name="why"/> starts waiting in the cleave stagger: an own non-killing melee hit on an Ork shown at the hit, refused by the own window or
    /// (gore-cues fix 3, lead 43: the own player is never shut out more than before) by a cap, the own showing or the total; <paramref name="windows"/> 0 (<c>--old-cleave-stagger</c>)
    /// never. Before fix 3 only the own window started a wait, so in a melee crowd a fresh hit the total refused was dropped while hits the window refused waited and often showed.
    /// </summary>
    public static bool StaggerStarts(int windows, bool own, bool lethal, bool melee, bool wasShown, Refusal why) =>
        windows > 0 && own && !lethal && melee && wasShown && why is Refusal.OwnWindow or Refusal.OwnLive or Refusal.Total;

    /// <summary>
    /// The cleave stagger's queue (gore-cues, owner 2026-11-30: "stagger the gore draw across melee cleaves"; engine-free): an own non-killing melee hit refused by the own window (fix 3:
    /// or a cap) waits here and is offered again each frame until a later admission takes it, its windows are spent, its enemy got a newer streak or is no longer shown, or it passes the
    /// hard age limit. One entry per enemy; at most <paramref name="capacity"/> (the oldest goes). Counts: every entry added is <see cref="Deferred"/> and ends as exactly one of
    /// <see cref="Shown"/>, <see cref="Expired"/>, <see cref="Superseded"/>, <see cref="Gone"/>, <see cref="CapDropped"/>, <see cref="Overflow"/>, or is still waiting.
    /// gore-cues fix 2: a waiting hit refused by a cap (own showing, total) keeps waiting as one refused by the own window does (a showing streak may end before its windows do).
    /// Follow-up (lead 45): a cap refusal or a held frame spends no window, so such a hit can wait up to the hard age limit and ends as <see cref="CapDropped"/> when its age runs out
    /// while its last refusal was a cap; a refusal by the own window at a restart still spends a window (at none left: <see cref="Expired"/>).
    /// gore-cues fix 3 (lead 43, QA re-gate on 50c35f65): a fresh hit refused by a cap starts waiting too (<see cref="StaggerStarts"/>; its start reason in <see cref="Entry.From"/>,
    /// counted in <see cref="FromTotal"/> / <see cref="FromLive"/> and, when shown, <see cref="FromTotalShown"/> / <see cref="FromLiveShown"/>), and the queue holds
    /// <see cref="StaggerCapacity"/> (the streak pool) instead of 64, so a melee crowd's burst no longer pushes waiting hits out (QA n2-s15 Overflow 147, c1-s30 Overflow 20).
    /// </summary>
    public sealed class Stagger<T>(int capacity = StaggerCapacity)
    {
        /// <summary>One waiting hit: <paramref name="From"/> the refusal that started its wait (fix 3); <paramref name="LastCap"/> whether its last refusal was a cap.</summary>
        public readonly record struct Entry(ushort Enemy, double HitAt, int WindowsLeft, T Item, bool LastCap = false, Refusal From = Refusal.OwnWindow);
        readonly int _capacity = Math.Max(1, capacity);
        readonly System.Collections.Generic.List<Entry> _entries = new(Math.Min(Math.Max(1, capacity), 64));
        public int Count => _entries.Count;
        public int Capacity => _capacity;
        public Entry this[int i] => _entries[i];
        public long Deferred, Shown, Expired, Superseded, Gone, CapDropped, Overflow;
        /// <summary>fix 3: the entries started by a refusal at the total or the own showing cap, and how many of them got their streak.</summary>
        public long FromTotal, FromTotalShown, FromLive, FromLiveShown;
        /// <summary>fix 3: the most entries waiting at once (after an add).</summary>
        public int Peak;
        /// <summary>Seconds waited by the shown ones.</summary>
        public double DelaySum;
        /// <summary>Every entry that left without its streak.</summary>
        public long Lost => Expired + Superseded + Gone + CapDropped + Overflow;

        /// <summary>
        /// A refused own melee ask starts waiting (<paramref name="from"/>: the refusal; a cap marks it <see cref="Entry.LastCap"/> from the start). A newer hit on the same enemy replaces
        /// the older entry (Superseded); past the capacity the oldest goes (Overflow).
        /// </summary>
        public void Add(ushort enemy, double hitAt, int windows, T item, Refusal from = Refusal.OwnWindow)
        {
            if (windows <= 0) return;
            for (int i = 0; i < _entries.Count; i++)
                if (_entries[i].Enemy == enemy) { _entries.RemoveAt(i); Superseded++; break; }
            if (_entries.Count >= _capacity) { _entries.RemoveAt(0); Overflow++; }
            _entries.Add(new Entry(enemy, hitAt, windows, item, from != Refusal.OwnWindow, from));
            Deferred++;
            if (from == Refusal.Total) FromTotal++;
            else if (from == Refusal.OwnLive) FromLive++;
            if (_entries.Count > Peak) Peak = _entries.Count;
        }

        /// <summary>
        /// Before a frame's admission: drops the entries whose enemy got a streak after the hit (<paramref name="lastStreakAt"/> later than the hit: Superseded), whose enemy is no
        /// longer shown (Gone), or that are older than <paramref name="maxAge"/> (Expired).
        /// </summary>
        public void Purge(double now, double maxAge, Func<ushort, double> lastStreakAt, Func<ushort, bool> shown)
        {
            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                var e = _entries[i];
                if (lastStreakAt(e.Enemy) > e.HitAt) { _entries.RemoveAt(i); Superseded++; }
                else if (!shown(e.Enemy)) { _entries.RemoveAt(i); Gone++; }
                else if (now - e.HitAt > maxAge) { _entries.RemoveAt(i); if (e.LastCap) CapDropped++; else Expired++; }
            }
        }

        /// <summary>A fresh hit on the entry's enemy took that enemy's one ask this frame: the entry goes (Superseded).</summary>
        public void Supersede(int i) { _entries.RemoveAt(i); Superseded++; }

        /// <summary>
        /// After a frame's admission, for entry <paramref name="i"/> offered with result <paramref name="why"/>: admitted, it goes (Shown, its wait added to <see cref="DelaySum"/>); refused by
        /// the own window it stays, and when this frame restarted the window it loses one; at none left it goes (Expired). Refused by a cap (own showing, total; gore-cues fix 2) it stays
        /// and spends no window (follow-up, lead 45: only an own-window refusal at a restart does), so the hard age limit ends it (<see cref="Purge"/>: CapDropped).
        /// Settle from the last index down: removals do not move the lower entries. Returns whether the entry stays.
        /// </summary>
        public bool Settle(int i, Refusal why, double now, bool windowRestarted)
        {
            var e = _entries[i];
            if (why == Refusal.None)
            {
                _entries.RemoveAt(i); Shown++; DelaySum += now - e.HitAt;
                if (e.From == Refusal.Total) FromTotalShown++;
                else if (e.From == Refusal.OwnLive) FromLiveShown++;
                return false;
            }
            if (why != Refusal.OwnWindow) { _entries[i] = e with { LastCap = true }; return true; }   // a cap spends no window (follow-up); Purge's age limit ends it as CapDropped
            if (windowRestarted && e.WindowsLeft <= 1) { _entries.RemoveAt(i); Expired++; return false; }
            _entries[i] = e with { WindowsLeft = windowRestarted ? e.WindowsLeft - 1 : e.WindowsLeft, LastCap = false };
            return true;
        }
    }

    /// <summary>What the cleave stagger's flush steps read from a fresh or waiting hit (<see cref="OfferWaiting"/>, <see cref="SettleWaiting"/>, <see cref="StartWaiting"/>).</summary>
    public readonly record struct FlushHit(ushort Enemy, bool Own, bool Lethal, bool Melee, bool WasShown, float Distance);

    /// <summary>
    /// The cleave stagger's first flush step, after the fresh asks are chosen (one per enemy): the waiting entries are offered as asks <c>fresh + j</c>; an entry whose enemy already has a
    /// fresh ask this frame is held back (<paramref name="held"/>, review L1: it is settled by that ask's outcome in <see cref="SettleWaiting"/>, never offered beside it).
    /// </summary>
    public static void OfferWaiting<T>(Stagger<T> q, System.Collections.Generic.ISet<ushort> freshEnemies, int fresh, Func<T, FlushHit> hit, System.Collections.Generic.List<StreakAsk> asks, bool[] held)
    {
        for (int j = 0; j < q.Count; j++)
        {
            held[j] = freshEnemies.Contains(q[j].Enemy);
            if (!held[j]) asks.Add(new StreakAsk(true, false, hit(q[j].Item).Distance, fresh + j, Deferred: true));
        }
    }

    /// <summary>
    /// The cleave stagger's settling step, after the admission (<paramref name="why"/>: the results, waiting entries at <c>fresh + j</c>): an offered entry by its result
    /// (<see cref="Stagger{T}.Settle"/>); a held one (review L1) goes as Superseded only when its enemy's fresh ask got its streak or itself starts waiting (<see cref="StaggerStarts"/>), and
    /// otherwise waits on as it was, spending no window (follow-up, lead 45: a held entry in the restart frame no longer goes as Expired): a fresh hit that is refused and dropped no longer costs the Ork its waiting streak.
    /// </summary>
    public static void SettleWaiting<T>(Stagger<T> q, System.Collections.Generic.IReadOnlyList<T> fresh, bool[] isAsk, bool[] held, Refusal[] why, Func<T, FlushHit> hit, int windows,
        double now, bool windowRestarted)
    {
        int n = fresh.Count;
        for (int j = q.Count - 1; j >= 0; j--)
        {
            if (!held[j]) { q.Settle(j, why[n + j], now, windowRestarted); continue; }
            ushort enemy = q[j].Enemy;
            bool took = false;
            for (int i = 0; i < n; i++)
            {
                if (!isAsk[i]) continue;
                var h = hit(fresh[i]);
                if (h.Enemy != enemy) continue;
                took = why[i] == Refusal.None || StaggerStarts(windows, h.Own, h.Lethal, h.Melee, h.WasShown, why[i]);
                break;
            }
            if (took) q.Supersede(j);   // else it waits on as it was: a held frame spends no window, a restart frame included (follow-up, lead 45, closing L-a)
        }
    }

    /// <summary>The cleave stagger's last flush step: each fresh ask not admitted starts waiting when <see cref="StaggerStarts"/> says so; returns how many fresh hits were dropped (the rest).</summary>
    public static int StartWaiting<T>(Stagger<T> q, System.Collections.Generic.IReadOnlyList<T> fresh, bool[] isAsk, Refusal[] why, Func<T, FlushHit> hit, Func<T, double> hitAt, int windows)
    {
        int dropped = 0;
        for (int i = 0; i < fresh.Count; i++)
        {
            if (isAsk[i] && why[i] == Refusal.None) continue;
            var h = hit(fresh[i]);
            if (isAsk[i] && StaggerStarts(windows, h.Own, h.Lethal, h.Melee, h.WasShown, why[i])) q.Add(h.Enemy, hitAt(fresh[i]), windows, fresh[i], why[i]);
            else dropped++;
        }
        return dropped;
    }

    /// <summary>A body <paramref name="height"/> m tall at <paramref name="distance"/> m, seen with a vertical field of view <paramref name="fovYDegrees"/> on a <paramref name="screenHeight"/>-pixel view: its height in pixels.</summary>
    public static float ProjectedPixels(float height, float distance, float fovYDegrees, float screenHeight) =>
        distance <= 0.01f ? float.PositiveInfinity : height / (2f * distance * MathF.Tan(fovYDegrees * MathF.PI / 360f)) * screenHeight;

    static float Smooth(float a, float b, float x) { float t = Math.Clamp((x - a) / (b - a), 0f, 1f); return t * t * (3f - 2f * t); }
}
