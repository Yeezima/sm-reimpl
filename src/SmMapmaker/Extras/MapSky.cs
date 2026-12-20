using System.Text.Json.Nodes;

namespace SmMapmaker;

/// <summary>
/// The map's own sky picture (format 6, optional top-level <c>sky</c>; docs/mapmaker.md "Sky picture"): an equirectangular panorama from the map's <see cref="MapDocument.Images"/>,
/// drawn as the sky in play with the ambient light and reflections taken from it, and the sun aimed where the picture's sun is so shadows match. GAME-VISIBLE: part of the map's hash.
/// It replaces the plain daylight look and cannot be combined with a Classic <see cref="MapLook"/> (that brings its own sky).
/// </summary>
/// <param name="Image">The image's id (its SHA-256); the map must list it.</param>
/// <param name="Rotation">Degrees the panorama is turned about the vertical axis (Godot's <c>Environment.sky_rotation.y</c>), 0 up to 360.</param>
/// <param name="SunAzimuth">Degrees, in game space (Z up): 0 toward +X, 90 toward +Y. Where the sun light comes from.</param>
/// <param name="SunElevation">Degrees above the horizon, 1 to 90.</param>
/// <param name="Energy">Brightness of the picture as sky and ambient light (the panorama's energy multiplier), 0.1 to 4.</param>
public sealed record MapSky(string Image, float Rotation = 0f, float SunAzimuth = 45f, float SunElevation = 45f, float Energy = 1f)
{
    public const float MinElevation = 1f, MaxElevation = 90f, MinEnergy = 0.1f, MaxEnergy = 4f;

    public JsonObject ToNode() => new()
    {
        ["image"] = Image, ["rotation"] = Rotation, ["sunAzimuth"] = SunAzimuth, ["sunElevation"] = SunElevation, ["energy"] = Energy,
    };

    /// <summary>The unit direction toward the sun in game space (Z up).</summary>
    public System.Numerics.Vector3 TowardSun()
    {
        double az = SunAzimuth * Math.PI / 180.0, el = SunElevation * Math.PI / 180.0;
        return new System.Numerics.Vector3((float)(Math.Cos(el) * Math.Cos(az)), (float)(Math.Cos(el) * Math.Sin(az)), (float)Math.Sin(el));
    }

    /// <summary>Reads <c>sky</c> (a file: <c>bad-file</c>) or a <c>set-sky</c> op's fields over <paramref name="current"/> (<c>bad-op</c>). Angles are normalised to 0 up to 360.</summary>
    public static MapSky FromNode(JsonNode? n, string code = "bad-file", MapSky? current = null)
    {
        var o = Json.Obj(n, "sky", code);
        var image = current is null ? Json.ReqStr(o, "image", "sky", code) : Json.Str(o["image"], "sky.image", code, nullable: true) ?? current.Image;
        if (!MapImage.IsImageId(image)) throw new MapException(code, $"sky.image '{image}' is not an image id (the SHA-256 of the file, 64 lowercase hex).");
        float rotation = Num(o, "rotation", current?.Rotation ?? 0f, code);
        float azimuth = Num(o, "sunAzimuth", current?.SunAzimuth ?? 45f, code);
        float elevation = Num(o, "sunElevation", current?.SunElevation ?? 45f, code);
        float energy = Num(o, "energy", current?.Energy ?? 1f, code);
        if (elevation < MinElevation || elevation > MaxElevation) throw new MapException(code, $"sky.sunElevation must be {MinElevation:0} to {MaxElevation:0} degrees.");
        if (energy < MinEnergy || energy > MaxEnergy) throw new MapException(code, $"sky.energy must be {MinEnergy} to {MaxEnergy:0}.");
        return new MapSky(image, Wrap(rotation), Wrap(azimuth), elevation, energy);
    }

    static float Num(JsonObject o, string key, float fallback, string code)
    {
        if (o[key] is null) return fallback;
        // any number type (review-1 N1): parsed text, or a node built in memory from a float or an int, read as Json.Num reads it (finite only)
        float f;
        try { f = Json.Num(o[key], $"sky.{key}", code); }
        catch (MapException) { throw new MapException(code, $"sky.{key} must be a number."); }
        if (Math.Abs(f) <= 100_000) return f;
        throw new MapException(code, $"sky.{key} must be a number.");
    }

    static float Wrap(float deg)
    {
        float w = deg % 360f;
        if (w < 0f) w += 360f;
        return w >= 360f ? 0f : w;
    }
}
