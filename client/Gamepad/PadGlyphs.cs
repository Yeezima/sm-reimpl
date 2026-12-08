using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;
using SmFormats.Obpk;

namespace SmClient;

/// <summary>
/// ui-slice1-build-1208 (owner, decisions item 19, plate 5): the original's own Xbox 360 button prompts for the Armoury's pad hint strip, read from the player's install at runtime
/// (<c>data/packages/ui_common_pc.oppc</c>, the atlas <c>xbox_button_y.png.dds</c>, 244 x 252: X, Y, A, B, Start and Back at about 31 px). Read-only, on a worker thread, nothing written
/// or cached on disk, nothing of it in the repo or a release. Until it is read, or when it cannot be, <see cref="Get"/> returns null and the strip shows the button's letter instead.
/// </summary>
public static class PadGlyphs
{
    public const string Package = "data/packages/ui_common_pc.oppc";
    const string AtlasName = "xbox_button_y";
    /// <summary>The atlas size the boxes below were measured on: another size (another build of the art) gets the letters, never wrong crops (review low 8).</summary>
    static readonly Vector2I AtlasSize = new(244, 252);

    /// <summary>The prompts' places in the atlas (px, mip 0), measured by the mockup worker on plate 5.</summary>
    static readonly Dictionary<JoyButton, Rect2> Boxes = new()
    {
        [JoyButton.Y] = new Rect2(173, 41, 30, 31), [JoyButton.A] = new Rect2(207, 41, 32, 31), [JoyButton.B] = new Rect2(175, 0, 31, 31),
        [JoyButton.X] = new Rect2(210, 0, 30, 30), [JoyButton.Start] = new Rect2(171, 78, 34, 32), [JoyButton.Back] = new Rect2(207, 78, 34, 32),
    };

    static Task<byte[]?>? _loading;
    static Texture2D? _atlas;
    static bool _failed;
    static readonly Dictionary<JoyButton, Texture2D> _glyphs = new();

    /// <summary>Starts the read (once). <paramref name="gameDir"/> null: no install, letters only.</summary>
    public static void Load(string? gameDir)
    {
        if (_loading is not null || _failed) return;
        if (gameDir is null) { _failed = true; return; }
        _loading = Task.Run(() => Read(gameDir));
    }

    static byte[]? Read(string gameDir)
    {
        try
        {
            byte[]? found = null;
            using var stream = new FileStream(Path.Combine(gameDir, Package), FileMode.Open, System.IO.FileAccess.Read, FileShare.Read);
            using var archive = ObpkArchive.Open(stream);
            archive.ReadEntries(e => archive.GroupName(e) == "dds" && e.FileName.StartsWith(AtlasName, StringComparison.OrdinalIgnoreCase), (_, d) => found ??= d.ToArray());
            return found;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The prompt of <paramref name="button"/>, or null (not read yet, not in the install, or no install).</summary>
    public static Texture2D? Get(JoyButton button)
    {
        if (_glyphs.TryGetValue(button, out var g)) return g;
        if (_atlas is null)
        {
            if (_failed || _loading is not { IsCompleted: true } t) return null;
            byte[]? dds = t.IsCompletedSuccessfully ? t.Result : null;
            var image = new Image();
            if (dds is null || image.LoadDdsFromBuffer(dds) != Error.Ok) { _failed = true; GD.Print("pad hints: the install's button art was not found; letters stand in"); return null; }
            if (image.IsCompressed()) image.Decompress();
            if (image.HasMipmaps()) image.ClearMipmaps();
            if (image.GetSize() != AtlasSize) { _failed = true; GD.Print($"pad hints: the install's button art is {image.GetWidth()} x {image.GetHeight()}, not {AtlasSize.X} x {AtlasSize.Y}; letters stand in"); return null; }
            _atlas = ImageTexture.CreateFromImage(image);
        }
        if (!Boxes.TryGetValue(button, out var box)) return null;
        var atlas = new AtlasTexture { Atlas = _atlas, Region = box, FilterClip = true };
        _glyphs[button] = atlas;
        return atlas;
    }

    /// <summary>Whether the install's art is in (false while loading or after a failure).</summary>
    public static bool Ready => _atlas is not null || Get(JoyButton.X) is not null;
}
