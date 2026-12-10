using SmMapmaker;

namespace SmMapmaker.Tests;

/// <summary>
/// mapmaker-cover-mark-1210 review follow-up 1: literal pins of an unmarked map's compile, captured on origin/main before shoot-through objects (379d8129f): the map hash (the canonical game text
/// and, for a decorated map, the decoration digest) and the compiled collision world's content hash. A build that changes how an unmarked map compiles fails here. Synthetic fixtures only.
/// </summary>
public sealed class UnmarkedMapGoldenTests : IDisposable
{
    readonly Lab _lab = new();
    public void Dispose() => _lab.Dispose();

    const string Floor = """{"op":"place","piece":{"kind":"box"},"name":"Floor","transform":{"position":[0,0,-1],"scale":[60,60,1]}}""";
    const string Block = """{"op":"place","piece":{"kind":"box"},"name":"Block","transform":{"position":[0,5,0],"scale":[4,1,3]}}""";
    const string Column = """{"op":"place","piece":{"kind":"column"},"name":"Column","transform":{"position":[6,2,0],"rotation":[0,0,30],"scale":[1.5,1.5,4]}}""";
    const string Wall = """{"op":"place","asset":{"source":"sm1","map":"mp_fake","definition":"def_wall"},"name":"Ruin wall","transform":{"position":[0,10,0],"rotation":[0,0,15]}}""";
    const string Spawn = """{"op":"place","piece":{"kind":"spawn-area","side":"marines"},"transform":{"position":[0,-20,0],"scale":[10,10,3]}}""";

    MapDocument Doc(params string[] ops)
    {
        var s = _lab.Session();
        foreach (var op in ops) { var r = s.Apply(Lab.Op(op)); Assert.True(r.Ok, r.ToJson()); }
        return s.Document;
    }

    [Fact]
    public void An_unmarked_pieces_map_compiles_to_the_pinned_hashes()
    {
        var map = CustomMap.Compile(Doc(Floor, Block, Column, Spawn));
        Assert.Equal((0xF10DF74EAC4CE952UL, 0x893243D428945B5AUL), (map.Hash, map.ToCollisionWorld().ContentHash));
    }

    [Fact]
    public void An_unmarked_decorated_map_compiles_to_the_pinned_hashes()
    {
        var map = CustomMap.Compile(Doc(Floor, Wall, Block, Spawn), new CompileOptions { Scenes = new FakeScenes(), Library = _lab.Library, Strict = true });
        Assert.Equal((0xC676730441CE1430UL, 0x73C2AFE729444372UL), (map.Hash, map.ToCollisionWorld().ContentHash));
    }
}
