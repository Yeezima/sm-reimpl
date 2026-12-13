using System;
using Godot;
using SmSim.Extras.Weather;

namespace SmClient.Extras.Weather;

/// <summary>
/// Weather to the real ground (weather-ground-1213; client only, presentation only, **ours**): the <see cref="WeatherCanopy"/> round the camera as a float texture the weather's shaders read per drop (Godot space, Y up): a
/// <see cref="Size"/> x <see cref="Size"/> window of <see cref="CellM"/> m texels (128 m) whose corner snaps to <see cref="SnapM"/> m, each texel the canopy's Godot height (<see cref="WeatherFieldWrap.CanopyUnknown"/> where its
/// tile is not built yet: the fields draw their drops there unculled, the ground layers hide theirs). Re-filled when the camera crosses a snap or a tile is finished, at most <see cref="RefreshHz"/> times a second. Also keeps the lowest canopy per
/// <see cref="BlockM"/> m block, so the rig can place its boxes' bottoms on the lowest ground round the camera without reading every texel.
/// <para>The game-to-Godot transform must turn game Z into Godot Y alone (a level map, as every map is); any other turns the canopy off (<see cref="Supported"/>) and the weather keeps its old behaviour.</para>
/// </summary>
public sealed class WeatherCanopyTexture
{
    public const int Size = 256;
    public const float CellM = 0.5f, SnapM = 16f, BlockM = 4f;
    public const double RefreshHz = 4.0;
    const int Blocks = (int)(Size * CellM / BlockM);   // 32
    const int TexelsPerBlock = Size / Blocks;           // 8

    readonly float[] _heights = new float[Size * Size];
    readonly float[] _blockMin = new float[Blocks * Blocks];
    readonly byte[] _bytes = new byte[Size * Size * 4];
    readonly Image _image;
    public ImageTexture Texture { get; }
    /// <summary>The window's corner (Godot x, z of texel (0, 0)'s outer corner) and its span (m).</summary>
    public Vector2 Origin { get; private set; }
    public float Span => Size * CellM;
    /// <summary>At least one texel holds a known canopy.</summary>
    public bool Ready { get; private set; }
    /// <summary>The transform is a level one (game Z is Godot Y alone).</summary>
    public bool Supported { get; private set; } = true;
    /// <summary>The share of known texels in the last fill (the log), and the fills so far.</summary>
    public float KnownShare { get; private set; }
    public int Fills { get; private set; }

    int _version = -1;
    Vector2 _filledFor = new(float.NaN, float.NaN);
    double _sinceFill = 1e9;

    public WeatherCanopyTexture()
    {
        Array.Fill(_heights, WeatherFieldWrap.CanopyUnknown);
        Array.Fill(_blockMin, float.PositiveInfinity);
        _image = Image.CreateEmpty(Size, Size, false, Image.Format.Rf);
        WriteBytes();
        _image.SetData(Size, Size, false, Image.Format.Rf, _bytes);
        Texture = ImageTexture.CreateFromImage(_image);
    }

    /// <summary>The texture's corner for a camera at Godot (<paramref name="x"/>, <paramref name="z"/>): the window centred on the camera, snapped.</summary>
    public static Vector2 OriginFor(float x, float z)
    {
        float half = Size * CellM * 0.5f;
        return new Vector2(MathF.Floor((x - half) / SnapM) * SnapM, MathF.Floor((z - half) / SnapM) * SnapM);
    }

    /// <summary>
    /// Once a frame: asks the canopy for the tiles round the camera and re-fills the texture when the window moved or a tile was finished (rate-limited). <paramref name="gameToGodot"/> is the game space's global transform.
    /// Returns true when the texture changed this frame.
    /// </summary>
    public bool Update(WeatherCanopy canopy, Transform3D gameToGodot, Vector3 cameraGodot, double dt)
    {
        _sinceFill += dt;
        var basis = gameToGodot.Basis;
        var up = basis * new Vector3(0f, 0f, 1f);
        var gx = basis * new Vector3(1f, 0f, 0f);
        var gy = basis * new Vector3(0f, 1f, 0f);
        Supported = up.Y > 1e-4f && MathF.Abs(up.X) < 1e-4f && MathF.Abs(up.Z) < 1e-4f && MathF.Abs(gx.Y) < 1e-4f && MathF.Abs(gy.Y) < 1e-4f;
        if (!Supported) { if (Ready) Clear(); return false; }
        var inv = gameToGodot.AffineInverse();
        var camGame = inv * cameraGodot;
        canopy.Request(camGame.X, camGame.Y);
        var origin = OriginFor(cameraGodot.X, cameraGodot.Z);
        if (Ready && origin != _filledFor)
        {
            // review N4: 1 m of hysteresis, so a camera resting on a snap line does not refill every frame
            var wobble = OriginFor(cameraGodot.X + (origin.X > _filledFor.X ? -1f : origin.X < _filledFor.X ? 1f : 0f), cameraGodot.Z + (origin.Y > _filledFor.Y ? -1f : origin.Y < _filledFor.Y ? 1f : 0f));
            if (wobble == _filledFor) origin = _filledFor;
        }
        bool moved = origin != _filledFor;
        bool newer = canopy.Version != _version;
        if (!moved && !newer) return false;
        if (!moved && _sinceFill < 1.0 / RefreshHz) return false;
        Fill(canopy, gameToGodot, inv, origin);
        return true;
    }

    void Fill(WeatherCanopy canopy, Transform3D toGodot, Transform3D toGame, Vector2 origin)
    {
        _version = canopy.Version;
        _filledFor = origin;
        _sinceFill = 0;
        Fills++;
        Origin = origin;
        float scaleY = (toGodot.Basis * new Vector3(0f, 0f, 1f)).Y, offY = toGodot.Origin.Y;   // a level transform: Godot y = scaleY x game z + offY
        int known = 0;
        (int X, int Y) lastTile = (int.MinValue, int.MinValue);
        float[]? cells = null;
        Array.Fill(_blockMin, float.PositiveInfinity);
        var step = toGame.Basis * new Vector3(CellM, 0f, 0f);   // a level transform is affine: one texel along x is one fixed step in game space
        for (int j = 0; j < Size; j++)
        {
            float z = origin.Y + (j + 0.5f) * CellM;
            var row = toGame * new Vector3(origin.X + 0.5f * CellM, 0f, z);
            for (int i = 0; i < Size; i++)
            {
                var g = row + step * i;
                float h = WeatherFieldWrap.CanopyUnknown;
                var t = WeatherCanopy.TileOf(g.X, g.Y);
                if (t != lastTile) { lastTile = t; cells = canopy.Tile(t.X, t.Y); }
                if (cells is not null) { float gz = cells[WeatherCanopy.CellIndex(g.X, g.Y, t)]; h = scaleY * gz + offY; known++; int b = (j / TexelsPerBlock) * Blocks + i / TexelsPerBlock; if (h < _blockMin[b]) _blockMin[b] = h; }
                _heights[j * Size + i] = h;
            }
        }
        KnownShare = known / (float)(Size * Size);
        Ready = known > 0;
        WriteBytes();
        _image.SetData(Size, Size, false, Image.Format.Rf, _bytes);
        Texture.Update(_image);
    }

    void Clear()
    {
        Array.Fill(_heights, WeatherFieldWrap.CanopyUnknown);
        Array.Fill(_blockMin, float.PositiveInfinity);
        Ready = false; _filledFor = new Vector2(float.NaN, float.NaN); _version = -1;
        WriteBytes();
        _image.SetData(Size, Size, false, Image.Format.Rf, _bytes);
        Texture.Update(_image);
    }

    void WriteBytes() => Buffer.BlockCopy(_heights, 0, _bytes, 0, _bytes.Length);

    /// <summary>The canopy's Godot height at Godot (<paramref name="x"/>, <paramref name="z"/>) as the shaders read it (<see cref="WeatherFieldWrap.CanopyUnknown"/> outside the window or where unknown).</summary>
    public float HeightAt(float x, float z)
    {
        if (!Ready) return WeatherFieldWrap.CanopyUnknown;
        int i = (int)MathF.Floor((x - Origin.X) / CellM), j = (int)MathF.Floor((z - Origin.Y) / CellM);
        if ((uint)i >= Size || (uint)j >= Size) return WeatherFieldWrap.CanopyUnknown;
        return _heights[j * Size + i];
    }

    /// <summary>The lowest known canopy (Godot y) in the square of half-side <paramref name="radius"/> round Godot (<paramref name="x"/>, <paramref name="z"/>), by <see cref="BlockM"/> m blocks; null when none is known.</summary>
    public float? LowestAround(float x, float z, float radius)
    {
        if (!Ready) return null;
        int b0 = (int)MathF.Floor((x - radius - Origin.X) / BlockM), b1 = (int)MathF.Floor((x + radius - Origin.X) / BlockM);
        int c0 = (int)MathF.Floor((z - radius - Origin.Y) / BlockM), c1 = (int)MathF.Floor((z + radius - Origin.Y) / BlockM);
        float best = float.PositiveInfinity;
        for (int c = Math.Max(0, c0); c <= Math.Min(Blocks - 1, c1); c++)
            for (int b = Math.Max(0, b0); b <= Math.Min(Blocks - 1, b1); b++)
                best = Math.Min(best, _blockMin[c * Blocks + b]);
        return float.IsFinite(best) ? best : null;
    }

    /// <summary>The share of the known texels whose canopy is over Godot height <paramref name="y"/> (the canopy log: an invisible ceiling over the streets would make it nearly 1).</summary>
    public float ShareAbove(float y)
    {
        int known = 0, above = 0;
        foreach (float h in _heights) { if (h <= WeatherFieldWrap.CanopyUnknown) continue; known++; if (h > y) above++; }
        return known > 0 ? above / (float)known : 0f;
    }

    /// <summary>Test seam (selftest, stills): fills the window round (<paramref name="x"/>, <paramref name="z"/>) from a canopy at once, whatever the rate limit.</summary>
    public void FillNow(WeatherCanopy canopy, Transform3D gameToGodot, float x, float z) => Fill(canopy, gameToGodot, gameToGodot.AffineInverse(), OriginFor(x, z));
}
