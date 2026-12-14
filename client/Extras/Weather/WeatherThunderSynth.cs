using System;

namespace SmClient.Extras.Weather;

/// <summary>
/// The Thunderstorm's generated rolling thunder (weather-ground-1213, the owner 2026-12-13: "Make a better generated thunder", then on the samples: "i like all the thunder sounds, use them in random variations for the
/// thunderstorm weather"; client only, presentation only, **ours**: noise filtered in code, no sample and no original file). Every strike's roll is its own variation, rendered from the strike's seed (the storm clock's, so every
/// client hears the same sequence) and its sound delay (the distance). Engine-free (float samples): the rig renders it on a worker and plays it; the preview clips were rendered offline the same way.
/// <para>A strike's sound is shaped by its distance, taken from the delay between the flash and the sound (sound at 343 m/s): the farther, the later, the quieter, the duller (a lower cut-off) and the longer and softer
/// its onset. Layers:</para>
/// <list type="bullet">
/// <item><b>Crack</b> (near strikes, under about 700 m): a broadband tearing transient of two to five short high-passed noise bursts over the first 0.05 to 0.25 s, each falling in about 20 to 40 ms.</item>
/// <item><b>Roll</b>: brown noise through a two-pole low-pass (about 1100 Hz near down to 180 Hz far) whose loudness is the sum of 6 to 14 random rumble segments (bumps 0.15 to 1.4 s wide, at random times over the roll's 4 to 10 s,
/// their heights falling away) so every roll swells and grumbles differently.</item>
/// <item><b>Body</b>: a sub-bass layer (about 70 Hz) under the roll with a slow envelope (the felt part of near thunder).</item>
/// <item><b>Echoes</b>: three to five copies of the roll, each 0.25 to 1.8 s later, duller and 7 to 16 dB down (the roll off buildings and clouds).</item>
/// </list>
/// The result is normalised to a fixed peak (so the caller's level caps hold) and ends in a 0.2 s fade. A burst plays several, each scaled by the caller (overlap-safe: <see cref="BurstGain"/>).
/// </summary>
public static class WeatherThunderSynth
{
    public const int Rate = 44100;
    public const double SpeedOfSound = 343.0;
    /// <summary>The peak every rendered roll is normalised to (full scale 1).</summary>
    public const float Peak = 0.89f;

    /// <summary>The strike's distance (m) for a sound delay (s).</summary>
    public static double DistanceOf(double delaySeconds) => Math.Max(50.0, delaySeconds * SpeedOfSound);

    /// <summary>The gain (linear) of a roll that starts while <paramref name="sounding"/> others still sound: -3 dB each, at most -9 dB, so a burst's rolls overlap without summing past the cap.</summary>
    public static float BurstGain(int sounding) => (float)Math.Pow(10.0, -Math.Min(9.0, 3.0 * Math.Max(0, sounding)) / 20.0);

    /// <summary>One roll of thunder for a strike <paramref name="distanceM"/> metres away (mono, <see cref="Rate"/> Hz, peak <see cref="Peak"/>). Pure on its seed.</summary>
    public static float[] Render(uint seed, double distanceM)
    {
        var rng = new Random((int)(seed & 0x7FFFFFFF) ^ 0x3C6EF372);
        double d = Math.Clamp(distanceM, 50.0, 2500.0);
        double far = Math.Clamp((d - 150.0) / 1600.0, 0.0, 1.0);          // 0 near, 1 far
        bool crack = d < 700.0;
        double length = 4.0 + 6.0 * far + rng.NextDouble() * 1.5;         // the roll's span (s)
        double onset = 0.01 + 0.7 * far * far;                             // a far roll swells in, a near one hits
        double cutoff = 1100.0 * Math.Pow(180.0 / 1100.0, far);           // Hz: duller with distance
        int n = (int)(Rate * (length + 2.2));
        var roll = new float[n];
        var outp = new float[n];

        // the rumble segments: random bumps whose heights fall away over the roll
        int segs = 6 + rng.Next(9);
        var segT = new double[segs]; var segW = new double[segs]; var segA = new double[segs];
        for (int k = 0; k < segs; k++)
        {
            double u = Math.Pow(rng.NextDouble(), 1.4);                    // more early than late
            segT[k] = onset + u * length * 0.85;
            segW[k] = 0.15 + rng.NextDouble() * 1.25 * (0.6 + far);
            segA[k] = (0.35 + 0.65 * rng.NextDouble()) * Math.Exp(-u * 2.2);
        }
        segA[0] = 1.0; segT[0] = onset + 0.05 + rng.NextDouble() * 0.25; segW[0] = 0.25 + 0.6 * far;   // the first big swell

        double alpha = 1.0 - Math.Exp(-2.0 * Math.PI * cutoff / Rate);
        double alphaSub = 1.0 - Math.Exp(-2.0 * Math.PI * 70.0 / Rate);
        double brown = 0, lp1 = 0, lp2 = 0, sub1 = 0, sub2 = 0, hpPrev = 0, hp = 0;
        for (int i = 0; i < n; i++)
        {
            double t = (double)i / Rate;
            double white = rng.NextDouble() * 2.0 - 1.0;
            brown = 0.985 * brown + 0.06 * white;                          // brown noise: the low weight of thunder
            lp1 += alpha * (brown + 0.25 * white - lp1);
            lp2 += alpha * (lp1 - lp2);
            hp = 0.997 * (hp + lp2 - hpPrev); hpPrev = lp2;                // no DC
            sub1 += alphaSub * (brown - sub1); sub2 += alphaSub * (sub1 - sub2);
            double env = 0;
            for (int k = 0; k < segs; k++) { double z = (t - segT[k]) / segW[k]; if (z > -3 && z < 4) env += segA[k] * (z < 0 ? Math.Exp(-z * z * 2.0) : Math.Exp(-z * 1.3)); }
            double tail = Math.Exp(-Math.Max(0, t - onset) / (1.6 + 2.6 * far));
            double flutter = 1.0 + 0.25 * Math.Sin(t * (3.0 + 4.0 * (1 - far)) + seed % 7);
            double rise = Math.Min(1.0, t / onset);
            roll[i] = (float)(hp * 6.0 * (0.6 * env + 0.4 * tail) * flutter * rise);
            double bodyEnv = rise * Math.Exp(-Math.Max(0, t - onset) / (2.5 + 2.0 * far));
            outp[i] = roll[i] + (float)(sub2 * 9.0 * (1.0 - 0.6 * far) * bodyEnv);
        }

        // echoes off buildings and clouds: duller, later, quieter copies of the roll
        int echoes = 3 + rng.Next(3);
        for (int e = 0; e < echoes; e++)
        {
            int lag = (int)(Rate * (0.25 + rng.NextDouble() * 1.55));
            float g = (float)Math.Pow(10.0, -(7.0 + rng.NextDouble() * 9.0) / 20.0);
            double a = 1.0 - Math.Exp(-2.0 * Math.PI * cutoff * 0.55 / Rate), y = 0;
            for (int i = 0; i + lag < n; i++) { y += a * (roll[i] - y); outp[i + lag] += (float)(y * g); }
        }

        // the crack: a tearing broadband transient for a near strike
        if (crack)
        {
            double near = 1.0 - d / 700.0;
            int bursts = 2 + rng.Next(4);
            double hpState = 0, prevW = 0;
            for (int b = 0; b < bursts; b++)
            {
                double at = (b == 0 ? 0.0 : rng.NextDouble() * (0.05 + 0.2 * near)) + 0.003;
                double fall = 0.02 + rng.NextDouble() * 0.02;
                double amp = (b == 0 ? 1.0 : 0.4 + 0.5 * rng.NextDouble()) * (0.6 + 0.9 * near);
                int start = (int)(at * Rate), len = (int)(fall * 6 * Rate);
                for (int i = 0; i < len && start + i < n; i++)
                {
                    double w = rng.NextDouble() * 2.0 - 1.0;
                    hpState = 0.6 * (hpState + w - prevW); prevW = w;     // high-passed: a snap, not a thud
                    double tt = (double)i / Rate;
                    double env = Math.Min(1.0, tt / 0.0015) * Math.Exp(-tt / fall);
                    outp[start + i] += (float)(hpState * amp * env * 1.6);
                }
            }
        }

        // normalise, a gentle soft clip, a fade at the end
        float peak = 1e-6f;
        foreach (float v in outp) peak = Math.Max(peak, Math.Abs(v));
        float gain = Peak / peak;
        for (int i = 0; i < n; i++) outp[i] = (float)Math.Tanh(outp[i] * gain * 1.1) / (float)Math.Tanh(1.1);
        int fade = Rate / 5;
        for (int i = 0; i < fade && i < n; i++) outp[n - 1 - i] *= (float)i / fade;
        return outp;
    }

    /// <summary>A strike's level and pitch variation from its seed (pure): 0 to -4 dB (never louder than its distance level) and -150 to +80 cents.</summary>
    public static (float Db, float Cents) Variation(uint seed)
    {
        uint a = unchecked(seed * 2654435761u ^ 0x68E31DA4u), b = unchecked((seed ^ 0xB5297A4Du) * 0x1B56C4E9u);
        a ^= a >> 15; b ^= b >> 13;
        return (-4f * (a % 1000u) / 999f, -150f + 230f * (b % 1000u) / 999f);
    }

    /// <summary>A roll's level (dB) under the near cap: its distance level, its own variation and the burst's ducking for <paramref name="sounding"/> rolls still sounding. Pure.</summary>
    public static float RollDb(uint seed, double delaySeconds, int sounding) =>
        DistanceDb(DistanceOf(delaySeconds)) + Variation(seed).Db + 20f * (float)Math.Log10(BurstGain(sounding));

    /// <summary>The level (dB, 0 or negative) a roll at <paramref name="distanceM"/> plays at relative to a near one: about -4 dB per doubling past 200 m, at most -14 dB.</summary>
    public static float DistanceDb(double distanceM) => (float)-Math.Min(14.0, Math.Max(0.0, 4.0 * Math.Log2(Math.Max(1.0, distanceM / 200.0))));
}
