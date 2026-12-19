using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace SmContent.Extras.LowPoly;

/// <summary>
/// The low-poly meshes' private cache (lowpoly-mode-1213 B1; engine-free, tested in LowPolyCacheTests). The simplified index lists are derived from the
/// player's own install, so they live only under <c>%LOCALAPPDATA%\sm-reimpl\cache\lowpoly</c>: never in the repository, a build or a release, and never inside
/// the game install (read-only). A folder inside a Git work tree or the install is refused (the weather sprite dump's rule). One file per source mesh, named by
/// a hash of everything the result depends on (the positions and triangles of every surface, the target, <see cref="LowPolyRules.AlgorithmVersion"/>): a
/// changed source or rule is a miss, never a wrong mesh; a damaged or foreign file is a miss too.
/// </summary>
public static class LowPolyCache
{
    const uint Magic = 0x504C4D53;   // "SMLP"
    const int MaxSurfaces = 4096;

    /// <summary>The cache folder in the client's data root (<c>GameInstall.DataRoot</c>: <c>%LOCALAPPDATA%\sm-reimpl</c>, or <c>SM_DATA_DIR</c>).</summary>
    public static string FolderIn(string dataRoot) => Path.Combine(dataRoot, "cache", "lowpoly");

    /// <summary>The hash key of a mesh's surfaces at a target ratio (FNV-1a 64 over the bytes; 16 hex digits).</summary>
    public static string Key(IReadOnlyList<LowPolySurfaceIn> surfaces, float targetRatio, bool skinned)
    {
        ulong h = 14695981039346656037UL;
        void Mix(ReadOnlySpan<byte> bytes) { foreach (byte b in bytes) { h ^= b; h *= 1099511628211UL; } }
        void MixInt(int v) => Mix(BitConverter.GetBytes(v));
        MixInt(LowPolyRules.AlgorithmVersion);
        MixInt(BitConverter.SingleToInt32Bits(targetRatio));
        MixInt(skinned ? 1 : 0);
        MixInt(surfaces.Count);
        foreach (var s in surfaces)
        {
            MixInt(s.Positions.Length);
            Mix(MemoryMarshal.AsBytes(s.Positions.AsSpan()));
            MixInt(s.Indices.Length);
            Mix(MemoryMarshal.AsBytes(s.Indices.AsSpan()));
        }
        return h.ToString("x16");
    }

    /// <summary>The file of a key in <paramref name="folder"/>.</summary>
    public static string PathOf(string folder, string key) => Path.Combine(folder, $"{key}-v{LowPolyRules.AlgorithmVersion}.bin");

    /// <summary>
    /// The result as bytes (magic, version, the fallback step that made it (lowpoly-shapes-1218: <see cref="LowPolyReduction.Step"/>, so a cached map still counts
    /// its steps), surface count, then per surface: extras count, extras as surface and vertex, index count, indices).
    /// </summary>
    public static byte[] Encode(IReadOnlyList<LowPolySurfaceOut> surfaces, int step = 0)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(Magic); w.Write(LowPolyRules.AlgorithmVersion); w.Write(step); w.Write(surfaces.Count);
        foreach (var s in surfaces)
        {
            w.Write(s.Extra.Length);
            foreach (var (surface, vertex) in s.Extra) { w.Write(surface); w.Write(vertex); }
            w.Write(s.Indices.Length);
            foreach (int i in s.Indices) w.Write(i);
        }
        w.Flush();
        return ms.ToArray();
    }

    /// <summary>
    /// Reads <see cref="Encode"/>'s bytes, checked against the source's surfaces (<paramref name="vertexCounts"/>: each surface's own vertex count): every
    /// extra names a real vertex, every index lies inside its surface's vertices and extras, and nothing is left over. Null for anything else.
    /// </summary>
    public static LowPolySurfaceOut[]? Decode(byte[] bytes, IReadOnlyList<int> vertexCounts) => Decode(bytes, vertexCounts, out _);

    /// <summary><see cref="Decode(byte[], IReadOnlyList{int})"/>, with the fallback step stored beside the result.</summary>
    public static LowPolySurfaceOut[]? Decode(byte[] bytes, IReadOnlyList<int> vertexCounts, out int step)
    {
        step = 0;
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes));
            if (r.ReadUInt32() != Magic || r.ReadInt32() != LowPolyRules.AlgorithmVersion) return null;
            step = r.ReadInt32();
            if (step < 0 || step > 64) return null;
            int n = r.ReadInt32();
            if (n != vertexCounts.Count || n < 0 || n > MaxSurfaces) return null;
            var result = new LowPolySurfaceOut[n];
            for (int s = 0; s < n; s++)
            {
                int extras = r.ReadInt32();
                if (extras < 0 || extras > bytes.Length / 8) return null;
                var extra = new (int, int)[extras];
                for (int e = 0; e < extras; e++)
                {
                    int surface = r.ReadInt32(), vertex = r.ReadInt32();
                    if ((uint)surface >= (uint)n || (uint)vertex >= (uint)vertexCounts[surface]) return null;
                    extra[e] = (surface, vertex);
                }
                int count = r.ReadInt32();
                if (count < 0 || count % 3 != 0 || count > bytes.Length / 4) return null;
                var indices = new int[count];
                int limit = vertexCounts[s] + extras;
                for (int i = 0; i < count; i++) { int v = r.ReadInt32(); if ((uint)v >= (uint)limit) return null; indices[i] = v; }
                result[s] = new LowPolySurfaceOut(indices, extra);
            }
            return r.BaseStream.Position == bytes.Length ? result : null;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException) { return null; }
    }

    /// <summary>
    /// Whether <paramref name="folder"/> may hold the cache: not inside <paramref name="gameDir"/> (the install is read-only) and not inside a Git work tree
    /// (no derived bytes in a checkout). Returns the refusal, or null when accepted.
    /// </summary>
    public static string? Refusal(string folder, string? gameDir)
    {
        string full;
        try { full = Path.GetFullPath(folder); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return "not a usable folder"; }
        if (!string.IsNullOrWhiteSpace(gameDir))
        {
            try
            {
                string game = Path.TrimEndingDirectorySeparator(Path.GetFullPath(gameDir));
                if (full.Equals(game, StringComparison.OrdinalIgnoreCase) || full.StartsWith(game + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return "inside the game install (read-only)";
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return "the game folder is not usable"; }
        }
        try
        {
            for (var d = new DirectoryInfo(full); d is not null; d = d.Parent)
                if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git"))) return "inside a Git work tree";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException) { return "not readable"; }
        return null;
    }

    /// <summary>Whether <paramref name="path"/> is <paramref name="folder"/> or lies inside it (false when either is blank or not a usable path).</summary>
    public static bool Inside(string path, string? folder)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
        try
        {
            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            return full.Equals(root, StringComparison.OrdinalIgnoreCase) || full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException) { return false; }
    }

    /// <summary>
    /// Deletes the cache files of other algorithm versions in <paramref name="folder"/> (review 1, R12: a version change made them misses for good). Only
    /// files named as <see cref="PathOf"/> names them (16 hex digits, <c>-v</c>, a number, <c>.bin</c>) are touched. Returns how many went.
    /// </summary>
    public static int RemoveOldVersions(string folder)
    {
        int removed = 0;
        try
        {
            if (!Directory.Exists(folder)) return 0;
            foreach (var path in Directory.EnumerateFiles(folder, "*-v*.bin"))
            {
                string name = Path.GetFileNameWithoutExtension(path);
                int dash = name.IndexOf("-v", StringComparison.Ordinal);
                if (dash != 16 || !IsHex(name.AsSpan(0, 16)) || !int.TryParse(name.AsSpan(dash + 2), System.Globalization.NumberStyles.None, null, out int version)) continue;
                if (version == LowPolyRules.AlgorithmVersion) continue;
                try { File.Delete(path); removed++; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return removed;

        static bool IsHex(ReadOnlySpan<char> s)
        {
            foreach (char c in s) if (!char.IsAsciiHexDigitLower(c) && !char.IsDigit(c)) return false;
            return true;
        }
    }

    /// <summary>Reads a cached result (null: a miss, a damaged file or a mismatch).</summary>
    public static LowPolySurfaceOut[]? TryRead(string folder, string key, IReadOnlyList<int> vertexCounts) => TryRead(folder, key, vertexCounts, out _);

    /// <summary>Reads a cached result and its fallback step.</summary>
    public static LowPolySurfaceOut[]? TryRead(string folder, string key, IReadOnlyList<int> vertexCounts, out int step)
    {
        step = 0;
        try
        {
            string path = PathOf(folder, key);
            if (!File.Exists(path)) return null;
            var info = new FileInfo(path);
            if (info.Length > 256L * 1024 * 1024) return null;
            return Decode(File.ReadAllBytes(path), vertexCounts, out step);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return null; }
    }

    /// <summary>Writes a result (a temporary file moved into place: a reader never sees half a file); false when it could not be written.</summary>
    public static bool TryWrite(string folder, string key, IReadOnlyList<LowPolySurfaceOut> surfaces, int step = 0)
    {
        try
        {
            Directory.CreateDirectory(folder);
            string path = PathOf(folder, key), tmp = path + $".{Environment.ProcessId}.tmp";
            File.WriteAllBytes(tmp, Encode(surfaces, step));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }
}
