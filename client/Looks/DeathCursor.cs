namespace SmClient.Looks;

/// <summary>
/// The mouse on the Classic death screen (owner 2026-12-05: "press spacebar to toggle mouse movement in the death screen, default to mouse being shown, space bar to orbit with mouse"), engine-free.
/// While the screen is up with the HUD shown the cursor is free and visible by default: the spawn rows and ARMORY take clicks and the mouse does not orbit the death camera. Space toggles: the
/// mouse is captured and orbits the camera; Space again frees the cursor. Each death starts with the cursor shown (a return from the scoreboard within the same death keeps the choice). When the
/// screen goes (the respawn, the scoreboard, Hide HUD) the mouse is captured again as before; the armory manages the mouse itself while it is open. With <c>--no-death-orbit</c> Space does nothing
/// and no hint is shown (the cursor stays free). Hide HUD keeps the behaviour before this change (captured, the mouse orbits). The right stick orbits in both modes (not handled here).
/// </summary>
public sealed class DeathCursor
{
    public const string ToggleKey = "SPACE", OrbitWords = "ORBIT CAMERA", ShowCursorWords = "SHOW CURSOR";

    /// <summary>What the caller does with the mouse this frame: nothing, free it (visible), or capture it.</summary>
    public enum Want { Leave, Free, Capture }

    /// <summary>The screen is up (shown, with the HUD, for a human) this frame.</summary>
    public bool Up { get; private set; }
    /// <summary>The mouse orbits the death camera (captured) rather than showing the cursor.</summary>
    public bool Orbit { get; private set; }
    /// <summary>The cursor is free over the screen: the rows take clicks and a click elsewhere does not capture the mouse.</summary>
    public bool CursorActive => Up && !Orbit;

    bool _deathSeen;
    Want _applied = Want.Leave;   // the mode last asked for while up

    /// <summary>
    /// Once a frame. <paramref name="up"/>: the Classic screen is shown with the HUD for a human; <paramref name="dead"/>: the own player is dead; <paramref name="pickerOpen"/>: the armory is open or
    /// opening (it frees and captures the mouse itself). Returns the change to make (<see cref="Want.Leave"/> when nothing changes this frame).
    /// </summary>
    public Want Step(bool up, bool dead, bool pickerOpen)
    {
        if (!dead) _deathSeen = false;
        else if (!_deathSeen) { _deathSeen = true; Orbit = false; }   // each death starts with the cursor shown
        bool wasUp = Up;
        Up = up;
        if (up)
        {
            var want = Orbit ? Want.Capture : Want.Free;
            if (wasUp && want == _applied) return Want.Leave;
            _applied = want;
            return want;
        }
        if (!wasUp) return Want.Leave;
        var had = _applied;
        _applied = Want.Leave;
        return had == Want.Free && !pickerOpen ? Want.Capture : Want.Leave;   // captured again as before (the armory manages the mouse itself)
    }

    /// <summary>
    /// The toggle key was pressed. True when it was taken (the screen up and the orbit allowed): the mode flips and the returned change is to be made at once (<paramref name="change"/>).
    /// </summary>
    public bool Toggle(bool orbitAllowed, out Want change)
    {
        change = Want.Leave;
        if (!Up || !orbitAllowed) return false;
        Orbit = !Orbit;
        change = _applied = Orbit ? Want.Capture : Want.Free;
        return true;
    }

    /// <summary>The hint's words under the spawn list (what the key does now); empty when the screen is down or the orbit is off.</summary>
    public string Hint(bool orbitAllowed) => !Up || !orbitAllowed ? "" : Orbit ? ShowCursorWords : OrbitWords;
}
