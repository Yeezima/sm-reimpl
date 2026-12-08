using System.Buffers.Binary;
using System.Numerics;
using SmSim;

namespace SmNet;

/// <summary>
/// Protocol 94 (claude/drop-pod-limit-1125, Phase B T2b; the number at the series-37 integration): room for Warfront's drop pod Marines, which are World players besides the humans and their retainers (owner 2026-11-24:
/// "Drop pod marines don't count towards the limit"). A snapshot carries at most <see cref="Protocol.MaxPlayers"/> (32) records: the slim and full ones as before, then, when the player count byte's bit 7
/// (<see cref="Protocol.LeanBlockFlag"/>) is set, a count byte and that many lean records of <see cref="Protocol.LeanRecordBytes"/> bytes (the server sends a Warfront run's AI Marines so,
/// <see cref="Snapshot.Lean"/>). A lean record is a slim one with its id in 16 bits, the position in 1/64 m (the projectiles' 24-bit form), the velocity in 1/64 m/s and the yaw and pitch in 16 bits; the
/// rest of the slim record follows byte for byte. The writer keeps every snapshot within <see cref="Protocol.SnapshotBudget"/> by leaving out the last records that do not fit (the recipient's own never),
/// and every scoreboard by leaving out its last rows. Shot records name their shooter by a 5-bit index (<see cref="ShotInfoByte"/>). A snapshot of at most 16 records with no lean block, and a shot of an
/// index under 16, are protocol 91's bytes.
/// </summary>
public static partial class Protocol
{
    /// <summary>Bit 7 of a snapshot's player count byte: a block of lean records follows the slim and full ones (protocol 94).</summary>
    public const int LeanBlockFlag = 0x80;
    /// <summary>Bytes of a lean player record (protocol 94): id u16, position 3 x i24, velocity 3 x i16, yaw i16, pitch i16, then the slim record's last 12 bytes.</summary>
    public const int LeanRecordBytes = 2 + 9 + 6 + 2 + 2 + 12;
    /// <summary>A lean record's velocity steps (1/64 m/s: +-512 m/s).</summary>
    public const float LeanVelocityScale = 64f;
    /// <summary>A lean record's yaw and pitch steps (radians per unit: +-pi in 16 bits).</summary>
    public const float LeanAngleScale = 32767f / MathF.PI;
    /// <summary>The surface field of a player-hit shot whose shooter's index is 16 or more (protocol 94; 15 for an index under 16, as before).</summary>
    const int HighIndexPlayerHitSurface = 14;

    /// <summary>
    /// The records a snapshot writes, in order: the slim and full ones (<paramref name="slim"/>, the recipient's own always among them), then the lean ones (<paramref name="lean"/>). The first
    /// <c>Players.Length - Lean</c> players are slim (or full), the last <see cref="Snapshot.Lean"/> lean. All of them when they fit the budget with every other block of the snapshot; otherwise the later
    /// slim ones and then the later lean ones are left out (the server orders them by priority, nearest first).
    /// </summary>
    static void SnapshotRecords(Snapshot s, Span<int> records, out int slim, out int lean)
    {
        var all = s.Players;
        int leanIn = Math.Clamp(s.Lean, 0, all.Length), slimIn = all.Length - leanIn;
        for (int k = slimIn; k < all.Length; k++)
        {
            int id = all[k].PlayerId;
            if (id is < 1 or > ushort.MaxValue || (s.Self != 0 && id == s.Self)) throw new ArgumentException("A lean record names a player 1..65535 that is not the recipient.");
        }
        if (leanIn == 0 && slimIn <= MaxMatchPlayers)
        {
            for (int k = 0; k < slimIn; k++) records[k] = k;
            slim = slimIn;
            lean = 0;
            return;
        }
        int room = SnapshotBudget - SnapshotOtherBytes(s);
        int self = -1;
        if (s.Self != 0)
            for (int k = 0; k < slimIn; k++)
                if (all[k].PlayerId == s.Self) { self = k; break; }
        int used = self >= 0 ? FullRecordBytes : 0;
        slim = 0;
        for (int k = 0; k < slimIn; k++)
        {
            if (k == self) { records[slim++] = k; continue; }
            if (slim + (self > k ? 1 : 0) >= MaxPlayers || used + SlimRecordBytes > room) continue;
            records[slim++] = k;
            used += SlimRecordBytes;
        }
        lean = used + 1 + LeanRecordBytes > room ? 0 : Math.Min(Math.Min(leanIn, (room - used - 1) / LeanRecordBytes), MaxPlayers - slim);
        for (int k = 0; k < lean; k++) records[slim + k] = slimIn + k;
    }

    /// <summary>The bytes of a snapshot besides its player records (and the lean block's count byte), with the shot records that always fit (<see cref="MinSnapshotShots"/>).</summary>
    static int SnapshotOtherBytes(Snapshot s) =>
        13 + 1 + Math.Min(s.Projectiles?.Length ?? 0, MaxSnapshotProjectiles) * 14 + 1
        + 9 + 1 + Math.Min(s.Kills?.Length ?? 0, MaxSnapshotKills) * KillEntryBytes + 1 + Math.Min(s.Points?.Length ?? 0, MaxSnapshotPoints) * 2
        + HitBlockBytes + 1 + Math.Min(s.Shots?.Length ?? 0, MinSnapshotShots) * ShotBytes;

    /// <summary>The bytes of a snapshot with these blocks and players (the measure of the budget; the writer leaves records out past <see cref="SnapshotBudget"/>).</summary>
    public static int SnapshotBytesOf(int projectiles, int kills, int points, int shots, int slimOthers, bool full, int lean) =>
        13 + 1 + projectiles * 14 + 1 + 9 + 1 + kills * KillEntryBytes + 1 + points * 2 + HitBlockBytes + 1 + shots * ShotBytes
        + slimOthers * SlimRecordBytes + (full ? FullRecordBytes : 0) + (lean > 0 ? 1 + lean * LeanRecordBytes : 0);

    /// <summary>Slim records shared by recipients of one snapshot fanout. Keep the source array immutable until that fanout finishes.</summary>
    public sealed class PreparedSnapshotPlayers
    {
        internal readonly PlayerState[] Source;
        internal readonly byte[] Slim;

        internal PreparedSnapshotPlayers(PlayerState[] players)
        {
            Source = players;
            Slim = new byte[checked(players.Length * SlimRecordBytes)];
            for (int k = 0; k < players.Length; k++)
                WriteSlimRecord(Slim.AsSpan(k * SlimRecordBytes, SlimRecordBytes), players[k], false);
        }
    }

    public static PreparedSnapshotPlayers PrepareSnapshotPlayers(PlayerState[] players) => new(players);

    // The full and lean player records end their public fields with the same 12 bytes as a slim record.
    const int PlayerFlagsOffset = SlimRecordBytes - 12;

    static int WeaponOf(in PlayerState p, WeaponSlot slot) => slot == WeaponSlot.Pistol ? p.Pistol : slot == WeaponSlot.Second ? p.Second : p.Primary;

    static void WriteSlimRecord(Span<byte> record, in PlayerState p, bool full)
    {
        BinaryPrimitives.WriteInt32LittleEndian(record, p.PlayerId);
        WriteVector(record[4..], p.Position);
        WriteVector(record[16..], p.Velocity);
        BinaryPrimitives.WriteSingleLittleEndian(record[28..], p.Yaw);
        BinaryPrimitives.WriteSingleLittleEndian(record[32..], p.Pitch);
        WritePlayerFlags(record[PlayerFlagsOffset..], p, full);
    }

    static void WriteVector(Span<byte> destination, Vector3 v)
    {
        BinaryPrimitives.WriteSingleLittleEndian(destination, v.X);
        BinaryPrimitives.WriteSingleLittleEndian(destination[4..], v.Y);
        BinaryPrimitives.WriteSingleLittleEndian(destination[8..], v.Z);
    }

    static void WritePlayerFlags(Span<byte> tail, in PlayerState p, bool full)
    {
        tail[0] = (byte)((p.Grounded ? 1 : 0) | (p.Alive ? 2 : 0) | (full ? 4 : 0) | (p.Charging ? 8 : 0) | (p.Throwing ? 16 : 0)
            | (JumpPack.Jumping(p.Jump) ? 32 : 0) | (JumpPack.Pounding(p.Jump) ? 64 : 0) | (p.Aiming ? 128 : 0));
        tail[1] = ClassAndTeam(p);
        tail[2] = Index(WeaponOf(p, p.Slot));
        tail[3] = Index(p.MeleeChoice);
        tail[4] = SlotByte(p);
        var (meleeByte, meleeTime) = MeleeField(p);
        tail[5] = meleeByte;
        BinaryPrimitives.WriteSingleLittleEndian(tail[6..], meleeTime);
        tail[10] = EvadeByte(p);
        tail[11] = (byte)((p.DamageCount & 7) | (p.DamageShield ? 8 : 0) | (p.DamageHealth ? 16 : 0) | (p.DamageFresh ? 32 : 0) | (p.HealthRegenWaived ? 64 : 0));
    }

    static void WriteLeanBlock(Writer w, PlayerState[] players, ReadOnlySpan<int> records)
    {
        w.U8((byte)records.Length);
        foreach (int source in records)
        {
            ref readonly var p = ref players[source];
            w.U16((ushort)p.PlayerId);
            w.I24(Fixed(p.Position.X)); w.I24(Fixed(p.Position.Y)); w.I24(Fixed(p.Position.Z));
            w.I16(LeanVelocity(p.Velocity.X)); w.I16(LeanVelocity(p.Velocity.Y)); w.I16(LeanVelocity(p.Velocity.Z));
            w.I16(LeanAngle(Wrapped(p.Yaw))); w.I16(LeanAngle(p.Pitch));
            WritePlayerFlags(w.Reserve(12), p, false);
        }
    }

    static int FindShooter(PlayerState[] players, ReadOnlySpan<int> records, int id)
    {
        for (int k = 0; k < records.Length; k++)
            if (players[records[k]].PlayerId == id) return k;
        return -1;
    }

    /// <summary>The lean block's count after the slim records: 0 without the flag, -1 (malformed) for an empty block or more than <see cref="MaxPlayers"/> records in all.</summary>
    static int ReadLeanCount(ref Reader r, int countByte, int slim)
    {
        if ((countByte & LeanBlockFlag) == 0) return 0;
        int m = r.U8();
        return m == 0 || slim + m > MaxPlayers ? -1 : m;
    }

    static void ReadLeanHead(ref Reader r, out int id, out Vector3 position, out Vector3 velocity, out float yaw, out float pitch)
    {
        id = r.U16();
        position = new Vector3(r.I24(), r.I24(), r.I24()) / PositionScale;
        velocity = new Vector3(r.I16(), r.I16(), r.I16()) / LeanVelocityScale;
        yaw = r.I16() / LeanAngleScale; pitch = r.I16() / LeanAngleScale;
    }

    static short LeanVelocity(float v) => float.IsNaN(v) ? (short)0 : (short)Math.Clamp(MathF.Round(v * LeanVelocityScale), -short.MaxValue, short.MaxValue);
    static short LeanAngle(float a) => float.IsFinite(a) ? (short)Math.Clamp(MathF.Round(a * LeanAngleScale), -short.MaxValue, short.MaxValue) : (short)0;
    /// <summary>An angle in -pi..pi (the same heading).</summary>
    static float Wrapped(float a) => float.IsFinite(a) ? a - MathF.Tau * MathF.Round(a / MathF.Tau) : 0f;

    /// <summary>
    /// A shot record's third byte (protocol 22; 94): the stage (bits 0..2), the surface field (3..6) and bit 7. A world hit or a miss puts its surface (15 for a miss) in the field and the shooter's index
    /// bit 4 in bit 7; a player hit, which names no surface, puts the armour flag in bit 7 and the index bit 4 in the field (15 under 16, 14 from 16). Under 16 the byte is protocol 91's.
    /// </summary>
    static byte ShotInfoByte(ShotView shot, int index)
    {
        bool high = index >= 16;
        bool player = shot.Hit is ShotHit.Body or ShotHit.Head;
        int field = player ? (high ? HighIndexPlayerHitSurface : UnknownSurface) : SurfaceCode(shot);
        bool bit7 = player ? ArmouredHit(shot) : high;
        return (byte)(shot.Stage | (field << 3) | (bit7 ? 128 : 0));
    }

    /// <summary>The shooter's index, the surface (15 none) and the armour flag of a shot record's first and third bytes (<see cref="ShotInfoByte"/>); null for a player hit naming a surface.</summary>
    static (int Index, int Surface, bool Armoured)? ShotInfoFields(int head, int info)
    {
        int low = head & 15, field = (info >> 3) & 15;
        bool bit7 = (info & 128) != 0;
        if ((ShotHit)((head >> 4) & 3) is ShotHit.Body or ShotHit.Head)
            return field switch { UnknownSurface => (low, UnknownSurface, bit7), HighIndexPlayerHitSurface => (low | 16, UnknownSurface, bit7), _ => null };
        return (low | (bit7 ? 16 : 0), field, false);
    }

    /// <summary>
    /// The scoreboard rows and spectators written, so that the board stays within <see cref="SnapshotBudget"/> (one packet). W4b review (M1): rows come first and no row of a match's
    /// <see cref="MaxMatchPlayers"/> players is ever left out: the first <see cref="MaxMatchPlayers"/> rows always fit (the fullest Seize Ground board, 8 points with 24-character names and 16 rows
    /// with 24-character names and the protocol 98 counters, is 1124 bytes before its spectators; <see cref="FullestRowsBytes"/>). The spectators (at most <see cref="MaxSpectators"/>) take the room
    /// left after those rows, the first that fit (2 of 4 long names on that fullest board); rows beyond <see cref="MaxMatchPlayers"/> (Warfront's drop pods, up to <see cref="MaxPlayers"/>) take what is
    /// left after the spectators, the first that fit (protocol 94).
    /// </summary>
    static (int Rows, int Spectators) ScoreboardLayout(Scoreboard b, int written)
    {
        int bytes = written + 1;   // the row count
        int rows = 0;
        foreach (var e in b.Players)
        {
            if (rows == MaxMatchPlayers) break;
            int row = RowBytesOf(e);
            if (bytes + row > SnapshotBudget) break;   // cannot happen within the protocol's limits (FullestRowsBytes); a guard only
            bytes += row; rows++;
        }
        int spectators = 0;
        if (b.Spectators is { Length: > 0 } listed)
        {
            int at = bytes + 1;   // the spectator count
            foreach (var e in listed.Take(MaxSpectators))
            {
                int entry = 4 + 1 + PlayerNames.Sanitise(e.Name).Length;
                if (at + entry > SnapshotBudget) break;
                at += entry; spectators++;
            }
            if (spectators > 0) bytes = at;
        }
        if (rows == MaxMatchPlayers)
            foreach (var e in b.Players.Skip(rows))
            {
                if (rows == MaxPlayers) break;
                int row = RowBytesOf(e);
                if (bytes + row > SnapshotBudget) break;
                bytes += row; rows++;
            }
        return (rows, spectators);
    }

    /// <summary>A scoreboard row's bytes on the wire: <see cref="ScoreRowBytes"/>, the counters when it carries them (protocol 98), the name.</summary>
    static int RowBytesOf(ScoreEntry e) => ScoreRowBytes + (HasRowCounters(e) ? ScoreRowCounterBytes : 0) + PlayerNames.Sanitise(e.Name).Length;

    /// <summary>
    /// W4b review (M1): the bytes of the fullest board before its spectators: the header (12), a Seize Ground block of <see cref="MaxSnapshotPoints"/> points with <see cref="MaxMapName"/>-character
    /// names (15 + 8 x 45), the row count and <see cref="MaxMatchPlayers"/> rows with counters and <see cref="PlayerNames.MaxLength"/>-character names: 1124, within <see cref="SnapshotBudget"/>.
    /// </summary>
    public const int FullestRowsBytes = 12 + 15 + MaxSnapshotPoints * (1 + MaxMapName + 12 + 4 + 4) + 1 + MaxMatchPlayers * (ScoreRowBytes + ScoreRowCounterBytes + PlayerNames.MaxLength);
}
