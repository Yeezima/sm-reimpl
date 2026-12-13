using System;
using Godot;
using SmSim.Extras.Weather;

namespace SmClient.Extras.Weather;

/// <summary>
/// The W2 half of the rig (client only, presentation only, **ours**): the Ash Squall's drifting ash (a sparse warning emitter in the buildup, a dense one at the peak, both leaning on the wind), Ember Wind's sparse
/// embers, the Thunderstorm's sky-only glow (a pale blue-white film on a half dome behind the world, additive, at most <see cref="WeatherPlan.GlowMaxAlpha"/>, pulsed by <see cref="WeatherPlan.CloudGlow"/>; with the full-flash setting up to <see cref="WeatherPlan.FullGlowMaxAlpha"/>; the screen's own lift is in the lighting grade), the procedural wind bed, thunder rumbles and the Ash Squall's short warning text.
/// </summary>
public sealed partial class WeatherRig
{
    WeatherField? _ashWarn, _ashMain, _embers;   // rain motion (series 37): wrapped world fields like the rain
    StandardMaterial3D? _glowMaterial;
    ShaderMaterial? _ashMainMaterial => _ashMain?.Material;
    ShaderMaterial? _ashWarnMaterial => _ashWarn?.Material;
    ShaderMaterial? _emberMaterial => _embers?.Material;
    MeshInstance3D? _glow;
    AudioStreamPlayer? _wind;
    CanvasLayer? _warnLayer;

    /// <summary>Hide HUD is on (the view's <c>HudShown</c> is false; owner 2026-12-01 "everything 2D"): the Ash Squall's warning text is not drawn.</summary>
    public bool WarningHidden { get; set; }
    Label? _warnLabel;
    AudioStreamWav?[]? _farThunder, _nearThunder;
    bool _fxActive;

    /// <summary>The sky glow's current alpha (0 when none), for the selftest and the log.</summary>
    public float GlowAlpha => _glowMaterial?.AlbedoColor.A ?? 0f;
    public bool AshFalling => (_ashMain is { Emitting: true }) || (_ashWarn is { Emitting: true });
    public bool Embering => _embers is { Emitting: true };
    public bool WindBlowing => _wind is { Playing: true };
    public bool WarningShown => _warnLabel is { Visible: true };
    public bool FxActive => _fxActive;

    void UpdateFx(WeatherState st, float i, float wind)
    {
        var id = st.Id;
        float yaw = WeatherPlan.WindYaw(id);
        var windDir = new Vector3(MathF.Cos(yaw), 0f, MathF.Sin(yaw));

        // ash (Ash Squall): the warning emitter sprinkles from the buildup, the dense one is the crosswind
        float ash = WeatherPlan.AshShare(st);
        bool warnOn = id == WeatherId.AshSquall && ash > 0.005f, mainOn = ash > 0.12f;   // the sparse emitter runs through the whole squall; the dense one adds to it at the peak
        if (warnOn) _ashWarn ??= BuildFlakes(WeatherTrim.Count(Math.Max(AshWarnFloor, (int)(AshCount * 0.2f * FlakeVolumeScale * QualityScale())), AshWarnFloor, Trim.Level));
        if (mainOn) _ashMain ??= BuildGrit(Count(AshCount, AshMainFloor));
        float near = CanopyActive ? 1f : WeatherShelterMix.NearAlpha(Shelter);
        bool cover = !CanopyActive && Shelter >= WeatherShelterMix.NearOffAbove;   // under cover no ash or ember falls near the player (the fade runs first, then the emitters stop); weather-ground-1213: with the canopy each column knows its own roof
        ConfigureFlakes(warnOn && !cover, ash, windDir, wind, near);
        ConfigureGrit(mainOn && !cover, ash, windDir, wind, near);

        // embers (Ember Wind, preview): sparse, lit by themselves, riding the wind and rising
        float ember = WeatherPlan.EmberDensity(id, i);
        bool embersOn = ember > 0.02f;
        if (embersOn) _embers ??= BuildEmbers();
        if (_embers is not null)
        {
            _embers.Emitting = embersOn && !cover;
            if (embersOn)
            {
                float speed = 2.5f + 4f * wind;
                _embers.Velocity = (windDir + Vector3.Up * 0.25f).Normalized() * speed + Vector3.Up * 0.5f;   // the old emitter's direction and speed, and half a second of its 0.25 m/s2 lift
                _emberMaterial?.SetShaderParameter(PTint, new Color(1f, 0.62f, 0.25f, (0.55f + 0.45f * ember) * near));
            }
        }

        // thunder's cloud glow: a pale film on the sky only (a half dome behind the world); never the screen
        float glowAlpha = 0f, flash = 0f;
        if (id == WeatherId.Thunderstorm)
        {
            glowAlpha = WeatherPlan.GlowMaxAlpha * WeatherPlan.CloudGlow(st.Elapsed, st.Span);   // reduced: faint and slow
            flash = FullFlash ? WeatherPlan.FullFlash(st.Elapsed, st.Span) : WeatherPlan.ReducedFlash(st.Elapsed, st.Span);   // weather-ground-1213: the split-second flash of each strike (softer with the reduced setting)
            glowAlpha = Math.Max(glowAlpha, (FullFlash ? WeatherPlan.FullGlowMaxAlpha : ReducedSkyFlashAlpha) * SkyRendererScale * flash);   // the sky's flash a little gentler in Compatibility too (SkyCompatScale)   // the sky brightens with the flash
        }
        if (glowAlpha > 0.0005f) EnsureGlow();
        if (_glow is not null)
        {
            _glow.Visible = glowAlpha > 0.0005f;
            if (_glowMaterial is not null) _glowMaterial.AlbedoColor = new Color(0.66f, 0.76f, 1f, 0f).Lerp(new Color(0.92f, 0.95f, 1f, 0f), Math.Clamp(flash, 0f, 1f)) with { A = glowAlpha };   // whiter at a strike
        }
        UpdateBolt(flash);

        // wind bed
        bool windOn = wind > 0.02f;
        if (windOn && _wind is null) { _wind = new AudioStreamPlayer { Name = "WindBed", Stream = WeatherSynth.Wind(), VolumeDb = SilentDb, Bus = AcquireBus() }; AddChild(_wind); }
        if (_wind is not null)
        {
            if (windOn)
            {
                _windFade.Cancel();
                // repair 2: the squall's and the storm's wind follow their level like the hiss (4 to 6 dB down at the lull); Ember Wind keeps its W2 law (its look and role are kept)
                float bed = id == WeatherId.EmberWind ? Mathf.Lerp(SilentDb, WindLoudestDb, Math.Clamp(wind, 0f, 1f)) : WeatherPlan.WindBedDb(i, st.Elapsed, WindLoudestDb, SilentDb);   // repair 3: by the intensity, not the wind strength
                _wind.VolumeDb = bed + WeatherShelterMix.WindDb(Shelter);
                if (!_wind.Playing) _wind.Play();
            }
            else if (_wind.Playing)
            {
                _windFade.Start(_wind.VolumeDb);   // repair 2: a 0.5 s fade to silence, then the stop
                _wind.VolumeDb = _windFade.Step(RealDt, out bool done);
                if (done) _wind.Stop();
            }
        }

        // the Ash Squall's warning text (a short cue beside the visible and audible ones; no critical cue is audio alone)
        bool warn = WeatherPlan.Warning(st);
        if (warn && _warnLabel is null) BuildWarning();
        if (_warnLabel is not null) _warnLabel.Visible = warn && !WarningHidden;   // Hide HUD hides the text (the squall itself goes on)

        PumpThunder(RealDt);
        _fxActive = AshFalling || Embering || (_glow is { Visible: true }) || BoltLit || windOn || warn || (_thunderPlayers > 0) || ThunderPending;
    }

    int _thunderPlayers;
    readonly System.Collections.Generic.List<(AudioStreamPlayer, float)> _rumbles = new();   // the procedural rumbles still sounding, with their own level (weather fix 5)
    float _thunderFadeDb;

    /// <summary>Weather fix 5: the rumbles sounding now are <paramref name="db"/> below their own level (the fade on a switch to None); 0 restores.</summary>
    public void FadeThunder(float db)
    {
        _thunderFadeDb = db;
        foreach (var (p, b) in _rumbles) if (GodotObject.IsInstanceValid(p)) p.VolumeDb = b + db;
    }

    /// <summary>Weather fix 5: every rumble stops at once and is freed (the end of the fade); the rig may then be freed as usual.</summary>
    public void StopThunder()
    {
        foreach (var (p, _) in _rumbles) if (GodotObject.IsInstanceValid(p)) { p.Stop(); p.QueueFree(); }
        _rumbles.Clear();
        _thunderPlayers = 0;
        ClearThunder();   // recheck 3 T1: a roll still rendering never starts after the stop
        _thunderFadeDb = 0f;
    }

    /// <summary>A rumble of thunder from the procedural synth (a far one at <see cref="FarThunderDb"/>, a near one at <see cref="NearThunderDb"/>); the plan spaces strikes at least 0.4 s apart (a burst may overlap its rolls), and each player frees itself.</summary>
    public void PlayRumble(uint seed, bool near, float extraDb = 0f, float pitchCents = 0f)
    {
        var bank = near ? (_nearThunder ??= new AudioStreamWav?[2]) : (_farThunder ??= new AudioStreamWav?[3]);
        int k = (int)(seed % (uint)bank.Length);
        var stream = bank[k] ??= WeatherSynth.Thunder(unchecked((uint)(k * 7919 + 13)), near);
        float baseDb = Math.Min(near ? NearThunderDb : FarThunderDb, (near ? NearThunderDb : FarThunderDb) + extraDb) + WeatherShelterMix.ThunderDb(Shelter);
        var player = new AudioStreamPlayer { Name = near ? "ThunderNear" : "ThunderFar", Stream = stream, VolumeDb = baseDb + _thunderFadeDb, Bus = AcquireBus(), PitchScale = MathF.Pow(2f, Math.Clamp(pitchCents, -1200f, 1200f) / 1200f) };   // weather-ground-1213: each roll its own pitch
        AddChild(player);
        _thunderPlayers++;
        _rumbles.Add((player, baseDb));
        player.Finished += () => { _thunderPlayers = Math.Max(0, _thunderPlayers - 1); _rumbles.RemoveAll(r => r.Item1 == player); player.QueueFree(); };
        player.Play();
    }

    // ---- builders ----

    static GradientTexture2D? _dot;

    /// <summary>A soft round dot (white to transparent, radial), so flecks and embers are round, not square quads. Shared.</summary>
    static GradientTexture2D SoftDot()
    {
        if (_dot is not null) return _dot;
        var g = new Gradient();
        g.SetColor(0, new Color(1f, 1f, 1f, 1f));
        g.SetColor(1, new Color(1f, 1f, 1f, 0f));
        g.AddPoint(0.5f, new Color(1f, 1f, 1f, 0.9f));   // a solid core, a soft rim
        return _dot = new GradientTexture2D { Gradient = g, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(0.5f, 0f), Width = 32, Height = 32 };
    }

    /// <summary>Repair 2: the ash colour (a pale grey-ochre), the soft flakes' size (m) and their near fade (m: invisible nearer than the first, full from the second, so no flake at the lens reads as a blurred orb).</summary>
    public const float AshR = 0.62f, AshG = 0.56f, AshB = 0.47f, AshFleckM = 0.16f, AshNearFadeM = 0.6f, AshNearFullM = 2.5f;
    /// <summary>
    /// Repair 2 (the second attempt: 800 then 1300 soft dots drifting through a 32 m box read as a handful of specks on Manufactorum): the squall's body is wind-driven grit, streaks along the wind drawn with the rain's axial streak
    /// shader (each streak the grit's speed times a short shutter, so even a far one is a visible line), emitted half a life upwind in a narrow street-level band (rain motion, series 37: now a wrapped world field round the camera, below) so the whole life is spent crossing the
    /// player's surroundings instead of leaving them. Width and length of a streak (m), the band's half-width, half-height and its middle's height over the camera (m), the life (s).
    /// </summary>
    public const float GritWidthM = 0.035f, GritLengthM = 0.5f, GritHalfHeightM = 2.2f, GritMidOverCameraM = -0.2f;
    /// <summary>
    /// Rain motion (series 37): the grit's band round the camera is a wrapped world field (<see cref="WeatherField"/>) <see cref="GritHalfWidthM"/> to each side (repair 2's emitter: 11 m, its grains crossing it in about 2 s, so about 0.6
    /// of a life's grains were beside the player at once; the wider field keeps that density with every grain shown: (11 / 13.5)^2 = 0.66).
    /// </summary>
    public const float GritHalfWidthM = 13.5f;

    WeatherField BuildGrit(int amount)
    {
        var p = new WeatherField("AshSquall", WeatherField.Kind.Streak, Capacity(AshCount, AshMainFloor), amount, new Vector3(GritHalfWidthM * 2f, GritHalfHeightM * 2f, GritHalfWidthM * 2f), new Vector2(GritWidthM, GritLengthM), 0.6f, 1.4f, 1.0f, 0f, 0x6A11)
        { Position = new Vector3(0f, GritMidOverCameraM, 0f), Canopy = Canopy };
        p.SetGroundRelative(true);   // weather-ground-1213: the street-level band over each column's own ground (0 to 4.4 m), not round the camera
        SetStreak(p.Material, new Vector3(1f, -0.04f, 0f), new Color(AshR, AshG, AshB), 0.6f);
        AddChild(p);
        return p;
    }

    void ConfigureGrit(bool on, float share, Vector3 windDir, float wind, float nearAlpha)
    {
        if (_ashMain is null) return;
        _ashMain.Emitting = on;
        if (!on) return;
        float speed = 8f + 10f * wind;   // a squall's grit outruns the flakes
        var dir = new Vector3(windDir.X, -0.04f, windDir.Z);
        _ashMain.Velocity = dir.Normalized() * speed - new Vector3(0f, 0.5f, 0f);   // along the wind, sinking a little (the old emitter's 0.5 m/s2 over its life)
        SetStreak(_ashMainMaterial, dir, new Color(AshR, AshG, AshB), (0.38f + 0.37f * Math.Clamp(share, 0f, 1f)) * nearAlpha);
    }

    /// <summary>The grit streaks' alpha now (selftest).</summary>
    public float GritAlpha => _ashMainMaterial?.GetShaderParameter("tint").AsColor().A ?? 0f;

    /// <summary>
    /// Rain motion (series 37): the soft flakes' and the embers' wrapped boxes round the camera (m, full size) and their middles' heights over the camera (m; the starting place: weather-ground-1213 moves the box's bottom to the
    /// ground round the camera each frame, <see cref="PlaceBoxes"/>). Weather-ground-1213: the boxes are 16 m (was 6) and 20 m (was 10) tall so the ash and the embers reach the street below a ledge; the counts rise with the volume
    /// (<see cref="FlakeVolumeScale"/>, <see cref="EmberCount"/>), so the density is today's.
    /// </summary>
    public static readonly Vector3 FlakeBox = new(24f, 16f, 24f), EmberBox = new(44f, 20f, 44f);
    /// <summary>The flakes' count over the old 6 m box's (16 / 6).</summary>
    public const float FlakeVolumeScale = 16f / 6f;
    public const float FlakeMidM = 0.5f, EmberMidM = 1.5f;
    /// <summary>Repair: the old flake emitter's life (s), which sets the share of flakes it kept near the player (<see cref="WeatherFieldWrap.EmitterShare"/>).</summary>
    public const float FlakeLifeSeconds = 3f;

    WeatherField BuildFlakes(int amount)
    {
        var p = new WeatherField("AshWarning", WeatherField.Kind.Dot, Capacity((int)(AshCount / 5 * FlakeVolumeScale), AshWarnFloor), amount, FlakeBox, new Vector2(AshFleckM, AshFleckM), 0.5f, 1.5f, AshNearFadeM, AshNearFullM, 0x6A12, grouped: true)
        { Position = new Vector3(0f, FlakeMidM, 0f), Canopy = Canopy };
        p.SetCanopyShape(0.3f, AshFleckM * 0.75f);
        p.Material.SetShaderParameter("tint", new Color(AshR, AshG, AshB, 0.7f));
        AddChild(p);
        return p;
    }

    void ConfigureFlakes(bool on, float share, Vector3 windDir, float wind, float nearAlpha)
    {
        if (_ashWarn is null) return;
        _ashWarn.Emitting = on;
        if (!on) return;
        float speed = 4f + 8f * wind;
        _ashWarn.Velocity = new Vector3(windDir.X, -0.02f, windDir.Z).Normalized() * (speed * 0.925f) - new Vector3(0f, 0.5f, 0f);   // the old emitter's mean speed (0.7 to 1.15 of it) and its slow sink
        _ashWarnMaterial?.SetShaderParameter(PTint, new Color(AshR, AshG, AshB, (0.5f + 0.35f * Math.Clamp(share, 0f, 1f)) * nearAlpha));
        _ashWarn.Keep = WeatherFieldWrap.EmitterShare(FlakeBox.X, speed * 0.925f, FlakeLifeSeconds);   // repair: the old emitter's near density at any wind (its 3 s flakes left the 24 m box at high wind; the field shows every drop)
    }

    WeatherField BuildEmbers()
    {
        var p = new WeatherField("Embers", WeatherField.Kind.Ember, Capacity(EmberCount, EmberFloor), Count(EmberCount, EmberFloor), EmberBox, new Vector2(0.16f, 0.16f), 0.5f, 1.4f, 0.01f, 0f, 0x6A13, grouped: true)   // sparse on purpose: about 4 in 100 m3 at High
        { Position = new Vector3(0f, EmberMidM, 0f), Canopy = Canopy };
        p.SetCanopyShape(0.3f, 0.12f);   // weather-ground-1213 (owner 2026-12-13: only the embers' ground and roof handling change): culled under their column's roof, down to the ground
        p.Material.SetShaderParameter("tint", new Color(1f, 0.62f, 0.25f, 0.8f));
        AddChild(p);
        return p;
    }

    void EnsureGlow()
    {
        if (_glow is not null) return;
        _glowMaterial = new StandardMaterial3D
        {
            ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            BlendMode = BaseMaterial3D.BlendModeEnum.Add,
            CullMode = BaseMaterial3D.CullModeEnum.Front,   // seen from inside
            AlbedoColor = new Color(0.66f, 0.76f, 1f, 0f),
            DisableFog = true,
            DisableReceiveShadows = true,
        };
        _glow = new MeshInstance3D
        {
            Name = "SkyGlow",
            Mesh = new SphereMesh { Radius = 120f, Height = 120f, IsHemisphere = true, RadialSegments = 24, Rings = 8, Material = _glowMaterial },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            Visible = false,
            ExtraCullMargin = 200f,
        };
        AddChild(_glow);
    }

    void BuildWarning()
    {
        _warnLayer = new CanvasLayer { Name = "WeatherWarning", Layer = 6 };
        _warnLabel = new Label { Text = "ASH SQUALL INTENSIFYING", Visible = false, HorizontalAlignment = HorizontalAlignment.Center, MouseFilter = Control.MouseFilterEnum.Ignore };
        _warnLabel.AddThemeColorOverride("font_color", new Color(1f, 0.78f, 0.45f));
        _warnLabel.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        _warnLabel.AddThemeConstantOverride("outline_size", 4);
        _warnLabel.AddThemeFontSizeOverride("font_size", 22);
        _warnLabel.SetAnchorsPreset(Control.LayoutPreset.CenterTop);
        _warnLabel.OffsetTop = 70f;
        _warnLabel.OffsetLeft = -300f;
        _warnLabel.OffsetRight = 300f;
        _warnLayer.AddChild(_warnLabel);
        AddChild(_warnLayer);
    }
}
