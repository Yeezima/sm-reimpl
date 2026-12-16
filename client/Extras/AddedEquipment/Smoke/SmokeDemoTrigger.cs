using SmSim;

namespace SmClient;

/// <summary>One stationary smoke demo cue. Only accepted own records can confirm the actor and the supply.</summary>
internal sealed class SmokeDemoTrigger(int playerId, int playerClass)
{
    internal static bool Requested(bool continuous, bool numericSpecified) => continuous && !numericSpecified;

    PlayerState? _actor;
    bool _holding;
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
            (_holding && (!playing || (_actor is { } held && (record.Position != held.Position || record.Slot != held.Slot)))))
        {
            Stop();
            return;
        }
        _actor = record;
    }

    internal bool Sample(bool cue, bool playing)
    {
        if (Stopped) return false;
        if ((cue && !_holding && _actor is not { Throwing: false, GrenadeHeld: false, GrenadeCooldown: <= 0f }) ||
            ((cue || _holding) && !playing))
        {
            Stop();
            return false;
        }
        _holding |= cue;
        return _holding;
    }

    internal void CheckSample(bool demoSample, bool stillHeld)
    {
        if (!demoSample || (_holding && !stillHeld)) Stop();
    }

    internal void Stop()
    {
        Stopped = true;
        _holding = false;
    }
}
