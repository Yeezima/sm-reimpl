using SmClient.Looks;
using W = SmClient.Looks.DeathCursor.Want;

namespace SmNet.Tests;

/// <summary>
/// Owner 2026-12-05 ("press spacebar to toggle mouse movement in the death screen, default to mouse being shown, space bar to orbit with mouse"): the Classic death screen's cursor and camera
/// orbit (<see cref="DeathCursor"/>), and the game view's wiring of it (source pins).
/// </summary>
public class DeathCursorTests
{
    [Fact]
    public void Each_death_starts_with_the_cursor_shown_and_Space_toggles_the_orbit()
    {
        var c = new DeathCursor();
        Assert.Equal(W.Leave, c.Step(false, false, false));   // alive: nothing
        Assert.Equal(W.Leave, c.Step(false, true, false));    // dead, the screen not up yet (the card's short delay): the mouse stays captured
        Assert.Equal(W.Free, c.Step(true, true, false));      // the screen comes up: the cursor is shown
        Assert.True(c.CursorActive);
        Assert.Equal(DeathCursor.OrbitWords, c.Hint(true));
        Assert.Equal(W.Leave, c.Step(true, true, false));     // no change while it stays
        Assert.True(c.Toggle(true, out var change));          // Space: the mouse orbits
        Assert.Equal(W.Capture, change);
        Assert.False(c.CursorActive);
        Assert.Equal(DeathCursor.ShowCursorWords, c.Hint(true));
        Assert.Equal(W.Leave, c.Step(true, true, false));
        Assert.True(c.Toggle(true, out change));              // Space again: the cursor
        Assert.Equal(W.Free, change);
        Assert.True(c.CursorActive);
        Assert.Equal(W.Capture, c.Step(false, false, false)); // the respawn: captured again
        Assert.False(c.CursorActive);
        Assert.Equal("", c.Hint(true));
    }

    [Fact]
    public void Orbiting_at_the_respawn_needs_no_change_and_the_next_death_shows_the_cursor_again()
    {
        var c = new DeathCursor();
        c.Step(true, true, false);
        c.Toggle(true, out _);                                 // orbiting (captured)
        Assert.Equal(W.Leave, c.Step(false, false, false));    // respawn: already captured
        Assert.Equal(W.Free, c.Step(true, true, false));       // next death: the cursor again
        Assert.False(c.Orbit);
    }

    [Fact]
    public void The_scoreboard_recaptures_and_a_return_within_the_same_death_keeps_the_choice()
    {
        var c = new DeathCursor();
        c.Step(true, true, false);
        Assert.Equal(W.Capture, c.Step(false, true, false));   // the scoreboard opens: captured as before
        Assert.Equal(W.Free, c.Step(true, true, false));       // back: the cursor
        c.Toggle(true, out _);
        Assert.Equal(W.Leave, c.Step(false, true, false));     // scoreboard while orbiting: already captured
        Assert.Equal(W.Capture, c.Step(true, true, false));    // back within the same death: still orbiting
        Assert.True(c.Orbit);
    }

    [Fact]
    public void The_armory_and_Hide_HUD_take_the_mouse_over()
    {
        var c = new DeathCursor();
        c.Step(true, true, false);
        Assert.Equal(W.Leave, c.Step(false, true, true));      // the armory opens: it frees the mouse itself (and captures it on closing)
        Assert.Equal(W.Free, c.Step(true, true, false));       // closed again, still dead: the cursor
        Assert.Equal(W.Capture, c.Step(false, true, false));   // Hide HUD: captured, the mouse orbits as before this change
        Assert.False(c.Toggle(true, out var change));          // Space does nothing then
        Assert.Equal(W.Leave, change);
        Assert.False(c.CursorActive);
    }

    [Fact]
    public void Without_the_orbit_Space_does_nothing_and_no_hint_is_shown()
    {
        var c = new DeathCursor();
        c.Step(true, true, false);
        Assert.False(c.Toggle(false, out var change));
        Assert.Equal(W.Leave, change);
        Assert.True(c.CursorActive);
        Assert.Equal("", c.Hint(false));
    }

    /// <summary>The game view's wiring, word for word: Space is taken before the spawn keys, a free cursor's click picks a row and never captures the mouse, Hide HUD keeps the orbit.</summary>
    [Fact]
    public void The_game_view_wires_the_cursor()
    {
        string client = Path.Combine(HudRedrawTests.RepoRoot(), "client");
        string view = File.ReadAllText(Path.Combine(client, "NetworkView.cs"));
        Assert.True(view.IndexOf("if (DeathCursorInput(e)) return;", StringComparison.Ordinal) is var a && a > 0 && a < view.IndexOf("if (SpawnChoiceInput(e)) return;", StringComparison.Ordinal));
        Assert.Contains("!ModelViewer.TestWindow && !_deathCursor.CursorActive)", view);
        string ds = File.ReadAllText(Path.Combine(client, "NetworkView.DeathScreen.cs"));
        Assert.Contains("ApplyDeathMouse(_deathCursor.Step(show && HudShown && DsHuman && !_bot && _demoPlayback is null, dead, PickerOpen || PickerBusy || _pickerWanted));", ds);
        Assert.Contains("e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Space }", ds);
        Assert.Contains("if (!_deathCursor.Toggle(!NoDeathOrbit, out var change)) return false;", ds);
        Assert.Contains("_spawnWanted = list.Rows[n].Choice;", ds);
        Assert.Contains("MouseButton.WheelUp or MouseButton.WheelDown", ds);
        Assert.Contains("_deathView.OldPositions = OldDeathPositions;", ds);
        Assert.Contains("DeathArgs.Contains(\"--old-death-positions\")", ds);
        // The death camera's mouse orbit needs the captured mouse (the cursor mode never orbits).
        Assert.Contains("e is InputEventMouseMotion deadMotion && MouseCaptured && OwnDead", view);
    }
}
