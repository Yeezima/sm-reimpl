using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text.Json;

namespace SmContent.Extras.MeleeOverhaul;

/// <summary>
/// Melee overhaul M0 spike 3 (test aid; ours): a full-body clip authored by us in Blender (<c>tools/blender/melee_m0_strike.py</c>), format <c>sm-authored-body-clip/1</c>.
/// It holds **our keyframes only**: bone names, per-bone delta rotations and the root's travel, sampled at <see cref="Fps"/>. No bind pose, bone length or mesh data of the
/// install is in it: a bone's local rotation is its bind rotation (read from the install at run time) times the delta (<see cref="Local"/>), and its position stays at the bind.
/// Units: seconds, metres; rotations as unit quaternions x, y, z, w in the bone's own bind frame; the root's travel in model space (Z up, +Y forward, +X right).
/// Deterministic; malformed data throws <see cref="FormatException"/>.
/// </summary>
public sealed class AuthoredBodyClip
{
    public const string Format = "sm-authored-body-clip/1";
    /// <summary>Longest clip accepted (s; ours: a test aid, no strike is near it).</summary>
    public const float MaxLength = 30f;
    /// <summary>Highest sample rate accepted (frames per second; ours).</summary>
    public const int MaxFps = 240;

    readonly Dictionary<string, Quaternion[]> _rotations;
    readonly Vector3[] _root;

    public string Name { get; }
    public int Fps { get; }
    public float Length { get; }
    /// <summary>The authored contact time (s from the start): where the blade meets the target.</summary>
    public float Contact { get; }
    public int FrameCount => _root.Length;
    public IReadOnlyCollection<string> Bones => _rotations.Keys;

    AuthoredBodyClip(string name, int fps, float length, float contact, Dictionary<string, Quaternion[]> rotations, Vector3[] root)
    {
        Name = name; Fps = fps; Length = length; Contact = contact; _rotations = rotations; _root = root;
    }

    public bool Has(string bone) => _rotations.ContainsKey(bone);

    /// <summary>The authored delta of <paramref name="bone"/> at <paramref name="time"/> s (clamped to the clip; NaN reads the start), slerped between frames; identity for a bone the clip lacks.</summary>
    public Quaternion Delta(string bone, float time)
    {
        if (!_rotations.TryGetValue(bone, out var frames)) return Quaternion.Identity;
        var (a, b, k) = Frame(time);
        return Quaternion.Normalize(Quaternion.Slerp(frames[a], frames[b], k));
    }

    /// <summary>The bone's local (parent-space) rotation: <paramref name="bind"/> first, then the delta in the bone's own bind frame (Hamilton product bind x delta).</summary>
    public Quaternion Local(string bone, Quaternion bind, float time) => Quaternion.Normalize(bind * Delta(bone, time));

    /// <summary>The root's travel from its bind position at <paramref name="time"/> s (model space, metres).</summary>
    public Vector3 Root(float time)
    {
        var (a, b, k) = Frame(time);
        return Vector3.Lerp(_root[a], _root[b], k);
    }

    (int A, int B, float K) Frame(float time)
    {
        if (float.IsNaN(time)) time = 0f;
        float f = Math.Clamp(time, 0f, Length) * Fps;
        int last = _root.Length - 1;
        int a = Math.Clamp((int)MathF.Floor(f), 0, last);
        int b = Math.Min(a + 1, last);
        return (a, b, Math.Clamp(f - a, 0f, 1f));
    }

    public static AuthoredBodyClip Parse(string json)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); }
        catch (JsonException e) { throw new FormatException($"authored clip: not JSON ({e.Message})"); }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new FormatException("authored clip: the document is not an object");
            string format = Str(root, "format");
            if (format != Format) throw new FormatException($"authored clip: format \"{format}\" is not {Format}");
            string name = Str(root, "name");
            int fps = (int)Num(root, "fps");
            float length = Num(root, "length");
            float contact = Num(root, "contact");
            if (fps < 1 || fps > MaxFps) throw new FormatException($"authored clip: fps {fps} outside 1..{MaxFps}");
            if (!(length > 0f) || length > MaxLength) throw new FormatException($"authored clip: length {length} outside (0, {MaxLength}] s");
            if (!(contact >= 0f) || contact > length) throw new FormatException($"authored clip: contact {contact} outside the clip");
            int frames = (int)MathF.Round(length * fps) + 1;

            if (!root.TryGetProperty("rotations", out var rots) || rots.ValueKind != JsonValueKind.Object) throw new FormatException("authored clip: no rotations object");
            var rotations = new Dictionary<string, Quaternion[]>(StringComparer.Ordinal);
            foreach (var bone in rots.EnumerateObject())
            {
                var values = Floats(bone.Value, $"rotations.{bone.Name}");
                if (values.Length != 4 * frames) throw new FormatException($"authored clip: {bone.Name} has {values.Length / 4.0:0.##} frames, expected {frames}");
                var q = new Quaternion[frames];
                for (int f = 0; f < frames; f++)
                {
                    var v = new Quaternion(values[4 * f], values[4 * f + 1], values[4 * f + 2], values[4 * f + 3]);
                    float len = v.Length();
                    if (!(len > 1e-6f) || !float.IsFinite(len)) throw new FormatException($"authored clip: {bone.Name} frame {f} is not a rotation");
                    q[f] = Quaternion.Normalize(v);
                }
                rotations[bone.Name] = q;
            }
            if (rotations.Count == 0) throw new FormatException("authored clip: no bones");

            if (!root.TryGetProperty("root", out var rootEl)) throw new FormatException("authored clip: no root track");
            var rv = Floats(rootEl, "root");
            if (rv.Length != 3 * frames) throw new FormatException($"authored clip: the root track has {rv.Length / 3.0:0.##} frames, expected {frames}");
            var travel = new Vector3[frames];
            for (int f = 0; f < frames; f++) travel[f] = new Vector3(rv[3 * f], rv[3 * f + 1], rv[3 * f + 2]);
            return new AuthoredBodyClip(name, fps, length, contact, rotations, travel);
        }
    }

    static string Str(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new FormatException($"authored clip: no \"{key}\" string");

    static float Num(JsonElement o, string key) =>
        o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && float.IsFinite(v.GetSingle()) ? v.GetSingle() : throw new FormatException($"authored clip: no finite \"{key}\"");

    static float[] Floats(JsonElement a, string what)
    {
        if (a.ValueKind != JsonValueKind.Array) throw new FormatException($"authored clip: {what} is not an array");
        var list = new float[a.GetArrayLength()];
        int i = 0;
        foreach (var v in a.EnumerateArray())
        {
            if (v.ValueKind != JsonValueKind.Number || !float.IsFinite(v.GetSingle())) throw new FormatException($"authored clip: {what}[{i}] is not a finite number");
            list[i++] = v.GetSingle();
        }
        return list;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Name}: {Length:0.###} s at {Fps} fps, contact {Contact:0.###} s, {_rotations.Count} bones");
}
