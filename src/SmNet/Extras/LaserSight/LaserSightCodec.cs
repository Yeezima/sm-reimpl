using System.Buffers.Binary;
using System.Numerics;
using SmSim.Extras.LaserSight;

namespace SmNet.Extras.LaserSight;

/// <summary>One holder's laser on the wire: the player, where his laser ends relative to his position (game space, metres) and what it lies on.</summary>
public readonly record struct LaserSightWireEnd(int PlayerId, Vector3 Offset, LaserEndKind Kind);

/// <summary>
/// The lascannon laser sight on the wire (docs/added-content.md section 22; ours): its own section of the extras envelope (<see cref="Tag"/>), sent by a server whose match shows the laser sight
/// (<see cref="LaserSightRules.On"/>) on every tick a recipient has a visible holder, followed by <see cref="TrailTicks"/> empty lists when the last one disappears.
/// Payload <c>[u8 n]{[u16 player][i16 x][i16 y][i16 z][u8 kind]}</c>, little-endian; the end relative to the holder's position in 1/32 m (the shot view's quantisation,
/// within ±1024 m). No change to <c>Protocol.Version</c> or <c>ContentExtras.WireVersion</c>: a new envelope tag that an older client skips (as Warfront's and the executions' tags).
/// </summary>
public static class LaserSightCodec
{
    /// <summary>The envelope tag (the next free after Warfront's vox, 52).</summary>
    public const byte Tag = 53;
    public const int RecordBytes = 9;
    /// <summary>Most holders in one section (the most players a match admits).</summary>
    public const int MaxHolders = 32;
    /// <summary>Quantisation steps per metre.</summary>
    public const float Scale = 32f;
    /// <summary>Ticks the empty section is still sent after the last holder (ours).</summary>
    public const int TrailTicks = 3;

    /// <summary>Whether <paramref name="offset"/> fits the encoding (every component within ±1023.9 m and finite).</summary>
    public static bool Fits(Vector3 offset) => Fit(offset.X) && Fit(offset.Y) && Fit(offset.Z);
    static bool Fit(float v) => float.IsFinite(v) && MathF.Abs(v * Scale) <= short.MaxValue - 1;

    static short Q(float v) => (short)Math.Clamp(MathF.Round(v * Scale), short.MinValue + 1, short.MaxValue - 1);

    /// <summary>The section's payload; ends that do not fit (<see cref="Fits"/>), an id outside 0 to 65535 or an unknown kind are left out, and at most <see cref="MaxHolders"/> are written.</summary>
    public static byte[] Write(IReadOnlyList<LaserSightWireEnd> ends)
    {
        var kept = new List<LaserSightWireEnd>(Math.Min(ends.Count, MaxHolders));
        foreach (var e in ends)
        {
            if (kept.Count >= MaxHolders) break;
            if (e.PlayerId is < 0 or > ushort.MaxValue || !Fits(e.Offset) || e.Kind > LaserEndKind.Body) continue;
            kept.Add(e);
        }
        var bytes = new byte[1 + kept.Count * RecordBytes];
        bytes[0] = (byte)kept.Count;
        for (int i = 0; i < kept.Count; i++)
        {
            var e = kept[i];
            var span = bytes.AsSpan(1 + i * RecordBytes, RecordBytes);
            BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)e.PlayerId);
            BinaryPrimitives.WriteInt16LittleEndian(span[2..], Q(e.Offset.X));
            BinaryPrimitives.WriteInt16LittleEndian(span[4..], Q(e.Offset.Y));
            BinaryPrimitives.WriteInt16LittleEndian(span[6..], Q(e.Offset.Z));
            span[8] = (byte)e.Kind;
        }
        return bytes;
    }

    /// <summary>The ends of a payload; null for a malformed one (empty, a count over <see cref="MaxHolders"/>, a length that does not match, an unknown kind).</summary>
    public static LaserSightWireEnd[]? Read(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 1) return null;
        int n = payload[0];
        if (n > MaxHolders || payload.Length != 1 + n * RecordBytes) return null;
        var ends = new LaserSightWireEnd[n];
        for (int i = 0; i < n; i++)
        {
            var span = payload.Slice(1 + i * RecordBytes, RecordBytes);
            var kind = (LaserEndKind)span[8];
            if (kind > LaserEndKind.Body) return null;
            var offset = new Vector3(BinaryPrimitives.ReadInt16LittleEndian(span[2..]), BinaryPrimitives.ReadInt16LittleEndian(span[4..]), BinaryPrimitives.ReadInt16LittleEndian(span[6..])) / Scale;
            ends[i] = new LaserSightWireEnd(BinaryPrimitives.ReadUInt16LittleEndian(span), offset, kind);
        }
        return ends;
    }
}

/// <summary>
/// The client's buffer of the replicated lasers (engine-free; tested): the sections by server tick, and each holder's end offset at a render tick, interpolated between the two sections around it
/// as the other players are (the remote-interpolation timeline). A holder missing from the section at or before the render tick is not drawn; nothing is drawn
/// <see cref="LaserSightRules.StaleTicks"/> ticks after the newest section.
/// </summary>
public sealed class LaserSightTimeline
{
    readonly List<(uint Tick, LaserSightWireEnd[] Ends)> _sections = new();
    const int Keep = 32;
    readonly HashSet<int> _visiblePlayers = new();
    uint _visibilityFloor;

    public uint SnapshotTick { get; private set; }
    public bool PlayerVisible(int player) => SnapshotTick == 0 || _visiblePlayers.Contains(player);

    /// <summary>Sections taken.</summary>
    public int Sections { get; private set; }
    /// <summary>A section this many ticks older than the newest held means the server restarted its clock: the held sections are dropped (as <c>TfwClientState.RestartTicks</c>; review F6).</summary>
    public const uint RestartTicks = 300;
    /// <summary>Clock restarts seen.</summary>
    public int Restarts { get; private set; }

    /// <summary>Notes a section of server tick <paramref name="tick"/> (out-of-order ones are put in place; a repeat of a tick replaces it).</summary>
    public void Add(uint tick, LaserSightWireEnd[] ends)
    {
        Sections++;
        if (tick < _visibilityFloor) return;
        if (_sections.Count > 0 && _sections[^1].Tick > RestartTicks && tick + RestartTicks < _sections[^1].Tick) { _sections.Clear(); Restarts++; }
        int i = _sections.Count;
        while (i > 0 && _sections[i - 1].Tick > tick) i--;
        if (i > 0 && _sections[i - 1].Tick == tick) { _sections[i - 1] = (tick, ends); return; }
        _sections.Insert(i, (tick, ends));
        while (_sections.Count > Keep) _sections.RemoveAt(0);
    }

    public void Clear()
    {
        _sections.Clear();
        _visiblePlayers.Clear();
        SnapshotTick = _visibilityFloor = 0;
    }

    /// <summary>Use the newest Classic snapshot for visibility. Older endpoints can involve a player who has just become absent, either as holder or as target.</summary>
    public void ObservePlayers(uint tick, IReadOnlyCollection<int> visiblePlayers)
    {
        if (tick <= SnapshotTick) return;
        foreach (int id in _visiblePlayers)
        {
            if (visiblePlayers.Contains(id)) continue;
            _visibilityFloor = tick;
            int keep = 0;
            while (keep < _sections.Count && _sections[keep].Tick < tick) keep++;
            _sections.RemoveRange(0, keep);
            break;
        }
        SnapshotTick = tick;
        _visiblePlayers.Clear();
        _visiblePlayers.UnionWith(visiblePlayers);
    }

    /// <summary>The newest section's tick, or null.</summary>
    public uint? Newest => _sections.Count == 0 ? null : _sections[^1].Tick;

    /// <summary>
    /// Every holder's end at <paramref name="renderTick"/> (fractional server ticks) into <paramref name="into"/>: the offset interpolated between the section at or before it and the one after
    /// (when the holder is in both), the kind of the nearer one. Before the first section: the first one's.
    /// </summary>
    public void At(double renderTick, List<LaserSightWireEnd> into)
    {
        into.Clear();
        if (_sections.Count == 0 || !double.IsFinite(renderTick)) return;
        if (renderTick - _sections[^1].Tick > LaserSightRules.StaleTicks) return;
        int a = -1;
        for (int i = _sections.Count - 1; i >= 0; i--) if (_sections[i].Tick <= renderTick) { a = i; break; }
        int first = Math.Max(0, a);
        var from = _sections[first];
        var to = a >= 0 && a + 1 < _sections.Count ? _sections[a + 1] : from;
        float f = from.Tick == to.Tick ? 0f : (float)Math.Clamp((renderTick - from.Tick) / (to.Tick - from.Tick), 0.0, 1.0);
        foreach (var e in from.Ends)
        {
            if (SnapshotTick != 0 && !StillVisible(first, e.PlayerId)) continue;
            if (from.Tick == to.Tick) { into.Add(e); continue; }
            LaserSightWireEnd? next = null;
            foreach (var n in to.Ends) if (n.PlayerId == e.PlayerId) { next = n; break; }
            if (next is not { } b) { into.Add(e); continue; }
            into.Add(new LaserSightWireEnd(e.PlayerId, Vector3.Lerp(e.Offset, b.Offset, f), f < 0.5f ? e.Kind : b.Kind));
        }
    }

    bool StillVisible(int first, int player)
    {
        if (!PlayerVisible(player)) return false;
        for (int i = first + 1; i < _sections.Count; i++)
        {
            var ends = _sections[i].Ends;
            int j = 0;
            while (j < ends.Length && ends[j].PlayerId != player) j++;
            if (j == ends.Length) return false;
        }
        return true;
    }
}
