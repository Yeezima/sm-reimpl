using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace SmClient;

/// <summary>
/// perf-variants-1130, variant 1 (HUD redraw only when needed; engine-free, so the tests link it): one recorded stream of the HUD's draw commands. Every draw call the HUD makes
/// while recording writes its operation code and every argument here: numbers as their exact bits (<see cref="F"/>: a float compares by its bit pattern, so -0 and 0 differ and a
/// NaN equals only the same NaN), resources and text in <see cref="Ref"/> (a string compares by value, anything else by reference). Two lists that are <see cref="SameAs"/> each
/// other hold the same calls with the same arguments in the same order, so drawing either gives the same pixels; a list can be <see cref="Poison"/>ed when it holds a call whose
/// state cannot be read back (it then never equals anything and always redraws). <see cref="Reader"/> reads a list back in order for the replay.
/// </summary>
public sealed class HudDrawList
{
    readonly List<int> _words = new();
    readonly List<object?> _refs = new();

    /// <summary>Operations recorded since the last <see cref="Clear"/>.</summary>
    public int Ops { get; private set; }
    /// <summary>Numeric words (operation codes and arguments) recorded.</summary>
    public int Words => _words.Count;
    /// <summary>References (resources, text) recorded.</summary>
    public int Refs => _refs.Count;
    /// <summary>True when the list holds a call whose drawing state could not be recorded: it never compares equal (the HUD redraws it every frame, as before).</summary>
    public bool Poisoned { get; private set; }

    public void Clear() { _words.Clear(); _refs.Clear(); Ops = 0; Poisoned = false; }

    /// <summary>Starts an operation (its code; the arguments follow).</summary>
    public void Op(int code) { _words.Add(code); Ops++; }
    public void F(float v) => _words.Add(BitConverter.SingleToInt32Bits(v));
    public void I(int v) => _words.Add(v);
    public void B(bool v) => _words.Add(v ? 1 : 0);
    public void Ref(object? o) => _refs.Add(o);
    /// <summary>Marks the list as never equal to another (a call whose state is not recorded).</summary>
    public void Poison() => Poisoned = true;

    /// <summary>Whether <paramref name="other"/> holds the same calls with the same arguments (never for a poisoned list).</summary>
    public bool SameAs(HudDrawList other)
    {
        if (Poisoned || other.Poisoned || Ops != other.Ops || _words.Count != other._words.Count || _refs.Count != other._refs.Count) return false;
        if (!CollectionsMarshal.AsSpan(_words).SequenceEqual(CollectionsMarshal.AsSpan(other._words))) return false;
        for (int i = 0; i < _refs.Count; i++)
        {
            object? a = _refs[i], b = other._refs[i];
            if (a is string sa ? !(b is string sb && string.Equals(sa, sb, StringComparison.Ordinal)) : !ReferenceEquals(a, b)) return false;
        }
        return true;
    }

    public Reader Read() => new(this);

    /// <summary>Reads a list back in the order it was written (the replay); reading past the end throws.</summary>
    public struct Reader(HudDrawList list)
    {
        int _w, _r;
        public readonly bool More => _w < list._words.Count;
        public int Op() => list._words[_w++];
        public float F() => BitConverter.Int32BitsToSingle(list._words[_w++]);
        public int I() => list._words[_w++];
        public bool B() => list._words[_w++] != 0;
        public T? Ref<T>() where T : class => (T?)list._refs[_r++];
    }
}

/// <summary>
/// perf-variants-1130 (engine-free): the HUD's recorded streams cut into <see cref="Count"/> segments in drawing order, each shown by its own canvas item. Per frame the HUD records
/// every segment (<see cref="BeginFrame"/>, then into <see cref="Recording"/>); <see cref="Commit"/> compares each with what its item shows now and swaps the changed ones in, so only
/// a segment whose calls changed is drawn again. A segment that was never shown counts as changed.
/// </summary>
public sealed class HudSegmentLists
{
    readonly HudDrawList[] _recording, _shown;
    readonly bool[] _everShown;
    readonly long[] _redraws;

    public HudSegmentLists(int count)
    {
        if (count < 1 || count > 30) throw new ArgumentOutOfRangeException(nameof(count));
        _recording = new HudDrawList[count]; _shown = new HudDrawList[count];
        for (int i = 0; i < count; i++) { _recording[i] = new HudDrawList(); _shown[i] = new HudDrawList(); }
        _everShown = new bool[count];
        _redraws = new long[count];
    }

    public int Count => _recording.Length;
    /// <summary>Frames committed so far.</summary>
    public long Frames { get; private set; }
    /// <summary>Frames in which segment <paramref name="i"/> was drawn again.</summary>
    public long Redraws(int i) => _redraws[i];

    public HudDrawList Recording(int i) => _recording[i];
    /// <summary>What segment <paramref name="i"/>'s canvas item shows (the replay reads it).</summary>
    public HudDrawList Shown(int i) => _shown[i];

    /// <summary>Empties every segment's recording for a new frame.</summary>
    public void BeginFrame() { foreach (var r in _recording) r.Clear(); }

    /// <summary>Swaps each changed segment's recording in as the shown one; bit <c>i</c> of the result is set when segment <c>i</c> changed (its item must be drawn again).</summary>
    public int Commit()
    {
        int changed = 0;
        for (int i = 0; i < _recording.Length; i++)
        {
            if (_everShown[i] && _recording[i].SameAs(_shown[i])) continue;
            (_recording[i], _shown[i]) = (_shown[i], _recording[i]);
            _everShown[i] = true;
            _redraws[i]++;
            changed |= 1 << i;
        }
        Frames++;
        return changed;
    }
}
