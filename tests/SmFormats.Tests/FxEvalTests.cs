using System.Collections.ObjectModel;
using System.Numerics;
using SmContent;
using SmFormats.Fx;

namespace SmFormats.Tests;

/// <summary>
/// perf-fx-sound E3: the effect player's span curve reads (<see cref="FxEval"/>) give the same bits as the records' own <see cref="FxCurve.Evaluate"/> and <see cref="FxColourCurve.Evaluate"/>
/// on synthetic curves (no original data): sorted, unsorted, repeated and negative key times, one key, no keys, and times inside, outside, on the keys and not finite. The streamer
/// history ring (<see cref="FxHistory{T}"/>) reads like the list it replaces under a random run of adds and removals, with and without the old shifting.
/// </summary>
public class FxEvalTests
{
    static readonly float[] Specials = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0f, 0f, 1f, -1f, 0.5f, 1e-7f, -1e-7f, 2f, float.Epsilon, float.MaxValue];

    static IEnumerable<FxKey[]> Curves(int seed, int count)
    {
        var rng = new Random(seed);
        yield return [];
        yield return [new FxKey(0.3f, 2.5f)];
        yield return [new FxKey(0f, 1f), new FxKey(0f, 3f), new FxKey(1f, -2f)];          // a repeated time: the later key's value
        yield return [new FxKey(0.8f, 1f), new FxKey(0.2f, 5f), new FxKey(0.5f, -1f)];    // unsorted, as a file could hold
        yield return [new FxKey(-1f, 0.1f), new FxKey(0.5f, 0.2f), new FxKey(0.5f, 0.3f), new FxKey(2f, 7f)];
        for (int i = 0; i < count; i++)
        {
            int n = rng.Next(1, 9);
            var keys = new FxKey[n];
            float t = (float)rng.NextDouble() * 0.2f - 0.1f;
            for (int k = 0; k < n; k++)
            {
                t += rng.Next(4) == 0 ? 0f : (float)rng.NextDouble() * 0.4f;
                if (rng.Next(10) == 0) t -= 0.3f;   // now and then out of order
                keys[k] = new FxKey(t, (float)(rng.NextDouble() * 20 - 10));
            }
            yield return keys;
        }
    }

    static IEnumerable<float> Times(FxKey[] keys, Random rng)
    {
        foreach (var s in Specials) yield return s;
        foreach (var k in keys) { yield return k.Time; yield return MathF.BitIncrement(k.Time); yield return MathF.BitDecrement(k.Time); }
        for (int i = 0; i < 40; i++) yield return (float)(rng.NextDouble() * 1.6 - 0.3);
    }

    static int Bits(float v) => BitConverter.SingleToInt32Bits(v);

    [Fact]
    public void Span_curve_reads_have_the_records_bits()
    {
        var rng = new Random(7);
        int checks = 0;
        foreach (var keys in Curves(11, 400))
        {
            // The same keys behind an array, a list and another list type (the fallback to the record's own method).
            foreach (var curve in new[] { new FxCurve(keys), new FxCurve(keys.ToList()), new FxCurve(new ReadOnlyCollection<FxKey>(keys)) })
                foreach (float t in Times(keys, rng))
                {
                    Assert.Equal(Bits(curve.Evaluate(t)), Bits(FxEval.Evaluate(curve, t)));
                    float fallback = -3.25f;
                    Assert.Equal(Bits(curve.IsEmpty ? fallback : curve.Evaluate(t)), Bits(FxEval.At(curve, t, fallback)));
                    checks++;
                }
        }
        Assert.True(checks > 50_000, $"{checks} checks");
        Assert.Equal(0f, FxEval.Evaluate(FxCurve.Empty, 0.5f));
        Assert.Equal(9f, FxEval.At(FxCurve.Empty, 0.5f, 9f));
    }

    [Fact]
    public void Span_colour_reads_have_the_records_bits()
    {
        var rng = new Random(5);
        int checks = 0;
        foreach (var keys in Curves(23, 300))
        {
            var colours = keys.Select(k => new FxColourKey(k.Time, new FxColour((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256)))).ToArray();
            foreach (var curve in new[] { new FxColourCurve(colours), new FxColourCurve(colours.ToList()), new FxColourCurve(new ReadOnlyCollection<FxColourKey>(colours)) })
                foreach (float t in Times(keys, rng))
                {
                    Vector4 a = curve.Evaluate(t), b = FxEval.Evaluate(curve, t);
                    Assert.Equal((Bits(a.X), Bits(a.Y), Bits(a.Z), Bits(a.W)), (Bits(b.X), Bits(b.Y), Bits(b.Z), Bits(b.W)));
                    checks++;
                }
        }
        Assert.True(checks > 30_000, $"{checks} checks");
        Assert.Equal(Vector4.One, FxEval.Evaluate(FxColourCurve.Empty, 0.2f));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_history_ring_reads_like_the_list_it_replaces(bool shift)
    {
        var rng = new Random(shift ? 3 : 4);
        var list = new List<(double T, int P)>();
        var ring = new FxHistory<(double T, int P)> { ShiftOnRemove = shift };
        double t = 0;
        for (int step = 0; step < 20_000; step++)
        {
            t += rng.NextDouble() * 0.01;
            list.Add((t, step)); ring.Add((t, step));
            // The player's rule: drop the oldest while more than 3 are kept and the oldest is more than a window old (the window varies here to make the ring wrap and grow).
            double window = step % 5000 < 2500 ? 0.4 : 4.0;
            while (list.Count > 3 && t - list[0].T > window) { list.RemoveAt(0); ring.RemoveFirst(); }
            Assert.Equal(list.Count, ring.Count);
            if (step % 97 == 0) for (int i = 0; i < list.Count; i++) Assert.Equal(list[i], ring[i]);
            else { Assert.Equal(list[0], ring[0]); Assert.Equal(list[^1], ring[ring.Count - 1]); }
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => ring[ring.Count]);
        Assert.Throws<ArgumentOutOfRangeException>(() => ring[-1]);
        while (ring.Count > 0) ring.RemoveFirst();
        Assert.Throws<InvalidOperationException>(() => ring.RemoveFirst());
    }
}
