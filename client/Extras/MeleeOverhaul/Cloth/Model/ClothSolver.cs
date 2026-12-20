using System;
using System.Numerics;

namespace SmClient.Extras.MeleeOverhaul.Cloth;

/// <summary>
/// Melee overhaul M3 (engine-free): the cloth whip's particle step, a position-based (Verlet) solve in world space, so the cloth lags the body's own velocity and
/// acceleration on every move, strike, roll and jump-pack burst. Each step: integrate (drag, gravity, the <see cref="ClothTuningRow.Lag"/> whip), pull every free
/// particle back toward its place in the animated pose (<see cref="ClothTuningRow.Pull"/>, looser toward the tip), solve the standard links (both ways, <see cref="ClothTuningRow.Iterations"/> passes) and the
/// stretch links (never longer than rest, one pass), leash each particle to its place, and push it out of the capsules (once per step: frame time). Fixed particles sit on their place. Allocation-free per step.
/// </summary>
public sealed class ClothSolver
{
    readonly ClothRig _rig;
    readonly ClothTuningRow _tuning;
    readonly Vector3[] _position, _previous, _lastTarget;
    readonly float[] _pullShare, _leash;
    bool _started;

    public ClothSolver(ClothRig rig, ClothTuningRow tuning)
    {
        _rig = rig; _tuning = tuning;
        int n = rig.Rest.Length;
        _position = new Vector3[n]; _previous = new Vector3[n]; _lastTarget = new Vector3[n];
        _pullShare = new float[n]; _leash = new float[n];
        int deepest = Math.Max(1, rig.MaxDepth);
        for (int i = 0; i < n; i++)
        {
            _pullShare[i] = 1f - tuning.TipLoose * rig.Depth[i] / deepest;
            _leash[i] = tuning.Leash * Math.Max(1, rig.Depth[i]);
        }
    }

    /// <summary>The particles' current world positions (index = particle).</summary>
    public ReadOnlySpan<Vector3> Positions => _position;
    public bool Started => _started;

    /// <summary>Forgets the state: the next <see cref="Step"/> starts the cloth at rest on its targets.</summary>
    public void Restart() => _started = false;

    /// <summary>Puts every particle on its target, at rest (the next step starts from there).</summary>
    public void Reset(ReadOnlySpan<Vector3> targets)
    {
        targets.CopyTo(_position); targets.CopyTo(_previous); targets.CopyTo(_lastTarget);
        _started = true;
    }

    /// <summary>
    /// One step of <paramref name="dt"/> seconds. <paramref name="targets"/>: every particle's world position in the animated pose (the cloth held rigid on its bones);
    /// <paramref name="capsules"/>: world segments and radii (A, B, radius); <paramref name="gravity"/>: world acceleration (m/s²).
    /// </summary>
    public void Step(float dt, ReadOnlySpan<Vector3> targets, ReadOnlySpan<(Vector3 A, Vector3 B, float Radius)> capsules, Vector3 gravity)
    {
        int n = _position.Length;
        if (!_started) { Reset(targets); return; }
        if (!(dt > 0f)) return;
        for (int i = 0; i < n; i++)
            if (Vector3.DistanceSquared(targets[i], _lastTarget[i]) > ClothTuning.TeleportDistance * ClothTuning.TeleportDistance) { Reset(targets); return; }

        float keep = MathF.Exp(-_tuning.Drag * dt);
        float pull = 1f - MathF.Exp(-_tuning.Pull * dt);
        var g = gravity * (_tuning.Gravity * dt * dt);
        float ride = 1f - _tuning.Lag;   // share of the hang point's own movement a free particle takes at once (negative: thrown back, the whip)
        for (int i = 0; i < n; i++)
        {
            if (_rig.Fixed[i]) { _position[i] = _previous[i] = targets[i]; continue; }
            var moved = targets[i] - _lastTarget[i];
            var velocity = (_position[i] - _previous[i]) * keep;
            _previous[i] = _position[i] + moved * ride;
            var x = _position[i] + moved * ride + velocity + g;
            _position[i] = x + (targets[i] - x) * (pull * _pullShare[i]);
        }
        for (int i = 0; i < n; i++) _lastTarget[i] = targets[i];

        for (int it = 0; it < _tuning.Iterations; it++)
            foreach (var (a, b, rest) in _rig.Links) Solve(a, b, rest, false);
        foreach (var (a, b, rest) in _rig.Stretch) Solve(a, b, rest, true);
        for (int i = 0; i < n; i++)
        {
            if (_rig.Fixed[i]) continue;
            var before = _position[i];
            var off = before - targets[i];
            float len = off.Length();
            if (len > _leash[i]) _position[i] = targets[i] + off * (_leash[i] / len);
            foreach (var c in capsules) _position[i] = PushOut(_position[i], c.A, c.B, c.Radius);
            _previous[i] += _position[i] - before;   // a correction is no velocity
            if (!float.IsFinite(_position[i].X + _position[i].Y + _position[i].Z)) { Reset(targets); return; }
        }
    }

    void Solve(int a, int b, float rest, bool stretchOnly)
    {
        bool fa = _rig.Fixed[a], fb = _rig.Fixed[b];
        if (fa && fb) return;
        var d = _position[b] - _position[a];
        float len = d.Length();
        if (len < 1e-6f || (stretchOnly && len <= rest)) return;
        var corr = d * ((len - rest) / len);
        if (fa) _position[b] -= corr;
        else if (fb) _position[a] += corr;
        else { _position[a] += corr * 0.5f; _position[b] -= corr * 0.5f; }
    }

    /// <summary>The point moved out of the capsule (segment <paramref name="a"/>-<paramref name="b"/>, <paramref name="radius"/>) along the shortest way, or unchanged outside.</summary>
    public static Vector3 PushOut(Vector3 p, Vector3 a, Vector3 b, float radius)
    {
        var ab = b - a;
        float len2 = ab.LengthSquared();
        float t = len2 > 1e-12f ? Math.Clamp(Vector3.Dot(p - a, ab) / len2, 0f, 1f) : 0f;
        var nearest = a + ab * t;
        var off = p - nearest;
        float d2 = off.LengthSquared();
        if (d2 >= radius * radius) return p;
        if (d2 < 1e-12f)
        {
            // On the axis: out along a direction square to it.
            var side = Vector3.Cross(len2 > 1e-12f ? ab : Vector3.UnitZ, Vector3.UnitX);
            if (side.LengthSquared() < 1e-12f) side = Vector3.Cross(ab, Vector3.UnitY);
            return nearest + Vector3.Normalize(side) * radius;
        }
        return nearest + off * (radius / MathF.Sqrt(d2));
    }
}
