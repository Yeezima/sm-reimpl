using System.Numerics;
using SmContent.Extras.AddedEquipment;
using SmSim;
using SmSim.Extras.AddedEquipment;

namespace SmNet.Tests.Extras.AddedEquipment.Smoke;

/// <summary>
/// stims-1213 T3: the smoke grenade (Classic Extended; docs/added-content.md section 21). The throw is the frag's to the tick and the point with no hit or damage; its detonation makes a cloud
/// (centre, start, end), the clouds grow, stay opaque and thin on <see cref="SmokeRules"/>' times, at most <see cref="AddedEquipmentRules.MaxSmokeClouds"/> live, gone at their end; sight lines
/// (the bots' <c>SightBlocked</c> and the client's hidden enemy tags) are blocked through the core and not beside it, a point inside sees nothing outside, arm's length always sees; outside
/// Classic Extended no cloud. Synthetic configs only (the frag of <see cref="GrenadeTests"/>, renamed as the install's).
/// </summary>
public class SmokeTests
{
    static readonly ThrownSpec Frag = GrenadeTests.Frag with { Name = AddedEquipmentItems.FragFile };

    /// <summary>Stim 0, frag 1, then the added items: smoke 2, stealth 3, overshield 4.</summary>
    static SimConfig Extended => AddedEquipmentItems.Append(StimTests.Config with { Thrown = [StimTests.Config.Thrown[0], Frag] }, null) with { Extras = ContentExtras.All };

    const int SmokeItem = 2, FragItem = 1;

    /// <summary>tuning-panel M3e: the rules read the config's tunables; these tests use the defaults (the old constants).</summary>
    static readonly AddedEquipmentTuning T = AddedEquipmentTuning.Default;

    static World Arena(SimConfig c, int equipment, int throwers = 1)
    {
        var spawns = Enumerable.Range(0, throwers + 1).Select(i => new SpawnPoint(new Vector3(i * 6f, i == throwers ? 80f : 0f, 0f), 0f)).ToArray();
        var w = new World(c, null, spawns);
        for (int i = 1; i <= throwers; i++) w.Spawn(i, 0, equipmentChoice: equipment);
        w.Spawn(100, 1, equipmentChoice: 0);
        return w;
    }

    /// <summary>One tick: every thrower presses the equipment on <paramref name="press"/>.</summary>
    static void Step(World w, bool press) =>
        w.Step(id => new PlayerInput(0, 0f, 0f, id == 100 ? MathF.PI : 0f, press && id != 100 ? InputButtons.Grenade : InputButtons.None) with { ViewTick = w.Tick });

    /// <summary>Steps until the first detonation (at most 400 ticks): the projectile's points per tick and the detonation.</summary>
    static (List<Vector3> Path, DetonationEvent Detonation) ThrowAndWatch(World w)
    {
        var path = new List<Vector3>();
        for (int k = 0; k < 400; k++)
        {
            Step(w, k == 0);
            if (w.LastDetonations.Count > 0) return (path, w.LastDetonations[0]);
            if (w.Projectiles.Count > 0) path.Add(w.Projectiles[0].Position);
        }
        throw new Xunit.Sdk.XunitException("no detonation in 400 ticks");
    }

    [Fact]
    public void The_smoke_grenade_flies_and_bounces_as_the_frag_to_the_tick_and_deals_nothing()
    {
        var (fragPath, fragBlast) = ThrowAndWatch(Arena(Extended, FragItem));
        var smokeWorld = Arena(Extended, SmokeItem);
        var (smokePath, smokeBlast) = ThrowAndWatch(smokeWorld);
        Assert.True(fragPath.Count > 10);
        Assert.Equal(fragPath, smokePath);   // the same points, tick for tick
        Assert.Equal((fragBlast.Tick, fragBlast.Position), (smokeBlast.Tick, smokeBlast.Position));
        Assert.True(fragBlast.Radius > 0f);
        Assert.Equal((0f, 0, 0f, 0f, 0), (smokeBlast.Radius, smokeBlast.Victims, smokeBlast.ShieldDamage, smokeBlast.HealthDamage, smokeBlast.Kills));
        Assert.Equal(Extended.HealthMax, smokeWorld.Players[1].Health);   // the thrower stands near nothing that hurts
    }

    [Fact]
    public void A_smoke_detonation_makes_a_cloud_above_its_point_for_15_seconds_and_a_frag_makes_none()
    {
        var c = Extended;
        var w = Arena(c, SmokeItem);
        var (_, blast) = ThrowAndWatch(w);
        var cloud = Assert.Single(w.SmokeClouds);
        Assert.Equal(blast.Position + new Vector3(0f, 0f, T.SmokeLift), cloud.Centre);
        Assert.Equal((blast.Tick, blast.Tick + 15u * (uint)c.TickRate), (cloud.StartTick, cloud.EndTick));
        Assert.Equal((cloud, 1), Assert.Single(w.SmokeCloudsMadeThisTick));
        // Live to its last tick, gone at its end.
        while (w.Tick + 1 < cloud.EndTick) Step(w, false);
        Assert.Single(w.SmokeClouds);
        Step(w, false);
        Assert.Empty(w.SmokeClouds);
        Assert.Equal(1, w.SmokeCloudsMade);

        var frag = Arena(c, FragItem);
        ThrowAndWatch(frag);
        Assert.Empty(frag.SmokeClouds);
    }

    [Fact]
    public void Outside_Classic_Extended_a_smoke_detonation_makes_no_cloud()
    {
        foreach (var extras in new[] { ContentExtras.None, ContentExtras.All & ~ContentExtras.FirstShot, ContentExtras.Musou })
        {
            var w = Arena(Extended with { Extras = extras }, SmokeItem);
            ThrowAndWatch(w);
            Assert.Empty(w.SmokeClouds);
            Assert.Equal(0, w.SmokeCloudsMade);
        }
    }

    [Fact]
    public void At_most_16_clouds_live_and_the_oldest_goes()
    {
        var w = Arena(Extended, SmokeItem, throwers: AddedEquipmentRules.MaxSmokeClouds + 1);
        ThrowAndWatch(w);
        for (int k = 0; k < 60 && w.SmokeCloudsMade < AddedEquipmentRules.MaxSmokeClouds + 1; k++) Step(w, false);
        Assert.Equal(AddedEquipmentRules.MaxSmokeClouds + 1, w.SmokeCloudsMade);
        Assert.Equal(AddedEquipmentRules.MaxSmokeClouds, w.SmokeClouds.Count);
        Assert.DoesNotContain(w.SmokeClouds, c => c.Id == 1);   // the first made went
        Assert.Equal(Enumerable.Range(2, AddedEquipmentRules.MaxSmokeClouds).Select(i => (ushort)i), w.SmokeClouds.Select(c => c.Id));
    }

    [Fact]
    public void The_cloud_grows_over_1_s_is_opaque_to_14_s_and_gone_at_15_s()
    {
        Assert.Equal(0f, SmokeRules.Radius(0f, T));
        Assert.Equal(0.75f * T.SmokeRadius, SmokeRules.Radius(0.5f, T), 4);   // eased out: three quarters at half time
        Assert.Equal(T.SmokeRadius, SmokeRules.Radius(1f, T));
        Assert.Equal(T.SmokeRadius, SmokeRules.Radius(14.9f, T));
        Assert.Equal(5.85f, AddedEquipmentRules.DefaultSmokeRadius);   // fog-glow-1218 T6: 30 % bigger than 4.5 m
        Assert.Equal(11.7f, 2f * T.SmokeRadius, 4);   // 11.7 m across
        Assert.Equal((1f, 1f, 1f), (SmokeRules.Opacity(0f, T), SmokeRules.Opacity(7f, T), SmokeRules.Opacity(14f, T)));
        Assert.Equal(0.5f, SmokeRules.Opacity(14.5f, T), 4);
        Assert.Equal((0f, 0f), (SmokeRules.Opacity(15f, T), SmokeRules.Opacity(-0.1f, T)));
        // The core blocks from the first instant to halfway through the thinning.
        Assert.True(SmokeRules.CoreRadius(0.01f, T) > 0f);
        Assert.Equal(T.SmokeRadius * T.SmokeCoreFraction, SmokeRules.CoreRadius(10f, T), 4);
        Assert.True(SmokeRules.CoreRadius(14.49f, T) > 0f);
        Assert.Equal(0f, SmokeRules.CoreRadius(14.6f, T));
        // Ages from ticks (30 Hz).
        var cloud = new SmokeCloud(1, Vector3.Zero, 300, 750);
        Assert.Equal(1f, SmokeRules.Age(cloud, 330, 30), 4);
        Assert.Equal(-1f, SmokeRules.Age(cloud, 270, 30), 4);
    }

    [Fact]
    public void Sight_is_blocked_through_the_core_and_from_inside_but_not_beside_it_or_at_arms_length()
    {
        var cloud = new SmokeCloud(1, new Vector3(0f, 10f, 1.2f), 0, 450);
        SmokeCloud[] clouds = [cloud];
        double tick = 150;   // 5 s: full size, opaque
        Vector3 eye = new(0f, 0f, 1.6f), beyond = new(0f, 20f, 1.2f);
        Assert.True(SmokeRules.SightBlocked(clouds, eye, beyond, tick, 30, T));   // straight through the middle
        Assert.True(SmokeRules.SightBlocked(clouds, beyond, eye, tick, 30, T));   // either way
        Assert.True(SmokeRules.SightBlocked(clouds, eye, new Vector3(6f, 20f, 1.2f), tick, 30, T));   // the wider core covers the former gap
        Assert.False(SmokeRules.SightBlocked(clouds, eye, new Vector3(12f, 20f, 1.2f), tick, 30, T));   // passes outside the wider core (5.15 m from the centre; 9 m before fog-glow-1218 T6's 5.85 m cloud)
        Assert.False(SmokeRules.SightBlocked(clouds, eye, new Vector3(0f, 5f, 1.2f), tick, 30, T));   // short of the cloud
        Assert.True(SmokeRules.SightBlocked(clouds, cloud.Centre, eye, tick, 30, T));   // from inside: nothing outside
        Assert.True(SmokeRules.SightBlocked(clouds, cloud.Centre + new Vector3(0.5f, 0f, 0f), cloud.Centre + new Vector3(-1.5f, 0.5f, 0f), tick, 30, T));   // 2.06 m inside: blocked
        Assert.False(SmokeRules.SightBlocked(clouds, cloud.Centre, cloud.Centre + new Vector3(1.4f, 0f, 0f), tick, 30, T));   // arm's length
        Assert.False(SmokeRules.SightBlocked(clouds, eye, beyond, 435, 30, T));   // 14.5 s: thin enough
        Assert.True(SmokeRules.SightBlocked(clouds, eye, beyond, 434, 30, T));
        Assert.False(SmokeRules.SightBlocked(clouds, eye, beyond, 460, 30, T));   // gone
        Assert.False(SmokeRules.SightBlocked([], eye, beyond, tick, 30, T));
        // The camera's grey: full in the core, none outside, rising across the rim, scaled by the opacity.
        Assert.Equal(1f, SmokeRules.Inside(cloud, cloud.Centre, tick, 30, T));
        Assert.Equal(0f, SmokeRules.Inside(cloud, eye, tick, 30, T));
        Assert.InRange(SmokeRules.Inside(cloud, cloud.Centre + new Vector3(0.92f * T.SmokeRadius, 0f, 0f), tick, 30, T), 0.01f, 0.99f);   // in the rim
        Assert.Equal(0.5f, SmokeRules.Inside(cloud, cloud.Centre, 435, 30, T), 3);
    }

    [Theory]
    [InlineData(0.1f)]
    [InlineData(1f)]
    [InlineData(14f)]
    [InlineData(14.25f)]
    public void Screen_opacity_follows_the_opaque_core_and_soft_rim_through_the_fade(float age)
    {
        var cloud = new SmokeCloud(1, Vector3.Zero, 0, 450);
        double tick = age * 30d;
        float radius = SmokeRules.Radius(age, T);
        float opacity = SmokeRules.Opacity(age, T);
        float core = T.SmokeCoreFraction;
        var justInside = Vector3.UnitX * (radius * (core - 0.001f));
        var middleOfRim = Vector3.UnitX * (radius * (1f + core) / 2f);
        Assert.Equal(opacity, SmokeRules.Inside(cloud, justInside, tick, 30, T), 5);
        Assert.Equal(opacity / 2f, SmokeRules.Inside(cloud, middleOfRim, tick, 30, T), 5);
        Assert.Equal(0f, SmokeRules.Inside(cloud, Vector3.UnitX * (radius * 1.001f), tick, 30, T));
    }

    // Engine-free reference for the shader's ray geometry. The live check still has to exercise GPU depth.
    // The drawn-look models below were laid out on the 4.5 m cloud (smoke brief v2): their eyes, pixels and reaches are fixed numbers and the shader
    // math they model scales with its radius uniform, so they keep that reference size (fog-glow-1218 T6 made the cloud 5.85 m).
    const float LookRadius = 4.5f;
    static float LookOuter(float age) => SmokeRules.Radius(age, T) * (LookRadius / T.SmokeRadius);

    static (float Entry, float Exit) SphereSpan(Vector3 eye, Vector3 ray, float radius)
    {
        float along = -Vector3.Dot(eye, ray);
        float halfSpan = MathF.Sqrt(radius * radius - Vector3.Cross(eye, ray).LengthSquared());
        return (along - halfSpan, along + halfSpan);
    }

    [Fact]
    public void Compatibility_core_covers_a_grazing_chord_that_misses_the_old_mesh()
    {
        var cloud = new SmokeCloud(1, Vector3.Zero, 0, 450);
        float k = T.SmokeRadius / LookRadius;   // the 4.5 m layout scaled to the cloud's size (fog-glow-1218 T6)
        Vector3 eye = new Vector3(3.79663f, -2.29091f, 0.37394f) * k, target = new Vector3(3.79663f, 1.5f, 0.37394f) * k;
        const double tick = 150;
        float core = SmokeRules.CoreRadius(SmokeRules.Age(cloud, tick, 30), T);
        float impact = SmokeRules.SegmentDistance(eye, target, cloud.Centre);
        float oldMeshReach = core * MathF.Cos(MathF.PI / 32f);
        Assert.InRange(impact, oldMeshReach + 0.001f, core - 0.001f);
        Assert.True(SmokeRules.Blocks(cloud, eye, target, tick, 30, T));
        var coreSpan = SphereSpan(eye, Vector3.UnitY, core);
        var shellSpan = SphereSpan(eye, Vector3.UnitY, T.SmokeRadius);
        float targetDepth = Vector3.Distance(eye, target);
        Assert.InRange(coreSpan.Entry, 2f * k, 2.04f * k);
        Assert.True(coreSpan.Entry < targetDepth && targetDepth < shellSpan.Exit);
    }

    [Theory]
    [InlineData(4.45f)]
    [InlineData(4.55f)]
    public void Compatibility_fade_uses_entry_depth_and_applies_opacity_once_on_either_side_of_the_rim(float eyeRadius)
    {
        var cloud = new SmokeCloud(1, Vector3.Zero, 0, 450);
        const double tick = 421;
        float age = SmokeRules.Age(cloud, tick, 30);
        float radius = SmokeRules.Radius(age, T), opacity = SmokeRules.Opacity(age, T);
        float k = T.SmokeRadius / LookRadius;   // the 4.5 m layout scaled to the cloud's size (fog-glow-1218 T6)
        Vector3 eye = new(0f, -eyeRadius * k, 0f), target = new(0f, 2.5f * k, 0f);
        float entry = SphereSpan(eye, Vector3.UnitY, SmokeRules.CoreRadius(age, T)).Entry;
        Assert.True(Vector3.Distance(eye, new Vector3(0f, -4.1f * k, 0f)) < entry);
        Assert.True(entry < Vector3.Distance(eye, target));
        Assert.True(Vector3.Distance(eye, target) < SphereSpan(eye, Vector3.UnitY, radius).Exit);
        Assert.True(SmokeRules.Blocks(cloud, eye, target, tick, 30, T));
        float overlay = SmokeRules.Inside(cloud, eye, tick, 30, T);
        float shellAlpha = (opacity - overlay) / (1f - overlay);
        Assert.InRange(overlay, 0f, 0.072f);
        Assert.Equal(0.96667f, overlay + (1f - overlay) * shellAlpha, 5);
    }

    static float Slope(float from, float to, float value)
    {
        float t = Math.Clamp((value - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    static float FeatherCoverage(float impact, float core, float reach) =>
        Slope(2f * core - reach, core, impact) * (1f - Slope(core, reach, impact));

    [Theory]
    [InlineData(0.92f)]
    [InlineData(1f)]
    public void Compatibility_feather_is_continuous_on_the_wall_in_front_of_core_tangency(float reachFraction)
    {
        const float age = 5f;
        float radius = SmokeRules.Radius(age, T), core = SmokeRules.CoreRadius(age, T), reach = radius * reachFraction;
        float k = T.SmokeRadius / LookRadius;   // the 4.5 m layout scaled to the cloud's size (fog-glow-1218 T6)
        Vector3 eye = new(core, -6.5f * k, 0f), justInside = new(core - 0.01f * k, -1f * k, 0f), justOutside = new(core + 0.01f * k, -1f * k, 0f);
        Vector3 inward = Vector3.Normalize(justInside - eye), outward = Vector3.Normalize(justOutside - eye);
        float innerImpact = Vector3.Cross(eye, inward).Length(), outerImpact = Vector3.Cross(eye, outward).Length();
        Assert.True(innerImpact < core && outerImpact > core);

        float innerWall = Vector3.Distance(eye, justInside), outerWall = Vector3.Distance(eye, justOutside);
        // Both feather entries are in front of the wall. The core entry lies behind it on the inner ray.
        Assert.True(SphereSpan(eye, inward, reach).Entry < innerWall);
        Assert.True(SphereSpan(eye, outward, reach).Entry < outerWall);
        Assert.True(SphereSpan(eye, inward, core).Entry > innerWall);
        Assert.InRange(FeatherCoverage(innerImpact, core, reach), 0.995f, 1f);
        Assert.InRange(FeatherCoverage(outerImpact, core, reach), 0.995f, 1f);

        // A nearby surface on a central ray is ahead of the core and receives no silhouette feather.
        Vector3 centralEye = new(0f, -6.5f * k, 0f), foreground = new(0f, -4.1f * k, 0f);
        Assert.True(Vector3.Distance(centralEye, foreground) < SphereSpan(centralEye, Vector3.UnitY, core).Entry);
        Assert.Equal(0f, FeatherCoverage(0f, core, reach));
    }

    [Theory]
    [InlineData(5f)]
    [InlineData(14f + 1f / 30f)]
    [InlineData(14.5f)]
    public void Compatibility_open_sight_keeps_a_closed_core_and_the_same_feather_as_it_fades(float age)
    {
        float radius = SmokeRules.Radius(age, T), core = radius * T.SmokeCoreFraction;
        float opacity = SmokeRules.Opacity(age, T), reach = 0.92f * radius;
        Vector3 innerEye = new(core - 0.01f, -6.5f, 0f), outerEye = new(core + 0.01f, -6.5f, 0f);
        float coreEntry = SphereSpan(innerEye, Vector3.UnitY, core).Entry;
        Assert.InRange(coreEntry, SphereSpan(innerEye, Vector3.UnitY, reach).Entry, 13f);
        Assert.InRange(SphereSpan(outerEye, Vector3.UnitY, reach).Entry, 0f, 13f);
        float justInside = opacity * FeatherCoverage(innerEye.X, core, reach);
        float justOutside = opacity * FeatherCoverage(outerEye.X, core, reach);
        float coreAlpha = opacity >= 1f ? 1f : (opacity - justInside) / (1f - justInside);
        Assert.Equal(opacity, justInside + (1f - justInside) * coreAlpha, 6);
        Assert.InRange(justOutside, opacity * 0.996f, opacity);
    }

    [Fact]
    public void Forward_plus_fading_core_keeps_coverage_for_a_surface_just_inside_its_front()
    {
        var cloud = new SmokeCloud(1, Vector3.Zero, 0, 450);
        const double tick = 421;
        float age = SmokeRules.Age(cloud, tick, 30), coreNow = SmokeRules.CoreRadius(age, T);
        Vector3 eye = new(0f, -6.5f, 0f), inside = new(0f, 0.05f - coreNow, 0f), foreground = new(0f, -0.05f - coreNow, 0f);   // 5 cm either side of the core's front
        float entry = SphereSpan(eye, Vector3.UnitY, SmokeRules.CoreRadius(age, T)).Entry;
        Assert.Equal(0.05f, Vector3.Distance(eye, inside) - entry, 4);
        Assert.Equal(0.05f, entry - Vector3.Distance(eye, foreground), 4);
        Assert.True(SmokeRules.Blocks(cloud, eye, inside, tick, 30, T));
        Assert.False(SmokeRules.Blocks(cloud, eye, foreground, tick, 30, T));
        float outerEntry = SphereSpan(eye, Vector3.UnitY, SmokeRules.Radius(age, T)).Entry;
        float oldOpticalLimit = 1f - MathF.Exp(-5.2f * 1.35f * (Vector3.Distance(eye, inside) - outerEntry) / SmokeRules.Radius(age, T));
        Assert.InRange(oldOpticalLimit, 0.67f, 0.68f);
        Assert.InRange(SmokeRules.Opacity(age, T), 0.966f, 0.967f);
    }

    [Fact]
    public void Vista_haze_character_coverage_and_smoke_use_strict_transparent_draw_order()
    {
        string quality = DeathFadeLayersTests.Src("RenderQuality.cs");
        string materials = DeathFadeLayersTests.Src("MapMaterials.cs");
        string haze = DeathFadeLayersTests.Src("Extras", "Visuals", "FarHaze.cs");
        string smoke = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Smoke", "NetworkView.Smoke.cs");
        int Priority(string name) => DeathFadeLayersTests.Const(quality, $@"public const int {name} = (-?\d+);");
        int cutout = Priority("CutOutPriority"), vista = Priority("VistaPriority"), hazeAndWater = Priority("WaterAndHazePriority");
        int character = Priority("CharacterCutOutPriority"), smokePass = Priority("TransparentEffectPriority");
        Assert.True(cutout < vista && vista < hazeAndWater && hazeAndWater < character && character < smokePass);
        Assert.Equal(0, smokePass); // Same tier as the other transparent effects.
        Assert.Contains("material.RenderPriority = RenderQuality.VistaPriority;", materials);
        Assert.Contains("material.RenderPriority = RenderQuality.WaterAndHazePriority;", materials);
        Assert.Contains("RenderPriority = RenderQuality.WaterAndHazePriority", haze);
        Assert.Contains("material.RenderPriority = RenderQuality.CharacterCutOutPriority;", haze);
        Assert.Contains("Shader = shader, RenderPriority = RenderQuality.TransparentEffectPriority", smoke);
        Assert.Contains("alpha_to_coverage, depth_draw_always", quality);
    }

    [Theory]
    [InlineData(13.99f, 1f)]
    [InlineData(14.01f, 0.99f)]
    [InlineData(14.25f, 0.75f)]
    [InlineData(15f, 0f)]
    public void Earlier_character_coverage_behind_smoke_entry_receives_the_fade(float age, float expectedOpacity)
    {
        Vector3 eye = new(0f, -20f, 0f);
        float entry = ForwardDepthTestDistance(eye, Vector3.UnitY, float.PositiveInfinity);
        Assert.Equal(16.175f, entry, 3);
        Assert.True(15f < entry && 16f < entry); // In front of the cloud and in the near rim.
        Assert.True(entry < 18f && entry < 21f); // Inside the front half and beyond the centre.
        Assert.Equal(expectedOpacity, SmokeRules.Opacity(age, T), 4);
        string volume = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Smoke", "NetworkView.SmokeVolume.cs");
        Assert.DoesNotContain("depth_test_disabled", volume);
        Assert.Contains("cull_front, depth_draw_never", volume);
        Assert.Contains("float live_entry = max(start, entry);", volume);
        Assert.Contains("DEPTH = max(raw_depth, projected_depth(local_to_clip, eye + ray * live_entry));", volume);
    }

    // Distance form of the reversed-depth max in the Forward+ shader.
    static float ForwardDepthTestDistance(Vector3 eye, Vector3 ray, float opaqueDistance)
    {
        float outer = LookRadius, core = outer * T.SmokeCoreFraction;
        float along = -Vector3.Dot(eye, ray);
        float impactSquared = Vector3.Cross(eye, ray).LengthSquared();
        float start = Math.Max(0f, along - MathF.Sqrt(outer * outer - impactSquared));
        float coreEntry = along - MathF.Sqrt(Math.Max(0f, core * core - impactSquared));
        return Math.Min(opaqueDistance, Math.Max(start, coreEntry));
    }

    [Theory]
    [InlineData(5f, 1f)]
    [InlineData(14.01f, 0.99f)]
    public void Forward_plus_keeps_a_covered_cutout_clear_on_both_sides_of_core_tangency(float age, float expectedOpacity)
    {
        float outer = LookOuter(age), core = outer * T.SmokeCoreFraction;
        Vector3 eye = new(core, -6.5f, 0f);
        foreach (var (offset, maxDepthGap) in new[] { (0.01f, 0.31f), (0.0001f, 0.035f) })
        {
            Vector3 innerPatch = new(core - offset, -1f, 0f), outerPatch = new(core + offset, -1f, 0f);
            Vector3 inward = Vector3.Normalize(innerPatch - eye), outward = Vector3.Normalize(outerPatch - eye);
            float innerImpact = Vector3.Cross(eye, inward).Length(), outerImpact = Vector3.Cross(eye, outward).Length();
            Assert.True(innerImpact < core && outerImpact > core);

            float innerLive = Vector3.Distance(eye, innerPatch), outerLive = Vector3.Distance(eye, outerPatch);
            // A covered cut-out writes live depth only. The opaque snapshot sees open space.
            float innerTest = ForwardDepthTestDistance(eye, inward, float.PositiveInfinity);
            float outerTest = ForwardDepthTestDistance(eye, outward, float.PositiveInfinity);
            Assert.InRange(outerTest - innerTest, 0f, maxDepthGap);
            Assert.True(innerLive < innerTest && outerLive < outerTest);

            // On the outside ray the old outer entry passed the same foreground cut-out.
            var shell = SphereSpan(eye, outward, outer);
            Assert.True(shell.Entry < outerLive);
            Assert.True(shell.Exit - outerTest > 0.24f * outer);
            float feather = 1f - Slope(core, core + 0.035f * outer, outerImpact);
            float opacity = SmokeRules.Opacity(age, T);
            Assert.Equal(expectedOpacity, opacity, 4);
            Assert.InRange(opacity * feather, 0.98f * opacity, opacity);

            // A hole keeps the open path. With an opaque wall behind the cut-out, the partial march
            // reaches it through the hole while covered samples still reject that depth.
            Assert.True(innerTest < 9f && outerTest < 9f);
            float opaqueWall = Math.Max(innerLive, outerLive) + 0.10f;
            Assert.True(innerLive < opaqueWall && outerLive < opaqueWall);
            Assert.Equal(opaqueWall, ForwardDepthTestDistance(eye, inward, opaqueWall));
            Assert.Equal(opaqueWall, ForwardDepthTestDistance(eye, outward, opaqueWall));
        }
    }

    static (float Old, float Soft) OpaqueContactCoverage(Vector3 eye, Vector3 surface, float reach)
    {
        float core = LookRadius * T.SmokeCoreFraction;
        Vector3 ray = Vector3.Normalize(surface - eye);
        float depth = Vector3.Distance(eye, surface);
        float impact = Vector3.Cross(eye, ray).Length();
        if (impact >= reach) return (0f, 0f);
        float entry = SphereSpan(eye, ray, reach).Entry;
        float coreEntry = impact < core ? SphereSpan(eye, ray, core).Entry : -Vector3.Dot(eye, ray);
        if (depth < entry) return (0f, 0f);
        if (impact < core && depth >= coreEntry) return (1f, 1f);
        float legacy = FeatherCoverage(impact, core, reach);
        if (depth >= coreEntry) return (legacy, legacy);
        float silhouette = 1f - Slope(core, reach, impact);
        float contactStart = entry + (coreEntry - entry) * 0.66f;
        return (legacy, silhouette * Slope(contactStart, coreEntry, depth));
    }

    [Theory]
    [InlineData(5f, 4.14f, 0.629f, 0f)]
    [InlineData(5f, 4.5f, 0.897f, 0.410f)]
    [InlineData(14.01f, 4.5f, 0.897f, 0.410f)]
    [InlineData(14.25f, 4.5f, 0.897f, 0.410f)]
    public void Compatibility_opaque_floor_contact_fades_without_a_clear_strip_or_detached_crescent(
        float age, float reach, float firstCoverage, float secondCoverage)
    {
        Vector3 eye = new(0f, -12f, 1.1f);
        (float Old, float Soft) At(float x) => OpaqueContactCoverage(eye, new(x, -3.4f, -1.2f), reach);
        float opacity = SmokeRules.Opacity(age, T);
        Assert.Equal(1f, At(1.2f).Soft);
        Assert.Equal(0f, At(1.4f).Old); // Bare floor immediately outside the old opaque contact.
        if (reach == 4.5f) Assert.True(At(2.4f).Old > 0.9f); // The old feather shows up again after the gap.
        Assert.InRange(opacity * At(1.4f).Soft, (firstCoverage - 0.002f) * opacity, (firstCoverage + 0.002f) * opacity);
        Assert.InRange(opacity * At(1.6f).Soft, Math.Max(0f, secondCoverage - 0.002f) * opacity, (secondCoverage + 0.002f) * opacity);
        Assert.Equal(0f, At(2.4f).Soft);
        float previous = opacity;
        for (int i = 121; i <= 280; i++)
        {
            float next = opacity * At(i * 0.01f).Soft;
            Assert.True(next <= previous + 0.0001f);
            previous = next;
        }
    }

    [Theory]
    [InlineData(4.14f)]
    [InlineData(4.5f)]
    public void Compatibility_soft_contact_preserves_wall_tangency_nearer_foreground_and_core_entry(float reach)
    {
        float core = LookRadius * T.SmokeCoreFraction;
        Vector3 wallEye = new(core, -6.5f, 0f);
        float left = OpaqueContactCoverage(wallEye, new(core - 0.01f, -1f, 0f), reach).Soft;
        float right = OpaqueContactCoverage(wallEye, new(core + 0.01f, -1f, 0f), reach).Soft;
        Assert.InRange(Math.Abs(left - right), 0f, 0.001f);
        Assert.InRange(left, 0f, 0.001f);
        Assert.InRange(right, 0f, 0.001f);

        Vector3 centralEye = new(0f, -20f, 0f);
        Vector3 foreground = new(0f, -4.1f, 0f), contact = new(0f, -3.95f, 0f);
        Assert.Equal(0f, OpaqueContactCoverage(centralEye, foreground, reach).Soft);
        Assert.InRange(OpaqueContactCoverage(centralEye, contact, reach).Soft, 0f, 0.45f);
        Assert.InRange(OpaqueContactCoverage(centralEye, new(0f, -core - 0.01f, 0f), reach).Soft, 0.97f, 1f);
        Assert.True(Vector3.Distance(centralEye, foreground) < Vector3.Distance(centralEye, contact)); // Live depth rejects a nearer covered fragment.
        Assert.Equal(1f, OpaqueContactCoverage(centralEye, new(0f, -core, 0f), reach).Soft);
    }

    // One fragment's opacity and depth are shared by four raster samples. The live
    // depths are independent of whichever opaque sample the resolve returned.
    static float MsaaContactCoverage(Vector3 eye, Vector3 ray, float reach, float opacity,
        float screen, float resolvedDistance, float liveDistance)
    {
        float core = LookRadius * T.SmokeCoreFraction;
        float impact = Vector3.Cross(eye, ray).Length(), along = -Vector3.Dot(eye, ray);
        if (impact >= reach) return screen;
        float entry = Math.Max(0f, SphereSpan(eye, ray, reach).Entry);
        float coreEntry = impact < core ? SphereSpan(eye, ray, core).Entry : along;
        float silhouette = 1f - Slope(core, reach, impact);
        float feather = FeatherCoverage(impact, core, reach);
        float featherDepth = entry;
        // Simplified reversed GL perspective depth along the test ray.
        static float Reversed(float distance) => distance <= 0.05f ? 1f : 0.05f / distance;
        if (coreEntry > entry && resolvedDistance >= entry && Reversed(resolvedDistance) < 1f
            && Reversed(resolvedDistance) > Reversed(coreEntry) + 0.00000012f)
        {
            feather = silhouette * Slope(entry + (coreEntry - entry) * 0.66f, coreEntry, resolvedDistance);
            featherDepth = resolvedDistance;
        }

        float BeforeOverlay(float alpha) => alpha > screen ? (alpha - screen) / (1f - screen) : 0f;
        float nearAlpha = BeforeOverlay(feather * opacity), total = BeforeOverlay(opacity);
        float coverage = featherDepth <= liveDistance ? nearAlpha : 0f;
        if (impact < core && coreEntry <= liveDistance && nearAlpha < total)
        {
            float residual = opacity >= 1f ? 1f : (total - nearAlpha) / (1f - nearAlpha);
            coverage += (1f - coverage) * residual;
        }
        return screen + (1f - screen) * coverage;
    }

    [Theory]
    [InlineData(5f, 4.14f, 0.629f, 0f, 0.054f)]
    [InlineData(5f, 4.5f, 0.897f, 0.410f, 0.029f)]
    [InlineData(14.01f, 4.5f, 0.897f, 0.410f, 0.029f)]
    [InlineData(14.25f, 4.5f, 0.897f, 0.410f, 0.029f)]
    public void Compatibility_4x_msaa_follows_the_continuous_floor_contact_on_a_fully_covered_pixel(
        float age, float reach, float first, float second, float maxStep)
    {
        Vector3 eye = new(0f, -12f, 1.1f);
        float opacity = SmokeRules.Opacity(age, T);
        float At(float x)
        {
            Vector3 toFloor = new Vector3(x, -3.4f, -1.2f) - eye;
            float depth = toFloor.Length();
            return MsaaContactCoverage(eye, toFloor / depth, reach, opacity, 0f, depth, depth);
        }

        Assert.Equal(opacity, At(1.2f), 6);
        Assert.InRange(At(1.4f), Math.Max(0f, first - 0.001f) * opacity, (first + 0.001f) * opacity);
        Assert.InRange(At(1.6f), Math.Max(0f, second - 0.001f) * opacity, (second + 0.001f) * opacity);
        Assert.Equal(0f, At(2.4f));
        float previous = opacity;
        for (int i = 121; i <= 280; i++)
        {
            float next = At(i * 0.01f);
            Assert.InRange(previous - next, -0.0001f, maxStep * opacity);
            previous = next;
        }
    }

    [Theory]
    [InlineData(13.99f)]
    [InlineData(14.01f)]
    [InlineData(14.25f)]
    [InlineData(14.99f)]
    [InlineData(15f)]
    public void Compatibility_4x_msaa_preserves_mixed_sample_depth_and_fills_core_once(float age)
    {
        Vector3 eye = new(0f, -20f, 0f);
        float opacity = SmokeRules.Opacity(age, T);
        // Sample 0 is ahead of the cloud. Sample 1 is a covered cut-out in the near rim.
        // The floor at sample 2 can contribute a feather. Sample 3 reaches the core.
        float[] live = [15.4f, 15.9f, 16.05f, 18f];
        foreach (float resolved in live.Append(float.PositiveInfinity).Append(0f))
        {
            float At(int sample) => MsaaContactCoverage(eye, Vector3.UnitY, 4.5f, opacity, 0f, resolved, live[sample]);
            Assert.Equal(0f, At(0));
            Assert.Equal(0f, At(1));
            Assert.Equal((resolved == live[2] ? 0.433f : 0f) * opacity, At(2), 3);
            Assert.Equal(opacity, At(3), 6);
        }

        // The camera inside the outer rim also gets only the specified fade through the core.
        var rimEye = new Vector3(0f, -4.45f, 0f);
        var cloud = new SmokeCloud(1, Vector3.Zero, 0, 450);
        float screen = SmokeRules.Inside(cloud, rimEye, age * 30d, 30, T);
        Assert.Equal(screen, MsaaContactCoverage(rimEye, Vector3.UnitY, 4.5f, opacity, screen, 0.55f, 0.4f), 6);
        Assert.Equal(opacity, MsaaContactCoverage(rimEye, Vector3.UnitY, 4.5f, opacity, screen, 0.55f, 0.8f), 6);
    }

    [Theory]
    [InlineData(4.14f, 5f)]
    [InlineData(4.5f, 5f)]
    [InlineData(4.5f, 14.01f)]
    public void Compatibility_4x_msaa_wall_contact_is_continuous_at_core_tangency(float reach, float age)
    {
        const float core = 3.825f;
        var eye = new Vector3(core, -6.5f, 0f);
        float opacity = SmokeRules.Opacity(age, T);
        foreach (float x in new[] { core - 0.01f, core + 0.01f })
        {
            Vector3 toWall = new Vector3(x, -1f, 0f) - eye;
            float wall = toWall.Length();
            Vector3 ray = toWall / wall;
            float At(float resolved, float live) => MsaaContactCoverage(eye, ray, reach, opacity, 0f, resolved, live);
            Assert.InRange(At(wall, wall), 0f, 0.0001f); // Wall sample on either side of tangency.
            Assert.Equal(0f, At(wall, wall - 0.05f)); // Covered detail in front of the resolved wall.
            float front = SphereSpan(eye, ray, reach).Entry - 0.01f;
            Assert.Equal(0f, At(front, front)); // Foreground selected by the resolve.
            Assert.Equal(0f, At(8f, front)); // Far sample selected, foreground still rejects.
            Assert.InRange(At(front, 8f), 0.995f * opacity, opacity); // Open sample behind it.
        }
    }

    [Fact]
    public void Smoke_shaders_use_analytic_depth_and_share_the_overlay_blend()
    {
        string view = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Smoke", "NetworkView.Smoke.cs");
        string volume = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Smoke", "NetworkView.SmokeVolume.cs");
        string core = view.Split("const string SmokeCoreCode", StringSplitOptions.None)[1]
                          .Split("const string SmokeShellCode", StringSplitOptions.None)[0];
        string shell = view.Split("const string SmokeShellCode", StringSplitOptions.None)[1];
        Assert.Contains("float entry = core_entry(along, impact_squared);", core);
        Assert.Contains("DEPTH = projected_depth", core);
        Assert.DoesNotContain("ALPHA =", core);
        Assert.Contains("render_mode blend_mix, depth_draw_never, cull_front, unshaded;", shell);
        Assert.Contains("DEPTH = live_depth;", shell);
        Assert.Contains("SafeMode.Compatibility ? GetViewport().Msaa3D : (Viewport.Msaa?)null", view);
        Assert.Contains("Viewport.Msaa.Disabled => contact,", view);
        Assert.Contains("Viewport.Msaa.Msaa4X => look.MsaaContactMaterial!,", view);
        Assert.Contains("_ => look.ShellMaterial,", view);
        Assert.Contains("SmokeShellCode.Replace(\"CONTACT_DEFINE\", \"\")", view);
        Assert.Contains("SmokeShellCode.Replace(\"CONTACT_DEFINE\", \"#define SOFT_CONTACT 1\")", view);
        Assert.Contains("msaaContactMaterial = Material(msaaContactShader);", view);
        Assert.Contains("msaaCoreFadeMaterial = Material(msaaContactShader);", view);
        Assert.Contains("msaaCoreFadeMaterial.SetShaderParameter(\"core_fade\", true);", view);
        Assert.Contains("var coreFadeMaterial = Material(shellShader);", view);
        Assert.Contains("uniform sampler2D opaque_depth : hint_depth_texture, filter_nearest, repeat_disable;", shell);
        Assert.Equal(2, shell.Split("texture(opaque_depth, screen_uv)", StringSplitOptions.None).Length);
        Assert.Contains("if (silhouette <= 0.0 || opaque_entry <= entry) return;", shell);
        Assert.Contains("if (surface_depth > core_depth + 0.00000012 && surface_depth < 1.0)", shell);
        Assert.Contains("surface_depth * 2.0 - 1.0", shell);
        Assert.Contains("if (surface_depth > live_depth) return;", shell);
        Assert.Contains("float contact_start = mix(entry, opaque_entry, 0.66);", shell);
        Assert.Contains("live_depth = surface_depth;", shell);
        Assert.DoesNotContain("depth_test_disabled", shell);
        Assert.DoesNotContain("hint_screen_texture", shell);
        Assert.Contains("depth = depth * 0.5 + 0.5;", volume);
        Assert.Contains("bool reaches_core = intersects_core && end > max(start, entry);", volume);
        Assert.Contains("owns_depth || reaches_core ? 1.0", volume);
        Assert.Contains("return (alpha - screen_opacity) / (1.0 - screen_opacity);", volume);
        Assert.Contains("float feather = smoothstep(inner, core_fraction, closest)", shell);
        Assert.Contains("alpha_before_overlay(opacity * feather)", shell);
        Assert.Contains("alpha = (total_alpha - alpha) / (1.0 - alpha);", shell);
        Assert.Contains("live_depth = projected_depth(local_to_clip, eye + ray * opaque_entry);", shell);
        Assert.Contains("coreFadeMaterial.SetShaderParameter(\"core_fade\", true);", view);
        Assert.Contains("alpha_before_overlay(opacity * coverage)", volume);
    }

    readonly record struct OverlapHit(float Entry, float HalfChord, float Opacity, float Sun);

    static OverlapHit CoreHit(Vector3 eye, Vector3 ray, Vector3 coreCentre, float coreRadius, float opacity, float sun)
    {
        var span = SphereSpan(eye - coreCentre, ray, coreRadius);
        return new(span.Entry, (span.Exit - span.Entry) / 2f, opacity, sun);
    }

    static (float Join, float Distance, float Sun) JoinedShade(OverlapHit[] hits, int index, float opaqueDistance)
    {
        var own = hits[index];
        float ownEdge = Slope(0f, 0.18f, own.HalfChord);
        float weightSum = ownEdge * own.Opacity;
        float distanceSum = own.Entry * weightSum, sunSum = own.Sun * weightSum;
        float first = own.Entry, join = 0f;
        for (int i = 0; i < hits.Length; i++)
        {
            if (i == index) continue;
            var other = hits[i];
            first = Math.Min(first, other.Entry);
            float proximity = 1f - Slope(0.055f, 0.48f, Math.Abs(own.Entry - other.Entry));
            float influence = proximity * Slope(0f, 0.18f, other.HalfChord);
            float weight = influence * other.Opacity;
            weightSum += weight;
            distanceSum += weight * other.Entry;
            sunSum += weight * other.Sun;
            join = Math.Max(join, influence * ownEdge * Math.Min(own.Opacity, other.Opacity));
        }
        return (opaqueDistance + 0.025f < first ? 0f : join, distanceSum / weightSum, sunSum / weightSum);
    }

    [Theory]
    [InlineData(1f, -6f, 2.1f, -4f, 730, 260, 0.997f, 0.008f)]
    [InlineData(1f, -6f, 2.1f, -4f, 723, 300, 1f, 0.003f)]
    [InlineData(1f, -6f, 2.1f, -4f, 717, 400, 1f, 0.0021f)]
    [InlineData(1f, -6f, 2.1f, -4f, 717, 500, 1f, 0.0021f)]
    [InlineData(-2.7f, -7.6f, 3.4f, -10f, 972, 310, 1f, 0.008f)]
    [InlineData(-2.7f, -7.6f, 3.4f, -10f, 983, 400, 1f, 0.006f)]
    [InlineData(-2.7f, -7.6f, 3.4f, -10f, 982, 500, 1f, 0.006f)]
    public void Forward_plus_overlap_sharing_survives_the_nearest_core_switch_at_adjacent_pixels(
        float cameraX, float cameraY, float cameraZ, float pitchDegrees, int left, int row, float minJoin, float maxDistanceChange)
    {
        float pitch = pitchDegrees * MathF.PI / 180f;
        float focus = 450f / MathF.Tan(32.5f * MathF.PI / 180f);
        float vertical = (450f - row - 0.5f) / focus;
        var eye = new Vector3(cameraX, cameraY, cameraZ);
        float radius = LookRadius * T.SmokeCoreFraction;
        (int Owner, float Join, float Distance, float Sun) At(int pixel)
        {
            var ray = Vector3.Normalize(new Vector3((pixel + 0.5f - 800f) / focus,
                MathF.Cos(pitch) - vertical * MathF.Sin(pitch), MathF.Sin(pitch) + vertical * MathF.Cos(pitch)));
            OverlapHit[] hits =
            [
                CoreHit(eye, ray, new(-2f, 5.8f, 1.2f), radius, 1f, 0.2f),
                CoreHit(eye, ray, new(2f, 5.8f, 1.2f), radius, 1f, 0.8f),
            ];
            int front = hits[0].Entry < hits[1].Entry ? 0 : 1;
            var shade = JoinedShade(hits, front, hits[front].Entry);
            return (front, shade.Join, shade.Distance, shade.Sun);
        }

        var a = At(left);
        var b = At(left + 1);
        Assert.NotEqual(a.Owner, b.Owner);
        Assert.InRange(a.Join, minJoin, 1f);
        Assert.InRange(b.Join, minJoin, 1f);
        Assert.InRange(MathF.Abs(a.Distance - b.Distance), 0f, maxDistanceChange);
        Assert.InRange(MathF.Abs(a.Sun - b.Sun), 0f, 0.0003f);
    }

    [Fact]
    public void Forward_plus_three_way_join_accounts_for_unequal_radii_sun_fade_and_foreground()
    {
        float radius = LookRadius * T.SmokeCoreFraction;
        float entry = 12f - MathF.Sqrt(radius * radius - 4f);
        var eye = new Vector3(0f, -12f, 0f);
        OverlapHit[] hits =
        [
            CoreHit(eye, Vector3.UnitY, new(-2f, 0f, 0f), radius, 1f, 0.2f),
            CoreHit(eye, Vector3.UnitY, new(2f, 0f, 0f), radius, 1f, 0.65f),
            CoreHit(eye, Vector3.UnitY, new(0f, entry + MathF.Sqrt(2.8f * 2.8f - 4f) - 12f, 2f), 2.8f, 1f, 1f),
        ];
        for (int i = 0; i < hits.Length; i++)
        {
            var shade = JoinedShade(hits, i, entry);
            Assert.Equal(1f, shade.Join);
            Assert.Equal(entry, shade.Distance, 4);
            Assert.Equal(0.616667f, shade.Sun, 5);
            Assert.Equal(0f, JoinedShade(hits, i, entry - 0.1f).Join); // A real opaque wall in front.
        }
        hits[2] = hits[2] with { Opacity = 0.75f };
        Assert.Equal(0.75f, JoinedShade(hits, 2, entry).Join);
        Assert.Equal(1f, JoinedShade(hits, 0, entry).Join);
        Assert.Equal(1.6f / 2.75f, JoinedShade(hits, 0, entry).Sun, 5);

        OverlapHit[] separated = [hits[0], hits[1] with { Entry = entry + 0.5f }];
        Assert.Equal(0f, JoinedShade(separated, 0, entry).Join);
        OverlapHit[] grazing = [hits[0], hits[1] with { HalfChord = 0f }];
        Assert.Equal(0f, JoinedShade(grazing, 0, entry).Join);
    }

    [Fact]
    public void Forward_plus_overlap_shares_lighting_after_coverage_and_preserves_the_solo_path()
    {
        string view = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Smoke", "NetworkView.Smoke.cs");
        string volume = DeathFadeLayersTests.Src("Extras", "AddedEquipment", "Smoke", "NetworkView.SmokeVolume.cs");
        Assert.Equal(16, AddedEquipmentRules.MaxSmokeClouds);
        Assert.Contains("vec4 overlap_cores[16]", volume);
        Assert.Contains("vec4 overlap_light[16]", volume);
        Assert.Contains("if (overlap_count > 1 && intersects_core)", volume);
        Assert.Contains("if (_smokeVolumeShader is not null && (_smokeClouds.Length > 1 || _smokeHasOverlap))", view);
        Assert.True(volume.IndexOf("float alpha = alpha_before_overlay(opacity * coverage);", StringComparison.Ordinal)
            < volume.IndexOf("if (overlap_count > 1 && intersects_core)", StringComparison.Ordinal));
        Assert.Contains("LIGHT_VERTEX = mix(LIGHT_VERTEX, shared_view, join);", volume);
        Assert.DoesNotContain("VERTEX = mix(VERTEX", volume);
        Assert.Contains("DEPTH = max(raw_depth, projected_depth(local_to_clip, eye + ray * live_entry));", volume);
        Assert.Contains("ALPHA = alpha;", volume);
    }

    [Fact]
    public void The_rules_version_and_the_sight_tunables_are_in_the_extended_config_hash()
    {
        Assert.True(AddedEquipmentRules.Version >= 5u);
        using var a = new MemoryStream();
        using (var w = new BinaryWriter(a, System.Text.Encoding.UTF8, leaveOpen: true)) AddedEquipmentRules.Hash(w, Extended);
        // version 2 + 5 smoke floats + 1 count + 3 sight floats + 3 stealth + 2 overshield, after the block's name
        Assert.Equal(1 + "added-equipment".Length + 4 + 5 * 4 + 4 + 3 * 4 + 3 * 4 + 2 * 4, a.Length);
    }
}
