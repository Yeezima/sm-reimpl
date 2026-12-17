using System;
using System.Numerics;
using SmSim;

namespace SmClient;

/// <summary>One stationary smoke demo cue. Only accepted own records can confirm the actor and the supply.</summary>
internal sealed class SmokeDemoTrigger(int playerId, int playerClass)
{
    // The capsule contact skin in CollisionWorld, used here only by the stationary QA cue.
    const float GroundContactSkin = 1e-4f;

    internal static bool Requested(bool continuous, bool numericSpecified) => continuous && !numericSpecified;

    /// <summary>The demo press's hold in input ticks: <paramref name="fallback"/> without the switch (release-aids-61), a given value clamped to 1-6, a missing or malformed value one tick (as before).</summary>
    internal static int HoldTicks(bool specified, string? value, int fallback) =>
        !specified ? fallback
        : int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int ticks) ? Math.Clamp(ticks, 1, 6) : 1;

    PlayerState? _actor;
    PlayerState? _cueActor;
    internal bool Stopped { get; private set; }

    internal void Observe(PlayerState record, bool hasSmoke, bool playing)
    {
        if (Stopped) return;
        if (record.PlayerId != playerId || record.Class != playerClass || record.Team != Team.SpaceMarines)
        {
            Stop();
            return;
        }
        // The very first own record can precede spawn. Once a live actor is seen, a dead record ends this cue.
        if (!record.Alive && _actor is null) return;
        if (!record.Alive || !hasSmoke || record.Grenades != 1 ||
            (_actor is { } actor && record.Equipment != actor.Equipment) ||
            (_cueActor is { } held && (!playing || record.Slot != held.Slot || !StationaryAt(record, held.Position))))
        {
            Stop();
            return;
        }
        _actor = record;
    }

    internal bool Sample(bool cue, bool playing)
    {
        if (Stopped) return false;
        if ((cue || _cueActor is not null) && !playing)
        {
            Stop();
            return false;
        }
        if (cue && _cueActor is null)
        {
            if (_actor is not { Throwing: false, GrenadeHeld: false, GrenadeCooldown: <= 0f } actor ||
                !StationaryAt(actor, actor.Position))
            {
                Stop();
                return false;
            }
            _cueActor = actor;   // Keep one reference through the hold so small changes cannot accumulate.
        }
        return _cueActor is not null;
    }

    static bool StationaryAt(PlayerState record, Vector3 anchor) =>
        record.Grounded && record.Velocity == Vector3.Zero &&
        float.IsFinite(record.Position.X) && float.IsFinite(record.Position.Y) &&
        record.Position.X == anchor.X && record.Position.Y == anchor.Y &&
        Math.Abs((double)record.Position.Z - anchor.Z) <= GroundContactSkin;

    internal void CheckSample(bool demoSample, bool stillHeld)
    {
        if (!demoSample || (_cueActor is not null && !stillHeld)) Stop();
    }

    internal void Stop()
    {
        Stopped = true;
        _cueActor = null;
    }
}
