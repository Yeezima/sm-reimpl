using SmClient.Extras.Weather;
using SmSim.Extras.Weather;

namespace SmNet.Tests.Extras.Weather;

/// <summary>Weather-ground-1213: the owner's approved generated thunder, a random variation per strike from its seed and delay (the same on every client), near with a crack, far quieter and duller, bursts ducked.</summary>
public class WeatherThunderSynthTests
{
    static double HighShare(float[] s, int from, int to)
    {
        double hi = 0, all = 0; float prev = 0;
        for (int i = Math.Max(1, from); i < Math.Min(to, s.Length); i++) { float d = s[i] - prev; prev = s[i]; hi += d * d; all += s[i] * s[i]; }
        return all > 0 ? hi / all : 0;
    }

    [Fact]
    public void Every_strike_is_its_own_variation_and_the_same_on_every_client()
    {
        var a = WeatherThunderSynth.Render(1234u, 900);
        Assert.Equal(a, WeatherThunderSynth.Render(1234u, 900));   // the same seed and delay: the same roll on every client
        var b = WeatherThunderSynth.Render(1235u, 900);
        Assert.NotEqual(a.Length == b.Length ? a.Take(20000) : a, b.Length == a.Length ? b.Take(20000) : b);
        var lengths = Enumerable.Range(0, 12).Select(k => WeatherThunderSynth.Render((uint)(500 + k), 900).Length).Distinct().Count();
        Assert.True(lengths >= 6, $"only {lengths} different roll lengths in 12 strikes");
        foreach (var s in new[] { a, b }) { Assert.All(s, v => Assert.True(float.IsFinite(v) && Math.Abs(v) <= 1f)); Assert.InRange(s.Max(Math.Abs), 0.8f, 1f); }
        var vars = Enumerable.Range(0, 50).Select(k => WeatherThunderSynth.Variation((uint)(k * 7919))).ToList();
        Assert.All(vars, v => { Assert.InRange(v.Db, -4f, 0f); Assert.InRange(v.Cents, -150f, 80f); });
        Assert.True(vars.Select(v => Math.Round(v.Cents)).Distinct().Count() > 20);
    }

    [Fact]
    public void Near_has_a_crack_far_is_longer_quieter_and_duller()
    {
        int r = WeatherThunderSynth.Rate;
        double nearHi = 0, farHi = 0, nearLen = 0, farLen = 0;
        for (uint k = 0; k < 6; k++)
        {
            var near = WeatherThunderSynth.Render(100 + k, WeatherThunderSynth.DistanceOf(0.7));
            var far = WeatherThunderSynth.Render(100 + k, WeatherThunderSynth.DistanceOf(5.5));
            nearHi += HighShare(near, 0, r / 8); farHi += HighShare(far, 0, r);
            nearLen += near.Length; farLen += far.Length;
        }
        Assert.True(nearHi > farHi * 3, $"the crack: near {nearHi:F4} far {farHi:F4}");
        Assert.True(farLen > nearLen * 1.3, $"far rolls are longer: {farLen / 6 / r:F1} s against {nearLen / 6 / r:F1} s");
        Assert.True(WeatherThunderSynth.DistanceDb(WeatherThunderSynth.DistanceOf(5.5)) < WeatherThunderSynth.DistanceDb(WeatherThunderSynth.DistanceOf(0.7)) - 6f);
        Assert.Equal(0f, WeatherThunderSynth.DistanceDb(150));
        Assert.True(WeatherThunderSynth.DistanceDb(1e6) >= -14f);
    }

    [Fact]
    public void A_burst_is_overlap_safe_and_a_roll_is_never_louder_than_the_near_cap()
    {
        Assert.Equal(1f, WeatherThunderSynth.BurstGain(0));
        Assert.True(WeatherThunderSynth.BurstGain(1) < 1f && WeatherThunderSynth.BurstGain(2) < WeatherThunderSynth.BurstGain(1));
        Assert.Equal(WeatherThunderSynth.BurstGain(3), WeatherThunderSynth.BurstGain(9));   // at most -9 dB
        Assert.InRange(20 * Math.Log10(WeatherThunderSynth.BurstGain(3)), -9.01, -8.99);
        foreach (var s in WeatherPlan.StrikesIn(0, 2400))
        {
            Assert.True(WeatherThunderSynth.RollDb(s.Seed, s.SoundDelay, 0) <= 0f);
            Assert.True(WeatherThunderSynth.RollDb(s.Seed, s.SoundDelay, 2) < WeatherThunderSynth.RollDb(s.Seed, s.SoundDelay, 0));
        }
    }
}
