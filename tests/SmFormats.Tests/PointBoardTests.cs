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
        Assert.Contains("bool column = _columnLeaf && e.PointColumn && !n.Looping && n.Duration <= 0.001f;", fx);   // re-review R3: only from the looping spray
        Assert.Contains("_columnLeaf = true;", fx);
        Assert.Contains("if (column && n.Additive && final.A < 0.004f) final.A = alphaScale;", fx);
        // Nothing else sets the flag.
        int setters = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(Root(), "client"), "*.cs", SearchOption.AllDirectories))
            if (File.ReadAllText(file).Contains("PointColumn = ", StringComparison.Ordinal)) setters++;
        Assert.Equal(1, setters);
    }

    /// <summary>Re-review (owner ruling 2026-12-11, "never below 35 %"): the pulse runs from a piece's own opacity down to 35 % shown, never under it; the old product behind the switch.</summary>
    [Fact]
    public void Pulse_never_shows_below_35_percent()
    {
        float floor = PointHudRules.ContestPulseFloor;
        Assert.Equal(0.35f, floor, 4);
        foreach (float b in new[] { 1f, PointHudRules.WorldMarkerAlpha, PointHudRules.WorldWordAlpha })
        {
            Assert.Equal(b, PointHudRules.PulseShown(1f, b), 4);   // at the top of the pulse: the piece's own opacity
            Assert.Equal(floor, PointHudRules.PulseShown(floor, b), 4);   // at the bottom: 35 % shown
            for (float p = floor; p <= 1f; p += 0.05f) Assert.True(PointHudRules.PulseShown(p, b) >= floor - 1e-4f);
        }
        Assert.Equal(0.75f * floor, PointHudRules.PulseShown(floor, 0.75f, old: true), 4);   // --old-point-pulse: 26 %
        Assert.Equal(0.2f, PointHudRules.PulseShown(floor, 0.2f), 4);   // a base already under the floor stays
        // Recheck: the capture bar's track (85 %) and rim (90 %) hold 35 % at the pulse's low, keep their share above it, never exceed the piece.
        Assert.Equal(floor, PointHudRules.ShareFloored(0.85f, floor), 4);
        Assert.Equal(0.85f, PointHudRules.ShareFloored(0.85f, 1f), 4);
        Assert.Equal(0.2f, PointHudRules.ShareFloored(0.9f, 0.2f), 4);
        Assert.Equal(0.85f * floor, PointHudRules.ShareFloored(0.85f, floor, old: true), 4);
    }

    /// <summary>M5f (owner 2026-12-12, "Brighter red shaft"): the enemy-held shaft's factor gives the red key the gold key's luminance; set on that effect only, behind its restore switch.</summary>
    [Fact]
    public void Red_shaft_gets_the_gold_shafts_luminance()
    {
        Assert.Equal(PointHudRules.Luma(72, 55, 2), PointHudRules.Luma(72 * PointHudRules.RedShaftBoost, 14 * PointHudRules.RedShaftBoost, 7 * PointHudRules.RedShaftBoost), 2);
        Assert.InRange(PointHudRules.RedShaftBoost, 2.0f, 2.2f);
        Assert.True(72 * PointHudRules.RedShaftBoost < 255f);   // no channel clips
        var beams = Read("client/NetworkView.SeizeBeams.cs");
        Assert.Contains("b.Effect.ColumnBoost = name == PointFxCapture && !OldPointRed ? SmClient.Customizer.Model.PointHudRules.RedShaftBoost : 1f;", beams);
        Assert.Contains("\"--old-point-red\"", beams);
        Assert.Contains("if (column && e.ColumnBoost != 1f)", Read("client/FxPlayer.cs"));
    }

    /// <summary>M5f (owner 2026-12-12, "Letters on triangles", board 08): the corner row's triangles carry their point's letter under NEW icons only, behind its restore switch.</summary>
    [Fact]
    public void Corner_row_letters_under_new_icons_only()
    {
        var fid = Read("client/Hud/Hud.Fidelity.cs");
        Assert.Contains("if (banners is false && PointIconsNew && !OldRowLetters)", fid);
        var hud = Read("client/Hud/Hud.PointHud.cs");
        Assert.Contains("\"--old-row-letters\"", hud);
        Assert.Contains("Txt(d.Points[index].Letter, centre.X, baseline, size,", hud);
        Assert.Contains("_rowLetters.Clear();", Read("client/Hud.cs"));
        Assert.InRange(PointHudRules.RowLetterSize, 0.3f, 0.6f);
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }
}
