using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using SmClient.ImpactRules;
using SmNet.Extras.Musou;
using SmSim;
using Xunit;
using static SmClient.ImpactRules.GoreStreakRules;

namespace SmNet.Tests;

/// <summary>
/// gore-cues (owner 2026-11-30, Warfront only, client only): the own and allied blood token, the guaranteed shares, the own-hit order, the cleave stagger and the measurement aid,
/// engine-free. No original bytes, no engine, no files besides the repository's own docs (T19); seeded random cases.
/// </summary>
public class WarfrontCuePriorityTests
{
    // ---- the admission of before, frozen from origin/main f6baceca (GoreStreakRules.AdmitStreaks and AskOrder) ----

    static readonly Comparison<StreakAsk> FrozenOrder = (a, b) => a.Own != b.Own ? (a.Own ? -1 : 1) : a.Lethal != b.Lethal ? (a.Lethal ? -1 : 1) : a.Distance.CompareTo(b.Distance);

    static List<int> FrozenAdmit(List<StreakAsk> asks, int ownInWindow, int liveOwn, int liveAll, Bucket bucket, double now)
    {
        var admitted = new List<int>();
        asks.Sort(FrozenOrder);
        foreach (var a in asks)
        {
            if (!a.Lethal)
            {
                if (liveAll >= WarfrontLiveMax) continue;
                if (a.Own)
                {
                    if (ownInWindow >= WarfrontOwnPerWindow || liveOwn >= WarfrontOwnLiveMax) continue;
                }
                else if (!bucket.Take(now)) continue;
            }
            if (a.Own) { ownInWindow++; liveOwn++; }
            liveAll++;
            admitted.Add(a.Index);
        }
        return admitted;
    }

    static int Drain(Bucket b, double now) { int n = 0; while (b.Take(now)) n++; return n; }

    static Bucket FilledBucket(int taken, float perSecond = WarfrontPerSecond, float burst = WarfrontBurst)
    {
        var b = new Bucket(perSecond, burst);
        for (int i = 0; i < taken; i++) b.Take(0.0);
        return b;
    }

    sealed record Frame(List<StreakAsk> Asks, int OwnInWindow, int LiveOwn, int LiveAll, int Taken);

    static Frame RandomFrame(Random r, bool reticle = false)
    {
        int n = r.Next(0, 61);
        var dists = Enumerable.Range(0, n).Select(i => (float)(r.NextDouble() * 50.0 + i * 1e-3)).ToArray();
        var asks = new List<StreakAsk>(n);
        for (int i = 0; i < n; i++) asks.Add(new StreakAsk(r.Next(2) == 0, r.Next(6) == 0, dists[i], i, Reticle: reticle && r.Next(5) == 0));
        int liveOwn = r.Next(0, 56);
        return new Frame(asks, r.Next(0, 10), liveOwn, liveOwn + r.Next(0, 30), r.Next(0, 17));
    }

    // T1
    [Fact]
    public void Old_rules_admit_exactly_as_before()
    {
        var r = new Random(20261130);
        for (int f = 0; f < 2000; f++)
        {
            var fr = RandomFrame(r);
            var b1 = FilledBucket(fr.Taken); var b2 = FilledBucket(fr.Taken);
            var want = FrozenAdmit([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, b1, 0.0);
            var got = new List<int>();
            AdmitStreaks([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, b2, 0.0, got, default);
            Assert.Equal(want, got);
            Assert.Equal(Drain(b1, 0.0), Drain(b2, 0.0));
            // the 6-argument overload too
            var b3 = FilledBucket(fr.Taken);
            Assert.Equal(want, AdmitStreaks([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, b3, 0.0));
        }
    }

    static Refusal[] Why(int n) => Enumerable.Repeat((Refusal)99, n).ToArray();
    static readonly AdmitRules Shares = new(true, false);

    // T2
    [Fact]
    public void Shares_cap_others_at_48()
    {
        var other = new StreakAsk(false, false, 1f, 0);
        foreach (int own in new[] { 0, 10 })
        {
            var why = Why(1);
            var got = new List<int>();
            AdmitStreaks([other], 0, own, own + 47, new Bucket(1f, 1f), 0.0, got, Shares, why);
            Assert.Equal([0], got);
            AdmitStreaks([other], 0, own, own + 48, new Bucket(1f, 1f), 0.0, got, Shares, why);
            Assert.Empty(got);
            Assert.Equal(Refusal.OthersLive, why[0]);
        }
        var w = Why(1);
        AdmitStreaks([other], 0, 20, 64, new Bucket(1f, 1f), 0.0, new List<int>(), Shares, w);
        Assert.Equal(Refusal.Total, w[0]);
        // an own ask with 48 others and 15 own: admitted; refused only by its own tests
        var mine = new StreakAsk(true, false, 1f, 0);
        Assert.Equal([0], Admit([mine], 0, 15, 63, new Bucket(1f, 1f), Shares, out _));
        Admit([mine], WarfrontOwnPerWindow, 15, 63, new Bucket(1f, 1f), Shares, out var r1);
        Assert.Equal(Refusal.OwnWindow, r1[0]);
        // a shares refusal leaves the bucket's token
        var keep = new Bucket(1f, 1f);
        Admit([other], 0, 0, 48, keep, Shares, out _);
        Assert.True(keep.Has(0.0));
        // another's killing ask: admitted at 48 others and at 64 in all
        Assert.Equal([0], Admit([new StreakAsk(false, true, 1f, 0)], 0, 0, 48, FilledBucket(16), Shares, out _));
        Assert.Equal([0], Admit([new StreakAsk(false, true, 1f, 0)], 0, 16, 64, FilledBucket(16), Shares, out _));
        // others admitted in the frame count toward the 48
        var three = new List<StreakAsk> { new(false, false, 1f, 0), new(false, false, 2f, 1), new(false, false, 3f, 2) };
        Assert.Equal([0, 1], Admit(three, 0, 0, 46, new Bucket(40f, 16f), Shares, out var r3));
        Assert.Equal(Refusal.OthersLive, r3[2]);
    }

    static List<int> Admit(List<StreakAsk> asks, int ownInWindow, int liveOwn, int liveAll, Bucket b, AdmitRules rules, out Refusal[] why, AdmitCounters? c = null, double now = 0.0)
    {
        why = Why(asks.Count == 0 ? 1 : asks.Max(a => a.Index) + 1);
        var got = new List<int>();
        AdmitStreaks(asks, ownInWindow, liveOwn, liveAll, b, now, got, rules, why, c);
        return got;
    }

    // T3
    [Fact]
    public void Shares_guarantee_both_sides()
    {
        var showing = new List<(double Start, bool Own)>();
        var bucket = new Bucket(WarfrontPerSecond, WarfrontBurst);
        double windowAt = double.NegativeInfinity; int inWindow = 0;
        var r = new Random(7);
        int ownRefusedTotal = 0, othersRefusedAtCap = 0;
        for (int f = 0; f < 180; f++)
        {
            double now = f / 60.0;
            showing.RemoveAll(s => now - s.Start >= LifeSeconds);
            if (now - windowAt >= WarfrontOwnWindow) { windowAt = now; inWindow = 0; }
            var asks = new List<StreakAsk>();
            int own = r.Next(4, 12), others = r.Next(10, 30);
            for (int i = 0; i < own; i++) asks.Add(new StreakAsk(true, false, (float)r.NextDouble() * 40f, asks.Count));
            for (int i = 0; i < others; i++) asks.Add(new StreakAsk(false, false, (float)r.NextDouble() * 40f, asks.Count));
            int liveOwn = showing.Count(s => s.Own), liveAll = showing.Count;
            var got = Admit(asks, inWindow, liveOwn, liveAll, bucket, Shares, out var why, now: now);
            var byIndex = asks.ToDictionary(a => a.Index);
            foreach (int i in got) { showing.Add((now, byIndex[i].Own)); if (byIndex[i].Own) inWindow++; }
            int ownNow = showing.Count(s => s.Own), othersNow = showing.Count - ownNow;
            Assert.True(othersNow <= WarfrontOthersLiveMax, $"others {othersNow}");
            Assert.True(ownNow <= WarfrontOwnLiveMax, $"own {ownNow}");
            Assert.True(showing.Count <= WarfrontLiveMax, $"all {showing.Count}");
            foreach (var a in asks)
            {
                if (a.Own && why[a.Index] == Refusal.Total) { ownRefusedTotal++; Assert.True(ownNow >= 16, $"own shut out at {ownNow}"); }
                if (!a.Own && why[a.Index] is Refusal.Total or Refusal.OthersLive) { othersRefusedAtCap++; Assert.True(othersNow >= 16, $"others shut out at {othersNow}"); }
            }
        }
        Assert.True(othersRefusedAtCap > 0);   // the simulation did reach the caps
    }

    // T4
    [Fact]
    public void Reasons_name_the_refusing_test()
    {
        Assert.Equal(Refusal.None, One(new(true, false, 1f, 0), 0, 0, 0, new Bucket(1f, 1f)));
        Assert.Equal(Refusal.Total, One(new(false, false, 1f, 0), 0, 0, WarfrontLiveMax, new Bucket(1f, 1f)));
        Assert.Equal(Refusal.Total, One(new(true, false, 1f, 0), WarfrontOwnPerWindow, 16, WarfrontLiveMax, new Bucket(1f, 1f)));   // the total first (fix 2: 16 own, the share met)
        Assert.Equal(Refusal.OwnWindow, One(new(true, false, 1f, 0), WarfrontOwnPerWindow, 0, WarfrontLiveMax, new Bucket(1f, 1f)));   // fix 2: under the share of 16 the total does not refuse
        Assert.Equal(Refusal.OwnWindow, One(new(true, false, 1f, 0), WarfrontOwnPerWindow, WarfrontOwnLiveMax, 50, new Bucket(1f, 1f)));   // the window before the own showing
        Assert.Equal(Refusal.OwnLive, One(new(true, false, 1f, 0), 0, WarfrontOwnLiveMax, WarfrontOwnLiveMax, new Bucket(1f, 1f)));
        Assert.Equal(Refusal.OthersLive, One(new(false, false, 1f, 0), 0, 0, WarfrontOthersLiveMax, new Bucket(1f, 1f)));
        Assert.Equal(Refusal.Bucket, One(new(false, false, 1f, 0), 0, 0, 0, FilledBucket(1, 1f, 1f)));
        Assert.Equal(6, Enum.GetValues<Refusal>().Length);
        // a killing ask is always None
        Assert.Equal(Refusal.None, One(new(true, true, 1f, 0), WarfrontOwnPerWindow, WarfrontOwnLiveMax, WarfrontLiveMax, FilledBucket(1, 1f, 1f)));
        Assert.Equal(Refusal.None, One(new(false, true, 1f, 0), 0, 0, WarfrontLiveMax, FilledBucket(1, 1f, 1f)));
        // written at Index; the other slots untouched
        var why = Why(8);
        AdmitStreaks([new StreakAsk(false, false, 1f, 5)], 0, 0, WarfrontLiveMax, new Bucket(1f, 1f), 0.0, new List<int>(), Shares, why);
        Assert.Equal(Refusal.Total, why[5]);
        Assert.All(why.Where((_, i) => i != 5), v => Assert.Equal((Refusal)99, v));
        // a null array and the 6-argument overload behave as before
        var r = new Random(4);
        for (int f = 0; f < 200; f++)
        {
            var fr = RandomFrame(r);
            var want = FrozenAdmit([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, FilledBucket(fr.Taken), 0.0);
            var got = new List<int>();
            AdmitStreaks([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, FilledBucket(fr.Taken), 0.0, got, default, null, null);
            Assert.Equal(want, got);
        }
    }

    static Refusal One(StreakAsk a, int ownInWindow, int liveOwn, int liveAll, Bucket b)
    {
        Admit([a], ownInWindow, liveOwn, liveAll, b, Shares, out var why);
        return why[a.Index];
    }

    static readonly AdmitRules Order = new(true, true);

    // T5
    [Fact]
    public void Own_order_is_kills_nearest_reticle_rest_then_waiting()
    {
        // seven fresh own asks at 1..7 m, the reticle on the one at 6 m (sorted position 5): it moves to position 1
        var asks = Enumerable.Range(0, 7).Select(i => new StreakAsk(true, false, 7 - i, i, Reticle: 7 - i == 6)).ToList();
        var c = new AdmitCounters();
        var got = Admit(asks, 0, 0, 0, new Bucket(1f, 1f), Order, out _, c);
        Assert.Equal([6, 1, 5, 4, 3, 2, 0], got);   // 1 m, the reticle's 6 m, then 2, 3, 4, 5, 7 m
        Assert.Equal(1, c.ReticlePromoted);
        // the reticle is the nearest, or already second: no move
        var nearest = Enumerable.Range(0, 4).Select(i => new StreakAsk(true, false, i + 1, i, Reticle: i == 0)).ToList();
        var c2 = new AdmitCounters();
        Assert.Equal([0, 1, 2, 3], Admit(nearest, 0, 0, 0, new Bucket(1f, 1f), Order, out _, c2));
        var second = Enumerable.Range(0, 4).Select(i => new StreakAsk(true, false, i + 1, i, Reticle: i == 1)).ToList();
        Assert.Equal([0, 1, 2, 3], Admit(second, 0, 0, 0, new Bucket(1f, 1f), Order, out _, c2));
        Assert.Equal(0, c2.ReticlePromoted);
        // a waiting ask marked Reticle is not promoted; a nearer waiting ask sorts after every fresh one; a far kill first
        var mixed = new List<StreakAsk>
        {
            new(true, false, 3f, 0), new(true, false, 4f, 1), new(true, false, 5f, 2),
            new(true, false, 0.5f, 3, Reticle: true, Deferred: true),
            new(true, true, 40f, 4),
            new(false, false, 0.1f, 5),
        };
        Assert.Equal([4, 0, 1, 2, 3, 5], Admit(mixed, 0, 0, 0, new Bucket(1f, 1f), Order, out _));
        // with the order off but a waiting ask offered, fresh still goes ahead of waiting
        Assert.Equal([4, 0, 1, 2, 3, 5], Admit([.. mixed], 0, 0, 0, new Bucket(1f, 1f), Shares, out _));
    }

    // T6
    [Fact]
    public void Own_order_is_the_same_for_any_input_order()
    {
        var baseAsks = new List<StreakAsk>
        {
            new(true, false, 5f, 0), new(true, false, 5f, 1), new(true, false, 2f, 2, Reticle: true), new(true, false, 9f, 3),
            new(false, false, 3f, 4), new(false, false, 3f, 5),
        };
        List<int>? first = null;
        foreach (var perm in Permutations(baseAsks))
        {
            var got = Admit(perm, 4, 0, 0, new Bucket(1f, 1f), Order, out _);
            first ??= got;
            Assert.Equal(first, got);
        }
        Assert.Equal([2, 0, 1, 4], first);   // three own (window 4 of 7 spent), the nearest first, equal distances by event order; one other by the bucket
    }

    static IEnumerable<List<StreakAsk>> Permutations(List<StreakAsk> items)
    {
        if (items.Count <= 1) { yield return [.. items]; yield break; }
        for (int i = 0; i < items.Count; i++)
        {
            var rest = items.Where((_, k) => k != i).ToList();
            foreach (var p in Permutations(rest)) { p.Insert(0, items[i]); yield return p; }
        }
    }

    // T7
    [Fact]
    public void Order_changes_no_count()
    {
        var r = new Random(99);
        for (int f = 0; f < 2000; f++)
        {
            var fr = RandomFrame(r, reticle: true);
            bool shares = r.Next(2) == 0;
            var b1 = FilledBucket(fr.Taken); var b2 = FilledBucket(fr.Taken);
            var on = Admit([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, b1, new(shares, true), out _);
            var off = Admit([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, b2, new(shares, false), out _);
            var own = fr.Asks.Where(a => a.Own).Select(a => a.Index).ToHashSet();
            Assert.Equal(off.Count(own.Contains), on.Count(own.Contains));
            Assert.Equal(off.Count, on.Count);
            Assert.Equal(Drain(b1, 0.0), Drain(b2, 0.0));
        }
    }

    // T8
    [Fact]
    public void Own_window_still_holds_seven()
    {
        var twelve = Enumerable.Range(0, 12).Select(i => new StreakAsk(true, false, i, i)).ToList();
        Assert.Equal(2, Admit([.. twelve], 5, 0, 0, new Bucket(1f, 1f), Order, out _).Count);
        Assert.Empty(Admit([.. twelve], 7, 0, 0, new Bucket(1f, 1f), Order, out _));
        var kills = Enumerable.Range(0, 3).Select(i => new StreakAsk(true, true, 20f + i, 100 + i)).Concat(Enumerable.Range(0, 9).Select(i => new StreakAsk(true, false, i, i))).ToList();
        var got = Admit(kills, 0, 0, 0, new Bucket(1f, 1f), Order, out _);
        Assert.Equal(3, got.Count(i => i >= 100));
        Assert.Equal(WarfrontOwnPerWindow - 3, got.Count(i => i < 100));   // kills count in the seven
        Assert.Equal(64, WarfrontLiveMax);
        Assert.Equal(48, WarfrontOwnLiveMax);
        Assert.Equal(7, WarfrontOwnPerWindow);
        Assert.Equal(0.15, WarfrontOwnWindow);
        Assert.Equal(40f, WarfrontPerSecond);
        Assert.Equal(16f, WarfrontBurst);
        Assert.Equal(48, WarfrontOthersLiveMax);
    }

    // T9
    [Fact]
    public void ReticleMiss_and_PickReticle()
    {
        var o = Vector3.Zero; var d = -Vector3.UnitZ;
        Assert.Equal(0f, ReticleMiss(o, d, new Vector3(0, 0, -5), out float along), 5);
        Assert.Equal(5f, along, 5);
        Assert.Equal(1f, ReticleMiss(o, d * 3f, new Vector3(1, 0, -10), out _), 5);   // the direction need not be unit length
        Assert.Equal(float.PositiveInfinity, ReticleMiss(o, d, new Vector3(0, 0, 4), out _));
        Vector3[] pts = [new(0.8f, 0, -10), new(0.3f, 0, -20), new(0, 0.3f, -5), new(5, 0, -5)];
        Assert.Equal(2, PickReticle(pts, o, d));   // 0.3 m twice: the nearer along the ray
        Assert.Equal(1, PickReticle([new(0.8f, 0, -10), new(0.3f, 0, -20), new(0, 0.3f, -20)], o, d));   // a full tie: the first
        Assert.Equal(-1, PickReticle([new(1.5f, 0, -10), new(0, 0, 3)], o, d));
        Assert.Equal(0, PickReticle([new(1f, 0, -10)], o, d));   // 1.0 m is within
        Assert.Equal(-1, PickReticle([], o, d));
        Assert.Equal(1.0f, WarfrontReticleMetres);
    }

    // T10
    [Fact]
    public void Blood_token_truth_table()
    {
        uint bits = Enum.GetValues<ContentExtras>().Aggregate(0u, (m, v) => m | (uint)v);
        bool[] tf = [false, true];
        for (uint m = 0; m <= bits; m++)
        {
            if ((m & ~bits) != 0 || (m & (uint)ContentExtras.Warfront) != 0) continue;
            var extras = (ContentExtras)m;
            foreach (bool oo in tf) foreach (bool oa in tf) foreach (bool ob in tf) foreach (bool ork in tf)
                for (int s = 0; s < 3; s++) for (int v = 0; v <= 3; v++) foreach (int p in new[] { 0, 3 })
                    Assert.True(BloodTokenTaken(extras, oo, oa, ob, s, ork, v, p), $"{extras} {oo} {oa} {ob} {s} {ork} {v} {p}");
        }
        foreach (var wf in new[] { ContentExtras.Musou | ContentExtras.Warfront, ContentExtras.Warfront })
        {
            for (int s = 0; s < 2; s++)
            {
                Assert.False(BloodTokenTaken(wf, false, false, false, s, true, 3, 5));
                Assert.False(BloodTokenTaken(wf, false, false, false, s, true, 0, 5));
                Assert.True(BloodTokenTaken(wf, false, false, false, s, true, 1, 5));
                Assert.True(BloodTokenTaken(wf, false, false, false, s, true, 2, 5));
                Assert.True(BloodTokenTaken(wf, false, false, false, s, false, 3, 5));   // Ork blood off: always
                Assert.True(BloodTokenTaken(wf, false, false, true, s, true, 3, 5));     // --musou-old-gore-budget restores both
            }
            for (int v = 0; v <= 3; v++) Assert.True(BloodTokenTaken(wf, false, false, false, 2, true, v, 0));   // fire support: always
            Assert.True(BloodTokenTaken(wf, true, false, false, 0, true, 3, 5));    // --old-own-blood-token: own only
            Assert.False(BloodTokenTaken(wf, true, false, false, 1, true, 3, 5));
            Assert.True(BloodTokenTaken(wf, false, true, false, 1, true, 3, 5));    // --old-ally-blood-token: ally only
            Assert.False(BloodTokenTaken(wf, false, true, false, 0, true, 3, 5));
        }
    }

    // T11
    [Fact]
    public void Kept_tokens_reach_the_shots()
    {
        foreach (var (source, perSecond) in new[] { (MusouGoreSource.Own, 40.0), (MusouGoreSource.Ally, 20.0) })
        {
            var (rate, burst) = MusouGorePriority.HitRate(source);
            var oldB = Run(source, perSecond, newRule: false, out long oldShotsRefusedLate);
            var newB = Run(source, perSecond, newRule: true, out long newShotsRefusedLate);
            Assert.True(oldB.HitsRefused[(int)source] > 0);
            Assert.True(oldShotsRefusedLate > 0, $"{source}: the old rule refuses shots");
            Assert.Equal(0, newShotsRefusedLate);
            Assert.True(newB.HitsTaken[(int)source] <= burst + rate * 3.0 + 1e-6);
            Assert.True(oldB.HitsTaken[(int)source] <= burst + rate * 3.0 + 1e-6);
        }
    }

    static MusouGoreBudget Run(MusouGoreSource source, double perSecond, bool newRule, out long shotsRefusedAfterBurst)
    {
        var b = new MusouGoreBudget();
        double melee = 0, shots = 0;
        shotsRefusedAfterBurst = 0;
        var wf = ContentExtras.Musou | ContentExtras.Warfront;
        for (int f = 0; f < 180; f++)
        {
            b.Refill(1f / 60f);
            melee += perSecond / 60.0; shots += perSecond / 60.0;
            for (; melee >= 1.0; melee -= 1.0)
                if (BloodTokenTaken(wf, !newRule, !newRule, false, (int)source, true, 3, 5)) b.TakeHit(source);
            for (; shots >= 1.0; shots -= 1.0)
                if (BloodTokenTaken(wf, !newRule, !newRule, false, (int)source, true, 1, 5) && !b.TakeHit(source) && f >= 60) shotsRefusedAfterBurst++;
        }
        return b;
    }

    // T12
    [Fact]
    public void Stagger_windows()
    {
        Assert.Equal(0.15, StaggerSeconds("0.15"));
        Assert.Equal(0.3, StaggerSeconds("0.3"));
        Assert.Equal(0.3, StaggerSeconds("0.30"));
        Assert.Equal(StaggerDefaultSeconds, StaggerSeconds("0.2"));
        Assert.Equal(StaggerDefaultSeconds, StaggerSeconds(""));
        Assert.Equal(StaggerDefaultSeconds, StaggerSeconds(null));
        Assert.Equal(StaggerDefaultSeconds, StaggerSeconds("0,3"));
        Assert.Equal(0.15, StaggerDefaultSeconds);
        Assert.Equal(1, StaggerWindows(0.15));
        Assert.Equal(2, StaggerWindows(0.3));
        Assert.Equal(0.10, StaggerGraceSeconds);
    }

    // ---- a driver with the flush's rules (NetworkView.WarfrontStreak.cs StreakWarfrontFlush), engine-free ----

    readonly record struct Hit(ushort Enemy, bool Own, bool Lethal, bool Melee, float Distance);

    sealed class Driver(int capacity = StaggerCapacity)
    {
        public readonly Stagger<Hit> Q = new(capacity);
        public Bucket B = new(WarfrontPerSecond, WarfrontBurst);
        public AdmitRules Rules = Order;
        public bool StaggerOn = true;
        public double Seconds = 0.15;
        public int LiveOwn, LiveAll;
        public HashSet<ushort>? Shown;
        public readonly Dictionary<ushort, double> Last = new();
        public double WindowAt = double.NegativeInfinity;
        public int OwnInWindow, PlainInWindow, MaxPlainInWindow;
        public readonly List<(int Frame, ushort Enemy, bool Late)> Spawned = new();
        public List<StreakAsk> LastAsks = new();
        public List<int> LastAdmitted = new();
        public readonly AdmitCounters C = new();
        int _frame;

        public void Frame(double now, IReadOnlyList<Hit> fresh)
        {
            int frame = _frame++;
            if (fresh.Count == 0 && Q.Count == 0) return;
            bool restarted = now - WindowAt >= WarfrontOwnWindow;
            if (restarted) { WindowAt = now; OwnInWindow = 0; PlainInWindow = 0; }
            if (Q.Count > 0) Q.Purge(now, Seconds + StaggerGraceSeconds, e => Last.TryGetValue(e, out double t) ? t : double.NegativeInfinity, e => Shown is null || Shown.Contains(e));
            var asks = new List<StreakAsk>();
            var enemies = new HashSet<ushort>();
            var isAsk = new bool[fresh.Count];
            for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < fresh.Count; i++)
                {
                    var h = fresh[i];
                    if (h.Lethal != (pass == 0) || !enemies.Add(h.Enemy)) continue;
                    asks.Add(new StreakAsk(h.Own, h.Lethal, h.Distance, i));
                    isAsk[i] = true;
                }
            var held = new bool[Q.Count];
            OfferWaiting(Q, enemies, fresh.Count, HitOf, asks, held);   // the shipped flush steps (review L4: the glue around them is this copy)
            var why = new Refusal[fresh.Count + Q.Count];
            var admitted = new List<int>();
            LastAsks = [.. asks];
            AdmitStreaks(asks, OwnInWindow, LiveOwn, LiveAll, B, now, admitted, Rules, why, C);
            LastAdmitted = admitted;
            foreach (int i in admitted)
            {
                bool late = i >= fresh.Count;
                var h = late ? Q[i - fresh.Count].Item : fresh[i];
                if (h.Own) { OwnInWindow++; if (!h.Lethal) PlainInWindow++; }
                Last[h.Enemy] = now;
                Spawned.Add((frame, h.Enemy, late));
            }
            MaxPlainInWindow = Math.Max(MaxPlainInWindow, PlainInWindow);
            int windows = StaggerOn ? StaggerWindows(Seconds) : 0;
            SettleWaiting(Q, fresh, isAsk, held, why, HitOf, windows, now, restarted);
            Dropped += StartWaiting(Q, fresh, isAsk, why, HitOf, _ => now, windows);
        }

        public long Dropped;
        static FlushHit HitOf(Hit h) => new(h.Enemy, h.Own, h.Lethal, h.Melee, WasShown: true, h.Distance);
    }

    static List<Hit> Cleave(int n, ushort first = 1) => Enumerable.Range(0, n).Select(i => new Hit((ushort)(first + i), true, false, true, 1f + i * 0.1f)).ToList();

    static Driver RunCleave(int n, double seconds, int frames = 40)
    {
        var d = new Driver { Seconds = seconds };
        for (int f = 0; f < frames; f++) d.Frame(f / 60.0, f == 0 ? Cleave(n) : []);
        return d;
    }

    // T13
    [Fact]
    public void A_cleave_of_twelve_bleeds_in_two_windows()
    {
        var d = RunCleave(12, 0.15);
        var byFrame = d.Spawned.GroupBy(s => s.Frame).Select(g => (g.Key, g.Count())).ToList();
        Assert.Equal(2, byFrame.Count);
        Assert.Equal((0, 7), byFrame[0]);
        int restart = Enumerable.Range(1, 40).First(f => f / 60.0 - 0.0 >= WarfrontOwnWindow);   // the first frame at or after 0.15 s
        Assert.Equal((restart, 5), byFrame[1]);
        Assert.Equal(5, d.Q.Shown);
        Assert.True(d.MaxPlainInWindow <= WarfrontOwnPerWindow);

        var one = RunCleave(20, 0.15);
        Assert.Equal(14, one.Spawned.Count);
        Assert.Equal(6, one.Q.Expired);
        Assert.Equal(0, one.Q.Count);
        Assert.True(one.MaxPlainInWindow <= WarfrontOwnPerWindow);

        var two = RunCleave(20, 0.3);
        Assert.Equal(new[] { 7, 7, 6 }, two.Spawned.GroupBy(s => s.Frame).Select(g => g.Count()).ToArray());
        Assert.Equal(13, two.Q.Shown);
        Assert.Equal(0, two.Q.Expired);
        Assert.True(two.MaxPlainInWindow <= WarfrontOwnPerWindow);
        Assert.Equal(two.Q.Deferred, two.Q.Shown + two.Q.Lost + two.Q.Count);
    }

    // T14
    [Fact]
    public void Waiting_hits_obey_the_rules()
    {
        static double None(ushort _) => double.NegativeInfinity;
        // superseded by a later streak on the enemy
        var q = new Stagger<int>();
        q.Add(1, 0.0, 1, 0);
        q.Purge(0.05, 0.25, _ => 0.02, _ => true);
        Assert.Equal((0, 1L), (q.Count, q.Superseded));
        // gone when not shown
        q.Add(2, 0.0, 1, 0);
        q.Purge(0.05, 0.25, None, _ => false);
        Assert.Equal((0, 1L), (q.Count, q.Gone));
        // a new entry for the enemy replaces the old one
        q.Add(3, 0.0, 1, 0); q.Add(3, 0.02, 1, 1);
        Assert.Equal((1, 2L, 4L), (q.Count, q.Superseded, q.Deferred));
        Assert.Equal(1, q[0].Item);
        // the own window inside the same window costs no window; a restart does
        Assert.True(q.Settle(0, Refusal.OwnWindow, 0.05, windowRestarted: false));
        Assert.Equal(1, q[0].WindowsLeft);
        // fix 2: a cap at its turn keeps it waiting; follow-up (lead 45): a cap refusal spends no window, a restart included, so the hard age limit ends it as CapDropped
        Assert.True(q.Settle(0, Refusal.OwnLive, 0.06, false));
        Assert.True(q[0].LastCap);
        Assert.Equal(1, q[0].WindowsLeft);
        Assert.True(q.Settle(0, Refusal.Total, 0.16, true));
        Assert.Equal((1, true), (q[0].WindowsLeft, q[0].LastCap));
        q.Purge(0.30, 0.25, None, _ => true);   // its hit was at 0.02: past 0.25 s of age
        Assert.Equal((0, 1L, 0L), (q.Count, q.CapDropped, q.Expired));
        // ...an entry whose last refusal was a cap and that runs out of age counts CapDropped; one last refused by the window, Expired
        q.Add(4, 0.0, 2, 0);
        Assert.True(q.Settle(0, Refusal.Total, 0.06, false));
        Assert.True(q.Settle(0, Refusal.OwnWindow, 0.16, true));
        Assert.Equal((1, false), (q[0].WindowsLeft, q[0].LastCap));
        Assert.True(q.Settle(0, Refusal.OwnLive, 0.20, false));
        q.Purge(0.5, 0.25, None, _ => true);
        Assert.Equal((0, 2L, 0L), (q.Count, q.CapDropped, q.Expired));
        // two windows: one lost at a restart, gone at the second
        q.Add(5, 0.0, 2, 0);
        Assert.True(q.Settle(0, Refusal.OwnWindow, 0.15, true));
        Assert.Equal(1, q[0].WindowsLeft);
        Assert.False(q.Settle(0, Refusal.OwnWindow, 0.30, true));
        Assert.Equal(1, q.Expired);
        // the hard age limit
        q.Add(6, 0.0, 2, 0);
        q.Purge(0.26, 0.25, None, _ => true);
        Assert.Equal(2, q.Expired);
        // past the capacity the oldest goes (a queue of 64, the capacity before fix 3)
        var big = new Stagger<int>(64);
        for (int i = 0; i < 65; i++) big.Add((ushort)i, i * 0.001, 1, i);
        Assert.Equal((64, 1L), (big.Count, big.Overflow));
        Assert.Equal(1, big[0].Enemy);
        Assert.Equal(big.Deferred, big.Lost + big.Count);
        // superseded by a fresh ask on the same enemy (the flush's rule)
        var d = new Driver();
        d.Frame(0.0, Cleave(8));                     // the eighth waits
        Assert.Equal(1, d.Q.Count);
        ushort waiting = d.Q[0].Enemy;
        d.Frame(1 / 60.0, [new Hit(waiting, true, false, true, 1f)]);
        Assert.Equal(1, d.Q.Superseded);
        Assert.Equal(1, d.Q.Count);                  // the fresh hit, refused by the same window, waits in its place
        // a slow frame of 120 ms at the window edge does not expire a 0.15 s entry
        var s = new Driver();
        s.Frame(0.0, Cleave(8));
        s.Frame(0.10, []);
        s.Frame(0.22, []);
        Assert.Equal((1L, 0L), (s.Q.Shown, s.Q.Expired));
    }

    // T15
    [Fact]
    public void Kills_and_shots_never_wait()
    {
        var d = new Driver();
        var hits = new List<Hit>();
        hits.AddRange(Cleave(6));                                                   // with the kill, fills the window
        hits.Add(new Hit(50, true, true, true, 0.5f));                              // a killing melee hit: always admitted
        hits.Add(new Hit(51, true, false, false, 5f));                              // an own shot refused by the window
        hits.Add(new Hit(52, false, false, true, 0.7f));                            // another's melee hit
        d.B = FilledBucket(16);                                                     // ...refused by the bucket
        d.Frame(0.0, hits);
        Assert.Contains(d.Spawned, s => s.Enemy == 50);
        Assert.Equal(0, d.Q.Deferred);
        // fix 3: an own melee hit refused by the own showing cap waits (T25); with the stagger off it is dropped as before
        var full = new Driver { LiveOwn = WarfrontOwnLiveMax, LiveAll = WarfrontOwnLiveMax };
        full.Frame(0.0, Cleave(3));
        Assert.Empty(full.Spawned);
        Assert.Equal((3L, 3L), (full.Q.Deferred, full.Q.FromLive));
        var off = new Driver { LiveOwn = WarfrontOwnLiveMax, LiveAll = WarfrontOwnLiveMax, StaggerOn = false };
        off.Frame(0.0, Cleave(3));
        Assert.Equal(0, off.Q.Deferred);
    }

    // T16
    [Fact]
    public void Fresh_swing_goes_ahead_of_leftovers()
    {
        var d = new Driver { Seconds = 0.3 };
        d.Frame(0.0, Cleave(12, 100));                                             // 7 shown, 5 wait
        Assert.Equal(5, d.Q.Count);
        double t = 1 / 60.0;
        for (; t < WarfrontOwnWindow - 1e-9; t += 1 / 60.0) d.Frame(t, []);
        int before = d.Spawned.Count;
        d.Frame(WarfrontOwnWindow + 0.001, Cleave(9, 200).Select(h => h with { Distance = h.Distance + 10f }).ToList());   // farther than the leftovers, still first
        var now = d.Spawned.Skip(before).ToList();
        Assert.Equal(7, now.Count);
        Assert.All(now, s => Assert.InRange(s.Enemy, 200, 208));
        Assert.Equal(7, d.Q.Count);
        Assert.Equal(5, Enumerable.Range(0, d.Q.Count).Count(i => d.Q[i].Enemy < 200 && d.Q[i].WindowsLeft == 1));
        Assert.Equal(2, Enumerable.Range(0, d.Q.Count).Count(i => d.Q[i].Enemy >= 200 && d.Q[i].WindowsLeft == 2));
    }

    // T17
    [Fact]
    public void Old_stagger_drops_as_before()
    {
        var r = new Random(31);
        var d = new Driver { StaggerOn = false, Rules = default };
        var frozenBucket = new Bucket(WarfrontPerSecond, WarfrontBurst);
        double windowAt = double.NegativeInfinity; int inWindow = 0;
        for (int f = 0; f < 600; f++)
        {
            double now = f / 60.0;
            int n = r.Next(0, 25);
            var hits = Enumerable.Range(0, n).Select(i => new Hit((ushort)r.Next(0, 40), r.Next(2) == 0, r.Next(8) == 0, r.Next(2) == 0, (float)(r.NextDouble() * 40.0 + i * 1e-3))).ToList();
            d.Frame(now, hits);
            if (n == 0) continue;
            if (now - windowAt >= WarfrontOwnWindow) { windowAt = now; inWindow = 0; }
            var want = FrozenAdmit([.. d.LastAsks], inWindow, 0, 0, frozenBucket, now);
            Assert.Equal(want, d.LastAdmitted);
            foreach (int i in want) if (hits[i].Own) inWindow++;
        }
        Assert.Equal(0, d.Q.Deferred);
    }

    // T18
    [Fact]
    public void Doubled_limits_are_the_aid_only()
    {
        var x2 = new AdmitRules(true, true, Doubled: true);
        var twenty = Enumerable.Range(0, 20).Select(i => new StreakAsk(true, false, i, i)).ToList();
        Assert.Equal(14, Admit([.. twenty], 0, 0, 0, new Bucket(1f, 1f), x2, out _).Count);
        Assert.Equal(7, Admit([.. twenty], 0, 0, 0, new Bucket(1f, 1f), Order, out _).Count);
        var mine = new StreakAsk(true, false, 1f, 0);
        Assert.Single(Admit([mine], 0, 95, 95, new Bucket(1f, 1f), x2, out _));
        Assert.Empty(Admit([mine], 0, 96, 96, new Bucket(1f, 1f), x2, out var r1));
        Assert.Equal(Refusal.OwnLive, r1[0]);
        var other = new StreakAsk(false, false, 1f, 0);
        Assert.Single(Admit([other], 0, 0, 95, new Bucket(1f, 1f), x2, out _));
        Admit([other], 0, 0, 96, new Bucket(1f, 1f), x2, out var r2);
        Assert.Equal(Refusal.OthersLive, r2[0]);
        Admit([other], 0, 32, 128, new Bucket(1f, 1f), x2, out var r3);
        Assert.Equal(Refusal.Total, r3[0]);
        Admit([other], 0, 32, 64, new Bucket(1f, 1f), Order, out var r4);
        Assert.Equal(Refusal.Total, r4[0]);   // default rules unaffected
        Assert.Equal(64, WarfrontLiveMax);
        Assert.Equal(48, WarfrontOwnLiveMax);
        Assert.Equal(7, WarfrontOwnPerWindow);
        Assert.Equal(48, WarfrontOthersLiveMax);
    }

    // T19
    [Trait("Category", "Guard")]   // guards.cmd
    [Fact]
    public void Switch_and_aid_names_are_the_documented_strings()
    {
        Assert.Equal("old-own-blood-token", OldOwnBloodTokenFlag);
        Assert.Equal("old-ally-blood-token", OldAllyBloodTokenFlag);
        Assert.Equal("old-streak-shares", OldSharesFlag);
        Assert.Equal("old-cleave-stagger", OldStaggerFlag);
        Assert.Equal("cleave-stagger", StaggerArg);
        Assert.Equal("old-own-hit-order", OldOwnOrderFlag);
        Assert.Equal("warfront-streak-limits-x2", LimitsX2Flag);
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        Assert.NotNull(d);
        string commands = File.ReadAllText(Path.Combine(d!.FullName, "docs", "commands.md"));
        string spec = File.ReadAllText(Path.Combine(d.FullName, "spec", "behavior.md"));
        foreach (var name in new[] { OldOwnBloodTokenFlag, OldAllyBloodTokenFlag, OldSharesFlag, OldStaggerFlag, StaggerArg, OldOwnOrderFlag, LimitsX2Flag })
        {
            Assert.Contains("--" + name, commands);
            Assert.Contains("--" + name, spec);
        }
        // the aid is off by default: no launcher or release script names it
        foreach (var f in Directory.EnumerateFiles(d.FullName, "*.cmd", SearchOption.TopDirectoryOnly).Concat(Directory.EnumerateFiles(d.FullName, "*.ps1", SearchOption.TopDirectoryOnly)))
            Assert.DoesNotContain(LimitsX2Flag, File.ReadAllText(f));
    }

    // ---- gore-cues fix 2 (lead 43 fifth rulings, 2026-12-01): the own player never shut out more than before; a waiting hit outlasts a cap; a killing hit after its death ----

    // T20
    [Fact]
    public void Late_streaks_never_take_a_fresh_own_hits_place()
    {
        var fresh = new StreakAsk(true, false, 1f, 0);
        var waiting = new StreakAsk(true, false, 1f, 0, Deferred: true);
        // the total: 64 showing of which 10 are late streaks; a fresh own ask sees 54, a waiting one 64
        Assert.Equal([0], AdmitLate([fresh], 0, 30, 64, 10, Order, out _));
        AdmitLate([waiting], 0, 30, 64, 10, Order, out var w1);
        Assert.Equal(Refusal.Total, w1[0]);
        AdmitLate([fresh], 0, 30, 64, 0, Order, out var w2);
        Assert.Equal(Refusal.Total, w2[0]);                       // no late streak: as before
        // the own showing cap: 48 own of which 5 late
        Assert.Equal([0], AdmitLate([fresh], 0, 48, 50, 5, Order, out _));
        AdmitLate([waiting], 0, 48, 50, 5, Order, out var w3);
        Assert.Equal(Refusal.OwnLive, w3[0]);
        // the late count is capped at the own showing; the window is never discounted
        AdmitLate([fresh], 0, 3, 70, 40, new AdmitRules(false, true), out var w4);
        Assert.Equal(Refusal.Total, w4[0]);                       // 70 - 3 (not 40) = 67: still full
        AdmitLate([fresh], WarfrontOwnPerWindow, 30, 40, 10, Order, out var w5);
        Assert.Equal(Refusal.OwnWindow, w5[0]);
        // review L2: with the shares the others meet the total without the late streaks too (64 - 10 = 54: admitted); without the shares in full, as before
        Assert.Equal([0], AdmitLate([new StreakAsk(false, false, 1f, 0)], 0, 30, 64, 10, Order, out _));
        AdmitLate([new StreakAsk(false, false, 1f, 0)], 0, 30, 64, 10, Order with { Shares = false }, out var w6);
        Assert.Equal(Refusal.Total, w6[0]);
        // fresh asks go first; a waiting ask admitted after them adds to the late peak
        var c = new AdmitCounters();
        var both = new List<StreakAsk> { new(true, false, 2f, 0, Deferred: true), new(true, false, 5f, 1) };
        Assert.Equal([1, 0], AdmitLate(both, 0, 10, 20, 2, Order, out _, c));
        Assert.Equal(3, c.LateLivePeak);
        // no late streak and no waiting ask: exactly the admission of before, for random frames
        var r = new Random(1201);
        for (int f = 0; f < 500; f++)
        {
            var fr = RandomFrame(r);
            var want = FrozenAdmit([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, FilledBucket(fr.Taken), 0.0);
            var got = new List<int>();
            AdmitStreaks([.. fr.Asks], fr.OwnInWindow, fr.LiveOwn, fr.LiveAll, FilledBucket(fr.Taken), 0.0, got, default, null, null, liveLate: 0);
            Assert.Equal(want, got);
        }
    }

    static List<int> AdmitLate(List<StreakAsk> asks, int ownInWindow, int liveOwn, int liveAll, int liveLate, AdmitRules rules, out Refusal[] why, AdmitCounters? c = null)
    {
        why = Why(asks.Max(a => a.Index) + 1);
        var got = new List<int>();
        AdmitStreaks(asks, ownInWindow, liveOwn, liveAll, new Bucket(40f, 16f), 0.0, got, rules, why, c, liveLate);
        return got;
    }

    // T21
    [Fact]
    public void Own_share_holds_when_others_kills_fill_the_total()
    {
        var mine = new StreakAsk(true, false, 1f, 0);
        // 54 others showing (48 plus 6 kills) and 10 own: the total is full, the own share of 16 still admits
        Assert.Equal([0], Admit([mine], 0, 10, 64, new Bucket(1f, 1f), Shares, out _));
        Assert.Equal([0], Admit([mine], 0, 15, 70, new Bucket(1f, 1f), Shares, out _));
        Admit([mine], 0, 16, 64, new Bucket(1f, 1f), Shares, out var r1);
        Assert.Equal(Refusal.Total, r1[0]);
        // without the shares (the switch): refused as before
        Admit([mine], 0, 10, 64, new Bucket(1f, 1f), new AdmitRules(false, true), out var r2);
        Assert.Equal(Refusal.Total, r2[0]);
        // a waiting own ask gets no share
        Admit([new StreakAsk(true, false, 1f, 0, Deferred: true)], 0, 10, 64, new Bucket(1f, 1f), Shares, out var r3);
        Assert.Equal(Refusal.Total, r3[0]);
        // the share fills only to 16 within a frame
        var many = Enumerable.Range(0, 7).Select(i => new StreakAsk(true, false, i, i)).ToList();
        Assert.Equal(6, Admit(many, 0, 10, 64, new Bucket(1f, 1f), Shares, out _).Count);
        // doubled (the aid): the share is 128 - 96 = 32
        Assert.Single(Admit([mine], 0, 31, 128, new Bucket(1f, 1f), new AdmitRules(true, true, Doubled: true), out _));
    }

    // T22
    [Fact]
    public void A_waiting_hit_outlasts_a_cap()
    {
        // 0.3 s: the own showing is full at the first restart, room frees before the second
        var d = new Driver { Seconds = 0.3 };
        d.Frame(0.0, Cleave(10, 300));                      // 7 shown, 3 wait
        Assert.Equal(3, d.Q.Count);
        d.LiveOwn = WarfrontOwnLiveMax; d.LiveAll = WarfrontOwnLiveMax;
        double t = 1 / 60.0;
        for (; t < 0.20; t += 1 / 60.0) d.Frame(t, []);
        Assert.Equal(3, d.Q.Count);                         // refused by the cap, still waiting
        Assert.Equal(0, d.Q.CapDropped);
        d.LiveOwn = 20; d.LiveAll = 30;
        for (; t < 0.40; t += 1 / 60.0) d.Frame(t, []);
        Assert.Equal((3L, 0L), (d.Q.Shown, d.Q.CapDropped));
        // a cap that never frees: CapDropped once the hard age runs out (a cap refusal spends no window)
        var full = new Driver { Seconds = 0.15 };
        full.Frame(0.0, Cleave(9, 400));
        full.LiveOwn = WarfrontOwnLiveMax; full.LiveAll = WarfrontOwnLiveMax;
        for (double u = 1 / 60.0; u < 0.5; u += 1 / 60.0) full.Frame(u, []);
        Assert.Equal((0, 2L, 0L), (full.Q.Count, full.Q.CapDropped, full.Q.Shown));
        Assert.Equal(full.Q.Deferred, full.Q.Shown + full.Q.Lost + full.Q.Count);
        Assert.True(full.MaxPlainInWindow <= WarfrontOwnPerWindow);
    }

    // T23
    [Fact]
    public void A_killing_hit_after_its_death_is_a_kill()
    {
        Assert.True(LateKill(own: true, oldOrder: false, deathTick: 812u, hitTick: 812u));
        Assert.False(LateKill(true, false, 811u, 812u));            // an older death on a reused id, or an earlier hit
        Assert.False(LateKill(true, false, null, 812u));            // no death seen
        Assert.False(LateKill(false, false, 812u, 812u));           // others: unchanged
        Assert.False(LateKill(true, true, 812u, 812u));             // --old-own-hit-order restores the batch test
    }

    // ---- gore-cues fix 3 (lead 43, QA re-gate on 50c35f65): counts per hit, a fresh hit refused by a cap waits, a queue that holds a crowd's burst ----

    // T24
    [Fact]
    public void Own_counts_count_each_hit_once_and_waiting_offers_apart()
    {
        var d = new Driver { Seconds = 0.3 };
        d.Frame(0.0, Cleave(10));                                   // 7 shown, 3 wait
        int frames = 0;
        for (double t = 1 / 60.0; t < WarfrontOwnWindow - 1e-9; t += 1 / 60.0) { d.Frame(t, []); frames++; }
        Assert.Equal((10L, 7L, 3L), (d.C.OwnAsked, d.C.OwnAdmitted, d.C.OwnRefusedWindow));
        Assert.Equal(3L * frames, d.C.WaitingOffers);               // each waiting hit once a frame, never in OwnAsked
        Assert.Equal(d.C.WaitingOffers, d.C.WaitingRefusedWindow);
        d.Frame(WarfrontOwnWindow + 0.001, []);                     // the next window takes them
        Assert.Equal((3L, 3L), (d.Q.Shown, d.C.WaitingAdmitted));
        Assert.Equal(10L, d.C.OwnAsked);                            // unchanged by the waiting hits' offers
        Assert.Equal(d.C.OwnAsked, d.C.OwnAdmitted + d.C.OwnRefusedTotal + d.C.OwnRefusedWindow + d.C.OwnRefusedLive);
        Assert.Equal(d.C.WaitingOffers, d.C.WaitingAdmitted + d.C.WaitingRefusedTotal + d.C.WaitingRefusedWindow + d.C.WaitingRefusedLive);
        // the same in a busy random run: per hit and per offer identities, the waiting admissions are the queue's Shown
        var r = new Random(1202);
        var busy = new Driver { Seconds = 0.3 };
        for (int f = 0; f < 900; f++)
        {
            busy.LiveOwn = r.Next(0, 60); busy.LiveAll = busy.LiveOwn + r.Next(0, 40);
            busy.Frame(f / 60.0, Enumerable.Range(0, r.Next(0, 20)).Select(i => new Hit((ushort)r.Next(0, 300), true, r.Next(10) == 0, r.Next(4) != 0, (float)(r.NextDouble() * 10.0))).ToList());
        }
        Assert.Equal(busy.C.OwnAsked, busy.C.OwnAdmitted + busy.C.OwnRefusedTotal + busy.C.OwnRefusedWindow + busy.C.OwnRefusedLive);
        Assert.Equal(busy.C.WaitingOffers, busy.C.WaitingAdmitted + busy.C.WaitingRefusedTotal + busy.C.WaitingRefusedWindow + busy.C.WaitingRefusedLive);
        Assert.Equal(busy.Q.Shown, busy.C.WaitingAdmitted);
        Assert.Equal(busy.Q.Deferred, busy.Q.Shown + busy.Q.Lost + busy.Q.Count);
        Assert.True(busy.MaxPlainInWindow <= WarfrontOwnPerWindow);
    }

    // T25
    [Fact]
    public void A_fresh_melee_hit_refused_by_a_cap_waits_and_bleeds_when_room_frees()
    {
        // the total full (64 showing, 20 own: past the own share of 16): three fresh melee hits wait instead of being dropped
        var d = new Driver { Seconds = 0.15, LiveOwn = 20, LiveAll = WarfrontLiveMax };
        d.Frame(0.0, Cleave(3, 500));
        Assert.Empty(d.Spawned);
        Assert.Equal((3, 3L, 3L), (d.Q.Count, d.Q.Deferred, d.Q.FromTotal));
        for (int i = 0; i < 3; i++) Assert.Equal((Refusal.Total, true), (d.Q[i].From, d.Q[i].LastCap));
        Assert.Equal(3L, d.C.OwnRefusedTotal);
        // room frees in the same window: shown at once (a cap refusal spent no window), counted as shown from the total
        d.LiveAll = 50;
        d.Frame(1 / 60.0, []);
        Assert.Equal(3, d.Spawned.Count(s => s.Late));
        Assert.Equal((3L, 3L, 0), (d.Q.Shown, d.Q.FromTotalShown, d.Q.Count));
        Assert.True(d.MaxPlainInWindow <= WarfrontOwnPerWindow);
        // the own showing cap the same (48 own)
        var live = new Driver { LiveOwn = WarfrontOwnLiveMax, LiveAll = WarfrontOwnLiveMax };
        live.Frame(0.0, Cleave(2, 600));
        Assert.Equal((2L, 2L, 0L), (live.Q.Deferred, live.Q.FromLive, live.Q.FromTotal));
        live.LiveOwn = 30; live.LiveAll = 40;
        live.Frame(1 / 60.0, []);
        Assert.Equal((2L, 2L), (live.Q.Shown, live.Q.FromLiveShown));
        // a cap that never frees: CapDropped once the age runs out (a cap refusal spends no window); the identity holds
        var stuck = new Driver { Seconds = 0.15, LiveOwn = 20, LiveAll = WarfrontLiveMax };
        stuck.Frame(0.0, Cleave(3, 700));
        for (double u = 1 / 60.0; u < 0.5; u += 1 / 60.0) stuck.Frame(u, []);
        Assert.Equal((0, 3L, 0L, 0L), (stuck.Q.Count, stuck.Q.CapDropped, stuck.Q.Shown, stuck.Q.FromTotalShown));
        Assert.Equal(stuck.Q.Deferred, stuck.Q.Shown + stuck.Q.Lost + stuck.Q.Count);
        // still never: a shot, another's hit, a kill; and nothing with the stagger off
        var never = new Driver { LiveOwn = 20, LiveAll = WarfrontLiveMax };
        never.Frame(0.0, [new Hit(800, true, false, false, 1f), new Hit(801, false, false, true, 1f), new Hit(802, true, true, true, 1f)]);
        Assert.Equal(0L, never.Q.Deferred);
        Assert.Contains(never.Spawned, s => s.Enemy == 802);       // the kill is admitted
        var off = new Driver { LiveOwn = 20, LiveAll = WarfrontLiveMax, StaggerOn = false };
        off.Frame(0.0, Cleave(3, 900));
        Assert.Equal(0L, off.Q.Deferred);
    }

    // T26
    [Fact]
    public void Which_refused_hits_start_waiting()
    {
        foreach (Refusal why in Enum.GetValues<Refusal>())
        {
            bool starts = why is Refusal.OwnWindow or Refusal.OwnLive or Refusal.Total;
            Assert.Equal(starts, StaggerStarts(1, own: true, lethal: false, melee: true, wasShown: true, why));
            Assert.Equal(starts, StaggerStarts(2, true, false, true, true, why));
            Assert.False(StaggerStarts(0, true, false, true, true, why));       // --old-cleave-stagger
            Assert.False(StaggerStarts(1, false, false, true, true, why));      // another's hit
            Assert.False(StaggerStarts(1, true, true, true, true, why));        // a kill (always admitted anyway)
            Assert.False(StaggerStarts(1, true, false, false, true, why));      // a shot or marker 0
            Assert.False(StaggerStarts(1, true, false, true, false, why));      // an Ork not shown at the hit
        }
    }

    // T27
    [Fact]
    public void The_queue_holds_a_melee_crowds_burst()
    {
        Assert.Equal(PoolSize, StaggerCapacity);
        Assert.Equal(256, new Stagger<int>().Capacity);
        var q = new Stagger<int>();
        for (int i = 0; i < 256; i++) q.Add((ushort)i, 0.0, 2, i);
        Assert.Equal((0L, 256), (q.Overflow, q.Peak));
        q.Add(1000, 0.0, 2, 0);
        Assert.Equal((1L, 256, 1), (q.Overflow, q.Peak, (int)q[0].Enemy));
        // a crowd: 10 distinct Orks hit by own melee every frame at 60/s for 1 s (600 a second; the logs' busiest 10 s held about 150 a second), 0.3 s stagger:
        // a waiting hit leaves at the second window restart, so at most two windows of adds (about 166) wait; the queue of before (64) pushes hits out, the new one none
        static Driver Burst(int capacity)
        {
            var d = new Driver(capacity) { Seconds = 0.3 };
            ushort id = 0;
            for (int f = 0; f < 60; f++) d.Frame(f / 60.0, Enumerable.Range(0, 10).Select(i => new Hit(id++, true, false, true, 1f + i * 0.05f)).ToList());
            for (int f = 60; f < 120; f++) d.Frame(f / 60.0, []);
            return d;
        }
        var before = Burst(64);
        var now = Burst(StaggerCapacity);
        Assert.True(before.Q.Overflow > 0);
        Assert.Equal(0L, now.Q.Overflow);
        Assert.True(now.Q.Peak > 64 && now.Q.Peak <= StaggerCapacity);
        Assert.Equal(now.Q.Deferred, now.Q.Shown + now.Q.Lost + now.Q.Count);
        Assert.True(now.MaxPlainInWindow <= WarfrontOwnPerWindow);   // the window's rate is unchanged
        Assert.True(now.Q.Shown >= before.Q.Shown);
    }

    // T28
    [Fact]
    public void A_refused_fresh_hit_does_not_cost_the_waiting_hit_its_streak()
    {
        // review L1: a fresh ask that is refused and dropped (here an own shot, refused by the full window: no melee hit, so it starts no wait) leaves the waiting hit waiting
        var d = new Driver();
        d.Frame(0.0, Cleave(8));                     // seven drawn, the eighth waits
        ushort waiting = d.Q[0].Enemy;
        d.Frame(1 / 60.0, [new Hit(waiting, true, false, false, 1f)]);
        Assert.Equal((1, 0L, 1L), (d.Q.Count, d.Q.Superseded, d.Dropped));
        Assert.Equal(waiting, d.Q[0].Enemy);
        Assert.DoesNotContain(d.LastAsks, a => a.Deferred);   // held back, not offered beside the fresh ask
        for (int f = 2; f < 20; f++) d.Frame(f / 60.0, []);
        Assert.Equal(1L, d.Q.Shown);                 // it bleeds at the window restart, as without the shot
        Assert.Contains(d.Spawned, s => s.Enemy == waiting && s.Late);
        // follow-up (lead 45, L-a): a held frame spends no window, the restart frame included; the caps open, seven nearer fresh melee hits fill the restarted window,
        // so the shot on the waiting Ork is refused by the window and dropped; the held entry keeps its one window (before: it went as Expired in that frame)
        var r = new Driver { Seconds = 0.15 };
        r.Frame(0.0, Cleave(8));
        ushort w = r.Q[0].Enemy;
        var restartFrame = Enumerable.Range(0, 7).Select(i => new Hit((ushort)(100 + i), true, false, true, 0.5f + i * 0.01f)).ToList();
        restartFrame.Add(new Hit(w, true, false, false, 1f));
        r.Frame(0.16, restartFrame);
        Assert.Equal((1, 0L, 0L, 1L), (r.Q.Count, r.Q.Superseded, r.Q.Expired, r.Dropped));
        Assert.Equal((w, 1), (r.Q[0].Enemy, r.Q[0].WindowsLeft));
        Assert.Equal(7, r.Spawned.Count(s => s.Frame == 1 && !s.Late));
        // the window stays full until 0.31 s, so the hard age limit (0.25 s) ends it then, still as Expired, never past it
        for (int f = 0; f < 6; f++) r.Frame(0.17 + f * 0.02, []);
        Assert.Equal((0, 1L, 0L), (r.Q.Count, r.Q.Expired, r.Q.Shown));
        // a fresh ask that gets its streak supersedes the waiting hit (a kill: exempt from the caps)
        var k = new Driver();
        k.Frame(0.0, Cleave(8));
        ushort kw = k.Q[0].Enemy;
        k.Frame(1 / 60.0, [new Hit(kw, true, true, true, 1f)]);
        Assert.Equal((0, 1L), (k.Q.Count, k.Q.Superseded));
        Assert.Contains(k.Spawned, s => s.Enemy == kw && !s.Late);
        // a fresh own melee hit refused by the same window starts waiting in its place (one Superseded, as before)
        var m = new Driver();
        m.Frame(0.0, Cleave(8));
        ushort mw = m.Q[0].Enemy;
        m.Frame(1 / 60.0, [new Hit(mw, true, false, true, 1f)]);
        Assert.Equal((1, 1L, 2L), (m.Q.Count, m.Q.Superseded, m.Q.Deferred));
        Assert.Equal(m.Q.Deferred, m.Q.Shown + m.Q.Lost + m.Q.Count);
    }

    // T29
    [Fact]
    public void The_others_keep_sixteen_when_late_streaks_show()
    {
        // review L2: 48 own showing beside 10 late ones (58 own, 58 in all): the others still get 64 - 48 = 16 under the shares, not 16 - 10
        var asks = Enumerable.Range(0, 20).Select(i => new StreakAsk(false, false, 1f + i, i)).ToList();
        var admitted = new List<int>();
        AdmitStreaks(asks, 0, 58, 58, new Bucket(1000, 1000), 0.0, admitted, Order, liveLate: 10);
        Assert.Equal(16, admitted.Count);
        // without the shares (--old-streak-shares) the total of before: 64 - 58 = 6
        asks = Enumerable.Range(0, 20).Select(i => new StreakAsk(false, false, 1f + i, i)).ToList();
        AdmitStreaks(asks, 0, 58, 58, new Bucket(1000, 1000), 0.0, admitted, Order with { Shares = false }, liveLate: 10);
        Assert.Equal(6, admitted.Count);
        // no late streaks: unchanged (16 left beside 48 own)
        asks = Enumerable.Range(0, 20).Select(i => new StreakAsk(false, false, 1f + i, i)).ToList();
        AdmitStreaks(asks, 0, 48, 48, new Bucket(1000, 1000), 0.0, admitted, Order);
        Assert.Equal(16, admitted.Count);
    }

    // T30
    [Fact]
    public void The_late_discount_is_capped_at_the_own_showing_cap()
    {
        // follow-up polish (L-b): merged late admissions count too, so the late count can pass 48; the discount stops at the own showing cap (48), so the total is passed by at most 48
        var fresh = new StreakAsk(true, false, 1f, 0);
        var noShares = new AdmitRules(false, true);
        AdmitLate([fresh], 0, 60, 112, 60, noShares, out var w1);
        Assert.Equal(Refusal.Total, w1[0]);                       // 112 - 48 (not 60) = 64: full
        Assert.Equal([0], AdmitLate([fresh], 0, 60, 111, 60, noShares, out _));   // 111 - 48 = 63: room
        // under the cap nothing changes: 10 late of 30 own
        Assert.Equal([0], AdmitLate([fresh], 0, 30, 64, 10, Order, out _));
    }

    // T31
    [Fact]
    public void A_cap_refused_wait_survives_a_restart_and_ends_at_the_hard_age()
    {
        // follow-up polish: one own melee hit refused by the own showing cap waits through the restart at 0.15 s and bleeds once the cap frees at 0.20 s (age 0.15 to 0.25 s)
        var d = new Driver { Seconds = 0.15, LiveOwn = WarfrontOwnLiveMax, LiveAll = WarfrontOwnLiveMax };
        d.Frame(0.0, Cleave(1, 800));
        Assert.Equal((1, 1L), (d.Q.Count, d.Q.FromLive));
        int f = 1;
        for (; f / 60.0 < 0.20; f++) d.Frame(f / 60.0, []);
        Assert.Equal((1, 1), (d.Q.Count, d.Q[0].WindowsLeft));    // the restart at 0.15 s spent no window
        d.LiveOwn = d.LiveAll = 20;
        d.Frame(f / 60.0, []);
        Assert.Equal((0, 1L, 1L), (d.Q.Count, d.Q.Shown, d.Q.FromLiveShown));
        double age = d.Q.DelaySum / d.Q.Shown;
        Assert.InRange(age, 0.15, 0.25);
        // at the 0.3 s stagger a cap that never frees holds it through both restarts (0.15 s, 0.30 s) to the 0.40 s hard age, then CapDropped, never past it
        var s = new Driver { Seconds = 0.3, LiveOwn = WarfrontOwnLiveMax, LiveAll = WarfrontOwnLiveMax };
        s.Frame(0.0, Cleave(1, 900));
        double gone = double.NaN;
        for (int g = 1; g <= 40; g++)
        {
            s.Frame(g / 60.0, []);
            if (double.IsNaN(gone) && s.Q.Count == 0) gone = g / 60.0;
        }
        Assert.Equal((0L, 1L, 0L), (s.Q.Shown, s.Q.CapDropped, s.Q.Expired));
        Assert.InRange(gone, 0.40, 0.40 + 1 / 60.0 + 1e-9);
    }
}
