using System.Globalization;

namespace SmContent;

/// <summary>What sound call covered a damage event in the coverage audit (<see cref="DamageCoverage"/>).</summary>
public enum DamageKind
{
    Shot, Melee, Blast,
    /// <summary>A call named the victim but queued no voice (the data has no sound for it, e.g. a strike whose ability has no hit container).</summary>
    Silent,
    None,
}

/// <summary>
/// sounds-bubble-1213 A0 (test aid, engine-free; part of <c>--sound-hit-audit</c>): the ground truth the client already has, every damage a player takes (another player's damage mark change,
/// protocol 71; the own player's shield plus health falling), against the on-hit sound calls (<see cref="HitSoundAudit"/>): a damage is <b>covered</b> when a call names its victim within
/// <see cref="Before"/> .. <see cref="After"/> of it (a blast call covers any victim in that window; a shot call with no attributed victim any victim within <see cref="Unattributed"/>). Counted by distance from the listener (<see cref="Bands"/>) and by the kind of the covering
/// call; plus, per call, its first voice's level when it took a player and <see cref="ProbeAfter"/> later (a crunch tail, a limit kill or a steal shows there), and the inferred-melee counters.
/// <c>DAMAGE-COVERAGE</c> lines every 10 s and at the end. Windows and the -45 dB bar are ours.
/// </summary>
public sealed class DamageCoverage
{
    /// <summary>A call may come this long before the damage shows (an own prediction, a shot record released ahead of the snapshot that carries the mark).</summary>
    public const double Before = 0.4;
    /// <summary>A shot call whose victim the client could not attribute (its end matched no shown body) covers any damage within this many seconds either side (the same shot record and mark).</summary>
    public const double Unattributed = 0.25;
    /// <summary>... or this long after it (an inferred melee hit confirmed by the mark; the snapshot order).</summary>
    public const double After = 0.5;
    /// <summary>Seconds after a call's first voice took a player at which its level is read again.</summary>
    public const double ProbeAfter = 0.15;
    /// <summary>The level (dB, effective at the voice) a hit must reach to count as audible (ours: the plan's pass bar).</summary>
    public const float AudibleDb = -45f;
    /// <summary>Upper edges of the distance bands (m); a damage beyond the last is counted as far.</summary>
    public static readonly float[] Bands = [10f, 25f, 50f];

    readonly record struct CallNote(int Victim, double At, DamageKind Kind, bool Silent = false);
    readonly record struct DamageNote(int Victim, double At, int Band, bool Own, float Distance, string Note);

    readonly List<CallNote> _calls = new();
    readonly List<DamageNote> _pending = new();
    readonly int[,] _counts = new int[Bands.Length + 1, Enum.GetValues<DamageKind>().Length];
    readonly int[] _ownCounts = new int[Enum.GetValues<DamageKind>().Length];
    int _levels, _startAudible, _probeAudible, _cutBeforeProbe, _endedBeforeProbe;
    float _worstStart = float.PositiveInfinity;

    /// <summary>Inferred melee hits (<c>NetworkView.Sound.Melee.cs</c>): candidates made, confirmed by the victim's reaction, expired unconfirmed, and damage marks with no candidate while an enemy within 4 m was in a melee step.</summary>
    public int MeleeCandidates, MeleeConfirmed, MeleeExpired, MeleeUnexplained;

    /// <summary>Called with a line for each damage within <see cref="Bands"/>[1] (or on the own player) that no sounding call covered (the client prints it with <c>--sound-hit-audit</c>).</summary>
    public Action<string>? MissLog { get; set; }

    /// <summary>The band index of a distance.</summary>
    public static int BandOf(float distance)
    {
        for (int i = 0; i < Bands.Length; i++) if (distance <= Bands[i]) return i;
        return Bands.Length;
    }

    /// <summary>The victim id a call's subject names (<c>P12</c>), or -1 (a level impact's place, a grenade's thrower is not parsed as a victim for a blast).</summary>
    public static int VictimOf(string subject) =>
        subject.Length > 1 && subject[0] == 'P' && int.TryParse(subject.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) ? id : -1;

    /// <summary>The kind a call class covers a damage as (null: a class that names no victim, a level impact).</summary>
    public static DamageKind? KindOf(HitCallClass cls) => cls switch
    {
        HitCallClass.BodyImpact or HitCallClass.Confirm => DamageKind.Shot,
        HitCallClass.Melee => DamageKind.Melee,
        HitCallClass.Blast => DamageKind.Blast,
        _ => null,
    };

    /// <summary>An on-hit sound call was opened (from <c>SoundSystem.BeginHitCall</c>).</summary>
    public void NoteCall(HitCallClass cls, string subject, double now)
    {
        if (KindOf(cls) is not { } kind) return;
        _calls.Add(new CallNote(kind == DamageKind.Blast ? -1 : VictimOf(subject), now, kind));
        _lastNoted = KindOf(cls) is not null;
    }

    bool _lastNoted;

    /// <summary>The call last opened was closed: <paramref name="sounded"/> false when it queued no voice (it then covers as <see cref="DamageKind.Silent"/>).</summary>
    public void CloseCall(bool sounded)
    {
        if (!_lastNoted || _calls.Count == 0) return;
        _lastNoted = false;
        if (!sounded) _calls[^1] = _calls[^1] with { Silent = true };
    }

    /// <summary>A player took damage <paramref name="distance"/> m from the listener (<paramref name="own"/>: the listener's own player).</summary>
    public void NoteDamage(int victim, double now, float distance, bool own, string note = "") => _pending.Add(new DamageNote(victim, now, own ? 0 : BandOf(distance), own, distance, note));

    /// <summary>
    /// A call's first voice: its level when it took a player and at <see cref="ProbeAfter"/> (null when it ended first: <paramref name="cut"/> when it was cut, by a limit, a steal or a stop).
    /// </summary>
    public void NoteLevel(float startDb, float? probeDb, bool cut, string evt = "", string why = "", float distance = 0f)
    {
        _levels++;
        if (startDb >= AudibleDb) _startAudible++;
        _worstStart = MathF.Min(_worstStart, startDb);
        bool near = distance <= Bands[1];
        if (near) { _nearLevels++; if (probeDb is float np && np >= AudibleDb) _nearProbeAudible++; }
        string? fail = null;
        if (probeDb is float p) { if (p >= AudibleDb) _probeAudible++; else fail = startDb < AudibleDb ? "quiet at start" : "quiet at 0.15 s"; }
        else if (cut) { _cutBeforeProbe++; fail = "cut" + (why.Length > 0 ? " (" + why + ")" : ""); }
        else { _endedBeforeProbe++; fail = "ended"; }
        if (fail is not null && evt.Length > 0)
        {
            string key = $"{evt} {fail} {(distance <= Bands[1] ? "within 25 m" : "beyond 25 m")}";
            _levelFails[key] = _levelFails.GetValueOrDefault(key) + 1;
        }
    }

    readonly Dictionary<string, int> _levelFails = new();
    int _nearLevels, _nearProbeAudible, _nearUnstarted, _farUnstarted;

    /// <summary>Fable recheck 2 R4: an on-hit call none of whose voices started (all refused by a limit or the full pool), <paramref name="distance"/> m from the listener.</summary>
    public void NoteUnstarted(float distance)
    {
        if (distance <= Bands[1]) _nearUnstarted++; else _farUnstarted++;
    }

    /// <summary>On-hit calls with no voice at all: within 25 m, beyond.</summary>
    public (int Near, int Far) Unstarted => (_nearUnstarted, _farUnstarted);
    readonly int[,] _refused = new int[2, 2];   // [within 25 m?, at or above AudibleDb?]
    int _refusedNearByLimit;

    /// <summary>
    /// An on-hit voice that never took a player: refused by an instance limit or by a full pool (<paramref name="levelDb"/>: the level it would have started at). Round 3 of sounds-bubble-1213:
    /// such a call never reaches <see cref="NoteLevel"/>, so the "levels within 25 m" bar alone cannot show a near hit the limits or the steal rule turned away. <paramref name="byLimit"/>: an instance limit
    /// refused it (else the full pool).
    /// </summary>
    public void NoteRefused(float distance, float levelDb, bool byLimit = false)
    {
        bool near = distance <= Bands[1];
        _refused[near ? 0 : 1, levelDb >= AudibleDb ? 1 : 0]++;
        if (near && byLimit) _refusedNearByLimit++;
    }

    /// <summary>Refused on-hit voices within 25 m that an instance limit refused (the rest of them the full pool).</summary>
    public int RefusedNearByLimit => _refusedNearByLimit;

    /// <summary>Refused on-hit voices: within 25 m (all, at or above <see cref="AudibleDb"/>), beyond it (all, at or above it).</summary>
    public (int Near, int NearAudible, int Far, int FarAudible) Refused => (_refused[0, 0] + _refused[0, 1], _refused[0, 1], _refused[1, 0] + _refused[1, 1], _refused[1, 1]);

    /// <summary>Calls whose first voice was within 25 m of the listener, and those still at or above <see cref="AudibleDb"/> at <see cref="ProbeAfter"/> (the bar the plan sets).</summary>
    public (int Calls, int ProbeAudible) NearLevels => (_nearLevels, _nearProbeAudible);

    /// <summary>Resolves the damages older than <see cref="After"/> and forgets old calls.</summary>
    public void Sweep(double now)
    {
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            var d = _pending[i];
            if (now - d.At < After) continue;
            _pending.RemoveAt(i);
            var kind = Cover(d);
            if (d.Own) _ownCounts[(int)kind]++;
            else _counts[d.Band, (int)kind]++;
            if (MissLog is not null && kind is DamageKind.None or DamageKind.Silent && (d.Own || d.Band <= 1))
            {
                var near = _calls.Where(c => Math.Abs(c.At - d.At) <= 1.0).Select(c => $"{c.Kind}{(c.Silent ? "(silent)" : "")} {(c.Victim < 0 ? "-" : "P" + c.Victim)} {c.At - d.At:+0.00;-0.00}s");
                MissLog($"DAMAGE-COVERAGE miss t {d.At:F2} {(d.Own ? "own player" : $"P{d.Victim} at {d.Distance:0.0} m")}: {kind}; calls within 1 s: {string.Join(", ", near.DefaultIfEmpty("none"))}{(d.Note.Length > 0 ? "; " + d.Note : "")}");
            }
        }
        _calls.RemoveAll(c => now - c.At > After + Before + 1.0);
    }

    DamageKind Cover(DamageNote d)
    {
        DamageKind best = DamageKind.None;
        foreach (var c in _calls)
        {
            double dt = c.At - d.At;
            if (dt < -Before || dt > After) continue;
            if (c.Victim == d.Victim && !c.Silent) return c.Kind;   // a sounding call naming the victim wins
            if (c.Victim == d.Victim) { if (best == DamageKind.None) best = DamageKind.Silent; continue; }
            if (c.Victim < 0 && c.Kind == DamageKind.Blast && !c.Silent) best = DamageKind.Blast;
            else if (c.Victim < 0 && c.Kind == DamageKind.Shot && !c.Silent && Math.Abs(dt) <= Unattributed && best is DamageKind.None or DamageKind.Silent) best = DamageKind.Shot;
        }
        return best;
    }

    /// <summary>Damages of a band (<see cref="Bands"/> index; the last + 1 = far) by kind so far; <paramref name="own"/>: the listener's own.</summary>
    public int Count(int band, DamageKind kind, bool own = false) => own ? _ownCounts[(int)kind] : _counts[band, (int)kind];

    /// <summary>The share (0..1) of other players' damages within <paramref name="maxBand"/> (inclusive) that a call covered; 1 with none.</summary>
    public double CoveredShare(int maxBand)
    {
        int all = 0, covered = 0;
        for (int b = 0; b <= maxBand; b++)
            foreach (var k in Enum.GetValues<DamageKind>()) { all += _counts[b, (int)k]; if (k is not DamageKind.None and not DamageKind.Silent) covered += _counts[b, (int)k]; }
        return all == 0 ? 1.0 : (double)covered / all;
    }

    /// <summary>The levels read so far: calls, those starting at or above <see cref="AudibleDb"/>, those at or above it at <see cref="ProbeAfter"/>, cut before it, ended before it.</summary>
    public (int Calls, int StartAudible, int ProbeAudible, int Cut, int Ended) Levels => (_levels, _startAudible, _probeAudible, _cutBeforeProbe, _endedBeforeProbe);

    static string BandName(int b) => b == 0 ? $"0-{Bands[0]:0} m" : b < Bands.Length ? $"{Bands[b - 1]:0}-{Bands[b]:0} m" : $">{Bands[^1]:0} m";

    /// <summary>The <c>DAMAGE-COVERAGE</c> lines.</summary>
    public IEnumerable<string> Lines(double now)
    {
        string Row(Func<DamageKind, int> n)
        {
            int all = Enum.GetValues<DamageKind>().Sum(n);
            int covered = all - n(DamageKind.None) - n(DamageKind.Silent);
            return $"damages {all} covered {covered} ({(all == 0 ? 100.0 : 100.0 * covered / all):0.0}%): shot {n(DamageKind.Shot)} melee {n(DamageKind.Melee)} blast {n(DamageKind.Blast)} silent call {n(DamageKind.Silent)} none {n(DamageKind.None)}";
        }
        for (int b = 0; b <= Bands.Length; b++) yield return $"DAMAGE-COVERAGE t {now:F1} others {BandName(b)}: {Row(k => _counts[b, (int)k])}";
        yield return $"DAMAGE-COVERAGE t {now:F1} own player: {Row(k => _ownCounts[(int)k])}";
        yield return $"DAMAGE-COVERAGE t {now:F1} within {Bands[1]:0} m: {100.0 * CoveredShare(1):0.0}% covered";
        yield return $"DAMAGE-COVERAGE t {now:F1} levels: calls {_levels}, start >= {AudibleDb:0} dB {_startAudible}, at {ProbeAfter:0.00} s >= {AudibleDb:0} dB {_probeAudible}, cut before {ProbeAfter:0.00} s {_cutBeforeProbe}, ended before it {_endedBeforeProbe}, quietest start {(_levels == 0 ? "-" : _worstStart.ToString("0.0", CultureInfo.InvariantCulture))} dB";
        yield return $"DAMAGE-COVERAGE t {now:F1} levels within {Bands[1]:0} m: calls {_nearLevels}, at {ProbeAfter:0.00} s >= {AudibleDb:0} dB {_nearProbeAudible} ({(_nearLevels == 0 ? 100.0 : 100.0 * _nearProbeAudible / _nearLevels):0.0}%); with the {_nearUnstarted} calls that got no voice: {(_nearLevels + _nearUnstarted == 0 ? 100.0 : 100.0 * _nearProbeAudible / (_nearLevels + _nearUnstarted)):0.0}% (calls with no voice beyond {Bands[1]:0} m {_farUnstarted})";
        var r = Refused;
        yield return $"DAMAGE-COVERAGE t {now:F1} hit voices refused (limit or full pool): within {Bands[1]:0} m {r.Near} (at or above {AudibleDb:0} dB {r.NearAudible}; by a limit {_refusedNearByLimit}), beyond it {r.Far} (at or above {AudibleDb:0} dB {r.FarAudible})";
        if (_levelFails.Count > 0) yield return $"DAMAGE-COVERAGE t {now:F1} level misses by event: {string.Join(", ", _levelFails.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} x{kv.Value}"))}";
        yield return $"DAMAGE-COVERAGE t {now:F1} inferred melee: candidates {MeleeCandidates} confirmed {MeleeConfirmed} expired {MeleeExpired} marks with an enemy swinging within 4 m and no candidate {MeleeUnexplained}";
    }
}
