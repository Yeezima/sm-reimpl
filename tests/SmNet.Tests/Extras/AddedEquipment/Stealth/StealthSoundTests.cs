using SmClient;

namespace SmNet.Tests.Extras.AddedEquipment.Stealth;

/// <summary>
/// fog-glow-1218 T5 (owner 2026-12-19: "the sound hurts the ears a make it more quiet and less sharp. More of a bassy low hum"): the stealth field's generated activation sound is quiet, its
/// energy sits in the low hum, it has no broadband noise, and it swells in and out without a click. Spec "Activation flash".
/// </summary>
public class StealthSoundTests
{
    static readonly float[] Samples = StealthSoundSynth.Samples();

    /// <summary>The share of the signal's energy at or below <paramref name="hz"/> (Parseval over a direct DFT of the low bins).</summary>
    static double EnergyShareBelow(float[] x, double hz)
    {
        int n = x.Length;
        double total = 0;
        foreach (var v in x) total += (double)v * v;
        int top = (int)(hz * n / StealthSoundSynth.SampleRate);
        double low = 0;
        for (int k = 0; k <= top; k++)
        {
            double re = 0, im = 0, w = -2 * Math.PI * k / n;
            for (int i = 0; i < n; i++) { re += x[i] * Math.Cos(w * i); im += x[i] * Math.Sin(w * i); }
            low += (k == 0 ? 1 : 2) * (re * re + im * im);
        }
        return low / (n * total);
    }

    /// <summary>The share of the signal's energy between <paramref name="lowHz"/> (exclusive) and <paramref name="highHz"/> (inclusive).</summary>
    static double EnergyShareBetween(float[] x, double lowHz, double highHz) => EnergyShareBelow(x, highHz) - EnergyShareBelow(x, lowHz);

    /// <summary>fog-glow-1218 T5 repair (owner 2026-12-19: "add some mids to the stealth him as well"): small speakers that drop the bass still carry the hum.</summary>
    [Fact]
    public void Mids_carry_on_small_speakers()
    {
        double mids = EnergyShareBetween(Samples, 200, 800);
        Assert.True(mids >= 0.15, $"energy 200-800 Hz {mids:P1}");
    }

    [Fact]
    public void Played_peak_is_quiet()
    {
        float peak = Samples.Max(MathF.Abs);
        double playedPeakDb = StealthSoundSynth.VolumeDb + 20 * Math.Log10(peak);
        Assert.InRange(playedPeakDb, -22, -18);
    }

    [Fact]
    public void Energy_is_a_low_hum()
    {
        double share = EnergyShareBelow(Samples, 200);
        Assert.True(share >= 0.6, $"energy below 200 Hz {share:P1}");
    }

    [Fact]
    public void No_broadband_noise()
    {
        double above = 1 - EnergyShareBelow(Samples, 1000);
        Assert.True(above <= 0.005, $"energy above 1 kHz {above:P2}");
        double hiss = 1 - EnergyShareBelow(Samples, 2000);
        Assert.True(hiss <= 0.002, $"energy above 2 kHz {hiss:P2}");
    }

    [Fact]
    public void Swells_in_and_out_without_a_click()
    {
        float peak = Samples.Max(MathF.Abs);
        int tenMs = StealthSoundSynth.SampleRate / 100;
        Assert.True(Samples.Take(tenMs).Max(MathF.Abs) <= 0.1f * peak, "attack too sharp");
        Assert.True(Samples.TakeLast(tenMs).Max(MathF.Abs) <= 0.05f * peak, "release clicks");
    }
}
