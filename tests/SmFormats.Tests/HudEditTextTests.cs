namespace SmFormats.Tests;

/// <summary>
/// classic-ui-1210 M5: HUD edit mode's own controls on the menus' text ramp (the approved HUD editor detail board): every piece of the bar, the part panel and the CAPTURE POINTS panel takes its
/// face, size and colour from a ramp role, each with the look of before M5 under <c>--old-menu-text</c>; the panel's plates and columns follow the board. The client's Godot code cannot be loaded
/// in a test, so the wiring is read as source (the live layout is checked by the UI self-test "M5 points editor" and the captures).
/// </summary>
public class HudEditTextTests
{
    static string Read(string rel) => File.ReadAllText(Path.Combine(Root(), rel.Replace('/', Path.DirectorySeparatorChar)));

    [Fact]
    public void Edit_mode_text_takes_ramp_roles_with_the_old_look_behind_the_switch()
    {
        var text = Read("client/FrontEnd/HudEditView.Text.cs");
        foreach (var (method, role) in new[] { ("Title(", "Role.Header"), ("Hint(", "Role.Small"), ("PartName(", "Role.Header"), ("PartValue(", "Role.Value") })
        {
            int at = text.IndexOf("public static void " + method, StringComparison.Ordinal);
            Assert.True(at > 0, method);
            var body = text.Substring(at, text.IndexOf("\n    }", at, StringComparison.Ordinal) - at);
            Assert.Contains("if (UiText.Old)", body);   // the restore switch keeps the old face, size and colour
            Assert.Contains("UiText.FontOf(UiText." + role + ")", body);
            Assert.Contains("UiText.Px(UiText." + role + ")", body);
        }
        // The view routes its pieces through these (no face or size of its own left for them).
        var view = Read("client/FrontEnd/HudEditView.cs");
        Assert.Contains("EditText.Title(_title, k);", view);
        Assert.Contains("EditText.Hint(_hint, k);", view);
        Assert.Contains("EditText.PartName(_panelName, plateSize); EditText.PartValue(_panelSize, plateSize);", view);
        Assert.Contains("b.AddThemeFontOverride(\"font\", EditText.PlateFont)", view);
    }

    [Fact]
    public void Bar_hint_is_sentence_case_now_and_the_old_capitals_under_the_switch()
    {
        var view = Read("client/FrontEnd/HudEditView.cs");
        int at = view.IndexOf("internal static string HintText(bool inMatch)", StringComparison.Ordinal);
        Assert.True(at > 0);
        var body = view.Substring(at, view.IndexOf("\n    }", at, StringComparison.Ordinal) - at);
        Assert.Contains("\"SAMPLE FRAME: EVERY ELEMENT SHOWN.\") + \"   DRAG TO MOVE.   CORNER HANDLE: SIZE.   HOLD SHIFT: NO SNAPPING.\"", body);   // before M5, unchanged
        Assert.Contains("return \"Drag to move.  Corner handle: size.  Shift: no snapping.\";", body);   // review C1: one text, in a match too (no "Live match." that ran past the bar)
        Assert.DoesNotContain("\"Live match.", body);
    }

    [Fact]
    public void Points_panel_follows_the_board_reset_left_cancel_and_save_right()
    {
        var points = Read("client/FrontEnd/HudEditView.Points.cs");
        Assert.Contains("\"CLASSIC PVP / HUD EDITOR\"", points);   // the board's tag line
        Assert.Contains("\"Preview values use the local HUD profile.\"", points);   // the board's note
        int ramp = points.IndexOf("void PlacePointsRamp(", StringComparison.Ordinal);
        Assert.True(ramp > 0);
        var body = points.Substring(ramp, points.IndexOf("\n    }", ramp, StringComparison.Ordinal) - ramp);
        Assert.Contains("ui.Reset.Position = new Vector2(inset, by)", body);   // RESET POINTS at the left inset
        Assert.Contains("ui.Save.Position = new Vector2(pw - inset - ws, by)", body);   // SAVE at the right inset
        Assert.Contains("ui.Cancel.Position = new Vector2(ui.Save.Position.X - gap - wc, by)", body);   // CANCEL left of SAVE
        Assert.Contains("UiText.Role.Title", body);
        Assert.Contains("UiText.Role.Tag", body);
        // Wider for the ramp's rows; the old widths under the switch.
        Assert.Contains("UiText.Old ? 640f * k : 810f * MathF.Max(k, RowPx / (float)UiType.Value)", points);
        Assert.Contains("_labelColumn = UiText.Old ? 250f : MathF.Ceiling(LongestRowLabel(labels) + 0.8f * RowPx);", points);   // review C2 (the longest label, "Capturing: Enemy", plus the inset, at the rows' own size), N2 (the old column unscaled)
        Assert.Contains("UiText.Old ? 90f : 124f * RowPx / UiType.Value", points);
        // Group headers are ramp headers (the old 20-unit row face behind the switch).
        Assert.Contains("UiText.Apply(l, UiText.Role.Header)", points);
    }

    [Fact]
    public void Capture_aid_opens_the_points_panel_and_is_documented()
    {
        Assert.Contains("case \"hud-edit-points\": case \"hud-edit-points-end\":", Read("client/FrontEnd/FrontEndView.cs"));
        Assert.Contains("EditDemo is \"points\" or \"points-end\"", Read("client/NetworkView.HudOptions.cs"));
        Assert.Contains("pv.DemoPoints(pointsEnd)", Read("client/FrontEnd/OptionsView.Hud.cs"));
        Assert.Contains("--menu-screen hud-edit-points", Read("docs/commands.md"));
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }
}
