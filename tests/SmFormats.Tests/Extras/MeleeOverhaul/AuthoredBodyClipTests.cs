using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
using SmContent.Extras.MeleeOverhaul;

namespace SmFormats.Tests;

/// <summary>
/// Melee overhaul M0 spike 3 (test aid): the authored full-body clip format <c>sm-authored-body-clip/1</c> (<see cref="AuthoredBodyClip"/>). Synthetic clips only: the parser keeps
/// the timing, samples between frames, clamps outside the clip, refuses malformed data, and composes a bone's local rotation as its bind rotation times the authored delta.
/// </summary>
public class AuthoredBodyClipTests
{
    static string F(float v) => v.ToString("0.#######", CultureInfo.InvariantCulture);

    /// <summary>A synthetic two-bone clip: "A" turns about Z from 0 to 90 degrees over its frames, "B" holds identity; the root moves along +Y.</summary>
    static string Synthetic(int fps = 10, float length = 1f, float contact = 0.4f, string? format = null, string? extraRot = null)
    {
        int frames = (int)MathF.Round(length * fps) + 1;
        var a = new StringBuilder(); var b = new StringBuilder(); var root = new StringBuilder();
        for (int f = 0; f < frames; f++)
        {
            float angle = MathF.PI / 2f * f / (frames - 1);
            var q = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
            if (f > 0) { a.Append(", "); b.Append(", "); root.Append(", "); }
            a.Append($"{F(q.X)}, {F(q.Y)}, {F(q.Z)}, {F(q.W)}");
            b.Append("0, 0, 0, 1");
            root.Append($"0, {F(0.5f * f / (frames - 1))}, 0");
        }
        return $$"""
        {
          "format": "{{format ?? AuthoredBodyClip.Format}}",
          "name": "synthetic",
          "fps": {{fps}},
          "length": {{F(length)}},
          "contact": {{F(contact)}},
          "rotations": { "A": [{{a}}], "B": [{{extraRot ?? b.ToString()}}] },
          "root": [{{root}}]
        }
        """;
    }

    [Fact]
    public void A_clip_keeps_its_name_timing_and_bones()
    {
        var clip = AuthoredBodyClip.Parse(Synthetic());
        Assert.Equal("synthetic", clip.Name);
        Assert.Equal(1f, clip.Length, 5);
        Assert.Equal(0.4f, clip.Contact, 5);
        Assert.Equal(10, clip.Fps);
        Assert.Equal(11, clip.FrameCount);
        Assert.Equal(new[] { "A", "B" }, clip.Bones.OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Sampling_between_frames_interpolates_the_rotation_and_the_root()
    {
        var clip = AuthoredBodyClip.Parse(Synthetic());
        // 0.25 s lies halfway between frames 2 and 3 (18 and 27 degrees): 22.5 degrees.
        var q = clip.Delta("A", 0.25f);
        var expected = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 8f);
        Assert.True(MathF.Abs(Quaternion.Dot(q, expected)) > 0.99999f, $"got {q}");
        Assert.Equal(0.125f, clip.Root(0.25f).Y, 5);
        Assert.Equal(Quaternion.Identity, clip.Delta("B", 0.25f));
    }

    [Fact]
    public void Times_outside_the_clip_clamp_to_its_ends_and_unknown_bones_are_identity()
    {
        var clip = AuthoredBodyClip.Parse(Synthetic());
        var end = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        Assert.True(MathF.Abs(Quaternion.Dot(clip.Delta("A", 5f), end)) > 0.99999f);
        Assert.True(MathF.Abs(Quaternion.Dot(clip.Delta("A", -1f), Quaternion.Identity)) > 0.99999f);
        Assert.Equal(0.5f, clip.Root(float.PositiveInfinity).Y, 5);
        Assert.Equal(0f, clip.Root(float.NaN).Y, 5);
        Assert.False(clip.Has("RIG_Nothing"));
        Assert.Equal(Quaternion.Identity, clip.Delta("RIG_Nothing", 0.5f));
    }

    [Fact]
    public void The_local_rotation_is_the_bind_rotation_times_the_delta()
    {
        var clip = AuthoredBodyClip.Parse(Synthetic());
        var bind = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.7f);
        var local = clip.Local("A", bind, 1f);
        var expected = bind * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
        Assert.True(MathF.Abs(Quaternion.Dot(local, expected)) > 0.99999f, $"got {local}");
        // Hamilton order: bind first in the parent's frame, then the delta in the bone's own bind frame (not delta * bind).
        var wrong = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f) * bind;
        Assert.True(MathF.Abs(Quaternion.Dot(local, wrong)) < 0.999f);
    }

    [Theory]
    [InlineData("sm-something-else/1", "format")]
    public void A_wrong_format_is_refused(string format, string expectWord)
    {
        var e = Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse(Synthetic(format: format)));
        Assert.Contains(expectWord, e.Message);
    }

    [Fact]
    public void Malformed_clips_are_refused()
    {
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse(Synthetic(length: 0f)));
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse(Synthetic(length: 31f)));       // past the cap
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse(Synthetic(contact: 2f)));       // contact after the end
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse(Synthetic(extraRot: "0, 0, 0, 1")));   // wrong frame count
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse(Synthetic(extraRot: string.Join(", ", Enumerable.Repeat("0, 0, 0, 0", 11)))));   // zero quaternion
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse("{ not json"));
        Assert.Throws<FormatException>(() => AuthoredBodyClip.Parse("[]"));
    }

    [Fact]
    public void Stored_rotations_are_normalised_and_parsing_is_deterministic()
    {
        string text = Synthetic(extraRot: string.Join(", ", Enumerable.Repeat("0, 0, 0, 2", 11)));
        var one = AuthoredBodyClip.Parse(text);
        var two = AuthoredBodyClip.Parse(text);
        Assert.Equal(1f, one.Delta("B", 0.3f).Length(), 5);
        for (float t = 0f; t <= 1f; t += 0.05f) Assert.Equal(one.Delta("A", t), two.Delta("A", t));
    }
}
