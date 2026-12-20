namespace SmContent;

/// <summary>How the client places the listener and shapes direction cues (sounds-bubble-1213, owner 2026-12-13). <c>--old-sound-direction</c> = <see cref="Old"/>.</summary>
public enum DirectionMode
{
    /// <summary>As before: the listener is the camera, others' voices pan at the soundscape's strength, the soundscape's small behind cue, no occlusion, the data's 2D voices stay flat.</summary>
    Old,
    /// <summary>The default in Classic PvP: the listener at the own character facing the camera's way, stronger panning, a clearer behind cue, occlusion, and no positional sound played flat.</summary>
    Precise,
}

/// <summary>
/// sounds-bubble-1213 (owner, 2026-12-13: "i can't reliably tell where sounds are coming from. make it so i can easily tell what direction precisely a sound is coming from at all times"; a
/// **deliberate change from the original**, docs/changes-from-original.md). Classic PvP client presentation only; Musou Mode, Warfront and the menus keep <see cref="DirectionMode.Old"/>.
/// Engine-free so it is tested without Godot. Every number is **ours** (provisional, for the owner's ear):
/// <list type="bullet">
/// <item><b>Listener</b> at the own character's sound point (chest, the point its own sounds come from) turned to the camera's heading (yaw only): in third person the camera sits about 3 m
/// behind and beside the character, so a sound beside the character was heard ahead of the listener and one just behind it (in front of the camera) as ahead; at the character the bearing is the
/// one the player turns his character by, and the camera's heading keeps screen left as ear left. Distances are measured from the same point. Dead or not shown: the camera, as before.</item>
/// <item><b>Panning</b>: Godot's <c>AudioStreamPlayer3D.PanningStrength</c> <see cref="PanningStrength"/> for every positioned voice that is not the own player's (the Clear soundscape already gave every
/// non-own emitter 1.8, which measures the same: left/right panning is unchanged, Fable review S7). <see cref="StereoGains"/> is Godot 4.7.2's stereo panner as the direction test aid measured it (front and back mirror
/// each other), so the left/right difference per angle is a table (<see cref="PanTable"/>) the aid checks against the mix.</item>
/// <item><b>Behind</b>: stereo cannot tell ahead from behind, so a source behind the listener is duller (<see cref="RearLpf"/>) and a little quieter (<see cref="RearDb"/>), blended by the cosine
/// (the head's shadow; a stand-in for an HRTF, which Godot 4.7 does not offer).</item>
/// <item><b>Occlusion</b>: a source the world's weapon collision hides from the listener is duller (<see cref="OcclusionLpf"/>) and quieter (<see cref="OcclusionDb"/>), eased over
/// <see cref="OcclusionEaseSeconds"/>, so behind a wall reads apart from in the open.</item>
/// <item><b>No flat positional sound</b>: a voice the data authors 2D (no position) on another player's or a one-shot place's emitter is played positioned (panned) at the data's own level (no distance
/// curve is added), so every sound that comes from somewhere has a direction (<see cref="Positions"/>). The own player's and the world's flat voices (confirms, stingers, UI) stay flat.</item>
/// </list>
/// </summary>
public static class SoundDirection
{
    /// <summary>Godot's <c>audio/general/3d_panning_strength</c> (the project does not set it: 0.5); a player's tightness is this × 2 × its <c>PanningStrength</c>.</summary>
    public const float GodotGlobalPanning = 0.5f;

    /// <summary>
    /// The panning strength of positioned voices that are not the own player's (ours): 2, so Godot's product with the project's 0.5 is 1, its documented full pan ("one of the channels will be muted
    /// when the sound is located exactly to the left (or right) of the listener"). Measured (direction aid): at 1.8, 2.2 and 2.5 alike about 4.5 dB at 30° and 9 to 12 dB at 60° (saturated), so the Clear
    /// soundscape's 1.8 for every non-own voice (before) pans the same: left/right is unchanged (Fable review S7). <c>--sound-pan-strength</c> 0..2.
    /// </summary>
    public const float PanningStrength = 2f;
    /// <summary>The highest strength that pans more (measured: strength 3 panned like 1, 2.7 dB at 30° and 5 dB at 60°; 2.5 less than 2), so <c>--sound-pan-strength</c> is held to 0..2.</summary>
    public const float MaxPanningStrength = 2f;

    /// <summary>Low-pass added straight behind the listener (Wwise 0..100 units; 30 = about 4.6 kHz with the client's mapping; the soundscape's old cue was 12, about 11 kHz).</summary>
    public const float RearLpf = 30f;
    /// <summary>Level change straight behind the listener (dB).</summary>
    public const float RearDb = -3f;

    /// <summary>Low-pass added to a fully occluded source (units; about 4.6 kHz) and its level change (dB).</summary>
    public const float OcclusionLpf = 30f, OcclusionDb = -5f;
    /// <summary>Seconds an occlusion change takes in full (a source stepping behind a pillar dulls over this, not at once).</summary>
    public const float OcclusionEaseSeconds = 0.12f;
    /// <summary>Seconds between occlusion rays of one emitter (ours: cheap enough for 48 voices; the ease hides the steps).</summary>
    public const double OcclusionRecheck = 0.1;

    // ---- review round 1 (Fable B1, B2): cue cap on hits, near field ----

    /// <summary>
    /// The most low-pass (Wwise units) the direction cues may bring an on-hit voice to, counting its own treatment (Fable review B1): 52, main's worst case (a bolter impact's 40 plus the old
    /// behind cue's 12, about 1.6 kHz). A hit already duller than that (the Extended clang's 75) takes no cue low-pass at all; the cues' level changes still apply.
    /// </summary>
    public const float HitLpfCap = 52f;

    /// <summary>The cue low-pass an on-hit voice whose own low-pass (mix plus post offset) is <paramref name="baseLpf"/> may take of <paramref name="cueLpf"/> (<see cref="HitLpfCap"/>).</summary>
    public static float CapHitCue(float baseLpf, float cueLpf) => Math.Clamp(Math.Min(cueLpf, HitLpfCap - baseLpf), 0f, Math.Max(0f, cueLpf));

    /// <summary>The near field (Fable review B2, ours): inside <see cref="NearFullM"/> the pan, the behind cue and the occlusion fade out, to none at <see cref="NearNoneM"/>; a source at the listener is centred.</summary>
    public const float NearNoneM = 0.5f, NearFullM = 2.5f;

    /// <summary>The weight (0..1) of pan and cues at <paramref name="distance"/> m: a smoothstep from <see cref="NearNoneM"/> to <see cref="NearFullM"/>.</summary>
    public static float NearWeight(float distance)
    {
        if (!float.IsFinite(distance)) return 1f;
        float t = Math.Clamp((distance - NearNoneM) / (NearFullM - NearNoneM), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>A flat voice is not positioned when its emitter is within this many metres of the listener (a sound on the listener's own body stays centred).</summary>
    public const float FlatNearM = 2f;

    /// <summary>A hit on the own player is heard this far from the listener toward its shooter (Fable review B2: the lag-compensated shot end means nothing as a bearing), with no behind cue.</summary>
    public const float OwnHitDistanceM = 2.5f;

    /// <summary>The panning strength for a positioned voice: <see cref="PanningStrength"/> (or <paramref name="strength"/> when given, <c>--sound-pan-strength</c>) unless it is the own player's; <paramref name="old"/> otherwise.</summary>
    /// Fable recheck F3: the own player's voices are not panned in Precise (strength 0): the listener stands at the own character, so an own sound at a fixed place a few centimetres off would
    /// otherwise take a side by chance.
    public static float PanningFor(DirectionMode mode, bool own, float old, float strength = PanningStrength) => mode == DirectionMode.Precise ? (own ? 0f : Math.Clamp(strength, 0f, MaxPanningStrength)) : old;

    /// <summary>
    /// The largest side component (sine of the bearing) the panner is given (round 3, the controlled pan run: Godot's stereo panner silences the far ear for a source exactly to the side at any
    /// strength; measured 65 to 76 dB between the ears at 90°). 0.98 gives <see cref="PanDb"/> 20 dB at 90° at full pan (the far ear faint, not silent); bearings under about 75° are unchanged.
    /// </summary>
    public const float SideMax = 0.98f;

    /// <summary>
    /// A source's place in the listener's own axes (x right, y up, z back) with its side component held to <paramref name="max"/> of its distance: the side part is clamped and the rest of the
    /// distance goes to ahead or behind (its sign kept; exactly to the side counts as ahead), so the distance is unchanged. Only the panner sees this place (the mix uses the true one).
    /// </summary>
    public static (float X, float Y, float Z) LimitSide(float x, float y, float z, float max = SideMax)
    {
        float len = MathF.Sqrt(x * x + y * y + z * z);
        if (!(len > 1e-6f) || MathF.Abs(x) <= max * len) return (x, y, z);
        float nx = MathF.CopySign(max * len, x);
        float rest = MathF.Sqrt(MathF.Max(0f, len * len - nx * nx - y * y));
        return (nx, y, z > 0f ? rest : -rest);
    }

    /// <summary>The behind cue (low-pass units, dB) for a source at <paramref name="frontDot"/> (dot of the listener's facing and the direction to the source: 1 ahead, -1 behind); none for the own player.</summary>
    public static (float Lpf, float Db) Rear(DirectionMode mode, bool own, float frontDot)
    {
        if (mode != DirectionMode.Precise || own || !float.IsFinite(frontDot)) return (0f, 0f);
        float behind = Math.Clamp((1f - frontDot) / 2f, 0f, 1f);
        return (RearLpf * behind, RearDb * behind);
    }

    // ---- audio-1220 W2: the measured loudness pass softens the cues (owner 2026-12-20 card "Measured loudness pass (Recommended)": "our direction cues muffle most enemy sounds") ----

    /// <summary>
    /// The softened behind cue (audio-1220, ours): low-pass units (15: about 9.6 kHz with the client's mapping, was 30: about 4.6 kHz) and dB (-1.5, was -3) straight behind. A source behind still
    /// reads duller than one ahead; most enemy sounds (behind or round a corner) are no longer muffled. <c>--old-classic-loudness</c> restores <see cref="RearLpf"/> / <see cref="RearDb"/>.
    /// </summary>
    public const float SoftRearLpf = 15f, SoftRearDb = -1.5f;

    /// <summary>The softened occlusion cue (audio-1220, ours): low-pass units (18: about 8.3 kHz, was 30) and dB (-3, was -5) for a fully hidden source.</summary>
    public const float SoftOcclusionLpf = 18f, SoftOcclusionDb = -3f;

    /// <summary>The behind cue with the cue set in force: <paramref name="soft"/> (the default since audio-1220) <see cref="SoftRearLpf"/> / <see cref="SoftRearDb"/>, else <see cref="Rear(DirectionMode, bool, float)"/>.</summary>
    public static (float Lpf, float Db) Rear(DirectionMode mode, bool own, float frontDot, bool soft)
    {
        var (lpf, db) = Rear(mode, own, frontDot);
        return soft ? (lpf * SoftRearLpf / RearLpf, db * SoftRearDb / RearDb) : (lpf, db);
    }

    /// <summary>The occlusion cue with the cue set in force: <paramref name="soft"/> <see cref="SoftOcclusionLpf"/> / <see cref="SoftOcclusionDb"/>, else <see cref="Occlusion(float)"/>.</summary>
    public static (float Lpf, float Db) Occlusion(float amount, bool soft)
    {
        var (lpf, db) = Occlusion(amount);
        return soft ? (lpf * SoftOcclusionLpf / OcclusionLpf, db * SoftOcclusionDb / OcclusionDb) : (lpf, db);
    }

    /// <summary>The occlusion amount eased toward 1 (hidden) or 0 (in sight) over <paramref name="dt"/> s.</summary>
    public static float EaseOcclusion(float current, bool hidden, float dt)
    {
        float step = OcclusionEaseSeconds > 0f ? Math.Max(0f, dt) / OcclusionEaseSeconds : 1f;
        float target = hidden ? 1f : 0f;
        return current < target ? Math.Min(target, current + step) : Math.Max(target, current - step);
    }

    /// <summary>The occlusion cue (low-pass units, dB) at an amount 0..1.</summary>
    public static (float Lpf, float Db) Occlusion(float amount)
    {
        float a = Math.Clamp(float.IsFinite(amount) ? amount : 0f, 0f, 1f);
        return (OcclusionLpf * a, OcclusionDb * a);
    }

    /// <summary>Whether a voice the data authors flat is played positioned: <see cref="DirectionMode.Precise"/>, not the own player's, on an emitter that is somewhere (a player or a one-shot place).</summary>
    public static bool Positions(DirectionMode mode, bool own, bool is3D, bool positional) => mode == DirectionMode.Precise && !own && !is3D && positional;

    /// <summary>The model's exponent for a panning strength: half of Godot's product (project 0.5 × strength), up to its full pan at strength 2 (measured; above 2 Godot pans less, which the model does not follow: the strength is held to <see cref="MaxPanningStrength"/>).</summary>
    public static float Tightness(float panningStrength) => 0.5f * Math.Clamp(GodotGlobalPanning * panningStrength, 0f, 1f);

    /// <summary>
    /// The stereo panner as measured in Godot 4.7.2 (<see cref="Tightness"/>; the direction aid, sounds-bubble-1213: 4.8 dB at 30°, 11 dB at 60° at full pan): gains (1 ∓ s)^tightness for left and right, s the sine of the bearing (the source's side component), the pair
    /// normalised to unit power. <paramref name="azimuthDegrees"/>: 0 ahead, 90 right, 180 behind, -90 left (horizontal plane). Ahead and behind give the same pan; the behind cue tells them apart.
    /// </summary>
    public static (float Left, float Right) StereoGains(float azimuthDegrees, float tightness)
    {
        float side = MathF.Sin(azimuthDegrees * MathF.PI / 180f);
        float gl = MathF.Pow(MathF.Max(0f, 1f - side), tightness), gr = MathF.Pow(MathF.Max(0f, 1f + side), tightness);
        float sum = gl * gl + gr * gr;
        if (!(sum > 0f)) return (0.70710678f, 0.70710678f);
        return (MathF.Sqrt(gl * gl / sum), MathF.Sqrt(gr * gr / sum));
    }

    /// <summary>Right minus left level (dB) of <see cref="StereoGains"/>, clamped to ±60 dB.</summary>
    public static float PanDb(float azimuthDegrees, float tightness)
    {
        var (l, r) = StereoGains(azimuthDegrees, tightness);
        float db = 20f * MathF.Log10(MathF.Max(r, 1e-6f) / MathF.Max(l, 1e-6f));
        return Math.Clamp(db, -60f, 60f);
    }

    /// <summary>The model's table for the test aid: per angle (0 to 330 by 30), the pan (dB, right minus left) and the behind cue.</summary>
    public static IEnumerable<(int Azimuth, float PanDb, float RearLpf, float RearDb)> PanTable(float panningStrength = PanningStrength)
    {
        float t = Tightness(panningStrength);
        for (int az = 0; az < 360; az += 30)
        {
            float rad = az * MathF.PI / 180f;
            var (lpf, db) = Rear(DirectionMode.Precise, false, MathF.Cos(rad));
            yield return (az, PanDb(az > 180 ? az - 360 : az, t), lpf, db);
        }
    }

    /// <summary>
    /// The listener's facing in the horizontal plane from a camera's forward vector (x, z of Godot space; y ignored): normalised, or null when the camera looks straight up or down.
    /// </summary>
    public static (float X, float Z)? Heading(float forwardX, float forwardZ)
    {
        float len = MathF.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
        return len > 1e-4f ? (forwardX / len, forwardZ / len) : null;
    }
}
