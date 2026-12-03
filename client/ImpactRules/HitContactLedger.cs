using System.Collections.Generic;

namespace SmClient.ImpactRules;

/// <summary>
/// hit-signatures treatment A (engine-free, tested): which contact effects were drawn lately, so the generic sparks of the same hit are held back (one contact effect per hit).
/// Review F5 (2026-12-02): keyed by victim, attacker and kind (melee or ranged), so a contact one attacker's bolter drew does not hold back another attacker's sparks or the same
/// attacker's melee sparks. A spark source that cannot name its attacker (an unpaired damage mark, <paramref name="attacker"/> at or under 0 in <see cref="Fresh"/>) matches any attacker's
/// contact of its kind on that victim (it may be that contact's own hit). The window is ours.
/// </summary>
public sealed class HitContactLedger
{
    /// <summary>A contact effect holds back the generic sparks of its victim, attacker and kind this long (s; ours, as before review F5).</summary>
    public const double Window = 0.6;

    readonly Dictionary<(int Victim, int Attacker, bool Melee), double> _at = new();
    readonly List<(int, int, bool)> _gone = new();

    /// <summary>A contact effect drawn on <paramref name="victim"/> by <paramref name="attacker"/>'s strike or shot, showing at <paramref name="at"/> (s).</summary>
    public void Drawn(int victim, int attacker, bool melee, double at)
    {
        if (victim <= 0) return;
        _at[(victim, attacker, melee)] = at;
        if (_at.Count <= 32) return;
        _gone.Clear();
        foreach (var kv in _at) if (at - kv.Value > 2.0) _gone.Add(kv.Key);
        foreach (var k in _gone) _at.Remove(k);
    }

    /// <summary>Whether a contact effect of this victim, attacker and kind was drawn within <see cref="Window"/> before <paramref name="now"/> (the generic sparks are then not drawn).</summary>
    public bool Fresh(int victim, int attacker, bool melee, double now)
    {
        if (victim <= 0) return false;
        if (attacker > 0) return _at.TryGetValue((victim, attacker, melee), out double at) && now - at < Window;
        foreach (var kv in _at)
            if (kv.Key.Victim == victim && kv.Key.Melee == melee && now - kv.Value < Window) return true;
        return false;
    }

    public int Count => _at.Count;
}
