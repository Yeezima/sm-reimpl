using System.Numerics;
using SmContent.Extras.Visuals;

namespace SmNet.Tests.Extras.Visuals;

/// <summary>
/// visuals-overhaul-1213 A1: the playable footprint on a synthetic walled yard (no install bytes): a 120 m floor, a 10 m boundary wall round the inner 42 m, a
/// 3 m crate inside and a 1 m step; the flood fill from a spawn reaches the yard and the step, not the crate top or the world past the wall.
/// </summary>
public class PlayableFootprintTests
{
    static void Quad(List<Vector3> v, List<int> i, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
    {
        int n = v.Count;
        v.AddRange([a, b, c, d]);
        i.AddRange([n, n + 1, n + 2, n, n + 2, n + 3]);
    }

    static void Box(List<Vector3> v, List<int> i, float x0, float y0, float x1, float y1, float z0, float z1)
    {
        Quad(v, i, new(x0, y0, z1), new(x1, y0, z1), new(x1, y1, z1), new(x0, y1, z1));   // top
        Quad(v, i, new(x0, y0, z0), new(x1, y0, z0), new(x1, y0, z1), new(x0, y0, z1));
        Quad(v, i, new(x1, y0, z0), new(x1, y1, z0), new(x1, y1, z1), new(x1, y0, z1));
        Quad(v, i, new(x1, y1, z0), new(x0, y1, z0), new(x0, y1, z1), new(x1, y1, z1));
        Quad(v, i, new(x0, y1, z0), new(x0, y0, z0), new(x0, y0, z1), new(x0, y1, z1));
    }

    static PlayableFootprint Yard(Func<Vector3, bool>? kill = null)
    {
        var v = new List<Vector3>(); var i = new List<int>();
        Quad(v, i, new(-60, -60, 0), new(60, -60, 0), new(60, 60, 0), new(-60, 60, 0));   // the ground, inside and outside the wall
        const float w = 21f, h = 10f;
        Quad(v, i, new(-w, -w, 0), new(w, -w, 0), new(w, -w, h), new(-w, -w, h));
        Quad(v, i, new(w, -w, 0), new(w, w, 0), new(w, w, h), new(w, -w, h));
        Quad(v, i, new(w, w, 0), new(-w, w, 0), new(-w, w, h), new(w, w, h));
        Quad(v, i, new(-w, w, 0), new(-w, -w, 0), new(-w, -w, h), new(-w, w, h));
        Box(v, i, 5f, 5f, 9f, 9f, 0f, 3f);      // a crate: too tall to step on
        Box(v, i, -15f, -15f, -9f, -9f, 0f, 1f); // a step: walkable
        var fp = new PlayableFootprint(2f);
        fp.Build([(v.ToArray(), i.ToArray())], [new Vector3(0.5f, 0.5f, 0.2f)], kill);
        return fp;
    }

    static int K(PlayableFootprint fp, float x, float y) => (int)MathF.Floor((y - fp.Origin.Y) / fp.Cell) * fp.Width + (int)MathF.Floor((x - fp.Origin.X) / fp.Cell);

    [Fact]
    public void The_yard_is_reached_and_the_world_past_the_wall_is_not()
    {
        var fp = Yard();
        Assert.Equal(1, fp.SeedCount);
        Assert.True(fp.Reached[K(fp, 0.5f, 0.5f)]);
        Assert.True(fp.Reached[K(fp, -17f, 15f)]);
        Assert.True(fp.Reached[K(fp, -12f, -12f)]);   // the step's top (1 m up)
        Assert.False(fp.Reached[K(fp, 7f, 7f)]);      // the crate's top (3 m up)
        Assert.False(fp.Reached[K(fp, 40f, 0.5f)]);   // outside the wall
        Assert.InRange(fp.ReachedCount, 300, 441);    // about the 40 m x 40 m yard in 2 m columns, less the crate
        Assert.Contains("seeds 1/1", fp.Note);
    }

    [Fact]
    public void The_distance_grows_outside_the_footprint_and_is_zero_inside()
    {
        var fp = Yard();
        Assert.Equal(0f, fp.Distance[K(fp, 0.5f, 0.5f)]);
        Assert.InRange(fp.Distance[K(fp, 41f, 0.5f)], 18f, 26f);
        Assert.True(fp.Distance[K(fp, 55f, 0.5f)] > fp.Distance[K(fp, 41f, 0.5f)]);
        Assert.Equal(0f, fp.RefHeight[K(fp, 41f, 0.5f)], 2);   // the nearest footprint column's top floor: the yard
    }

    [Fact]
    public void The_outer_shell_includes_the_wall_and_beyond_but_never_an_inner_crate()
    {
        var fp = Yard();
        Assert.True(fp.Exterior[K(fp, 21f, 0.5f)]);    // the boundary wall's column
        Assert.True(fp.Exterior[K(fp, 45f, 0.5f)]);    // the world past it
        Assert.False(fp.Exterior[K(fp, 7f, 7f)]);      // the crate is an inner hole
        Assert.False(fp.Exterior[K(fp, 0.5f, 0.5f)]);  // the footprint itself
        Assert.True(fp.ExteriorCount > 0);
    }

    [Fact]
    public void A_kill_volume_is_not_entered()
    {
        var fp = Yard(p => p.X < -8f);
        Assert.True(fp.Reached[K(fp, 0.5f, 0.5f)]);
        Assert.False(fp.Reached[K(fp, -17f, 15f)]);
    }

    [Fact]
    public void No_seeds_gives_an_empty_footprint_with_a_note()
    {
        var fp = new PlayableFootprint(2f);
        fp.Build([([new(0, 0, 0), new(1, 0, 0), new(0, 1, 0)], [0, 1, 2])], [], null);
        Assert.Equal(0, fp.ReachedCount);
        Assert.Contains("no seeds", fp.Note);
    }
}
