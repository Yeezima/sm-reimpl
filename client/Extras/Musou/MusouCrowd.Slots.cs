using System;
using System.Collections.Generic;
using Godot;
using SmNet.Extras.Musou;
using SmSim.Extras.Musou;

namespace SmClient;

/// <summary>
/// Warfront perf C5 (2026-11-30, identical output): the crowd's per-enemy bookkeeping in one slot per id (ids are 16-bit, so 65,536 slots) instead of the loop clocks' and gaits' dictionaries
/// and the seen and flinchable sets. A slot holds the looping clip's clock, the gait track and two frame stamps (seen, flinchable). The rule stays the old one: an id's clock and gait are dropped
/// in the first frame it is absent (here: a slot not stamped in the frame before its next sighting starts again from zero, which is what the old removal gave). <c>--old-crowd-frame</c>
/// restores the dictionaries and sets; <c>--crowd-frame-verify</c> runs both every frame and compares every item field bit for bit, the gait tracks, and every seen and flinchable answer.
/// </summary>
public partial class MusouCrowd
{
    /// <summary>Switch (warfront perf C5): <c>--old-crowd-frame</c>, the per-enemy dictionaries and sets of before (and the per-frame key copies). Read at each frame's start.</summary>
    public static bool OldCrowdFrame { get; set; } = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-crowd-frame") >= 0;
    /// <summary>Test aid (C5 proof): <c>--crowd-frame-verify</c>, both bookkeepings every frame, compared; a report line every 5 s.</summary>
    public static readonly bool FrameVerify = Array.IndexOf(OS.GetCmdlineUserArgs(), "--crowd-frame-verify") >= 0;

    struct Slot
    {
        public float Clock;
        public MusouGaitTrack Gait;
        public int Seen, Flinchable;
    }

    const int SlotCount = 65536;
    Slot[]? _slots;
    int _frameNo;
    bool _frameOld = true, _slotVerify;
    readonly List<int> _slotKeys = new();

    /// <summary>The ids seen this frame, as <c>_seen.Contains</c> reads them (MusouCrowd.Dizzy.cs too): the frame stamp, or the old set.</summary>
    sealed class SeenIds
    {
        readonly MusouCrowd _crowd;
        public readonly HashSet<int> Old = new();
        public SeenIds(MusouCrowd crowd) => _crowd = crowd;
        public bool Contains(int id) => _crowd.SeenNow(id);
    }

    long _vFrames, _vItems, _vItemsBad, _vSeen, _vSeenBad, _vGait, _vGaitBad, _vFlinchable, _vFlinchableBad;
    ulong _vPrinted;

    /// <summary>The frame's start: the mode for this frame, the frame stamp, and the old sets emptied when they are kept.</summary>
    void BeginSlots()
    {
        bool old = OldCrowdFrame;
        if (_frameNo > 0 && old != _frameOld) CarryState(old);   // a runtime flip: the members' clocks and gaits go on in the other bookkeeping
        _frameOld = old;
        _slotVerify = FrameVerify && !_frameOld;
        _frameNo++;
        if (!_frameOld) _slots ??= new Slot[SlotCount];
        if (_frameOld || _slotVerify) { _seen.Old.Clear(); _flinchableOld.Clear(); }
        if (_slotVerify) _vFrames++;
    }

    /// <summary>
    /// Review L1: <c>--old-crowd-frame</c> flipped at runtime (an A/B). Called before the frame's stamp moves on, so <c>_frameNo</c> is still the last frame's. To the old dictionaries: they are
    /// emptied and get the clock and gait of every id seen last frame, as the old end-of-frame removal would have left them. To the slots: every id seen last frame (the old set, still last frame's)
    /// gets last frame's stamp, its clock and its gait, so its next sighting goes on instead of starting again; the other slots are stale and start again, as before.
    /// </summary>
    void CarryState(bool toOld)
    {
        if (toOld)
        {
            _clocks.Clear(); _gait.Clear();
            if (_slots is not { } slots) return;
            for (int id = 0; id < SlotCount; id++)
                if (slots[id].Seen == _frameNo) { _clocks[id] = slots[id].Clock; _gait[id] = slots[id].Gait; }
            return;
        }
        _slots ??= new Slot[SlotCount];
        foreach (int id in _seen.Old)
        {
            ref var s = ref _slots[(ushort)id];
            s.Seen = _frameNo;
            s.Clock = _clocks.GetValueOrDefault(id);
            s.Gait = _gait.GetValueOrDefault(id);
        }
    }

    void MarkSeen(int id)
    {
        if (_frameOld || _slotVerify) _seen.Old.Add(id);
        if (_frameOld) return;
        ref var s = ref _slots![(ushort)id];
        if (s.Seen == _frameNo) return;
        if (s.Seen != _frameNo - 1) { s.Clock = 0f; s.Gait = default; }   // absent last frame: the old removal dropped both
        s.Seen = _frameNo;
    }

    bool SeenNow(int id)
    {
        if (_frameOld) return _seen.Old.Contains(id);
        bool now = (uint)id < SlotCount && _slots![id].Seen == _frameNo;
        if (_slotVerify) { _vSeen++; if (now != _seen.Old.Contains(id)) _vSeenBad++; }
        return now;
    }

    void MarkFlinchable(int id)
    {
        if (_frameOld || _slotVerify) _flinchableOld.Add(id);
        if (!_frameOld) _slots![(ushort)id].Flinchable = _frameNo;
    }

    /// <summary>Drawn in the last frame (or so far in this one) and flinching (<see cref="MusouOrkFlinchRules.Flinches"/>): read by <see cref="Recoil"/> between frames.</summary>
    bool FlinchableNow(int id)
    {
        if (_frameOld) return _flinchableOld.Contains(id);
        bool now = _slots is { } slots && (uint)id < SlotCount && slots[id].Flinchable == _frameNo;
        if (_slotVerify) { _vFlinchable++; if (now != _flinchableOld.Contains(id)) _vFlinchableBad++; }
        return now;
    }

    /// <summary>A member's clip and clip time after its gait and loop clock (the old dictionaries, or its slot; both and compared under the verify mode).</summary>
    (int Clip, float Time) ClockOf(in MusouShown e, Vector3 p, int clip, float delta, out int oldClip, out float oldTime)
    {
        oldClip = clip; oldTime = 0f;
        if (_frameOld || _slotVerify)
        {
            float rate = 1f, time;
            int c = clip;
            if (c == MusouLooks.Run && !OldGait) { _gait.TryGetValue(e.Id, out var track); (c, rate) = GaitOf(ref track, e, p, delta); _gait[e.Id] = track; }
            if (MusouLooks.Loops(c)) { _clocks.TryGetValue(e.Id, out time); time += delta * rate; _clocks[e.Id] = time; }
            else time = e.State == MusouEnemyState.Knocked ? KnockedTime(e, c) : e.StateSeconds;
            oldClip = c; oldTime = time;
            if (_frameOld) return (c, time);
        }
        ref var s = ref _slots![e.Id];
        float r = 1f, t;
        int n = clip;
        if (n == MusouLooks.Run && !OldGait)
        {
            (n, r) = GaitOf(ref s.Gait, e, p, delta);
            if (_slotVerify) { _vGait++; if (!_gait.TryGetValue(e.Id, out var old) || !SameGait(old, s.Gait)) _vGaitBad++; }
        }
        if (MusouLooks.Loops(n)) { float time = s.Clock; time += delta * r; s.Clock = time; t = time; }
        else t = e.State == MusouEnemyState.Knocked ? KnockedTime(e, n) : e.StateSeconds;
        return (n, t);
    }

    static bool SameGait(in MusouGaitTrack a, in MusouGaitTrack b) =>
        BitConverter.SingleToInt32Bits(a.Last.X) == BitConverter.SingleToInt32Bits(b.Last.X) && BitConverter.SingleToInt32Bits(a.Last.Y) == BitConverter.SingleToInt32Bits(b.Last.Y)
        && BitConverter.SingleToInt32Bits(a.Speed) == BitConverter.SingleToInt32Bits(b.Speed) && a.Running == b.Running && a.Seen == b.Seen && a.Sprinting == b.Sprinting;

    void VerifyItem(in Item now, in Item old)
    {
        _vItems++;
        if (!SameItem(now, old)) _vItemsBad++;
    }

    /// <summary>The frame's end: the old dictionaries drop the ids not seen (only where they are kept), and the verify line.</summary>
    void EndSlots()
    {
        if (_frameOld || _slotVerify)
        {
            _gone.Clear();
            foreach (var id in _clocks.Keys) if (!_seen.Old.Contains(id)) _gone.Add(id);
            foreach (var id in _gone) _clocks.Remove(id);
            _gone.Clear();
            foreach (var id in _gait.Keys) if (!_seen.Old.Contains(id)) _gone.Add(id);
            foreach (var id in _gone) _gait.Remove(id);
        }
        if (!_slotVerify) return;
        ulong now = Time.GetTicksMsec();
        if (now - _vPrinted < 5000) return;
        _vPrinted = now;
        GD.Print($"crowd frame verify: frames {_vFrames}, items {_vItems} (mismatched {_vItemsBad}), seen answers {_vSeen} (mismatched {_vSeenBad}), gait tracks {_vGait} (mismatched {_vGaitBad}), flinchable answers {_vFlinchable} (mismatched {_vFlinchableBad})");
    }

    /// <summary>The keys of a dictionary, copied into one reused list (the old path: a new list a frame).</summary>
    List<int> KeysOf<T>(Dictionary<int, T> d)
    {
        if (_frameOld) return new List<int>(d.Keys);
        _slotKeys.Clear();
        foreach (var id in d.Keys) _slotKeys.Add(id);
        return _slotKeys;
    }
}
