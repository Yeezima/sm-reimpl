using System;
using Godot;
using SmSim.Extras.Weather;

namespace SmClient.Extras.Weather;

/// <summary>
/// Weather to the real ground (weather-ground-1213; client only, presentation only, **ours**; spec/behavior.md "Weather canopy"): the rig's half of the canopy (<see cref="WeatherCanopy"/>, <see cref="WeatherCanopyTexture"/>).
/// With a canopy bound and known:
/// <list type="bullet">
/// <item>every precipitation field culls its drops under their column's top surface and fades them as they land on it (<see cref="WeatherField.Canopy"/>), so rain, ash and embers fall all the way to the street below a ledge or stair
/// and never under a roof or grate, while the open columns beside a roof still show them;</item>
/// <item>the rain, flake and ember boxes reach down to the lowest canopy round the camera (<see cref="PlaceBoxes"/>; their tops stay today's), the grit is a band over each column's own ground;</item>
/// <item>the ground layers (splashes, mist, Low Fog, the squall's dust) lie on their own column's canopy (<see cref="WeatherGroundMaterial"/>);</item>
/// <item>W4's per-viewer visual switches (the near layers off under cover, the far rain's dry ring, the fog and dust off) are not used: the shelter level stays for the sound only (the muffled bus, the beds' levels) and the light.</item>
/// </list>
/// Without one (before the first tiles are built, a bot, a map the transform does not suit) the rig draws as before.
/// </summary>
public sealed partial class WeatherRig
{
    WeatherCanopyTexture? _canopy;

    /// <summary>The canopy round the camera (set by the view; null: none).</summary>
    public WeatherCanopyTexture? Canopy
    {
        get => _canopy;
        set
        {
            _canopy = value;
            if (_rain is not null) _rain.Canopy = value;
            if (_rainFar is not null) _rainFar.Canopy = value;
            if (_ashMain is not null) _ashMain.Canopy = value;
            if (_ashWarn is not null) _ashWarn.Canopy = value;
            if (_embers is not null) _embers.Canopy = value;
        }
    }

    /// <summary>The canopy acts now (bound and holding a known column).</summary>
    public bool CanopyActive => _canopy is { Ready: true };

    float _groundRef = float.NaN;

    /// <summary>
    /// Review B1 (Fable, 2026-12-13): the height (Godot y) the ground layers' emitters lay their particles out on while the canopy acts. It is fixed from the moment the canopy acts (the floor under the player then) and never
    /// follows the player, because a live particle keeps the world height it was emitted at and the shader moves it by its column's canopy less this reference: a reference that moved (a stair, a ledge) shifted every live
    /// card, sheet or puff by the change for its whole life. Without a canopy the emitters follow the player's floor as before. NaN: none yet.
    /// </summary>
    float GroundLayout(float floorNow)
    {
        if (!CanopyActive) { _groundRef = float.NaN; return floorNow; }
        // recheck 2: taken again when the player's floor is more than ReanchorM from it (a reference taken while spectating or before a spawn, a teleport, a very tall map): the live particles shift once, then hold
        if (float.IsNaN(_groundRef) || float.IsFinite(floorNow) && Math.Abs(floorNow - _groundRef) > ReanchorM)
        {
            bool again = !float.IsNaN(_groundRef);
            _groundRef = MathF.Round(floorNow);
            if (again)
            {
                // recheck 3 F4: the live particles were laid out on the old height; the emitters start again (fog and dust preprocess a full life, so they refill at once). Recheck 4 P1: only the ones emitting now, because
                // Restart() also switches an emitter on, and the rig keeps the stopped emitters of earlier presets (a Low Fog bank must not reappear in an Ash Squall after a 30 m fall)
                foreach (var p in new[] { _splash, _mist, _fog, _dust }) if (p is { Emitting: true }) p.Restart();
                Reanchors++;
            }
        }
        return _groundRef;
    }

    /// <summary>How far (m) the player's floor may be from the layout height before it is taken again (recheck 2).</summary>
    public const float ReanchorM = 30f;

    /// <summary>The times the layout height was taken again (the selftest).</summary>
    public int Reanchors { get; private set; }

    /// <summary>The ground layers' fixed layout height now (NaN without a canopy; the selftest).</summary>
    public float GroundLayoutRef => _groundRef;

    float _nearBottom = float.NaN, _farBottom = float.NaN, _flakeBottom = float.NaN, _emberBottom = float.NaN;

    /// <summary>The flakes' and embers' drawn top over the camera (m; today's box tops) and the least they reach under it (m; today's), with the tops' fades (m).</summary>
    public const float FlakeTopOverM = 3.5f, FlakeUnderM = 2.5f, FlakeTopSoftM = 0.45f, EmberTopOverM = 6.5f, EmberUnderM = 3.5f, EmberTopSoftM = 0.75f;

    /// <summary>
    /// Once a frame: each box's bottom (relative to the camera) moves toward <see cref="WeatherFieldWrap.BoxBottomOffset"/> of the lowest canopy round the camera within the box's half-width (the down-ray ground
    /// <paramref name="fallbackGround"/> without a canopy), at most <see cref="BoxEaseMps"/>, and its top is cut at today's height over the camera. The field wraps by its box, so moving the box never moves a drop.
    /// </summary>
    void PlaceBoxes(Vector3 cameraAt, float fallbackGround)
    {
        float dt = (float)Math.Clamp(RealDt, 0.0, 0.25);
        Place(_rain, NearBox, NearTopOverM, NearUnderM, NearTopSoftM, ref _nearBottom);
        Place(_rainFar, FarBox, FarTopOverM, FarUnderM, FarTopSoftM, ref _farBottom);
        Place(_ashWarn, FlakeBox, FlakeTopOverM, FlakeUnderM, FlakeTopSoftM, ref _flakeBottom);
        Place(_embers, EmberBox, EmberTopOverM, EmberUnderM, EmberTopSoftM, ref _emberBottom);

        void Place(WeatherField? f, Vector3 box, float topOver, float under, float topSoft, ref float bottom)
        {
            if (f is null) return;
            float? lowest = _canopy is { Ready: true } c ? c.LowestAround(cameraAt.X, cameraAt.Z, box.X * 0.5f) : null;
            lowest ??= fallbackGround;
            float fade = WeatherFieldWrap.EdgeShare * box.Y * 0.5f;
            float want = WeatherFieldWrap.BoxBottomOffset(lowest.Value - cameraAt.Y, box.Y, topOver, under, fade);
            bottom = float.IsNaN(bottom) ? want : bottom + Math.Clamp(want - bottom, -BoxEaseMps * dt, BoxEaseMps * dt);
            f.Position = new Vector3(0f, bottom + box.Y * 0.5f, 0f);
            f.SetTop(cameraAt.Y + topOver, topSoft);
        }
    }

    /// <summary>The boxes' bottoms under the camera now (m; the selftest and the density log).</summary>
    public (float Near, float Far, float Flakes, float Embers) BoxBottoms => (_nearBottom, _farBottom, _flakeBottom, _emberBottom);
}
