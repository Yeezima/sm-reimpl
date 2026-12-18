using System;
using System.Linq;

namespace SmClient;

/// <summary>
/// The stealth field's activation sound (stims-1213 T4; ours, generated, no install file: a *placeholder demonstration*), engine-free so the tests can measure it
/// (spec "Activation flash"). <see cref="NetworkView"/> wraps the samples in a 16-bit mono stream and plays it at <see cref="VolumeDb"/>.
/// </summary>
public static class StealthSoundSynth
{
    /// <summary>Sample rate, Hz.</summary>
    public const int SampleRate = 22050;
    /// <summary>Length, s.</summary>
    public const float Seconds = 0.7f;
    /// <summary>The player's level, dB (before the global gain); was -4 dB before fog-glow-1218 T5.</summary>
    public const float VolumeDb = -14f;
    /// <summary>The hum's fundamental at the start and at the end, Hz (a slight fall as the field settles).</summary>
    public const float StartHz = 62f, EndHz = 52f;
    /// <summary>Soft swell in and fade out, s (raised cosine).</summary>
    public const float AttackSeconds = 0.15f, ReleaseSeconds = 0.35f;
    /// <summary>
    /// The soft mid layer (fog-glow-1218 T5 repair, owner 2026-12-19: "add some mids"): these harmonics of the hum (about 210 to 560 Hz over the fall) at these levels
    /// relative to the fundamental, so speakers that drop the bass still carry it; all below 600 Hz, so no hiss.
    /// </summary>
    public static readonly int[] MidHarmonics = [4, 5, 7, 9];
    /// <inheritdoc cref="MidHarmonics"/>
    public static readonly float[] MidLevels = [0.4f, 0.35f, 0.2f, 0.1f];
    /// <summary>The file's peak, linear (about -6 dBFS).</summary>
    public const float Peak = 0.5f;

    /// <summary>
    /// The samples, -1..1 (fog-glow-1218 T5, owner 2026-12-19: quieter, less sharp, "a bassy low hum"): a 62 to 52 Hz sine with its 2nd and 3rd harmonics and a soft mid layer (<see cref="MidHarmonics"/>, so small speakers still carry it),
    /// a slow 5 Hz shimmer in the level, a raised-cosine swell and fade; no noise. Replaces the noise band over a 700 to 220 Hz tone.
    /// </summary>
    public static float[] Samples()
    {
        int samples = (int)(SampleRate * Seconds);
        var raw = new float[samples];
        double phase = 0;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate, u = t / Seconds;
            phase += Math.Tau * (StartHz + (EndHz - StartHz) * u) / SampleRate;
            float hum = (float)(Math.Sin(phase) + 0.45 * Math.Sin(2 * phase) + 0.15 * Math.Sin(3 * phase));
            float mids = 0f;
            for (int h = 0; h < MidHarmonics.Length; h++) mids += MidLevels[h] * (float)Math.Sin(MidHarmonics[h] * phase);
            hum += mids;
            float wobble = 0.85f + 0.15f * MathF.Sin(MathF.Tau * 5f * t);
            float rise = t < AttackSeconds ? 0.5f - 0.5f * MathF.Cos(MathF.PI * t / AttackSeconds) : 1f;
            float left = Seconds - t;
            float fall = left < ReleaseSeconds ? 0.5f - 0.5f * MathF.Cos(MathF.PI * MathF.Max(0f, left) / ReleaseSeconds) : 1f;
            raw[i] = hum * wobble * rise * fall;
        }
        float peak = raw.Max(MathF.Abs);
        float gain = peak > 0f ? Peak / peak : 1f;
        for (int i = 0; i < samples; i++) raw[i] *= gain;
        return raw;
    }

    /// <summary>The samples as 16-bit little-endian PCM.</summary>
    public static byte[] Pcm16()
    {
        var raw = Samples();
        var data = new byte[raw.Length * 2];
        for (int i = 0; i < raw.Length; i++)
        {
            short s = (short)Math.Clamp(raw[i] * 32767f, -32768f, 32767f);
            data[2 * i] = (byte)s; data[2 * i + 1] = (byte)(s >> 8);
        }
        return data;
    }
}
