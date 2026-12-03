using System;
using System.Collections.Generic;
using SmContent;

namespace SmClient.ImpactRules;

/// <summary>
/// hit-signatures part S (owner 2026-11-30; engine-free, tested): what this client knows of each OTHER player's armour, for the hit sounds. Another player's record carries no
/// shield and no health (slim records), so the book is fed by the exact sources there are: the first sight and a respawn (full armour), the damage mark of every record (protocol 71:
/// the shield and health bits of the last damaging tick), the own hit reports (the shield left after them) and the own predicted hits (booked as they play). All rules are ours
/// (spec "What a hit struck"). The one line it must hold: never armour once health was seen hit, until the armour can have come back (the class's regeneration delay) or the
/// prediction that put it down was never confirmed (a ghost). Not <see cref="ArmourFlashTracker"/>: that one reads a breaking mark as armour up.
/// </summary>
public sealed class VictimArmourBook
{
    /// <summary>A report's shield-left is used for a break estimate this long (s; ours, the old <c>OwnHitArmoured</c> window).</summary>
    public const double ReportFresh = 2.0;
    /// <summary>An own predicted break no report or health mark confirms within this long goes up again (s; = <c>PredictedHitLedger.Window</c>).</summary>
    public const double PredictedExpiry = 0.75;
    /// <summary>A prediction breaks the armour when the estimated shield left is at most one hit's shield damage plus this (shield points; ours, the snapshot quantisation).</summary>
    public const float BreakMargin = 0.5f;
    /// <summary>The melee keys of <see cref="Predict"/> and <see cref="Report"/> (weapon indices are 0 and up).</summary>
    public const int LightMeleeKey = -1, HeavyMeleeKey = -2;

    sealed class Entry
    {
        public bool Up = true;
        public bool NoArmour;
        public float Left = float.NaN;
        public double LeftAt = double.NegativeInfinity;
        public bool LeftFromSpawn;
        public double RegenAt = double.NegativeInfinity;
        public float RegenDelay;
        public bool PredictedDown;
        public double PredictedDownAt = double.NegativeInfinity;
        public readonly List<(double At, float Shield)> Queue = new();
        public readonly Dictionary<int, float> PerHit = new();
    }

    readonly Dictionary<int, Entry> _book = new();
    readonly List<int> _gone = new();

    /// <summary>Predicted breaks that went up again unconfirmed (ghosts; diagnostics).</summary>
    public int Ghosts { get; private set; }

    /// <summary>
    /// A player as he is shown now: the first sight alive or a respawn starts him up with the class's maximum (<paramref name="shieldMax"/>; perks of others are not known); a
    /// death forgets him. <paramref name="regenDelay"/>: the class's armour regeneration delay (s), kept for a predicted break. A class with no armour (<paramref name="shieldMax"/> 0;
    /// review F9) starts down and never regenerates up (a report that he has shield left still lifts him).
    /// </summary>
    public void Seen(int id, bool alive, double now, float shieldMax, float regenDelay = 0f)
    {
        if (!alive) { _book.Remove(id); return; }
        if (_book.TryGetValue(id, out var known)) { if (regenDelay > 0f) known.RegenDelay = regenDelay; return; }
        bool none = shieldMax <= HitFeedbackRules.DamageEpsilon;
        _book[id] = new Entry { Up = !none, NoArmour = none, Left = Math.Max(0f, shieldMax), LeftAt = now, LeftFromSpawn = true, RegenDelay = regenDelay };
    }

    /// <summary>
    /// A confirmed damage on him (a damage mark changed): health hit = down (armour gone); shield alone = up, but only while the book has him up (a shield-only mark shown after a
    /// down is older news: the interpolation delay shows it after the report that broke the armour, and the armour cannot come back before its regeneration delay).
    /// </summary>
    public void Mark(int id, double now, bool shield, bool health, float regenDelay)
    {
        if (!_book.TryGetValue(id, out var e) || (!shield && !health)) return;
        Apply(e, now);
        if (regenDelay > 0f) e.RegenDelay = regenDelay;
        if (health)
        {
            e.Up = false; e.Left = 0f; e.LeftAt = now; e.LeftFromSpawn = false; e.PredictedDown = false;
            e.RegenAt = now + Delay(e);
            return;
        }
        if (!e.Up) return;   // stale shield-only news after a down
        e.RegenAt = now + Delay(e);
        if (e.LeftFromSpawn || now - e.LeftAt > ReportFresh) { e.Left = float.NaN; e.LeftFromSpawn = false; }   // someone else took an unknown amount
    }

    /// <summary>
    /// The own hit report on him: the shield left after it is exact (<paramref name="shieldLeft"/>, points); drops the <paramref name="hits"/> oldest predictions it answers and
    /// learns one hit's shield damage for <paramref name="key"/> (a weapon index, or <see cref="LightMeleeKey"/> / <see cref="HeavyMeleeKey"/>) from an armour-only report.
    /// </summary>
    public void Report(int id, double now, int hits, float shieldDamage, float healthDamage, float shieldLeft, float regenDelay, int key)
    {
        if (!_book.TryGetValue(id, out var e)) return;
        Apply(e, now);
        if (regenDelay > 0f) e.RegenDelay = regenDelay;
        e.Left = Math.Max(0f, shieldLeft); e.LeftAt = now; e.LeftFromSpawn = false;
        e.Up = shieldLeft > HitFeedbackRules.DamageEpsilon;
        e.PredictedDown = false;
        e.RegenAt = now + Delay(e);
        for (int i = 0; i < hits && e.Queue.Count > 0; i++) e.Queue.RemoveAt(0);
        if (hits > 0 && shieldDamage > HitFeedbackRules.DamageEpsilon && healthDamage <= HitFeedbackRules.DamageEpsilon) e.PerHit[key] = shieldDamage / hits;
    }

    /// <summary>
    /// An own predicted hit on him now: what it strikes, booked so the next prediction (ahead of the reports, a lagged burst) knows. Down: flesh. Up with a fresh shield-left and a
    /// learned per-hit damage: the breaking hit once the estimate is within one hit (the book then has him down, predicted); otherwise armour. Never seen: armour, not booked.
    /// </summary>
    public HitStruck Predict(int id, double now, int key)
    {
        if (!_book.TryGetValue(id, out var e)) return HitStruck.Armour;
        Apply(e, now);
        float perHit = e.PerHit.TryGetValue(key, out var p) ? p : 0f;
        HitStruck struck;
        if (!e.Up) struck = HitStruck.Flesh;
        else if (!float.IsNaN(e.Left) && (e.LeftFromSpawn || now - e.LeftAt <= ReportFresh) && perHit > 0f)
        {
            float est = e.Left;
            foreach (var q in e.Queue) est -= q.Shield;
            if (est <= perHit + BreakMargin)
            {
                struck = HitStruck.Breaking;
                e.Up = false; e.PredictedDown = true; e.PredictedDownAt = now;
                e.RegenAt = Math.Max(e.RegenAt, now + Delay(e));
            }
            else struck = HitStruck.Armour;
        }
        else struck = HitStruck.Armour;
        e.Queue.Add((now, perHit));
        return struck;
    }

    /// <summary>Whether his armour is up now (regeneration and ghost expiry applied); null: never seen (or dead).</summary>
    public bool? Up(int id, double now)
    {
        if (!_book.TryGetValue(id, out var e)) return null;
        Apply(e, now);
        return e.Up;
    }

    /// <summary>Forgets the players <paramref name="present"/> says are gone.</summary>
    public void Prune(Func<int, bool> present)
    {
        _gone.Clear();
        foreach (var id in _book.Keys) if (!present(id)) _gone.Add(id);
        foreach (var id in _gone) _book.Remove(id);
    }

    public int Count => _book.Count;

    void Apply(Entry e, double now)
    {
        if (e.PredictedDown && now - e.PredictedDownAt >= PredictedExpiry)
        {
            e.PredictedDown = false; e.Up = true; e.Left = float.NaN; e.LeftFromSpawn = false;
            Ghosts++;
        }
        if (!e.Up && !e.NoArmour && now >= e.RegenAt) { e.Up = true; e.Left = float.NaN; e.LeftFromSpawn = false; }
        e.Queue.RemoveAll(q => now - q.At > PredictedExpiry);
    }

    /// <summary>Used when the class's delay is not known (s; ours, a guard so a break never lifts at once).</summary>
    public const float FallbackRegenDelay = 3f;

    /// <summary>
    /// The regeneration delay to feed the book for a body (<paramref name="delay"/> s, <paramref name="rate"/> shield points per s, as <c>HitBars.BodyOf</c> gives them under
    /// the host rules): no regeneration (the host rule armour regeneration off, rate 0) is an infinite delay, so armour once down never comes up again in this life
    /// (item 5 review M1, 2026-12-03); a report that he has shield left still lifts him.
    /// </summary>
    public static float RegenDelayOf(float delay, float rate) => rate <= HitFeedbackRules.DamageEpsilon ? float.PositiveInfinity : delay;

    static float Delay(Entry e) => e.RegenDelay > 0f ? e.RegenDelay : FallbackRegenDelay;
}
