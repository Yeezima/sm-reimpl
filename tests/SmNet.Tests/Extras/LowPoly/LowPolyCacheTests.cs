using System.Numerics;
using SmContent.Extras.LowPoly;

namespace SmNet.Tests.Extras.LowPoly;

/// <summary>
/// lowpoly-mode-1213 B1: the low-poly cache (<see cref="LowPolyCache"/>): keys change with anything the result depends on, files round-trip, damaged or
/// foreign files are misses, and the cache is refused inside a Git work tree or the game install. Synthetic data and temporary folders only.
/// </summary>
public sealed class LowPolyCacheTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "sm-lowpoly-cache-" + Guid.NewGuid().ToString("N"));

    public LowPolyCacheTests() => Directory.CreateDirectory(_dir);

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    static LowPolySurfaceIn[] Mesh(float z = 0f) =>
    [
        new([new(0, 0, z), new(1, 0, z), new(0, 1, z), new(1, 1, z)], [0, 1, 2, 1, 3, 2]),
        new([new(1, 0, z), new(2, 0, z), new(1, 1, z)], [0, 1, 2]),
    ];

    [Fact]
    public void The_key_changes_with_the_positions_the_triangles_the_target_and_skinning_and_not_otherwise()
    {
        string k = LowPolyCache.Key(Mesh(), 0.2f, false);
        Assert.Equal(16, k.Length);
        Assert.Equal(k, LowPolyCache.Key(Mesh(), 0.2f, false));
        Assert.NotEqual(k, LowPolyCache.Key(Mesh(0.001f), 0.2f, false));
        Assert.NotEqual(k, LowPolyCache.Key(Mesh(), 0.35f, false));
        Assert.NotEqual(k, LowPolyCache.Key(Mesh(), 0.2f, true));
        var flipped = Mesh();
        flipped[0] = flipped[0] with { Indices = [0, 2, 1, 1, 3, 2] };
        Assert.NotEqual(k, LowPolyCache.Key(flipped, 0.2f, false));
        Assert.NotEqual(k, LowPolyCache.Key(Mesh()[..1], 0.2f, false));
        Assert.EndsWith($"-v{LowPolyRules.AlgorithmVersion}.bin", LowPolyCache.PathOf(_dir, k));
    }

    [Fact]
    public void A_result_round_trips_through_a_file()
    {
        var outs = new[] { new LowPolySurfaceOut([0, 1, 2], []), new LowPolySurfaceOut([0, 3, 2], [(0, 3)]) };
        Assert.True(LowPolyCache.TryWrite(_dir, "abc", outs));
        var back = LowPolyCache.TryRead(_dir, "abc", [4, 3]);
        Assert.NotNull(back);
        Assert.Equal([0, 1, 2], back![0].Indices);
        Assert.Equal([0, 3, 2], back[1].Indices);
        Assert.Equal([(0, 3)], back[1].Extra);
        Assert.Empty(Directory.GetFiles(_dir, "*.tmp"));
        Assert.Null(LowPolyCache.TryRead(_dir, "missing", [4, 3]));
    }

    [Fact]
    public void A_damaged_or_mismatched_file_is_a_miss()
    {
        var outs = new[] { new LowPolySurfaceOut([0, 1, 2], []), new LowPolySurfaceOut([0, 3, 2], [(0, 3)]) };
        var bytes = LowPolyCache.Encode(outs);
        Assert.NotNull(LowPolyCache.Decode(bytes, [4, 3]));
        Assert.Null(LowPolyCache.Decode(bytes, [4]));          // another surface count
        Assert.Null(LowPolyCache.Decode(bytes, [3, 3]));       // the borrowed vertex 3 of surface 0 does not exist there
        Assert.Null(LowPolyCache.Decode(bytes, [4, 2]));       // index 3 of surface 1 is past its vertices and extras
        Assert.Null(LowPolyCache.Decode(bytes[..^2], [4, 3])); // cut short
        Assert.Null(LowPolyCache.Decode([.. bytes, 0], [4, 3]));   // trailing bytes
        var foreign = (byte[])bytes.Clone(); foreign[0] ^= 0xFF;
        Assert.Null(LowPolyCache.Decode(foreign, [4, 3]));
        var version = (byte[])bytes.Clone(); version[4] ^= 0x01;
        Assert.Null(LowPolyCache.Decode(version, [4, 3]));
        File.WriteAllBytes(LowPolyCache.PathOf(_dir, "junk"), [1, 2, 3]);
        Assert.Null(LowPolyCache.TryRead(_dir, "junk", [4, 3]));
    }

    [Fact]
    public void The_fallback_step_is_stored_with_the_result()
    {
        // lowpoly-shapes-1218: a cached map still counts its fallback steps (the log and the audit)
        var outs = new[] { new LowPolySurfaceOut([0, 1, 2], []) };
        Assert.True(LowPolyCache.TryWrite(_dir, "stepped", outs, step: 3));
        Assert.NotNull(LowPolyCache.TryRead(_dir, "stepped", [3], out int step));
        Assert.Equal(3, step);
        Assert.NotNull(LowPolyCache.Decode(LowPolyCache.Encode(outs), [3], out int none));
        Assert.Equal(0, none);
        var bad = LowPolyCache.Encode(outs, 2); bad[8] = 0xFF;   // a step past any real one: a miss
        Assert.Null(LowPolyCache.Decode(bad, [3]));
    }

    [Fact]
    public void The_folder_is_the_data_root_s_cache_and_is_refused_inside_a_git_tree_or_the_install()
    {
        Assert.Equal(Path.Combine("root", "cache", "lowpoly"), LowPolyCache.FolderIn("root"));
        string plain = Path.Combine(_dir, "data", "cache", "lowpoly");
        Assert.Null(LowPolyCache.Refusal(plain, Path.Combine(_dir, "game")));
        string game = Path.Combine(_dir, "game");
        Assert.NotNull(LowPolyCache.Refusal(Path.Combine(game, "cache"), game));
        Assert.NotNull(LowPolyCache.Refusal(game, game));
        string repo = Path.Combine(_dir, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Assert.Equal("inside a Git work tree", LowPolyCache.Refusal(Path.Combine(repo, "cache", "lowpoly"), null));
        string worktree = Path.Combine(_dir, "worktree");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), "gitdir: elsewhere");
        Assert.NotNull(LowPolyCache.Refusal(Path.Combine(worktree, "x"), null));
    }
}
