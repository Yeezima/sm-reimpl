using System.Linq;
using Godot;
using SmMapmaker;

namespace SmClient;

/// <summary>
/// A Mapmaker map's own sky picture in play (mapmaker-custom-sky-1221; added content, docs/mapmaker.md "Sky picture"): the map's panorama becomes the sky, the ambient light and reflections
/// come from it, and the sun is aimed where the map says the picture's sun is, so shadows fall away from it. Client only (the picture is presentation; the server never reads it). A picture
/// this PC lacks, or cannot decode, leaves the plain daylight look and says why (like a material's missing picture: presentation never refuses a join).
/// </summary>
public static class CustomMapSky
{
    /// <summary>Ours (estimate, to tune by eye): the sun under a sky picture; the picture's own brightness drives the ambient light.</summary>
    static readonly Color SunColor = new(1f, 0.88f, 0.74f);
    const float SunEnergy = 1.5f, AmbientEnergy = 1f, ShadowDistance = 160f;
    /// <summary>The widest sky this client decodes for drawing (a 2:1 panorama of 4096 x 2048 is about 45 MB with mipmaps); a larger picture is scaled down first, so a shared map cannot stall the join on an 8192 px sky (review).</summary>
    const int MaxSkyWidth = 4096;

    /// <summary>Applies <paramref name="sky"/> of <paramref name="doc"/> (the map file at <paramref name="mapPath"/>) to the view's sun and environment. Returns the line to log; throws on a missing or unreadable picture.</summary>
    public static string Apply(MapDocument doc, SmMapmaker.MapSky sky, string? mapPath, DirectionalLight3D sun, Godot.Environment env)
    {
        var info = doc.Images.FirstOrDefault(i => i.Id == sky.Image) ?? throw new System.InvalidOperationException($"the map lists no image {sky.Image[..12]}...");
        var data = MapImages.Read(info, mapPath, new MapLibrary(null))
            ?? throw new System.InvalidOperationException($"the sky picture '{info.Name}' ({info.Id[..12]}...) is neither in the images folder beside the map nor in the library");
        var image = new Image();
        var err = info.Format == "jpg" ? image.LoadJpgFromBuffer(data) : image.LoadPngFromBuffer(data);
        if (err != Error.Ok) throw new System.InvalidOperationException($"the sky picture '{info.Name}' could not be decoded ({err})");
        if (image.GetWidth() > MaxSkyWidth) image.Resize(MaxSkyWidth, System.Math.Max(1, (int)((long)image.GetHeight() * MaxSkyWidth / image.GetWidth())), Image.Interpolation.Bilinear);
        image.GenerateMipmaps();
        env.BackgroundMode = Godot.Environment.BGMode.Sky;
        env.Sky = new Sky
        {
            SkyMaterial = new PanoramaSkyMaterial { Panorama = ImageTexture.CreateFromImage(image), EnergyMultiplier = sky.Energy },
            RadianceSize = Sky.RadianceSizeEnum.Size256,
            ProcessMode = Sky.ProcessModeEnum.Quality,
        };
        env.SkyRotation = new Vector3(0f, Mathf.DegToRad(sky.Rotation), 0f);
        env.AmbientLightSource = Godot.Environment.AmbientSource.Sky;
        env.AmbientLightSkyContribution = 1f;
        env.AmbientLightEnergy = AmbientEnergy;
        env.ReflectedLightSource = Godot.Environment.ReflectionSource.Sky;

        // Game space is Z up; the world (and the sky) is Y up: game (x, y, z) is world (x, z, -y), the client's GameSpace basis.
        var g = sky.TowardSun();
        var toSun = new Vector3(g.X, g.Z, -g.Y).Normalized();
        var up = Mathf.Abs(toSun.Y) > 0.999f ? Vector3.Forward : Vector3.Up;
        sun.Basis = Basis.LookingAt(-toSun, up);   // a directional light shines along its -Z
        sun.LightColor = SunColor;
        sun.LightEnergy = SunEnergy;
        sun.ShadowEnabled = true;
        sun.DirectionalShadowMaxDistance = ShadowDistance;
        return $"sky picture '{info.Name}' ({image.GetWidth()} x {image.GetHeight()}), turned {sky.Rotation:0.#} degrees, sun from azimuth {sky.SunAzimuth:0.#} at {sky.SunElevation:0.#} degrees, energy {sky.Energy:0.##}";
    }
}
