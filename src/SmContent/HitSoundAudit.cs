using System;
using System.Collections.Generic;
using System.Linq;

namespace SmContent;

/// <summary>
/// The kinds of on-hit sound call the audit counts (sound-reliability-1209). <see cref="VictimSmack"/> (audio-1220 review S1): the shot player's smack, subject the shooter; a class of its own so that,
/// in a duel, it never pairs with the own confirm on that same player id as a false double.
/// </summary>
public enum HitCallClass { BodyImpact, WorldImpact, Confirm, Melee, Blast, VictimSmack }

/// <summary>What became of one voice of a post (sound-reliability-1209): the audit's outcome of each voice a sound call queued.</summary>
public enum VoiceFate
{
    /// <summary>Played to its natural end, or was cut after <see cref="HitSoundAudit.HeardAfter"/> (heard).</summary>
    Heard,
    /// <summary>A positioned voice beyond its curve's end (or under the volume threshold): silent by the data's own rule, not a miss.</summary>
    OutOfRange,
    /// <summary>Its stream was not decoded within <c>SoundSystem.MaxLate</c>.</summary>
    Late,
    /// <summary>The data's instance limit dropped the new voice (kill newest).</summary>
    LimitDrop,
    /// <summary>The voice cap was full and no voice could be taken (every candidate of higher priority or protected).</summary>
    StealFail,
    /// <summary>It took a player, but a later start of the same frame took that player before its <c>Play()</c>: nothing sounded.</summary>
    SameFrameStolen,
    /// <summary>Taken by another voice at the cap before <see cref="HitSoundAudit.HeardAfter"/>.</summary>
    CutYoung,
    /// <summary>Killed by the data's instance limit (a newer instance) before <see cref="HitSoundAudit.HeardAfter"/>.</summary>
    LimitKilled,
    /// <summary>Ended by a Stop action or its emitter stopping before <see cref="HitSoundAudit.HeardAfter"/>.</summary>
    Stopped,
    /// <summary>Removed while pending (a Stop action, an instance-limit cancel, the emitter stopped) or never resolved.</summary>
    Dropped,
}

/// <summary>
/// sound-reliability-1209 (test aid, engine-free): counts on-hit sound calls (one logical request of the game: a ranged impact on a body, a level impact, the shooter's hit confirmation,
/// a melee hit, a blast's damage smack) against what was heard: a call is <b>played</b> when at least one of its voices was heard, <b>out of range</b> when its every voice was silent by the
/// data's own distance or threshold rule, <b>missed</b> otherwise (by the first voice's reason), and <b>doubled</b> when a second played call of the same class and subject came within
/// <see cref="DoubleWindow"/> of an earlier played one from another source (the same sound called twice for one hit). Voices of every other post are tallied by fate too (the "other
/// classes not worse" check).
/// </summary>
public sealed class HitSoundAudit
{
    /// <summary>Seconds a voice must have sounded before a cut still counts it heard (ours: a hit is 0.16 to 0.7 s long; under 0.12 s its attack is lost).</summary>
    public const double HeardAfter = 0.12;
    /// <summary>Seconds within which a second call of the same class and subject from the same source counts as a repeat (ours: shorter than any weapon's refire, longer than a frame or two).</summary>
    public const double DoubleWindow = 0.15;
    /// <summary>Seconds within which a second call of the same class and subject from another source counts as a double (ours: a prediction and the server's report of it, a round trip at 100 ms and the lead apart).</summary>
    public const double CrossWindow = 0.35;
    /// <summary>Seconds after which an unresolved call is closed with its open voices as <see cref="VoiceFate.Dropped"/>.</summary>
    public const double CloseAfter = 5.0;

    sealed class Call
    {
        public long Id;
        public HitCallClass Class;
        public string Source = "", Subject = "";
        public double At;
        public int Queued, Resolved;
        public bool Open = true, Heard, AnyAudibleMiss, Counted, Paired;
        public VoiceFate? FirstMiss;
    }

    readonly Dictionary<long, Call> _calls = new();
    readonly List<Call> _recent = new();
    long _next;

    sealed class Row { public int Calls, Played, OutOfRange, Missed, Empty, Doubled, Repeats; public readonly int[] MissBy = new int[Enum.GetValues<VoiceFate>().Length]; public readonly Dictionary<string, int> Sources = new(); }
    readonly Dictionary<HitCallClass, Row> _rows = new();
    readonly int[] _otherFates = new int[Enum.GetValues<VoiceFate>().Length];
    readonly Dictionary<string, int> _doublePairs = new();
    readonly Dictionary<string, int> _missEvents = new();

    /// <summary>Opens a call; every voice queued until <see cref="EndCall"/> belongs to it.</summary>
    public long BeginCall(HitCallClass cls, string source, string subject, double now)
    {
        var c = new Call { Id = ++_next, Class = cls, Source = source, Subject = subject, At = now };
        _calls[c.Id] = c;
        var row = RowOf(cls);
        row.Calls++;
        row.Sources[source] = row.Sources.GetValueOrDefault(source) + 1;
        return c.Id;
    }

    /// <summary>The call's posts are all made (voices queued later, a continuation, do not belong to it).</summary>
    public void EndCall(long id, double now)
    {
        if (!_calls.TryGetValue(id, out var c)) return;
        c.Open = false;
        TryClose(c, now);
    }

    /// <summary>A voice of the call was queued.</summary>
    public void Queued(long id) { if (_calls.TryGetValue(id, out var c)) c.Queued++; }

    /// <summary>
    /// A voice resolved: of call <paramref name="id"/> (0: another post's voice, tallied by fate only). <paramref name="evt"/> names the event for the miss list.
    /// </summary>
    public void Resolve(long id, VoiceFate fate, double now, string evt = "")
    {
        if (id == 0 || !_calls.TryGetValue(id, out var c)) { if (id == 0) _otherFates[(int)fate]++; return; }
        c.Resolved++;
        if (fate == VoiceFate.Heard) c.Heard = true;
        else if (fate != VoiceFate.OutOfRange)
        {
            c.AnyAudibleMiss = true;
            c.FirstMiss ??= fate;
            if (evt.Length > 0) { string key = $"{c.Class}/{fate}/{evt}"; _missEvents[key] = _missEvents.GetValueOrDefault(key) + 1; }
        }
        TryClose(c, now);
    }

    /// <summary>Closes calls older than <see cref="CloseAfter"/> (their open voices count as dropped) and forgets old ones.</summary>
    public void Sweep(double now)
    {
        foreach (var c in _calls.Values.Where(c => now - c.At > CloseAfter).ToList())
        {
            c.Open = false;
            while (c.Resolved < c.Queued) { c.Resolved++; c.AnyAudibleMiss = true; c.FirstMiss ??= VoiceFate.Dropped; }
            TryClose(c, now);
            _calls.Remove(c.Id);
        }
        _recent.RemoveAll(r => now - r.At > CrossWindow * 2);
    }

    void TryClose(Call c, double now)
    {
        if (c.Open || c.Resolved < c.Queued || c.Counted) return;
        c.Counted = true;
        _calls.Remove(c.Id);
        var row = RowOf(c.Class);
        if (c.Queued == 0) { row.Empty++; return; }
        if (c.Heard)
        {
            row.Played++;
            foreach (var r in _recent)
                if (!r.Paired && r.Class == c.Class && r.Subject == c.Subject && Math.Abs(c.At - r.At) <= (r.Source == c.Source ? DoubleWindow : CrossWindow))
                {
                    r.Paired = true;   // each earlier call pairs once
                    if (r.Source == c.Source) row.Repeats++; else row.Doubled++;   // a repeat from the same source may be a fast refire: listed apart
                    string pair = $"{c.Class}: {r.Source} + {c.Source}";
                    _doublePairs[pair] = _doublePairs.GetValueOrDefault(pair) + 1;
                    break;
                }
            _recent.Add(c);
        }
        else if (!c.AnyAudibleMiss) row.OutOfRange++;
        else { row.Missed++; row.MissBy[(int)(c.FirstMiss ?? VoiceFate.Dropped)]++; }
    }

    Row RowOf(HitCallClass cls) => _rows.TryGetValue(cls, out var r) ? r : _rows[cls] = new Row();

    /// <summary>Played, missed and doubled calls of a class so far (closed calls only), for tests and the summary.</summary>
    public (int Calls, int Played, int OutOfRange, int Missed, int Empty, int Doubled) Counts(HitCallClass cls)
    {
        var r = RowOf(cls);
        return (r.Calls, r.Played, r.OutOfRange, r.Missed, r.Empty, r.Doubled);
    }

    /// <summary>Played calls of a class that followed a played call of the same class, subject and source within <see cref="DoubleWindow"/> (a fast refire or a same-path double).</summary>
    public int Repeats(HitCallClass cls) => RowOf(cls).Repeats;

    /// <summary>Misses of a class by reason.</summary>
    public int MissedBy(HitCallClass cls, VoiceFate fate) => RowOf(cls).MissBy[(int)fate];

    /// <summary>Voices of other posts by fate.</summary>
    public int OtherFate(VoiceFate fate) => _otherFates[(int)fate];

    /// <summary>The <c>HIT-AUDIT</c> lines: one per class, the other voices, the double pairs and the most missed events.</summary>
    public IEnumerable<string> Lines(double now)
    {
        foreach (var cls in Enum.GetValues<HitCallClass>())
        {
            if (!_rows.TryGetValue(cls, out var r) || r.Calls == 0) continue;
            string misses = string.Join(" ", Enum.GetValues<VoiceFate>().Where(f => r.MissBy[(int)f] > 0).Select(f => $"{f}={r.MissBy[(int)f]}"));
            string sources = string.Join(" ", r.Sources.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key}={kv.Value}"));
            yield return $"HIT-AUDIT t {now:F1} {cls}: calls {r.Calls} played {r.Played} out-of-range {r.OutOfRange} missed {r.Missed}{(misses.Length > 0 ? $" ({misses})" : "")} empty {r.Empty} doubled {r.Doubled} repeats {r.Repeats} open {r.Calls - r.Played - r.OutOfRange - r.Missed - r.Empty}; sources {sources}";
        }
        yield return $"HIT-AUDIT t {now:F1} other voices: {string.Join(" ", Enum.GetValues<VoiceFate>().Select(f => $"{f}={_otherFates[(int)f]}"))}";
        if (_doublePairs.Count > 0) yield return $"HIT-AUDIT t {now:F1} doubles: {string.Join(", ", _doublePairs.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} x{kv.Value}"))}";
        if (_missEvents.Count > 0) yield return $"HIT-AUDIT t {now:F1} missed events: {string.Join(", ", _missEvents.OrderByDescending(kv => kv.Value).Take(10).Select(kv => $"{kv.Key} x{kv.Value}"))}";
    }
}
