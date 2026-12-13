using System;
using System.Threading.Tasks;
using Godot;
using SmClient.Extras.Weather;
using SmSim;
using SmNet.Extras.Weather;
using SmSim.Extras.Weather;

namespace SmClient;

/// <summary>
/// Weather W1 and W2 without a server (headless: <c>godot.cmd res://Extras/Weather/WeatherSelfTest.tscn -- --weather-selftest</c>): the weather's look through <see cref="LightingGradeView"/> on a real Godot environment and sun
/// (Rain, Low Fog and Clear change the values, None and a cleared model write every base back exactly) and <see cref="WeatherRig"/> (rain particles and the synthesised hiss start and stop, nothing is left behind).
/// Prints one SELFTEST PASS or FAIL per check and WEATHER SELFTEST RESULT; quits non-zero on a failure.
/// </summary>
public sealed partial class WeatherSelfTest : Node
{
    int _passed, _failed;

    public override void _Ready() => _ = RunAsync();

    void Check(string name, bool ok, string detail = "")
    {
        if (ok) _passed++; else _failed++;
        GD.Print($"SELFTEST {(ok ? "PASS" : "FAIL")} {name}{(ok || detail.Length == 0 ? "" : " - " + detail)}");
    }

    /// <summary>
    /// Weather-ground-1213: the canopy on the stills' ground stage (its synthetic collision, built by the real <see cref="WeatherCanopy"/> on its worker): the texture holds the ledge, the street and the roof; every field and ground layer
    /// takes it; on the ledge rain falls past the player's floor to the street and none below it; under the roof none falls under it while the open street beside it rains; the ground layers lie on their columns; the grit is a
    /// band over each column; under cover the rain outside stays (no per-viewer switch) and the sound is still muffled.
    /// </summary>
    async Task CanopyChecks(Node3D anchor)
    {
        var gameSpace = new Node3D { Transform = new Transform3D(WeatherStills.GameToGodot, Vector3.Zero) };
        anchor.AddChild(gameSpace);
        var canopy = new WeatherCanopy(WeatherStills.GroundStageCollision());
        var toGame = gameSpace.GlobalTransform.AffineInverse();
        var ledgeCam = new Vector3(41.5f, 7.7f, 0f);   // on the platform, 1.5 m from its edge
        var g0 = toGame * ledgeCam; canopy.Request(g0.X, g0.Y);
        ulong t0 = Time.GetTicksMsec();
        while (canopy.Busy && Time.GetTicksMsec() - t0 < 60000) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var tex = new WeatherCanopyTexture();
        tex.Update(canopy, gameSpace.GlobalTransform, ledgeCam, 1.0);
        Check("canopy: built on the worker from the synthetic collision; the texture holds the ledge (6 m), the street beside it (0), the roof (3.7 m) and the stair", tex.Ready && canopy.Built == 25
            && Math.Abs(tex.HeightAt(45f, 0f) - 6f) < 0.01f && Math.Abs(tex.HeightAt(38f, 0f)) < 0.01f && Math.Abs(tex.HeightAt(63f, 0f) - 3.7f) < 0.01f && Math.Abs(tex.HeightAt(52.5f, 0f)) < 0.01f && Math.Abs(tex.HeightAt(35.1f, 13f) - 3.2f) < 0.45f,
            $"{canopy.Built} tiles, mean {canopy.MeanTileMs:F1} ms; ledge {tex.HeightAt(45f, 0f)} street {tex.HeightAt(38f, 0f)} roof {tex.HeightAt(63f, 0f)} gap {tex.HeightAt(52.5f, 0f)} stair {tex.HeightAt(35.1f, 13f)}");
        GD.Print($"SELFTEST INFO canopy: {canopy.Built} tiles of 64 x 64 cells (65 x 65 rays each) built on the worker in {Time.GetTicksMsec() - t0} ms, mean {canopy.MeanTileMs:F1} ms a tile; texture fill known share {tex.KnownShare:P0}");
        Check("canopy: the lowest ground round the ledge is the street", tex.LowestAround(ledgeCam.X, ledgeCam.Z, 12f) is { } low && Math.Abs(low) < 0.01f, $"{tex.LowestAround(ledgeCam.X, ledgeCam.Z, 12f)}");

        var rainAt = WeatherClock.At(WeatherId.Thunderstorm, 135);
        var rig = new WeatherRig(); anchor.AddChild(rig);
        rig.Canopy = tex;
        for (int f = 0; f < 3; f++) { rig.Update(rainAt, 1f, ledgeCam, 6f); rig.SettleFields(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        var near = rig.GetNodeOrNull<WeatherField>("Rain"); var far = rig.GetNodeOrNull<WeatherField>("RainFar");
        var splashM = (rig.GetNodeOrNull<CpuParticles3D>("Splash")?.Mesh as PrimitiveMesh)?.Material as ShaderMaterial;
        var mistM = (rig.GetNodeOrNull<CpuParticles3D>("RainMist")?.Mesh as PrimitiveMesh)?.Material as ShaderMaterial;
        Check("canopy: every rain layer takes it (the fields and the splashes and mist)", rig.CanopyActive && near is { CanopyOn: true } && far is { CanopyOn: true } && splashM is not null && WeatherGroundMaterial.CanopyOn(splashM) && mistM is not null && WeatherGroundMaterial.CanopyOn(mistM));
        Check("canopy: on the ledge the rain boxes reach down to the street (the bottoms under it, by the face fade)", rig.BoxBottoms.Near <= -7.7f - 2f && rig.BoxBottoms.Far <= -7.7f - 2f, $"{rig.BoxBottoms}");
        var (belowLedge, allBeside) = near!.CountColumn(36.5f, 0f, 3f, 6f);
        var (belowStreet, _) = near.CountColumn(36.5f, 0f, 3f, 0.0f);
        Check("canopy: on a ledge, rain beside it falls past the player's floor all the way to the street, and none under the street", belowLedge >= 4 && belowStreet == 0, $"{belowLedge} of {allBeside} under the ledge's level, {belowStreet} under the street");
        var (onLedgeBelow, onLedge) = near.CountColumn(45f, 0f, 3f, 6f);
        GD.Print($"SELFTEST INFO canopy ledge: street column {belowLedge} of {allBeside} drops under the ledge's level, {belowStreet} under the street; ledge column {onLedgeBelow} of {onLedge} under its top; box bottoms {rig.BoxBottoms}");
        Check("canopy: on the ledge itself no drop shows under its top", onLedge >= 10 && onLedgeBelow == 0, $"{onLedgeBelow} of {onLedge}");
        // under the roof (the far field covers it from the ledge's camera; the near box from a camera under the roof)
        var roofCam = new Vector3(60f, 1.7f, 0f);   // under the roof (x 56..70), 4 m in from its edge
        tex.Update(canopy, gameSpace.GlobalTransform, roofCam, 1.0);
        rig.SetShelter(1f, false);
        for (int f = 0; f < 3; f++) { rig.Update(rainAt, 1f, roofCam, 0f); rig.SettleFields(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        var (underRoof, roofCol) = near.CountColumn(64f, 0f, 2.5f, 3.7f);
        int outsideLow = 0, outside = 0, outsideHigh = 0;
        foreach (float z in new[] { -8f, -4f, 0f, 4f, 8f }) { var (lo, all) = near.CountColumn(53f, z, 2.5f, 3.7f); outsideLow += lo; outside += all; outsideHigh += near.CountColumn(53f, z, 2.5f, 9f).Below; }   // the open strip between the platform and the roof
        Check("canopy: under a roof no drop falls under it (all of its column's drops are over the roof); the open street beside it still rains down to the ground, seen from cover", underRoof == 0 && roofCol > 10 && outsideLow > 0, $"under the roof {underRoof} of {roofCol} below 3.7 m; outside {outsideLow} of {outside} below 3.7 m, {outsideHigh} below 9 m");
        GD.Print($"SELFTEST INFO canopy roof: under the roof {underRoof} of {roofCol} drops below 3.7 m; the open strip beside it {outsideLow} of {outside} below 3.7 m, {outsideHigh} below 9 m");
        Check("canopy: under cover nothing is switched off any more (the near rain, the far rain without a dry ring, the splashes), and the sound is still muffled", rig.Raining && near.Emitting && far!.Emitting && !rig.FarHoleOn && rig.Splashing
            && rig.BusCutoffHz < WeatherShelterMix.OpenHz * 0.5f, $"{rig.BusCutoffHz} Hz hole {rig.FarHoleOn}");
        rig.SetShelter(0f, false);
        // the ash: the grit is a band over each column's own ground; the flakes and embers are culled under the roof
        var ash = new WeatherRig(); anchor.AddChild(ash); ash.Canopy = tex;
        var sq = WeatherClock.At(WeatherId.AshSquall, 60 + 45 + 40);
        for (int f = 0; f < 3; f++) { ash.Update(sq, sq.Intensity, roofCam, 0f); ash.SettleFields(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        var grit = ash.GetNodeOrNull<WeatherField>("AshSquall"); var flakes = ash.GetNodeOrNull<WeatherField>("AshWarning");
        var (gritUnder, gritRoof) = grit!.CountColumn(63f, 0f, 3f, 3.7f);
        var (gritOverStreetHigh, gritStreet) = grit.CountColumn(53f, 0f, 2f, WeatherRig.GritHalfHeightM * 2f + 0.01f);
        Check("canopy: the grit is a street-level band over each column (on the roof over the roof, over the street on the street)", grit.GroundRelative && gritRoof > 5 && gritUnder == 0 && gritStreet > 5 && gritOverStreetHigh == gritStreet, $"roof {gritUnder}/{gritRoof} street {gritOverStreetHigh}/{gritStreet}");
        var (flakesUnder, _) = flakes is null ? (0, 0) : flakes.CountColumn(63f, 0f, 3f, 3.7f);
        Check("canopy: no flake under the roof", flakes is { CanopyOn: true } && flakesUnder == 0, $"{flakesUnder}");
        var dustM = (ash.GetNodeOrNull<CpuParticles3D>("AshDust")?.Mesh as PrimitiveMesh)?.Material as ShaderMaterial;
        Check("canopy: the squall's dust lies on its columns' ground and blows under cover too", ash.Dusting && dustM is not null && WeatherGroundMaterial.CanopyOn(dustM));
        var ew = new WeatherRig(); anchor.AddChild(ew); ew.Canopy = tex;
        var ewSt = WeatherClock.At(WeatherId.EmberWind, 150);
        ew.SetShelter(1f, false);
        for (int f = 0; f < 3; f++) { ew.Update(ewSt, ewSt.Intensity, roofCam, 0f); ew.SettleFields(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); }
        var em = ew.GetNodeOrNull<WeatherField>("Embers");
        var (emUnder, _) = em is null ? (0, 0) : em.CountColumn(63f, 0f, 3f, 3.7f);
        var (emOut, _) = em is null ? (0, 0) : em.CountColumn(50f, 0f, 9f, 3.7f);
        Check("canopy: embers under cover go on outside (none under the roof)", ew.Embering && em is { CanopyOn: true } && emUnder == 0 && emOut > 0, $"{emUnder} under, {emOut} outside");
        var lf = new WeatherRig(); anchor.AddChild(lf); lf.Canopy = tex;
        var lfSt = WeatherClock.At(WeatherId.LowFog, 150);
        lf.SetShelter(1f, false);
        lf.Update(lfSt, lfSt.Intensity, roofCam, 0f);
        var fogM = (lf.GetNodeOrNull<CpuParticles3D>("LowFog")?.Mesh as PrimitiveMesh)?.Material as ShaderMaterial;
        Check("canopy: Low Fog lies on its columns' ground and stays outside a roof (no per-viewer switch)", lf.Fogging && fogM is not null && WeatherGroundMaterial.CanopyOn(fogM));
        // review B1: the player climbs a 3 m stair and drops off the 6 m ledge: the ground layers' layout height must not follow (a live card keeps the height it was laid out at; the shader moves it by its own column)
        {
            float ref0 = lf.GroundLayoutRef, fogY0 = lf.GetNodeOrNull<CpuParticles3D>("LowFog")!.GlobalPosition.Y;
            lf.Update(lfSt, lfSt.Intensity, new Vector3(35.2f, 3.2f + 1.7f, 13f), 3.2f);   // up the stair
            float fogStair = lf.GetNodeOrNull<CpuParticles3D>("LowFog")!.GlobalPosition.Y;
            lf.Update(lfSt, lfSt.Intensity, new Vector3(44f, 7.7f, 0f), 6f);               // onto the ledge
            lf.Update(lfSt, lfSt.Intensity, new Vector3(36f, 1.7f, 0f), 0f);               // off it to the street
            float fogStreet = lf.GetNodeOrNull<CpuParticles3D>("LowFog")!.GlobalPosition.Y;
            var sqm = new WeatherRig(); anchor.AddChild(sqm); sqm.Canopy = tex;
            sqm.Update(sq, sq.Intensity, new Vector3(36f, 1.7f, 0f), 0f);
            float dust0 = sqm.GetNodeOrNull<CpuParticles3D>("AshDust")!.GlobalPosition.Y;
            sqm.Update(sq, sq.Intensity, new Vector3(35.2f, 4.9f, 13f), 3.2f);
            float dust1 = sqm.GetNodeOrNull<CpuParticles3D>("AshDust")!.GlobalPosition.Y;
            Check("canopy (review B1): climbing a stair and dropping off a ledge leaves the fog's and dust's layout height where it was, so no live card or sheet sinks or floats", !float.IsNaN(ref0) && Math.Abs(fogStair - fogY0) < 1e-3f && Math.Abs(fogStreet - fogY0) < 1e-3f && Math.Abs(dust1 - dust0) < 1e-3f && lf.GroundLayoutRef == ref0,
                $"fog {fogY0} -> {fogStair} -> {fogStreet}, dust {dust0} -> {dust1}, ref {ref0} -> {lf.GroundLayoutRef}");
            sqm.QueueFree();
            float before = lf.GroundLayoutRef;
            lf.Update(lfSt, lfSt.Intensity, new Vector3(36f, 1.7f + 45f, 0f), 45f);   // a floor 45 m off the reference (a far teleport, a reference taken while spectating): taken again
            Check("canopy (recheck 2, 3): the layout height is taken again when the player's floor is more than 30 m from it (the emitters restart), and the cull boxes reach 250 m", lf.Reanchors >= 1 && Math.Abs(lf.GroundLayoutRef - 45f) < 0.6f && Math.Abs(before - lf.GroundLayoutRef) > WeatherRig.ReanchorM
                && lf.GetNodeOrNull<CpuParticles3D>("LowFog")!.VisibilityAabb.Size.Y >= 2f * WeatherRig.GroundShiftM, $"{before} -> {lf.GroundLayoutRef}");
            // recheck 4 P1: the rig keeps the stopped emitters of an earlier preset; a re-anchor under the Ash Squall must not switch the Low Fog back on
            int re0 = lf.Reanchors;
            lf.Update(sq, sq.Intensity, new Vector3(36f, 1.7f + 45f, 0f), 45f);
            bool fogOffBefore = lf.GetNodeOrNull<CpuParticles3D>("LowFog") is not { Emitting: true };
            lf.Update(sq, sq.Intensity, new Vector3(36f, 1.7f, 0f), 0f);   // back down 45 m: taken again
            var dustLf = lf.GetNodeOrNull<CpuParticles3D>("AshDust");
            Check("canopy (recheck 4 P1): a re-anchor restarts only the emitters in use, so the Low Fog of an earlier preset stays off under the Ash Squall", lf.Reanchors == re0 + 1 && fogOffBefore && lf.GetNodeOrNull<CpuParticles3D>("LowFog") is not { Emitting: true } && dustLf is { Emitting: true },
                $"reanchors {re0} -> {lf.Reanchors}, fog off before {fogOffBefore}, fog emitting {lf.GetNodeOrNull<CpuParticles3D>("LowFog")?.Emitting}, dust emitting {dustLf?.Emitting}");
        }
        foreach (var code in new[] { WeatherField.ShaderCode(WeatherField.Kind.Streak), WeatherField.ShaderCode(WeatherField.Kind.Dot, true), WeatherField.ShaderCode(WeatherField.Kind.Ember), WeatherGroundMaterial.Code(true, true), WeatherGroundMaterial.Code(false, false) })
            if (!code.Contains("canopy_at(")) { Check("canopy: every weather shader reads the canopy", false, code[..60]); break; }
        Check("canopy: no canopy (a bot, before the tiles, --weather-no-canopy) leaves the old behaviour", new WeatherRig() is { CanopyActive: false } r0 && r0.Canopy is null);
        canopy.Dispose();
        rig.QueueFree(); ash.QueueFree(); ew.QueueFree(); lf.QueueFree(); gameSpace.QueueFree();
    }

    static byte[] Section(WeatherId id, double seconds)
    {
        var d = new WeatherDirector(id); d.Advance(seconds);
        return WeatherWire.Encode(WeatherWire.Of(d));
    }

    static float AlphaOf(GeometryInstance3D? p) => (p is WeatherField f ? f.Material : (p as CpuParticles3D)?.Mesh is PrimitiveMesh pm ? pm.Material : null) switch
    {
        StandardMaterial3D m => m.AlbedoColor.A,
        ShaderMaterial sm => sm.GetShaderParameter("tint").AsColor().A,   // the weather finish: the rain streaks are a shader
        _ => 0f,
    };

    static int Peak(AudioStreamWav w)
    {
        int peak = 0;
        var d = w.Data;
        for (int i = 0; i + 1 < d.Length; i += 2) peak = Math.Max(peak, Math.Abs((short)(d[i] | d[i + 1] << 8)));
        return peak;
    }

    async Task RunAsync()
    {
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var env = new Godot.Environment { FogEnabled = true, FogMode = Godot.Environment.FogModeEnum.Exponential, FogDensity = 0.0036f, TonemapExposure = 0.9f, AmbientLightEnergy = 2.4f, AdjustmentEnabled = true, AdjustmentSaturation = 0.58f };
        var sun = new DirectionalLight3D { LightEnergy = 0.62f, LightColor = new Color(1f, 0.9f, 0.8f) };
        AddChild(sun);
        float fog0 = env.FogDensity, exp0 = env.TonemapExposure, amb0 = env.AmbientLightEnergy, sat0 = env.AdjustmentSaturation, sun0 = sun.LightEnergy;
        var grade = new LightingGradeView();
        var model = new WeatherClientModel();
        WeatherClientLink.Model = model;

        grade.Frame(env, sun);
        Check("no weather: nothing is touched", env.FogDensity == fog0 && sun.LightEnergy == sun0 && env.TonemapExposure == exp0);

        model.Receive(Section(WeatherId.LowFog, 200));   // the peak
        grade.Frame(env, sun);
        Check("low fog peak: a light depth haze only (the ground fog is the rig's), within 3.5 times", env.FogDensity > fog0 * 1.3f && env.FogDensity <= fog0 * 2f + 1e-6f, env.FogDensity.ToString());
        Check("low fog peak: the shade is never darker", env.AmbientLightEnergy >= amb0);

        model.Receive(Section(WeatherId.Rain, 130));
        grade.Frame(env, sun);
        Check("rain peak: the sun is weaker and the colour paler", sun.LightEnergy < sun0 * 0.6f && env.AdjustmentSaturation < sat0, $"{sun.LightEnergy} {env.AdjustmentSaturation}");

        model.Receive(Section(WeatherId.Clear, 200));
        grade.Frame(env, sun);
        Check("clear, entered from rain: every value is the map's own, exactly (no grade)", env.FogDensity == fog0 && sun.LightEnergy == sun0 && env.TonemapExposure == exp0 && env.AmbientLightEnergy == amb0 && env.AdjustmentSaturation == sat0, $"{sun.LightEnergy} {env.FogDensity}");
        model.Clear(); grade.Frame(env, sun);
        model.Receive(Section(WeatherId.Clear, 0));
        grade.Frame(env, sun);
        Check("clear, from a clean start: every value is the map's own, exactly", env.FogDensity == fog0 && sun.LightEnergy == sun0 && env.TonemapExposure == exp0 && env.AmbientLightEnergy == amb0 && env.AdjustmentSaturation == sat0, $"{sun.LightEnergy} {env.FogDensity}");

        model.Receive(Section(WeatherId.Thunderstorm, 200));   // the peak (45 + 75 = 120 s)
        grade.Frame(env, sun);
        Check("thunderstorm peak: darker sun, thicker haze (within 3.5 times), the shade never darker, exposure never below its floor",
            sun.LightEnergy < sun0 * 0.55f && env.FogDensity > fog0 * 2f && env.FogDensity <= fog0 * 3.5f + 1e-6f && env.AmbientLightEnergy >= amb0 && env.TonemapExposure >= exp0 * 0.94f - 1e-4f, $"{sun.LightEnergy} {env.FogDensity} {env.TonemapExposure}");

        model.Receive(Section(WeatherId.AshSquall, 160));   // the peak (60 + 45 = 105 s)
        grade.Frame(env, sun);
        Check("ash squall peak: a dim ochre sun and a thick warm haze", sun.LightEnergy < sun0 * 0.7f && env.FogDensity > fog0 * 2f && env.FogDensity <= fog0 * 3.5f + 1e-6f, $"{sun.LightEnergy} {env.FogDensity}");

        model.Receive(Section(WeatherId.EmberWind, 200));
        grade.Frame(env, sun);
        Check("ember wind: a faint warm change only", env.FogDensity < fog0 * 1.5f && sun.LightEnergy > sun0 * 0.8f, $"{sun.LightEnergy} {env.FogDensity}");

        model.Receive(Section(WeatherId.Rain, 130));
        grade.Frame(env, sun);
        model.Clear();   // the connection ended or None
        grade.Frame(env, sun);
        Check("teardown: every value is back to the baseline", env.FogDensity == fog0 && sun.LightEnergy == sun0 && env.TonemapExposure == exp0 && env.AmbientLightEnergy == amb0 && env.AdjustmentSaturation == sat0,
            $"{env.FogDensity} {sun.LightEnergy} {env.TonemapExposure} {env.AmbientLightEnergy} {env.AdjustmentSaturation}");

        // a view that leaves the tree lets go of the static link: a later Classic or Musou view keeps no grade and no F6 section
        var viewA = new WeatherClientModel(); var viewB = new WeatherClientModel();
        viewA.Receive(Section(WeatherId.Rain, 130));
        WeatherClientLink.Model = viewA; WeatherClientLink.Send = _ => true;
        Check("link: set while a Warfront view is up", WeatherClientLink.Available);
        WeatherClientLink.Release(viewB);
        Check("link: another view cannot clear it", WeatherClientLink.Available);
        WeatherClientLink.Release(viewA); viewA.Clear();
        grade.Frame(env, sun);
        Check("link: after the view is gone the section is off and the grade is the identity", !WeatherClientLink.Available && WeatherClientLink.Model is null && sun.LightEnergy == sun0 && env.FogDensity == fog0, $"{sun.LightEnergy} {env.FogDensity}");

        // W3, Classic PvP: a cycle fitted to a 600 s match. Held before play: the map as it is; mid-match: the rain's peak; the end: eased.
        WeatherClientLink.Model = model;
        var fitted = new WeatherDirector(WeatherId.Rain, 600) { Held = true };
        model.Receive(WeatherWire.Encode(WeatherWire.Of(fitted)));
        grade.Frame(env, sun);
        Check("classic held before play: the chosen weather shows at full at once (the weather finish), its clock still", model.Held && model.State.Intensity > 0.99f && sun.LightEnergy < sun0 * 0.6f, $"{sun.LightEnergy} {env.FogDensity}");
        fitted.Held = false; fitted.Advance(300);
        model.Receive(WeatherWire.Encode(WeatherWire.Of(fitted)));
        grade.Frame(env, sun);
        Check("classic fitted: mid-match is the rain's peak (the sun weaker, the colour paler)", model.State.Phase == WeatherPhase.Peak && sun.LightEnergy < sun0 * 0.6f && env.AdjustmentSaturation < sat0, $"{model.State.Phase} {sun.LightEnergy}");
        fitted.Advance(290);
        model.Receive(WeatherWire.Encode(WeatherWire.Of(fitted)));
        grade.Frame(env, sun);
        Check("classic fitted: near the end it has eased (the sun between the peak and the map's own)", model.State.Phase == WeatherPhase.Recovery && sun.LightEnergy > sun0 * 0.6f && sun.LightEnergy < sun0, $"{model.State.Phase} {sun.LightEnergy}");
        model.Receive(WeatherWire.Encode(WeatherWire.Of(new WeatherDirector(WeatherId.None, 600))));   // a weather capable server with the preset None
        grade.Frame(env, sun);
        Check("classic None: every value is the map's own, exactly", env.FogDensity == fog0 && sun.LightEnergy == sun0 && env.TonemapExposure == exp0 && env.AmbientLightEnergy == amb0 && env.AdjustmentSaturation == sat0, $"{env.FogDensity} {sun.LightEnergy}");
        model.Clear();
        grade.Frame(env, sun);

        // W3: the Host panel's WEATHER row (the extended profile only), its choice and what it hands the launch.
        {
            ContentExtras content = ContentExtras.All;
            var host = new SmClient.FrontEnd.HostPanel("SmServer.exe", "", new System.Collections.Generic.Dictionary<string, string?>(), _ => { }, (_, _) => { }, () => content, null, () => { });
            AddChild(host);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            var row = host.WeatherRowState;
            Check("host: the Classic panel has a WEATHER row on the extended profile, NONE by default, nothing to send", row is { Exists: true, Applies: true, Key: "none", Value: "NONE" } && host.WeatherChosen is null, $"{row}");
            host.ChooseWeatherForTest("thunderstorm");
            Check("host: choosing a preset is what the launch gets", host.WeatherChosen == "thunderstorm" && host.WeatherRowState.Value == "THUNDERSTORM", host.WeatherRowState.ToString());
            host.ChooseWeatherForTest("random");
            Check("host: RANDOM is the last choice and goes to the server as it is", host.WeatherChosen == "random" && host.WeatherRowState.Value == "RANDOM");
            host.ChooseWeatherForTest("none");
            Check("host: NONE sends nothing again", host.WeatherChosen is null);
            host.ChooseWeatherForTest("rain");
            content = ContentExtras.None;   // the lobby's profile goes to Faithful: the row is gone and nothing is sent, whatever was picked
            Check("host: Faithful has no weather row and sends nothing", !host.WeatherRowState.Applies && host.WeatherChosen is null);
            content = ContentProfiles.WarfrontProfile;
            Check("host: Warfront has no Classic weather row either", !host.WeatherRowState.Applies && host.WeatherChosen is null);
            host.QueueFree();
        }

        var anchor = new Node3D();
        AddChild(anchor);
        var rig = new WeatherRig();
        anchor.AddChild(rig);
        rig.Update(WeatherClock.At(WeatherId.Rain, 130), 1f, new Vector3(3f, 2f, 1f));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        var rain = rig.GetNodeOrNull<WeatherField>("Rain");
        var hiss = rig.GetNodeOrNull<AudioStreamPlayer>("RainHiss");
        Check("rain: particles are emitting and follow the camera", rig.Raining && rain is { Emitting: true } && rig.GlobalPosition.IsEqualApprox(new Vector3(3f, 2f, 1f)));
        Check("rain: the hiss plays at most -22 dB", hiss is { Playing: true } && hiss.VolumeDb <= WeatherRig.LoudestDb + 0.01f, hiss?.VolumeDb.ToString() ?? "no player");
        Check("rain: the particle count follows the graphics settings", rain is not null && rain.Amount >= 120 && rain.Amount <= (int)(WeatherRig.RainNearCount * 1.2f), rain?.Amount.ToString() ?? "");
        var farRain = rig.GetNodeOrNull<WeatherField>("RainFar"); var splash = rig.GetNodeOrNull<CpuParticles3D>("Splash"); var mist = rig.GetNodeOrNull<CpuParticles3D>("RainMist");
        int total = (rain?.Amount ?? 0) + (farRain?.Amount ?? 0) + (splash?.Amount ?? 0) + (mist?.Amount ?? 0);
        Check("rain: a far layer, ground splashes and low mist beside the near layer, in a sane total", farRain is { Emitting: true } && splash is { Emitting: true } && mist is { Emitting: true } && total <= (int)((WeatherRig.RainNearCount + WeatherRig.RainFarCount + WeatherRig.SplashCount + WeatherRig.MistCount) * 1.2f) + 4, $"total {total}: {rain?.Amount} + {farRain?.Amount} + {splash?.Amount} + {mist?.Amount}");
        Check("rain: the near layer is denser than the far one and the splashes lie on the ground under the camera", rain is not null && farRain is not null && rain.Amount > farRain.Amount && splash is not null && Math.Abs(splash.GlobalPosition.Y - (2f - 1.8f)) < 0.2f, splash?.GlobalPosition.ToString() ?? "");
        rig.Update(WeatherClock.At(WeatherId.None, 0), 0f, Vector3.Zero);
        Check("none: the rain stops at once; the hiss fades out (repair 2: a 0.5 s fade, never a cut)", !rig.Raining && (hiss is { Playing: false } || rig.BedsFading));
        ulong fadeStart = Time.GetTicksMsec();   // review: wait on real time (the fade is 0.5 s of wall clock), up to 3 s, not on a frame count
        while (hiss is { Playing: true } && Time.GetTicksMsec() - fadeStart < 3000) { await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame); rig.Update(WeatherClock.At(WeatherId.None, 0), 0f, Vector3.Zero); }
        Check("none: the hiss has stopped after its fade", hiss is { Playing: false } && !rig.BedsFading);
        // the W2 looks: thunderstorm (rain from the late buildup, wind, the sky glow only at a strike, thunder), ash squall (warning flecks, the crosswind's ash, the warning text), ember wind (sparse embers)
        var storm = new WeatherRig(); anchor.AddChild(storm);
        double strikeAt = WeatherPlan.StrikesIn(120, 400)[0].Time;
        storm.Update(WeatherClock.At(WeatherId.Thunderstorm, strikeAt), 1f, Vector3.Zero);
        Check("thunderstorm peak at a strike (reduced): rain falls, the wind blows, the sky brightens within the reduced cap and the overhead light flashes at the reduced energy", storm.Raining && storm.WindBlowing && storm.GlowAlpha > WeatherPlan.GlowMaxAlpha && storm.GlowAlpha <= WeatherRig.ReducedSkyFlashAlpha + 1e-6f
            && storm.BoltLit && storm.BoltEnergy > WeatherRig.BoltReducedEnergy * WeatherRig.BoltRendererScale * 0.9f && storm.BoltEnergy <= WeatherRig.BoltReducedEnergy * WeatherRig.BoltRendererScale + 1e-4f && storm.GetNodeOrNull<DirectionalLight3D>("LightningLight") is { } bolt && bolt.GlobalBasis.Z.Y > 0.9f, $"{storm.GlowAlpha} {storm.BoltEnergy}");   // the light's -Z points down
        double quiet = 120;
        while (WeatherPlan.CloudGlow(quiet) > 0f || WeatherPlan.FullFlash(quiet) > 0f || WeatherPlan.ReducedFlash(quiet) > 0f) quiet += 0.5;
        storm.Update(WeatherClock.At(WeatherId.Thunderstorm, quiet), 1f, Vector3.Zero);
        Check("thunderstorm between strikes: no glow, the overhead light is off", storm.GlowAlpha == 0f && !storm.BoltLit, $"{storm.GlowAlpha} {storm.BoltEnergy}");
        // full flash: the glow pulse is brighter, still capped
        storm.FullFlash = true;
        storm.Update(WeatherClock.At(WeatherId.Thunderstorm, strikeAt), 1f, Vector3.Zero);
        Check("full flash: the sky glow and the overhead light are brighter than the reduced ones and within their caps", storm.GlowAlpha > WeatherRig.ReducedSkyFlashAlpha * WeatherRig.BoltRendererScale && storm.GlowAlpha <= WeatherPlan.FullGlowMaxAlpha + 1e-6f && storm.BoltEnergy > WeatherRig.BoltReducedEnergy * WeatherRig.BoltRendererScale && storm.BoltEnergy <= WeatherRig.BoltFullEnergy * WeatherRig.BoltRendererScale + 1e-4f, $"{storm.GlowAlpha} {storm.BoltEnergy}");
        storm.FullFlash = false;
        storm.Update(WeatherClock.At(WeatherId.Thunderstorm, strikeAt), 1f, Vector3.Zero);
        Check("reduced flash again: the glow and the light are back to the reduced ones", storm.GlowAlpha <= WeatherRig.ReducedSkyFlashAlpha + 1e-6f && storm.BoltEnergy <= WeatherRig.BoltReducedEnergy + 1e-4f, $"{storm.GlowAlpha}");
        storm.Update(WeatherClock.At(WeatherId.Thunderstorm, strikeAt + WeatherPlan.ReducedFall + 0.05), 1f, Vector3.Zero);
        Check("lightning: the light is a split second (off again 0.35 s after the strike unless the next one of a burst has come)", !storm.BoltLit || WeatherPlan.StrikesIn(strikeAt, strikeAt + 0.36).Count > 0, $"{storm.BoltEnergy}");
        // the lighting grade: reduced never touches the exposure at a strike; full lifts it a little
        var mm = new WeatherClientModel(); WeatherClientLink.Model = mm; mm.Receive(Section(WeatherId.Thunderstorm, strikeAt));
        grade.Frame(env, sun); float expReduced = env.TonemapExposure;
        mm.FullFlash = true; grade.Frame(env, sun); float expFull = env.TonemapExposure;
        Check("lightning in the grade: the full setting lifts the exposure a little, the reduced one does not", expFull > expReduced && expFull - expReduced <= WeatherPlan.FlashExposure * exp0 + 1e-3f, $"{expReduced} {expFull}");
        mm.Clear(); WeatherClientLink.Model = null; grade.Frame(env, sun);
        storm.PlayRumble(1, false); storm.PlayRumble(2, true);
        var players = 0; foreach (var c in storm.GetChildren()) if (c is AudioStreamPlayer p && p.Name.ToString().StartsWith("Thunder")) { players++; if (p.VolumeDb > WeatherRig.NearThunderDb + 0.01f) players += 100; }
        Check("thunder: a far and a near rumble play, never louder than the near limit", players == 2, players.ToString());
        {
            // weather-ground-1213: the approved generated thunder: each strike's roll rendered on a worker and played on the weather bus, a second one while the first sounds ducked (burst-safe)
            var strikes = WeatherPlan.StrikesIn(120, 1200);
            var s1 = strikes[0]; var s2 = strikes[1];
            int rollsBefore = 0; foreach (var c in storm.GetChildren()) if (c is AudioStreamPlayer p && p.Name.ToString().StartsWith("Thunder")) rollsBefore++;
            storm.PlayThunder(s1); storm.WaitThunderRenders(10000); storm.Update(WeatherClock.At(WeatherId.Thunderstorm, quiet), 1f, Vector3.Zero);
            float first = storm.LastRollDb;
            storm.PlayThunder(s2); storm.WaitThunderRenders(10000); storm.Update(WeatherClock.At(WeatherId.Thunderstorm, quiet), 1f, Vector3.Zero);
            float second = storm.LastRollDb;
            int after = 0; foreach (var c in storm.GetChildren()) if (c is AudioStreamPlayer p && p.Name.ToString().StartsWith("Thunder") && p.Bus == WeatherRig.BusName) after++;
            float undamped = WeatherRig.NearThunderDb + WeatherThunderSynth.RollDb(s2.Seed, s2.SoundDelay, 0);
            Check("thunder (generated rolls): two strikes' own rolls are rendered and started (headless audio may end them at once), never above the near cap, the second ducked while the first sounds", first > WeatherRig.SilentDb && second > WeatherRig.SilentDb && first <= WeatherRig.NearThunderDb + 1e-3f && second < undamped - 2f && storm.ThunderDropped == 0,
                $"players {rollsBefore} -> {after}, first {first:F1} dB, second {second:F1} dB (undamped {undamped:F1})");
            GD.Print($"SELFTEST INFO thunder: last render {storm.LastRenderMs:F0} ms, {storm.LastRenderBytes / 1024} KB of PCM (one roll, one worker)");
            // recheck 3 T1: rolls asked for ahead that never come due (a preset change, a clock jump) are evicted, so the cache never fills and silences later thunder
            // recheck 4 P2 and P5: exact counts, so the check fails if the eviction or the accounting breaks
            int dropped0 = storm.ThunderDropped, evicted0 = storm.ThunderEvicted, held0 = storm.ThunderHeld;
            var ahead = WeatherPlan.StrikesIn(1300, 3000);
            int asked = 0; foreach (var s in ahead) { if (asked == WeatherRig.ThunderPrefetchMax - held0) break; storm.PrefetchThunder(s); asked++; }
            int heldFull = storm.ThunderHeld;
            storm.PrefetchThunder(ahead[asked]);                 // a full cache refuses a prefetch: not a loss
            int droppedAfterRefusal = storm.ThunderDropped;
            storm.PlayThunder(strikes[2]);                       // a sound that arrives while the cache is full: a loss
            int droppedFullDue = storm.ThunderDropped;
            storm.PruneThunder(1e6);                             // every held roll is far behind this clock and never came due: evicted, not lost
            int evicted = storm.ThunderEvicted - evicted0, heldAfter = storm.ThunderHeld, started0 = storm.ThunderStarted;
            storm.PlayThunder(strikes[3]); storm.WaitThunderRenders(10000); storm.Update(WeatherClock.At(WeatherId.Thunderstorm, quiet), 1f, Vector3.Zero);
            Check("thunder (recheck 3, 4): stale rolls are evicted (counted apart, not as lost), a strike due while the cache is full counts as lost, a refused prefetch does not, and a later strike plays",
                asked > 0 && heldFull == WeatherRig.ThunderPrefetchMax && droppedAfterRefusal == dropped0 && droppedFullDue == dropped0 + 1 && evicted == heldFull && heldAfter == 0 && storm.ThunderStarted == started0 + 1 && storm.ThunderDropped == dropped0 + 1,
                $"held {held0} -> {heldFull} -> {heldAfter}, dropped {dropped0} -> {droppedAfterRefusal} -> {droppedFullDue} -> {storm.ThunderDropped}, evicted {evicted}, started {started0} -> {storm.ThunderStarted}");
        }
        var stormStart = WeatherClock.At(WeatherId.Thunderstorm, 0.2);
        storm.Update(stormStart, stormStart.Intensity, Vector3.Zero);   // the weather finish: the storm is full the moment it starts
        Check("thunderstorm start: full at once (rain, wind, its sky blending in)", stormStart.Intensity > 0.99f && storm.Raining && storm.WindBlowing && storm.SkyLook == WeatherId.Thunderstorm, $"{stormStart.Intensity}");

        var squall = new WeatherRig(); anchor.AddChild(squall);
        var sqStart = WeatherClock.At(WeatherId.AshSquall, 0.2);
        squall.Update(sqStart, sqStart.Intensity, Vector3.Zero);   // the weather finish: no near-empty opening
        var dense = squall.GetNodeOrNull<WeatherField>("AshSquall");
        Check("ash squall start: the dense ash blows at once along the wind, the wind blows, no text yet", dense is { Emitting: true } && dense.Velocity.X > 0.3f && squall.WindBlowing && !squall.WarningShown && WeatherPlan.AshShare(sqStart) > 0.99f, dense?.Velocity.ToString() ?? "no ash");
        var sqWarn = WeatherClock.At(WeatherId.AshSquall, 60 + 45 - 20);   // 20 s before the buildup ends
        squall.Update(sqWarn, sqWarn.Intensity, Vector3.Zero);
        Check("ash squall late buildup: the ash still falls and the intensifying text shows", squall.AshFalling && squall.WarningShown);
        var sqPeak = WeatherClock.At(WeatherId.AshSquall, 60 + 45 + 40);
        squall.Update(sqPeak, sqPeak.Intensity, Vector3.Zero, 0f);
        var dustNode = squall.GetNodeOrNull<CpuParticles3D>("AshDust");
        Check("ash squall peak (repair 1): wind-driven dust sheets blow along the wind at street level, faded near the camera, with dense pale ash", squall.Dusting && dustNode is not null && dustNode.Direction.X > 0.3f
            && squall.DustAlpha >= WeatherRig.DustAlphaFull * 0.99f && dustNode.Mesh is QuadMesh { Material: ShaderMaterial dm } && WeatherGroundMaterial.DistanceFade(dm) == (WeatherRig.DustFadeNearM, WeatherRig.DustFadeFarM)
            && dense is { Emitting: true } && dense.Amount >= (int)(WeatherRig.AshCount * 0.8f * 0.25f), $"{squall.DustAlpha} {dense?.Amount}");
        squall.SetShelter(1f, false); squall.Update(sqPeak, sqPeak.Intensity, Vector3.Zero, 0f);
        Check("ash squall: no dust under a roof", !squall.Dusting);
        squall.SetShelter(0f, false);
        var rec = WeatherClock.At(WeatherId.AshSquall, 60 + 45 + 90 + 59);
        squall.Update(rec, rec.Intensity, Vector3.Zero);
        Check("ash squall recovery: the ash eases but never stops (at least half)", dense is { Emitting: true } && WeatherPlan.AshShare(rec) >= 0.5f, WeatherPlan.AshShare(rec).ToString());

        var embers = new WeatherRig(); anchor.AddChild(embers);
        var ew = WeatherClock.At(WeatherId.EmberWind, 150);
        embers.Update(ew, ew.Intensity, Vector3.Zero);
        var em = embers.GetNodeOrNull<WeatherField>("Embers");
        Check("ember wind: sparse embers rise on the wind (at most the sparse count), nothing else", embers.Embering && em is { Amount: <= WeatherRig.EmberCount * 2 } && !embers.Raining && !embers.AshFalling && embers.GlowAlpha == 0f, em?.Amount.ToString() ?? "");
        // weather fidelity (owner 2026-11-25): the embers keep their rain-motion shader and look (no sprite, no tier, no light factor); the others take the sprite and tier shaders, which compile in every renderer
        string emberCode = WeatherField.ShaderCode(WeatherField.Kind.Ember);
        em?.UseSprite(null); em?.SetTier(true, 1f);
        Check("fidelity: the ember shader is the rain-motion one (no sprite, no depth read) and the ember layer takes no tier", !emberCode.Contains("sprite") && !emberCode.Contains("depth_tex") && em is { High: false }, "");
        Check("fidelity: the ember tint is the rain-motion tint (1, 0.62, 0.25), not lit by the grade", em is not null && em.Material.GetShaderParameter("tint").AsColor() is var et && Mathf.IsEqualApprox(et.R, 1f) && Mathf.IsEqualApprox(et.G, 0.62f) && Mathf.IsEqualApprox(et.B, 0.25f), em?.Material.GetShaderParameter("tint").AsColor().ToString() ?? "");
        string streakLow = WeatherField.ShaderCode(WeatherField.Kind.Streak), streakHigh = WeatherField.ShaderCode(WeatherField.Kind.Streak, true), dotHigh = WeatherField.ShaderCode(WeatherField.Kind.Dot, true);
        Check("fidelity: the Medium/Compatibility streak reads no depth; the High streak and flake do", !streakLow.Contains("hint_depth_texture") && streakHigh.Contains("hint_depth_texture") && dotHigh.Contains("hint_depth_texture") && streakLow.Contains("uniform sampler2D sprite"), "");
        Check("fidelity: the grade's light stays within its bounds and is 1 with no weather", Mathf.IsEqualApprox(WeatherRig.GradeLight(SmClient.Customizer.Model.LightingGrade.Identity), 1f)
            && WeatherRig.GradeLight(WeatherGrade.For(WeatherId.Thunderstorm, 1f)) is >= WeatherRig.LightMin and < 1f
            && WeatherRig.GradeLight(WeatherGrade.For(WeatherId.AshSquall, 1f)) is >= WeatherRig.LightMin and < 1f, $"storm {WeatherRig.GradeLight(WeatherGrade.For(WeatherId.Thunderstorm, 1f)):F2} ash {WeatherRig.GradeLight(WeatherGrade.For(WeatherId.AshSquall, 1f)):F2}");
        // tune (review): the layers follow the map's light at the camera: a dark interior (dim ambient, the sun shut out) is darker than an open street, the sun counts only under open sky, and the factor stays in bounds
        float street = WeatherRig.MapLight(0.25f, 1f, 1f), interior = WeatherRig.MapLight(0.21f, 1.2f, 0f), half = WeatherRig.MapLight(0.25f, 1f, 0.5f);
        Check("fidelity tune: the map's light is lower in a covered, dim place than on an open street, and in bounds", interior < half && half < street && interior >= WeatherRig.MapLightMin && street <= WeatherRig.MapLightMax
            && WeatherRig.MapLight(float.NaN, float.PositiveInfinity, float.NaN) is >= WeatherRig.MapLightMin and <= WeatherRig.MapLightMax, $"street {street:F2} half {half:F2} interior {interior:F2}");
        Check("fidelity tune 2/3: grit and dust are darker in shade than in sun, the dust keeps more of its light than the grit, both at least 0.65 at the light's floor", WeatherRig.GritLight(WeatherRig.MapLightMin) >= 0.65f && WeatherRig.GritLight(0.5f) < WeatherRig.GritLight(0.86f)
            && WeatherRig.VolumeLight(0.5f) > WeatherRig.GritLight(0.5f) && WeatherRig.VolumeLight(WeatherRig.MapLightMin) >= 0.7f, $"grit shade {WeatherRig.GritLight(0.5f):F2} sun {WeatherRig.GritLight(0.86f):F2} dust shade {WeatherRig.VolumeLight(0.5f):F2}");
        {
            string repo = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
            string install = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sm-wx-fake-install");
            bool refusedRepo = WeatherSprites.TrySetDump(System.IO.Path.Combine(repo, "dump"), repo, install) is not null && WeatherSprites.DumpDir is null;
            bool refusedInstall = WeatherSprites.TrySetDump(System.IO.Path.Combine(install, "data", "x"), repo, install) is not null && WeatherSprites.DumpDir is null;
            bool accepted = WeatherSprites.TrySetDump(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sm-wx-dump"), repo, install) is null && WeatherSprites.DumpDir is not null;
            string gitTree = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sm-wx-gittree-" + System.Environment.ProcessId);
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(gitTree, ".git"));
            bool refusedGit = WeatherSprites.TrySetDump(System.IO.Path.Combine(gitTree, "sub", "dump"), repo, install) is not null && WeatherSprites.DumpDir is null;
            try { System.IO.Directory.Delete(gitTree, true); } catch (System.IO.IOException) { } catch (System.UnauthorizedAccessException) { }
            Check("fidelity tune 3: the sprite dump refuses a folder inside any Git work tree outside the repository too", refusedGit, gitTree);
            WeatherSprites.TrySetDump(null, repo, install);
            Check("fidelity tune: the sprite dump refuses the repository and the game install, accepts a private folder", refusedRepo && refusedInstall && accepted && WeatherSprites.DumpDir is null, $"{refusedRepo} {refusedInstall} {accepted}");
        }
        embers.Update(WeatherClock.At(WeatherId.None, 0), 0f, Vector3.Zero);
        squall.Update(WeatherClock.At(WeatherId.None, 0), 0f, Vector3.Zero);
        storm.Update(WeatherClock.At(WeatherId.None, 0), 0f, Vector3.Zero);
        Check("none: every W2 effect stops at once (the wind bed fades out over 0.5 s)", !embers.Embering && !squall.AshFalling && !squall.WarningShown && (!squall.WindBlowing || squall.BedsFading) && !storm.Raining && storm.GlowAlpha == 0f);

        var wind = WeatherSynth.Wind();
        var far = WeatherSynth.Thunder(5, false); var near = WeatherSynth.Thunder(5, true);
        Check("synth: wind loops, thunder does not, none is silent or clipping", wind.LoopMode == AudioStreamWav.LoopModeEnum.Forward && far.LoopMode == AudioStreamWav.LoopModeEnum.Disabled && Peak(wind) > 400 && Peak(wind) < 30000 && Peak(far) > 400 && Peak(far) < 32767 && Peak(near) > 400 && Peak(near) < 32767,
            $"wind {Peak(wind)} far {Peak(far)} near {Peak(near)}");

        // repair 1: the --dev-script words survive stray quotes from nested quoting
        Check("dev script: stray quotes are dropped, every word kept", string.Join("|", DevToolsPanel.SplitScript("\"weather:rain, wxslide:20:3 ,weather:clear\"")) == "weather:rain|wxslide:20:3|weather:clear", string.Join("|", DevToolsPanel.SplitScript("\"weather:rain, wxslide:20:3 ,weather:clear\"")));
        Check("skies: drawn in this renderer only when it is not Compatibility", WeatherRig.SkyDrawn == (RenderingServer.GetCurrentRenderingMethod() != "gl_compatibility"));

        // the weather finish: rain coverage at speed, Low Fog's ground fog, the preset skies and Clear's removal. Rain motion (series 37): the rain is a field wrapped round the camera, so the drops round it are as many wherever it jumps to
        {
            var fast = new WeatherRig(); anchor.AddChild(fast);
            var rainAt = WeatherClock.At(WeatherId.Rain, 130);
            fast.Update(rainAt, 1f, Vector3.Zero);
            var nfield = fast.GetNodeOrNull<WeatherField>("Rain");
            Check("rain motion repair: a field switched on fades in (hidden at first, not popped in)", nfield is { Emitting: true, Visible: false, Level: 0f });
            fast.SettleFields();
            int rest = fast.DensityAround().Near, lo = int.MaxValue, hi = 0;
            foreach (var at in new[] { new Vector3(3.3f, 0f, 0f), new Vector3(9.1f, -5.5f, 0.4f), new Vector3(9.1f, -17f, 2f), new Vector3(30f, 12f, -7f), new Vector3(-41f, 18f, 63f), new Vector3(-41.5f, 1.2f, 63f) })   // sideways at 20 m/s, a fall at 33 m/s, a jump-pack lift-off, far jumps
            {
                fast.Update(rainAt, 1f, at);
                int n = fast.DensityAround().Near;
                lo = Math.Min(lo, n); hi = Math.Max(hi, n);
            }
            Check("rain motion: the near drops within 8 m of the camera stay as many wherever and however fast it moves (no fewer than 30 % under standing; weather-ground-1213: a sample of about 150 drops, so up to 40 % over it is the draw)", rest > 40 && lo >= rest * 0.7f && hi <= rest * 1.4f, $"{rest}: {lo}..{hi}");
            Check("rain motion (weather-ground-1213 boxes): with no canopy, on flat ground the near rain spans today's 11 m under the camera to its 13 m drawn top, not ahead of it", fast.GetNodeOrNull<WeatherField>("Rain") is { } nf && Math.Abs(nf.Position.X) < 1e-4f && Math.Abs(nf.Position.Z) < 1e-4f
                && Math.Abs(nf.Position.Y - nf.Box.Y * 0.5f + WeatherRig.NearUnderM) < 0.01f && Math.Abs(nf.TopY - (fast.GlobalPosition.Y + WeatherRig.NearTopOverM)) < 0.01f, $"{fast.GetNodeOrNull<WeatherField>("Rain")?.Position} top {fast.GetNodeOrNull<WeatherField>("Rain")?.TopY}");
            if (nfield is not null)
            {
                nfield.Emitting = false; nfield.Advance(0.1);
                bool fadingOut = nfield.Visible && nfield.Level > 0.7f && nfield.Level < 0.9f && fast.FieldsFading && fast.Active;
                nfield.Advance(0.25); nfield.Advance(0.25);
                Check("rain motion repair: a field switched off fades over 0.5 s (still drawn, the rig kept), then hides", fadingOut && !nfield.Visible && nfield.Level == 0f, $"{nfield.Level}");
                nfield.Emitting = true; nfield.Settle();
            }
            fast.Update(rainAt, 1f, Vector3.Zero);
            float alphaFull = fast.RainAlpha;
            var rainLull = WeatherClock.At(WeatherId.Rain, 45);   // the opening's end: the lull
            fast.Update(rainLull, rainLull.Intensity, Vector3.Zero);
            Check("rain lull: still raining, fainter than full, never near none", fast.Raining && fast.RainAlpha < alphaFull && fast.RainAlpha > alphaFull * 0.5f && rainLull.Intensity >= 0.5f, $"{alphaFull} -> {fast.RainAlpha} at {rainLull.Intensity}");
            var hissP = fast.GetNodeOrNull<AudioStreamPlayer>("RainHiss");
            Check("rain lull: the hiss follows the rain's amplitude (within 7 dB of full)", hissP is { Playing: true } && hissP.VolumeDb > WeatherRig.LoudestDb - 7f, hissP?.VolumeDb.ToString() ?? "");
            fast.Update(WeatherClock.At(WeatherId.Rain, 130), 1f, Vector3.Zero);
            Check("rain: an overcast sky of its own blends in (not all at once)", fast.SkyLook == WeatherId.Rain && fast.SkyCover > 0f && fast.SkyCover < WeatherRig.RainSkyFull, fast.SkyCover.ToString());
            float nearAlphaRaining = fast.RainAlpha, farAlphaRaining = AlphaOf(fast.GetNodeOrNull<WeatherField>("RainFar"));
            var nearVelRaining = fast.GetNodeOrNull<WeatherField>("Rain")?.Velocity ?? Vector3.Zero;
            fast.Update(WeatherClock.At(WeatherId.Clear, 10), 1f, Vector3.Zero);
            Check("clear, entered from rain: no rain, no splashes, the hiss fading (0.5 s), the sky fading out", !fast.Raining && (hissP is { Playing: false } || fast.BedsFading) && !fast.Splashing && WeatherRig.SkyTarget(WeatherId.Clear, 1f) == 0f);
            Check("rain motion repair 2: the rain fading out keeps its last tint and fall (no step to a fainter look, no snapped lean)", fast.RainAlpha == nearAlphaRaining && AlphaOf(fast.GetNodeOrNull<WeatherField>("RainFar")) == farAlphaRaining
                && (fast.GetNodeOrNull<WeatherField>("Rain")?.Velocity ?? Vector3.One) == nearVelRaining && fast.FieldsFading, $"{nearAlphaRaining} -> {fast.RainAlpha}");
            fast.QueueFree();

            var fog = new WeatherRig(); anchor.AddChild(fog);
            var fogStart = WeatherClock.At(WeatherId.LowFog, 0.2);
            fog.Update(fogStart, fogStart.Intensity, new Vector3(0f, 6f, 0f), 2f);
            var cards = fog.GetNodeOrNull<CpuParticles3D>("LowFog");
            Check("low fog: ground cards at once, on the ground under the player, fading near the camera, within the sparse count", fog.Fogging && cards is not null && Math.Abs(fog.FogBase - 2f) < 0.01f && Math.Abs(cards.GlobalPosition.Y - (2f + WeatherRig.FogBandM * 0.5f)) < 0.01f
                && cards.Amount <= (int)(WeatherRig.FogCount * 1.2f) && cards.Mesh is QuadMesh { Material: ShaderMaterial fm } && WeatherGroundMaterial.DistanceFade(fm) == (WeatherRig.FogFadeNearM, WeatherRig.FogFadeFarM), $"{fog.FogBase} {cards?.GlobalPosition}");
            Check("low fog: no sky of its own, no rain", fog.SkyLook == WeatherId.None && !fog.Raining);
            fog.Update(fogStart, fogStart.Intensity, new Vector3(0f, 12f, 0f), 8f);   // up on a balcony: the fog's base climbs slowly
            Check("low fog: on a balcony the fog stays lower for a while", fog.FogBase < 3f, fog.FogBase.ToString());
            fog.SetShelter(1f, false); fog.Update(fogStart, fogStart.Intensity, Vector3.Zero, 0f);
            Check("low fog: none under a roof", !fog.Fogging);
            fog.SetShelter(0f, false);
            fog.Update(WeatherClock.At(WeatherId.Clear, 1), 1f, Vector3.Zero);
            Check("clear, entered from low fog: the ground fog stops at once", !fog.Fogging);
            fog.QueueFree();
            Check("skies: rain overcast, the storm heavier, none for the quiet presets", WeatherRig.SkyTarget(WeatherId.Thunderstorm, 0.5f) > WeatherRig.SkyTarget(WeatherId.Rain, 0.5f) && WeatherRig.SkyTarget(WeatherId.Rain, 1f) > 0f
                && WeatherRig.SkyTarget(WeatherId.LowFog, 1f) == 0f && WeatherRig.SkyTarget(WeatherId.AshSquall, 1f) == 0f && WeatherRig.SkyTarget(WeatherId.EmberWind, 1f) == 0f && WeatherRig.SkyTarget(WeatherId.None, 1f) == 0f);
        }

        // W4: shelter. Under cover the near layers stop and fade, the far layer rains outside a hole, the weather bus is low-passed, the sounds are cut (never louder); back in the open everything returns.
        var sh = new WeatherRig(); anchor.AddChild(sh);
        var shStorm = WeatherClock.At(WeatherId.Thunderstorm, 135);
        sh.Update(shStorm, 1f, Vector3.Zero);
        var shRain = sh.GetNodeOrNull<WeatherField>("Rain"); var shFar = sh.GetNodeOrNull<WeatherField>("RainFar"); var shSplash = sh.GetNodeOrNull<CpuParticles3D>("Splash"); var shMist = sh.GetNodeOrNull<CpuParticles3D>("RainMist");
        var shHiss = sh.GetNodeOrNull<AudioStreamPlayer>("RainHiss"); var shWind = sh.GetNodeOrNull<AudioStreamPlayer>("WindBed");
        float hissOpen = shHiss?.VolumeDb ?? 0f, windOpen = shWind?.VolumeDb ?? 0f;
        var nearAlphaOpen = AlphaOf(shRain);
        Check("shelter, in the open: all four rain layers fall, the bus is not filtering, no hole in the far layer", shRain is { Emitting: true } && shFar is { Emitting: true } && shSplash is { Emitting: true } && shMist is { Emitting: true } && sh.BusCutoffHz >= WeatherShelterMix.OpenHz - 1f && !sh.FarHoleOn, $"{sh.BusCutoffHz} {sh.FarHoleOn}");
        sh.SetShelter(0.5f, false);
        sh.Update(shStorm, 1f, Vector3.Zero);
        var nearAlphaHalf = AlphaOf(shRain);
        Check("shelter halfway: the near rain is fainter and the bus half-way muffled, still falling", shRain is { Emitting: true } && nearAlphaHalf < nearAlphaOpen * 0.7f && sh.BusCutoffHz < WeatherShelterMix.OpenHz * 0.5f && sh.BusCutoffHz > WeatherShelterMix.MuffledHz, $"{nearAlphaOpen} -> {nearAlphaHalf}, {sh.BusCutoffHz} Hz");
        sh.SetShelter(1f, false);
        sh.Update(shStorm, 1f, Vector3.Zero);
        Check("sheltered: the near rain, splashes and mist have stopped", shRain is { Emitting: false } && shSplash is { Emitting: false } && shMist is { Emitting: false } && !sh.Splashing);
        Check("sheltered: the far layer keeps raining outside a hole round the player, fainter", shFar is { Emitting: true } && sh.FarHoleOn && Math.Abs(shFar.HoleM - (WeatherShelterMix.FarHoleRadiusM + WeatherField.HoleSoftM)) < 0.01f && shFar.HoleNowM < WeatherShelterMix.FarHoleRadiusM - 1f, $"hole now {shFar?.HoleNowM}");   // repair: the hole eases open over 0.5 s (not yet, in the same frame)
        Check("sheltered: the weather bus is low-passed to the muffled cutoff", Math.Abs(sh.BusCutoffHz - WeatherShelterMix.MuffledHz) < 30f && AudioServer.GetBusIndex(WeatherRig.BusName) >= 0, $"{sh.BusCutoffHz}");
        Check("sheltered: rain and wind are quieter than in the open, never above their caps; the hiss and wind play on the weather bus",
            shHiss is { Playing: true } && shHiss.VolumeDb < hissOpen - 1f && shHiss.VolumeDb <= WeatherRig.LoudestDb && shHiss.Bus == WeatherRig.BusName && shWind is { Playing: true } && shWind.VolumeDb < windOpen - 1f && shWind.VolumeDb <= WeatherRig.WindLoudestDb && shWind.Bus == WeatherRig.BusName, $"{hissOpen}->{shHiss?.VolumeDb} {windOpen}->{shWind?.VolumeDb}");
        sh.PlayRumble(3, false); sh.PlayRumble(4, true);
        bool thunderOk = true; int thunders = 0;
        foreach (var c in sh.GetChildren()) if (c is AudioStreamPlayer tp && tp.Name.ToString().StartsWith("Thunder")) { thunders++; thunderOk &= tp.Bus == WeatherRig.BusName && tp.VolumeDb <= WeatherRig.NearThunderDb && tp.VolumeDb > -30f; }
        Check("sheltered: thunder still plays (duller on the muffled bus, a little quieter, never above its cap)", thunders == 2 && thunderOk, $"{thunders}");
        sh.SetShelter(0f, false);
        sh.Update(shStorm, 1f, Vector3.Zero);
        Check("back in the open: the near layers fall again, the hole closes, the bus is unfiltered, the sounds are back",
            shRain is { Emitting: true } && shSplash is { Emitting: true } && !sh.FarHoleOn && shFar is { HoleM: 0f } && sh.BusCutoffHz >= WeatherShelterMix.OpenHz - 1f && Math.Abs((shHiss?.VolumeDb ?? 0f) - hissOpen) < 0.01f, $"{sh.BusCutoffHz}");
        // ash and embers: none under cover
        var shAsh = new WeatherRig(); anchor.AddChild(shAsh);
        var ashPeak = WeatherClock.At(WeatherId.AshSquall, 60 + 45 + 40);
        shAsh.Update(ashPeak, ashPeak.Intensity, Vector3.Zero);
        var shAshMain = shAsh.GetNodeOrNull<WeatherField>("AshSquall");
        bool ashOpen = shAshMain is { Emitting: true };
        shAsh.SetShelter(1f, true);
        shAsh.Update(ashPeak, ashPeak.Intensity, Vector3.Zero);
        Check("shelter: the ash stops under cover and returns outside; the warning text is a readability cue and stays", ashOpen && shAshMain is { Emitting: false } && !shAsh.AshFalling, $"{ashOpen}");
        var shAshWarn = WeatherClock.At(WeatherId.AshSquall, 60 + 45 - 20);
        shAsh.Update(shAshWarn, shAshWarn.Intensity, Vector3.Zero);
        Check("shelter: the ash warning text still shows under cover", shAsh.WarningShown);
        shAsh.SetShelter(0f, false);
        shAsh.Update(ashPeak, ashPeak.Intensity, Vector3.Zero);
        Check("shelter: the ash is back when the cover ends", shAsh.AshFalling);
        var shEmber = new WeatherRig(); anchor.AddChild(shEmber);
        var ewState = WeatherClock.At(WeatherId.EmberWind, 150);
        shEmber.SetShelter(1f, false);
        shEmber.Update(ewState, ewState.Intensity, Vector3.Zero);
        Check("shelter: no embers under cover", !shEmber.Embering);
        shEmber.SetShelter(0f, false);
        shEmber.Update(ewState, ewState.Intensity, Vector3.Zero);
        Check("shelter: embers back outside", shEmber.Embering);

        await CanopyChecks(anchor);

        // W4: trim. The counts step down on long frames, stay at or above every floor and at or below the preset's own count, and come back.
        var tr = new WeatherRig(); anchor.AddChild(tr);
        tr.Update(shStorm, 1f, Vector3.Zero);
        var trRain = tr.GetNodeOrNull<WeatherField>("Rain"); var trFar = tr.GetNodeOrNull<WeatherField>("RainFar"); var trSplash = tr.GetNodeOrNull<CpuParticles3D>("Splash"); var trMist = tr.GetNodeOrNull<CpuParticles3D>("RainMist");
        int full = tr.ParticleTotal; int changes = 0; tr.TrimChanged += (_, _) => changes++;
        for (int f = 0; f < 600 && tr.Trim.Level < WeatherTrim.MaxLevel; f++) tr.StepTrim(0.05);   // 50 ms frames
        Check("trim: long frames step the counts down to the lowest level, one change per step", tr.Trim.Level == WeatherTrim.MaxLevel && changes == WeatherTrim.MaxLevel && tr.ParticleTotal < full * 0.6f, $"{full} -> {tr.ParticleTotal} in {changes} steps");
        Check("trim: no layer goes below its floor", trRain!.Amount >= WeatherRig.NearFloor && trFar!.Amount >= WeatherRig.FarFloor && trSplash!.Amount >= WeatherRig.SplashFloor && trMist!.Amount >= WeatherRig.MistFloor, $"{trRain.Amount} {trFar.Amount} {trSplash.Amount} {trMist.Amount}");
        Check("trim: the readability cues are unchanged (the glow limits and the ash warning text stand)", WeatherPlan.GlowMaxAlpha <= 0.06f + 1e-6f && (tr.GlowAlpha == 0f || tr.GlowAlpha <= WeatherRig.ReducedSkyFlashAlpha + 1e-6f));
        for (int f = 0; f < 60 * 60 && tr.Trim.Level > 0; f++) tr.StepTrim(1.0 / 60);   // then calm 60 fps frames
        Check("trim: with headroom the counts return to the preset's own", tr.Trim.Level == 0 && tr.ParticleTotal == full && trRain.Amount == (int)Math.Max(WeatherRig.NearFloor, WeatherRig.RainNearCount * WeatherRig.QualityScale()), $"{tr.ParticleTotal} vs {full}");
        int before = changes; for (int f = 0; f < 60 * 30; f++) tr.StepTrim(1.0 / 60);
        Check("trim: healthy frames cause no more changes (no oscillation)", changes == before);
        tr.QueueFree(); sh.QueueFree(); shAsh.QueueFree(); shEmber.QueueFree();

        rig.QueueFree(); storm.QueueFree(); squall.QueueFree(); embers.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Check("the rigs are freed", !IsInstanceValid(rig) && !IsInstanceValid(storm) && !IsInstanceValid(squall) && !IsInstanceValid(embers));

        Check("the weather bus goes with the last rig", AudioServer.GetBusIndex(WeatherRig.BusName) < 0);

        WeatherClientLink.Model = null;
        GD.Print($"WEATHER SELFTEST RESULT {(_failed == 0 ? "PASS" : "FAIL")} ({_passed} passed, {_failed} failed)");
        GetTree().Quit(_failed == 0 ? 0 : 1);
    }
}
