using SmClient.Customizer.Model;

namespace SmFormats.Tests;

/// <summary>
/// fog-glow-1218 T3 (owner 2026-12-18, card 2026-12-19 "Mapmaker maps only"): on a Mapmaker map (wire name <c>cm_</c>) a Seize Ground point's light shaft starts at the bottom of the point's
/// cylinder and rises to the point icon (6 m over the centre); on an imported map the shaft stays where it was (at the original marker, the floor). The client's drawing is read as source
/// (Godot code cannot be loaded in a test); the live look is in the captures.
/// </summary>
public class PointShaftTests
{
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void Mapmaker_map_shaft_starts_at_the_cylinder_bottom()
    {
        // A default Mapmaker point: 8 x 8 x 4, centre 2 m over the floor at z 10.
        Assert.Equal(10f, PointShaft.Base(centerZ: 12f, halfHeight: 2f, PointShaft.IsMapmakerMap("cm_test")), 4);
        Assert.True(PointShaft.IsMapmakerMap("cm_test"));
    }

    [Fact]
    public void Imported_map_shaft_is_unchanged()
    {
        // Manufactorum-like: the marker at the floor with a 20 m tall cylinder; the shaft stays at the marker.
        Assert.False(PointShaft.IsMapmakerMap("mp_tdm_09"));
        Assert.False(PointShaft.IsMapmakerMap(""));
        Assert.False(PointShaft.IsMapmakerMap(null));
        Assert.False(PointShaft.IsMapmakerMap("CM_upper"));   // the wire prefix is lower case (CustomMap.Prefix, BotNavigation)
        Assert.Equal(4f, PointShaft.Base(4f, 10f, customMap: false), 4);
        Assert.Null(PointShaft.SpanFor(mapName: "mp_tdm_09", centerZ: 4f, halfHeight: 10f, heightFactor: 1f, oldShaft: false));
    }

    [Fact]
    public void Span_runs_from_the_floor_to_the_icon()
    {
        Assert.Equal(6f, PointShaft.IconLift, 4);   // the HUD's icon anchor (NetworkView.FillPoints)
        var s = PointShaft.Span(baseZ: 10f, iconZ: 18f, heightFactor: 1f);
        Assert.Equal(0f, s.From, 4);
        Assert.Equal(8f, s.To, 4);   // factor 1: exactly icon - base
        Assert.Equal(12f, PointShaft.Span(10f, 18f, 1.5f).To, 4);   // the HUD editor's beam height scales it
        Assert.Equal(0f, PointShaft.Span(10f, 5f, 1f).To, 4);   // never negative
        Assert.Equal(0f, PointShaft.Span(10f, 18f, -1f).To, 4);
        var full = PointShaft.SpanFor("cm_arena", centerZ: 12f, halfHeight: 2f, heightFactor: 1f, oldShaft: false);
        Assert.NotNull(full);
        Assert.Equal(0f, full!.Value.From, 4);
        Assert.Equal(8f, full.Value.To, 4);   // floor 10 to icon 18
        Assert.Null(PointShaft.SpanFor("cm_arena", 12f, 2f, 1f, oldShaft: true));   // --old-point-shaft: today's drawing
    }

    [Fact]
    public void Client_places_the_point_effect_on_the_floor_only_for_mapmaker_maps()
    {
        var beams = Read("client/NetworkView.SeizeBeams.cs");
        Assert.Contains("\"--old-point-shaft\"", beams);
        Assert.Contains("PointShaft.Base(info.Center.Z, info.HalfHeight, shaftOnFloor)", beams);
        Assert.Contains("fx.ColumnSpan = PointShaft.SpanFor(", beams);
        var fx = Read("client/FxPlayer.cs");
        Assert.Contains("public (float From, float To)? ColumnSpan;", fx);
        Assert.Contains("if (column && e.ColumnSpan is { } shaft)", fx);
        // Only the point beams set the span.
        int setters = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "client"), "*.cs", SearchOption.AllDirectories))
            if (File.ReadAllText(file).Contains("ColumnSpan = ", StringComparison.Ordinal)) setters++;
        Assert.Equal(1, setters);
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }
}
