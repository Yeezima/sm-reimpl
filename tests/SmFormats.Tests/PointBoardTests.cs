using SmClient.Customizer.Model;

namespace SmFormats.Tests;

/// <summary>
/// classic-ui-1210 M5 review corrections (lead 54, 2026-12-11): the in-match Seize point HUD brought to the approved boards 08 / 09 where the review found it differed: the CAPTURE word about as
/// wide as the standard, SM1's triangles in the corner row under the NEW standards, and the point effects' light shaft drawn. Each has its restore switch. The client's drawing is read as source
/// (Godot code cannot be loaded in a test); the live look is in the captures.
/// </summary>
public class PointBoardTests
{
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void World_word_is_smaller_and_the_old_size_is_kept_for_the_switch_and_original()
    {
        Assert.Equal(28, PointHudRules.WorldWordSize);
        Assert.Equal(44, PointHudRules.OldWorldWordSize);
        Assert.Equal(16, PointHudRules.PinWordSize);   // pins unchanged
        var hud = Read("client/Hud/Hud.PointHud.cs");
        Assert.Contains("(OldPointWord ? PointHudRules.OldWorldWordSize : PointHudRules.WorldWordSize) * k", hud);   // NEW standards
        Assert.Contains("PointHudRules.OldWorldWordSize * 0.62f * k", hud);   // the ORIGINAL triangle's word as before
        Assert.Contains("\"--old-point-word\"", hud);
    }

    [Fact]
    public void Corner_row_keeps_sm1_triangles_under_new_icons_unless_the_switch()
    {
        Assert.Contains("bool banners = PointIconsNew && OldPointRow;", Read("client/Hud/Hud.Fidelity.cs"));
        Assert.Contains("\"--old-point-row\"", Read("client/Hud/Hud.PointHud.cs"));
    }

    [Fact]
    public void Point_effects_draw_their_light_shaft_scoped_to_those_effects()
    {
        var beams = Read("client/NetworkView.SeizeBeams.cs");
        Assert.Contains("b.Effect.PointColumn = !OldPointBeams;", beams);
        Assert.Contains("\"--old-point-beams\"", beams);
        var fx = Read("client/FxPlayer.cs");
        // The spray branch: only a point effect's looping duration-0 spray of beams, drawn once in the effect's frame.
        Assert.Contains("if (e.PointColumn && n.Looping && n.Duration <= 0.001f && Array.TrueForAll(n.Children, k => k is CBeam))", fx);
        // The beam: steady at the curve's middle key, an additive alpha of 0 read as full, both only for that effect's duration-0 beams.
        Assert.Contains("bool column = e.PointColumn && !n.Looping && n.Duration <= 0.001f;", fx);
        Assert.Contains("if (column && n.Additive && final.A < 0.004f) final.A = alphaScale;", fx);
        // Nothing else sets the flag.
        int setters = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "client"), "*.cs", SearchOption.AllDirectories))
            if (File.ReadAllText(file).Contains("PointColumn = ", StringComparison.Ordinal)) setters++;
        Assert.Equal(1, setters);
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }
}
