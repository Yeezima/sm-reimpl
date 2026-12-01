using System.Numerics;
using System.Runtime.InteropServices;
using SmFormats.Fx;

namespace SmContent;

/// <summary>
/// perf-fx-sound E3 (2026-11-30, identical output; engine-free, tested): the effect player's curve reads over a span of the keys instead of through <see cref="IReadOnlyList{T}"/>.
/// The arithmetic is <see cref="FxCurve.Evaluate"/>'s and <see cref="FxColourCurve.Evaluate"/>'s, operation for operation, so every result has the same bits (FxEvalTests).
/// The records are not changed: a cached key array on them would change their equality. A key list of any other type than an array or a <see cref="List{T}"/> falls back to the record's own method.
/// </summary>
public static class FxEval
{
    /// <summary>The curve's keys as a span when they are an array or a list; false for any other list type.</summary>
    static bool Span<T>(IReadOnlyList<T> keys, out ReadOnlySpan<T> span)
    {
        switch (keys)
        {
            case T[] a: span = a; return true;
            case List<T> l: span = CollectionsMarshal.AsSpan(l); return true;
            default: span = default; return false;
        }
    }

    /// <summary><see cref="FxCurve.Evaluate"/> over a span of keys (0 for none).</summary>
    public static float Evaluate(ReadOnlySpan<FxKey> keys, float t)
    {
        if (keys.Length == 0) return 0f;
        if (!(t > keys[0].Time)) return keys[0].Value;
        for (int i = 1; i < keys.Length; i++)
        {
            var (a, b) = (keys[i - 1], keys[i]);
            if (t > b.Time) continue;
            float span = b.Time - a.Time;
            return span > 0f ? a.Value + (b.Value - a.Value) * ((t - a.Time) / span) : b.Value;
        }
        return keys[^1].Value;
    }

    /// <summary><see cref="FxCurve.Evaluate"/> of <paramref name="c"/>, the same bits.</summary>
    public static float Evaluate(FxCurve c, float t) => Span(c.Keys, out var keys) ? Evaluate(keys, t) : c.Evaluate(t);

    /// <summary>The effect player's read of a curve: <paramref name="fallback"/> when it has no keys, else its value at <paramref name="t"/>.</summary>
    public static float At(FxCurve c, float t, float fallback)
    {
        if (!Span(c.Keys, out var keys)) return c.IsEmpty ? fallback : c.Evaluate(t);
        return keys.Length == 0 ? fallback : Evaluate(keys, t);
    }

    /// <summary><see cref="FxColourCurve.Evaluate"/> over a span of keys (opaque white for none).</summary>
    public static Vector4 Evaluate(ReadOnlySpan<FxColourKey> keys, float t)
    {
        if (keys.Length == 0) return Vector4.One;
        if (!(t > keys[0].Time)) return keys[0].Colour.ToVector();
        for (int i = 1; i < keys.Length; i++)
        {
            var (a, b) = (keys[i - 1], keys[i]);
            if (t > b.Time) continue;
            float span = b.Time - a.Time;
            return span > 0f ? Vector4.Lerp(a.Colour.ToVector(), b.Colour.ToVector(), (t - a.Time) / span) : b.Colour.ToVector();
        }
        return keys[^1].Colour.ToVector();
    }

    /// <summary><see cref="FxColourCurve.Evaluate"/> of <paramref name="c"/>, the same bits.</summary>
    public static Vector4 Evaluate(FxColourCurve c, float t) => Span(c.Keys, out var keys) ? Evaluate(keys, t) : c.Evaluate(t);
}

/// <summary>
/// perf-fx-sound E3 (engine-free, tested): an effect's streamer history (time, place), oldest first, as the list it replaces reads (<see cref="Count"/>, an indexer from the oldest),
/// with an O(1) <see cref="RemoveFirst"/> (a ring) instead of <see cref="List{T}.RemoveAt"/>(0), which moved up to 960 samples a frame. <see cref="ShiftOnRemove"/> keeps the old cost
/// (every removal moves the rest down, as the list did), for the before / after timing; the contents read the same either way.
/// </summary>
public sealed class FxHistory<T>
{
    T[] _items = new T[16];
    int _head, _count;

    /// <summary>True: every <see cref="RemoveFirst"/> moves the remaining items down one place (the old list's cost; <c>--old-fx-eval</c>).</summary>
    public bool ShiftOnRemove { get; init; }

    public int Count => _count;

    public T this[int index]
    {
        get
        {
            if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index));
            int i = _head + index;
            return _items[i >= _items.Length ? i - _items.Length : i];
        }
    }

    public void Add(T item)
    {
        if (_count == _items.Length) Grow();
        int i = _head + _count;
        _items[i >= _items.Length ? i - _items.Length : i] = item;
        _count++;
    }

    public void RemoveFirst()
    {
        if (_count == 0) throw new InvalidOperationException("empty");
        if (ShiftOnRemove)
        {
            // The old cost: the rest moved down one place (the items stay contiguous from the head).
            Normalise();
            Array.Copy(_items, 1, _items, 0, _count - 1);
            _items[_count - 1] = default!;
            _count--;
            return;
        }
        _items[_head] = default!;
        _head = _head + 1 == _items.Length ? 0 : _head + 1;
        _count--;
    }

    void Grow()
    {
        var bigger = new T[_items.Length * 2];
        for (int k = 0; k < _count; k++) bigger[k] = this[k];
        _items = bigger;
        _head = 0;
    }

    /// <summary>Moves the items to start at index 0 of the store (only when they wrap or start later).</summary>
    void Normalise()
    {
        if (_head == 0) return;
        var copy = new T[_items.Length];
        for (int k = 0; k < _count; k++) copy[k] = this[k];
        _items = copy;
        _head = 0;
    }
}
