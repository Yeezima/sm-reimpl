using SmClient;
using SmSim;

namespace SmNet.Tests;

/// <summary>
/// ui/keybinds (the owner's request 2026-10-31; engine-free, client/Controls/ControlBindings.cs): the defaults are today's bindings, conflicts are resolved by swap or replace, the file
/// loads and saves, and a remapped action drives the same input bits the old hard-coded key did.
/// </summary>
public class ControlBindingsTests
{
    static BindingSet Fresh() => BindingSet.Defaults();

    /// <summary>No input is held by two actions of a device unless the two may share it (camera-flip-1213: only the shoulder flip and the orbital strike; review N3).</summary>
    static void AssertNoForbiddenDoubles(BindingSet s, BindDevice device)
    {
        var holders = ControlActions.For(device, true).SelectMany(a => s.Inputs(device, a.Action).Select(i => (Input: i, a.Action))).GroupBy(x => x.Input);
        foreach (var g in holders)
        {
            var acts = g.Select(x => x.Action).ToList();
            for (int i = 0; i < acts.Count; i++)
                for (int j = i + 1; j < acts.Count; j++)
                    Assert.True(ControlActions.MayShare(acts[i], acts[j]), $"{g.Key} held by {acts[i]} and {acts[j]}");
        }
    }

    static (float X, float Y, InputButtons Buttons) Sample(BindingSet set, BindDevice device, IEnumerable<string> down, bool captured = true)
    {
        var pressed = down.ToHashSet();
        var s = BindingSet.Sample(a => set.Inputs(device, a).Any(pressed.Contains), captured, includeMove: device == BindDevice.Keyboard);
        return (s.X, s.Y, s.Buttons);
    }

    // ---- defaults ----

    [Fact]
    public void The_keyboard_defaults_are_the_documented_keys()
    {
        var s = Fresh();
        string K(GameAction a, int slot = 0) => s.Get(BindDevice.Keyboard, a, slot) ?? "";
        Assert.Equal(new[] { "Key:W", "Key:S", "Key:A", "Key:D" }, new[] { K(GameAction.MoveForward), K(GameAction.MoveBack), K(GameAction.MoveLeft), K(GameAction.MoveRight) });
        Assert.Equal("Key:Shift", K(GameAction.Sprint));
        Assert.Equal("Mouse:Left", K(GameAction.Fire));
        Assert.Equal("Key:Ctrl", K(GameAction.Aim));
        Assert.Equal("Mouse:Right", K(GameAction.Melee)); Assert.Equal("Key:V", K(GameAction.Melee, 1));
        Assert.Equal("Key:F", K(GameAction.StunStrike));
        Assert.Equal("Key:Space", K(GameAction.Jump));
        Assert.Equal("Key:G", K(GameAction.Grenade)); Assert.Equal("Key:R", K(GameAction.Reload)); Assert.Equal("Key:E", K(GameAction.Use));
        Assert.Equal(new[] { "Key:Key1", "Key:Key2", "Key:Key3" }, new[] { K(GameAction.Weapon1), K(GameAction.Weapon2), K(GameAction.Weapon3) });
        Assert.Equal("Key:X", K(GameAction.NextWeapon)); Assert.Equal("Mouse:Wheel", K(GameAction.NextWeapon, 1));
        Assert.Equal("Key:Tab", K(GameAction.Scoreboard));
        Assert.Equal("Key:T", K(GameAction.Stab));   // classic-stab-on-t: T is the sword stab; the voice call has no default key (Musou Mode reads T for it from the stab action)
        Assert.Equal("", K(GameAction.Shout));
    }

    // ---- zoom-steps-1201 (owner 2026-12-01: "a new rebindable 'Zoom cycle' key, default middle mouse") ----

    [Fact]
    public void Zoom_cycle_is_middle_mouse_on_the_keyboard_and_r3_on_the_pad()
    {
        var s = Fresh();
        Assert.Equal("Mouse:Middle", s.Get(BindDevice.Keyboard, GameAction.ZoomCycle, 0));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.ZoomCycle, 1));
        Assert.Equal("Pad:RightStick", s.Get(BindDevice.Controller, GameAction.ZoomCycle, 0));
        // Middle mouse was free: no other default action holds it, and it is not reserved.
        Assert.Equal([GameAction.ZoomCycle], s.ActionsFor(BindDevice.Keyboard, "Mouse:Middle"));
        Assert.Null(BindingSet.Reserved(BindDevice.Keyboard, "Mouse:Middle"));
        // The keyboard screen lists it (it was controller-only before); it presses no simulation button (client-only camera).
        var info = ControlActions.Info(GameAction.ZoomCycle);
        Assert.True(info.Keyboard && info.Controller && !info.ExtendedOnly);
        Assert.Equal(InputButtons.None, info.Buttons);
        Assert.Contains(ControlActions.For(BindDevice.Keyboard, extended: false), a => a.Action == GameAction.ZoomCycle);
        Assert.Equal(InputButtons.None, Sample(s, BindDevice.Keyboard, ["Mouse:Middle"]).Buttons);
    }

    [Fact]
    public void A_version_1_file_gets_middle_mouse_for_zoom_cycle_where_free()
    {
        // A version 1 file saved Zoom cycle's keyboard slots empty (there was no keyboard row): it gets the default.
        var v1 = BindingSet.FromJson("""{ "version": 1, "keyboard": { "ZoomCycle": [null, null], "Reload": ["Key:K", null] } }""", out var notes);
        Assert.Equal("Mouse:Middle", v1.Get(BindDevice.Keyboard, GameAction.ZoomCycle, 0));
        Assert.Equal("Key:K", v1.Get(BindDevice.Keyboard, GameAction.Reload, 0));
        Assert.Empty(notes);
        // A version 1 file that gave middle mouse to another action keeps it there; Zoom cycle stays unbound, with a note.
        var taken = BindingSet.FromJson("""{ "version": 1, "keyboard": { "ZoomCycle": [null, null], "Jump": ["Key:Space", "Mouse:Middle"] } }""", out var takenNotes);
        Assert.Equal("Mouse:Middle", taken.Get(BindDevice.Keyboard, GameAction.Jump, 1));
        Assert.Null(taken.Get(BindDevice.Keyboard, GameAction.ZoomCycle, 0));
        Assert.Single(takenNotes);
        // A version 2 file that cleared Zoom cycle keeps it cleared (the player's choice), and a saved set round-trips.
        var cleared = Fresh();
        cleared.Clear(BindDevice.Keyboard, GameAction.ZoomCycle, 0);
        var back = BindingSet.FromJson(cleared.ToJson(), out _);
        Assert.Null(back.Get(BindDevice.Keyboard, GameAction.ZoomCycle, 0));
        Assert.Contains("\"version\": 3", cleared.ToJson());   // camera-flip-1213: version 3 adds the modes
    }

    [Fact]
    public void The_controller_defaults_are_the_sm1_layout_of_the_binding_table()
    {
        var s = Fresh();
        string P(GameAction a) => s.Get(BindDevice.Controller, a, 0) ?? "";
        Assert.Equal("Pad:LT", P(GameAction.Aim)); Assert.Equal("Pad:RT", P(GameAction.Fire));
        Assert.Equal("Pad:LeftShoulder", P(GameAction.Grenade)); Assert.Equal("Pad:RightShoulder", P(GameAction.Reload));
        Assert.Equal("Pad:X", P(GameAction.Melee)); Assert.Equal("Pad:Y", P(GameAction.StunStrike));
        Assert.Equal("Pad:B", P(GameAction.Use)); Assert.Equal("Pad:A", P(GameAction.Jump));
        Assert.Equal("Pad:LeftStick", P(GameAction.Sprint)); Assert.Equal("Pad:RightStick", P(GameAction.ZoomCycle)); Assert.Equal("Pad:Back", P(GameAction.Scoreboard));
        // The weapon-swap buttons are the table's D-pad rows (GamepadRules.WeaponSwap).
        Assert.Equal(InputButtons.SlotPistol, GamepadRules.WeaponSwap(PadControl.DpadUp)); Assert.Equal("Pad:DpadUp", P(GameAction.Weapon1));
        Assert.Equal(InputButtons.SlotPrimary, GamepadRules.WeaponSwap(PadControl.DpadRight)); Assert.Equal("Pad:DpadRight", P(GameAction.Weapon2));
        Assert.Equal(InputButtons.SlotSecond, GamepadRules.WeaponSwap(PadControl.DpadDown)); Assert.Equal("Pad:DpadDown", P(GameAction.Weapon3));
    }

    [Theory]
    [InlineData(BindDevice.Keyboard)]
    [InlineData(BindDevice.Controller)]
    public void No_default_input_is_used_twice_and_none_is_reserved(BindDevice device)
    {
        var s = Fresh();
        // camera-flip-1213: the shoulder flip and Warfront's orbital strike share D-pad left on purpose (ControlActions.MayShare); every other default input is used once.
        AssertNoForbiddenDoubles(s, device);
        var all = ControlActions.For(device, true).SelectMany(a => s.Inputs(device, a.Action)).ToList();
        Assert.All(all, i => Assert.Null(BindingSet.Reserved(device, i)));
        Assert.True(s.IsDefault(device));
    }

    [Fact]
    public void Every_action_with_a_button_has_its_own_bit()
    {
        var bits = ControlActions.All.Where(a => a.Buttons != InputButtons.None).Select(a => a.Buttons).ToList();
        Assert.Equal(bits.Count, bits.Distinct().Count());
        Assert.All(bits, b => Assert.Equal(1, System.Numerics.BitOperations.PopCount((uint)b)));
    }

    // ---- conflicts ----

    [Fact]
    public void A_free_input_binds_and_clear_empties_the_slot()
    {
        var s = Fresh();
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Reload, 1, "Key:K"));
        Assert.Equal("Key:K", s.Get(BindDevice.Keyboard, GameAction.Reload, 1));
        Assert.False(s.IsDefault(BindDevice.Keyboard));
        s.Clear(BindDevice.Keyboard, GameAction.Reload, 1);
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Reload, 1));
        Assert.True(s.IsDefault(BindDevice.Keyboard));
    }

    [Fact]
    public void A_used_input_is_reported_and_replace_unbinds_the_other_action()
    {
        var s = Fresh();
        var conflict = s.FindConflict(BindDevice.Keyboard, GameAction.Reload, 0, "Key:G");
        Assert.Equal((GameAction.Grenade, 0), conflict);
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Reload, 0, "Key:G", ConflictChoice.Replace));
        Assert.Equal("Key:G", s.Get(BindDevice.Keyboard, GameAction.Reload, 0));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Grenade, 0));
        Assert.Single(s.ActionsFor(BindDevice.Keyboard, "Key:G"));
    }

    [Fact]
    public void Swap_gives_the_other_action_the_old_input()
    {
        var s = Fresh();
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Reload, 0, "Key:G", ConflictChoice.Swap));
        Assert.Equal("Key:G", s.Get(BindDevice.Keyboard, GameAction.Reload, 0));
        Assert.Equal("Key:R", s.Get(BindDevice.Keyboard, GameAction.Grenade, 0));
        Assert.Single(s.ActionsFor(BindDevice.Keyboard, "Key:R"));
        Assert.Single(s.ActionsFor(BindDevice.Keyboard, "Key:G"));
    }

    [Fact]
    public void The_two_slots_of_one_action_never_hold_the_same_input()
    {
        var s = Fresh();
        // Melee: slot 0 right mouse, slot 1 V. Binding V to slot 0 swaps the slots.
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Melee, 0, "Key:V", ConflictChoice.Swap));
        Assert.Equal("Key:V", s.Get(BindDevice.Keyboard, GameAction.Melee, 0));
        Assert.Equal("Mouse:Right", s.Get(BindDevice.Keyboard, GameAction.Melee, 1));
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Melee, 1, "Key:V", ConflictChoice.Replace));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Melee, 0));
    }

    [Fact]
    public void Swap_with_an_empty_slot_leaves_the_other_action_unbound()
    {
        var s = Fresh();
        Assert.True(s.Assign(BindDevice.Controller, GameAction.NextWeapon, 0, "Pad:A", ConflictChoice.Swap));   // NextWeapon had nothing on the pad
        Assert.Null(s.Get(BindDevice.Controller, GameAction.Jump, 0));
        Assert.Equal("Pad:A", s.Get(BindDevice.Controller, GameAction.NextWeapon, 0));
    }

    [Theory]
    [InlineData(BindDevice.Keyboard, "Key:Escape")]
    [InlineData(BindDevice.Keyboard, "Key:F1")]
    [InlineData(BindDevice.Keyboard, "Pad:A")]
    [InlineData(BindDevice.Keyboard, "Key:F3")]   // polish pass P1: the performance readout
    [InlineData(BindDevice.Controller, "Pad:Start")]
    [InlineData(BindDevice.Controller, "Key:W")]
    [InlineData(BindDevice.Keyboard, "")]
    [InlineData(BindDevice.Keyboard, "Key:")]
    [InlineData(BindDevice.Keyboard, "Key:W;")]
    public void Reserved_and_foreign_inputs_are_refused(BindDevice device, string input)
    {
        var s = Fresh();
        Assert.NotNull(BindingSet.Reserved(device, input));
        Assert.False(s.Assign(device, GameAction.Fire, 0, input));
        Assert.True(s.IsDefault(device));
    }

    [Fact]
    public void Slots_that_do_not_exist_are_refused()
    {
        var s = Fresh();
        Assert.False(s.Assign(BindDevice.Controller, GameAction.Fire, 1, "Pad:A"));
        Assert.False(s.Assign(BindDevice.Keyboard, GameAction.Fire, 2, "Key:Z"));
    }

    [Fact]
    public void Reset_restores_one_device_only()
    {
        var s = Fresh();
        s.Assign(BindDevice.Keyboard, GameAction.Reload, 0, "Key:Z");
        s.Assign(BindDevice.Controller, GameAction.Reload, 0, "Pad:A");
        s.ResetDevice(BindDevice.Keyboard);
        Assert.True(s.IsDefault(BindDevice.Keyboard));
        Assert.False(s.IsDefault(BindDevice.Controller));
        s.ResetDevice(BindDevice.Controller);
        Assert.True(s.IsDefault(BindDevice.Controller));
    }

    [Fact]
    public void The_two_devices_do_not_conflict_with_each_other()
    {
        var s = Fresh();
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Fire, 1, "Key:Z"));
        Assert.Equal("Pad:RT", s.Get(BindDevice.Controller, GameAction.Fire, 0));
    }

    // ---- saving ----

    static string TempDir() => Path.Combine(Path.GetTempPath(), "sm-reimpl-tests", "controls-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void A_changed_set_saves_and_loads_back()
    {
        string dir = TempDir();
        try
        {
            var s = Fresh();
            s.Assign(BindDevice.Keyboard, GameAction.Reload, 0, "Key:Q");
            s.Clear(BindDevice.Keyboard, GameAction.Melee, 1);
            s.Assign(BindDevice.Controller, GameAction.Jump, 0, "Pad:RightShoulder", ConflictChoice.Swap);
            Assert.Null(s.Save(dir));
            Assert.True(File.Exists(Path.Combine(dir, BindingSet.FileName)));
            var back = BindingSet.Load(dir, out var notes);
            Assert.Empty(notes);
            Assert.Equal("Key:Q", back.Get(BindDevice.Keyboard, GameAction.Reload, 0));
            Assert.Null(back.Get(BindDevice.Keyboard, GameAction.Melee, 1));
            Assert.Equal("Mouse:Right", back.Get(BindDevice.Keyboard, GameAction.Melee, 0));
            Assert.Equal("Pad:RightShoulder", back.Get(BindDevice.Controller, GameAction.Jump, 0));
            Assert.Equal("Pad:A", back.Get(BindDevice.Controller, GameAction.Reload, 0));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_set_equal_to_the_defaults_leaves_no_file()
    {
        string dir = TempDir();
        try
        {
            var s = Fresh();
            s.Assign(BindDevice.Keyboard, GameAction.Reload, 0, "Key:Q");
            Assert.Null(s.Save(dir));
            Assert.True(File.Exists(Path.Combine(dir, BindingSet.FileName)));
            s.ResetDevice(BindDevice.Keyboard);
            Assert.Null(s.Save(dir));
            Assert.False(File.Exists(Path.Combine(dir, BindingSet.FileName)));
            Assert.True(BindingSet.Load(dir, out _).IsDefault(BindDevice.Keyboard));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_missing_or_unreadable_file_gives_the_defaults()
    {
        Assert.True(BindingSet.Load(TempDir(), out var none).IsDefault(BindDevice.Keyboard));
        Assert.Empty(none);
        var broken = BindingSet.FromJson("{ not json", out var notes);
        Assert.True(broken.IsDefault(BindDevice.Keyboard) && broken.IsDefault(BindDevice.Controller));
        Assert.Single(notes);
        Assert.True(BindingSet.FromJson("[1,2]", out _).IsDefault(BindDevice.Keyboard));
        Assert.True(BindingSet.FromJson("", out _).IsDefault(BindDevice.Keyboard));
    }

    [Fact]
    public void Bad_entries_are_dropped_and_doubles_are_kept_once()
    {
        const string json = """
            { "version": 1,
              "keyboard": { "Fire": ["Key:Z", null], "Reload": ["Key:Z", "Key:Escape"], "Nonsense": ["Key:Q"], "Jump": ["Pad:A"] },
              "controller": { "Fire": ["Key:W"], "Aim": ["Pad:Start"] } }
            """;
        var s = BindingSet.FromJson(json, out var notes);
        Assert.Equal("Key:Z", s.Get(BindDevice.Keyboard, GameAction.Fire, 0));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Reload, 0));   // Z is Fire's already
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Reload, 1));   // Esc is reserved
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Jump, 0));     // a pad input on the keyboard table
        Assert.Null(s.Get(BindDevice.Controller, GameAction.Fire, 0));
        Assert.Null(s.Get(BindDevice.Controller, GameAction.Aim, 0));
        Assert.NotEmpty(notes);
        // Whatever was read is a consistent table: no input twice (but the pair that may share one, camera-flip-1213), nothing reserved.
        foreach (var device in new[] { BindDevice.Keyboard, BindDevice.Controller })
        {
            AssertNoForbiddenDoubles(s, device);
        }
    }

    [Fact]
    public void Actions_missing_from_the_file_keep_their_defaults()
    {
        var s = BindingSet.FromJson("""{ "version": 1, "keyboard": { "Reload": ["Key:Q", null] } }""", out _);
        Assert.Equal("Key:Q", s.Get(BindDevice.Keyboard, GameAction.Reload, 0));
        Assert.Equal("Mouse:Left", s.Get(BindDevice.Keyboard, GameAction.Fire, 0));
        Assert.True(s.IsDefault(BindDevice.Controller));
    }

    // ---- executions X1 (owner 2026-11-25: "Q, gamepad unbound") ----

    [Fact]
    public void Execute_is_q_on_the_keyboard_unbound_on_the_pad_and_extended_only()
    {
        var s = Fresh();
        Assert.Equal("Key:Q", s.Get(BindDevice.Keyboard, GameAction.Execute, 0));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.Execute, 1));
        Assert.Null(s.Get(BindDevice.Controller, GameAction.Execute, 0));
        var info = ControlActions.Info(GameAction.Execute);
        Assert.Equal(InputButtons.Execute, info.Buttons);
        Assert.True(info.ExtendedOnly && info.Keyboard && info.Controller && info.NeedsCapture);
        Assert.DoesNotContain(ControlActions.For(BindDevice.Keyboard, extended: false), a => a.Action == GameAction.Execute);
        Assert.Equal(21, (int)GameAction.Execute);   // appended after Stab: the saved numbers of every older action stay (HUD options' Hide HUD comes after it)
        Assert.Equal(InputButtons.Execute, Sample(s, BindDevice.Keyboard, ["Key:Q"]).Buttons);
        Assert.NotEqual(InputButtons.Melee, InputButtons.Execute);   // its own action, never a melee input
    }

    // ---- HUD options (owner 2026-12-01: Hide HUD, default F10, rebindable under Interface) ----

    [Fact]
    public void Hide_hud_is_f10_on_the_keyboard_under_interface_and_appended_last()
    {
        var s = Fresh();
        Assert.Equal("Key:F10", s.Get(BindDevice.Keyboard, GameAction.HideHud, 0));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.HideHud, 1));
        var info = ControlActions.Info(GameAction.HideHud);
        Assert.Equal("Interface", info.Group);
        Assert.Equal(InputButtons.None, info.Buttons);   // client only: no sim input
        Assert.True(info.Keyboard && !info.Controller && !info.ExtendedOnly);
        Assert.Contains(ControlActions.For(BindDevice.Keyboard, extended: false), a => a.Action == GameAction.HideHud);
        Assert.True(GameAction.HideHud < GameAction.FlipShoulder && GameAction.FlipShoulder < GameAction.OrbitalStrike);   // camera-flip-1213 appended after it
        Assert.Equal(GameAction.OrbitalStrike, Enum.GetValues<GameAction>().Last());
        Assert.Null(BindingSet.Reserved(BindDevice.Keyboard, "Key:F10"));
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.HideHud, 0, "Key:H"));
        Assert.Equal("Key:H", s.Get(BindDevice.Keyboard, GameAction.HideHud, 0));
        // An old controls.json without it takes F10 where the file left it free, and none where the file bound F10 itself.
        var loaded = BindingSet.FromJson("""{ "version": 1, "keyboard": { "Reload": ["Key:R", null] } }""", out var notes);
        Assert.Equal("Key:F10", loaded.Get(BindDevice.Keyboard, GameAction.HideHud, 0));
        Assert.Empty(notes);
        var taken = BindingSet.FromJson("""{ "version": 1, "keyboard": { "Reload": ["Key:F10", null] } }""", out var takenNotes);
        Assert.Equal("Key:F10", taken.Get(BindDevice.Keyboard, GameAction.Reload, 0));
        Assert.Null(taken.Get(BindDevice.Keyboard, GameAction.HideHud, 0));
        Assert.Single(takenNotes);
    }

    /// <summary>A controls.json saved before executions (no Execute entry) loads exactly as it was saved; Execute takes Q only where the file left it free.</summary>
    [Fact]
    public void An_old_controls_file_loads_unchanged()
    {
        var old = Fresh();
        old.Assign(BindDevice.Keyboard, GameAction.Melee, 1, "Key:B");
        old.Assign(BindDevice.Controller, GameAction.Jump, 0, "Pad:RightShoulder", ConflictChoice.Swap);
        var json = System.Text.Json.Nodes.JsonNode.Parse(old.ToJson())!.AsObject();
        json["keyboard"]!.AsObject().Remove("Execute");
        json["controller"]!.AsObject().Remove("Execute");
        var loaded = BindingSet.FromJson(json.ToJsonString(), out var notes);
        Assert.Empty(notes);
        foreach (var device in new[] { BindDevice.Keyboard, BindDevice.Controller })
            foreach (var info in ControlActions.All.Where(a => a.Action != GameAction.Execute))
                for (int i = 0; i < BindingSet.Slots(device); i++)
                    Assert.Equal(old.Get(device, info.Action, i), loaded.Get(device, info.Action, i));
        Assert.Equal("Key:Q", loaded.Get(BindDevice.Keyboard, GameAction.Execute, 0));
        Assert.Null(loaded.Get(BindDevice.Controller, GameAction.Execute, 0));

        // An old file that bound Q itself keeps it there; Execute is left unbound (with a note), never the other way round.
        var taken = BindingSet.FromJson("""{ "version": 1, "keyboard": { "Grenade": ["Key:Q", null], "Reload": ["Key:R", null] } }""", out var takenNotes);
        Assert.Equal("Key:Q", taken.Get(BindDevice.Keyboard, GameAction.Grenade, 0));
        Assert.Null(taken.Get(BindDevice.Keyboard, GameAction.Execute, 0));
        Assert.Single(takenNotes);
    }

    // ---- a remapped action drives the same input bits ----

    [Fact]
    public void The_default_inputs_make_the_bits_the_old_keys_made()
    {
        var s = Fresh();
        Assert.Equal((0f, 1f, InputButtons.Sprint), Sample(s, BindDevice.Keyboard, ["Key:W", "Key:Shift"]));
        Assert.Equal((1f, 0f, InputButtons.Fire), Sample(s, BindDevice.Keyboard, ["Key:D", "Mouse:Left"]));
        Assert.Equal((-1f, -1f, InputButtons.None), Sample(s, BindDevice.Keyboard, ["Key:A", "Key:S"]));
        Assert.Equal(InputButtons.Melee, Sample(s, BindDevice.Keyboard, ["Mouse:Right"]).Buttons);
        Assert.Equal(InputButtons.Melee, Sample(s, BindDevice.Keyboard, ["Key:V"]).Buttons);   // the second binding is the same button
        Assert.Equal(InputButtons.MeleeHeavy, Sample(s, BindDevice.Keyboard, ["Key:F"]).Buttons);
        Assert.Equal(InputButtons.Aim | InputButtons.Jump | InputButtons.Reload | InputButtons.Grenade, Sample(s, BindDevice.Keyboard, ["Key:Ctrl", "Key:Space", "Key:R", "Key:G"]).Buttons);
        Assert.Equal(InputButtons.SlotPistol | InputButtons.SlotPrimary | InputButtons.SlotSecond, Sample(s, BindDevice.Keyboard, ["Key:Key1", "Key:Key2", "Key:Key3"]).Buttons);
        Assert.Equal(InputButtons.Switch, Sample(s, BindDevice.Keyboard, ["Key:X"]).Buttons);
    }

    [Fact]
    public void A_remapped_action_drives_the_same_bit_and_the_old_input_does_nothing()
    {
        var s = Fresh();
        s.Assign(BindDevice.Keyboard, GameAction.Fire, 0, "Key:Z");
        s.Assign(BindDevice.Keyboard, GameAction.Reload, 0, "Mouse:Left", ConflictChoice.Replace);
        Assert.Equal(InputButtons.Fire, Sample(s, BindDevice.Keyboard, ["Key:Z"]).Buttons);
        Assert.Equal(InputButtons.Reload, Sample(s, BindDevice.Keyboard, ["Mouse:Left"]).Buttons);
        Assert.Equal(InputButtons.None, Sample(s, BindDevice.Keyboard, ["Key:R"]).Buttons);
    }

    [Fact]
    public void Remapped_movement_gives_the_same_axes()
    {
        var s = Fresh();
        s.Assign(BindDevice.Keyboard, GameAction.MoveForward, 0, "Key:I");
        s.Assign(BindDevice.Keyboard, GameAction.MoveRight, 1, "Key:L");
        Assert.Equal((0f, 1f, InputButtons.None), Sample(s, BindDevice.Keyboard, ["Key:I"]));
        Assert.Equal((1f, 0f, InputButtons.None), Sample(s, BindDevice.Keyboard, ["Key:L"]));
        Assert.Equal((0f, 0f, InputButtons.None), Sample(s, BindDevice.Keyboard, ["Key:W"]));   // W is free now and does nothing
    }

    [Fact]
    public void The_charge_inputs_follow_the_bound_actions()
    {
        // The charge is sprint + forward + stun strike (the sim reads these bits); with all three remapped the same bits and the forward axis are sent.
        var s = Fresh();
        s.Assign(BindDevice.Keyboard, GameAction.Sprint, 0, "Key:Capslock");
        s.Assign(BindDevice.Keyboard, GameAction.MoveForward, 0, "Key:I");
        s.Assign(BindDevice.Keyboard, GameAction.StunStrike, 0, "Key:H");
        var sample = Sample(s, BindDevice.Keyboard, ["Key:Capslock", "Key:I", "Key:H"]);
        Assert.Equal(1f, sample.Y);
        Assert.Equal(InputButtons.Sprint | InputButtons.MeleeHeavy, sample.Buttons);
        // And the old keys no longer make a charge.
        var old = Sample(s, BindDevice.Keyboard, ["Key:Shift", "Key:W", "Key:F"]);
        Assert.Equal((0f, InputButtons.None), (old.Y, old.Buttons));
    }

    [Fact]
    public void Mouse_actions_need_the_mouse_captured_and_the_others_do_not()
    {
        var s = Fresh();
        var down = new[] { "Mouse:Left", "Key:Ctrl", "Key:F", "Key:G", "Key:X", "Mouse:Right", "Key:Shift", "Key:Space", "Key:R", "Key:Key2" };
        Assert.Equal(InputButtons.Sprint | InputButtons.Jump | InputButtons.Reload | InputButtons.SlotPrimary, Sample(s, BindDevice.Keyboard, down, captured: false).Buttons);
        Assert.Equal(InputButtons.Fire | InputButtons.Aim | InputButtons.Melee | InputButtons.MeleeHeavy | InputButtons.Grenade | InputButtons.Switch | InputButtons.Sprint | InputButtons.Jump | InputButtons.Reload | InputButtons.SlotPrimary,
            Sample(s, BindDevice.Keyboard, down, captured: true).Buttons);
    }

    [Fact]
    public void The_controller_samples_buttons_only_and_a_remapped_pad_button_drives_the_bit()
    {
        var s = Fresh();
        Assert.Equal((0f, 0f, InputButtons.Fire | InputButtons.Aim), Sample(s, BindDevice.Controller, ["Pad:RT", "Pad:LT"]));
        s.Assign(BindDevice.Controller, GameAction.Jump, 0, "Pad:LeftShoulder", ConflictChoice.Swap);
        Assert.Equal(InputButtons.Jump, Sample(s, BindDevice.Controller, ["Pad:LeftShoulder"]).Buttons);
        Assert.Equal(InputButtons.Grenade, Sample(s, BindDevice.Controller, ["Pad:A"]).Buttons);   // the swap gave A to the grenade
    }

    // ---- display ----

    [Theory]
    [InlineData("Key:W", "W")]
    [InlineData("Key:Key1", "1")]
    [InlineData("Key:Kp1", "Num 1")]
    [InlineData("Key:Capslock", "Caps Lock")]
    [InlineData("Mouse:Left", "Left mouse")]
    [InlineData("Mouse:Wheel", "Mouse wheel")]
    [InlineData("Pad:LeftShoulder", "LB")]
    [InlineData("Pad:RT", "RT")]
    [InlineData("Pad:DpadUp", "D-pad up")]
    public void Names_read_well(string input, string shown) => Assert.Equal(shown, BindingSet.Display(input));

    [Fact]
    public void An_empty_binding_shows_a_dash() => Assert.Equal("-", BindingSet.Display(null));

    // ---- survey-extras: the loading tips' binding tokens ----

    [Fact]
    public void The_loading_tips_tokens_show_the_players_current_keys()
    {
        var s = Fresh();
        Assert.Equal("Shift", ControlActions.TextTokenKey(s, "SPRINT"));
        Assert.Equal("Ctrl", ControlActions.TextTokenKey(s, "AIM_MODE"));
        Assert.Equal("R", ControlActions.TextTokenKey(s, "ABILITY_RELOAD"));
        Assert.Equal("Space", ControlActions.TextTokenKey(s, "ABILITY_CONTEXTMOTION"));
        Assert.Equal("G", ControlActions.TextTokenKey(s, "ABILITY_USEEQUIPMENT"));
        Assert.Equal("Right mouse", ControlActions.TextTokenKey(s, "ABILITY_MELEE"));
        Assert.Equal("F", ControlActions.TextTokenKey(s, "ABILITY_MELEE_HEAVY"));
        Assert.Null(ControlActions.TextTokenKey(s, "NOT_A_TOKEN"));
        Assert.True(s.Assign(BindDevice.Keyboard, GameAction.Sprint, 0, "Key:H"));   // a rebinding shows in the next tip
        Assert.Equal("H", ControlActions.TextTokenKey(s, "SPRINT"));
        s.Clear(BindDevice.Keyboard, GameAction.Sprint, 0);
        Assert.Null(ControlActions.TextTokenKey(s, "SPRINT"));   // unbound: the token stays as written
    }

    // ---- camera-flip-1213 (owner 2026-12-13): Flip camera shoulder (C, D-pad left; Toggle / Hold) and the pad's rebindable orbital strike ----

    [Fact]
    public void Flip_shoulder_is_c_and_dpad_left_after_aim_in_combat_with_a_toggle_default()
    {
        var s = Fresh();
        Assert.Equal("Key:C", s.Get(BindDevice.Keyboard, GameAction.FlipShoulder, 0));
        Assert.Null(s.Get(BindDevice.Keyboard, GameAction.FlipShoulder, 1));
        Assert.Equal("Pad:DpadLeft", s.Get(BindDevice.Controller, GameAction.FlipShoulder, 0));
        var info = ControlActions.Info(GameAction.FlipShoulder);
        Assert.Equal(("Flip camera shoulder", "Combat", "Shoulder flip mode"), (info.Label, info.Group, info.ModeLabel));
        Assert.True(info.Keyboard && info.Controller && !info.ExtendedOnly && info.HasMode);
        Assert.Equal(InputButtons.None, info.Buttons);   // client only: the camera, no sim input
        foreach (var device in new[] { BindDevice.Keyboard, BindDevice.Controller })
        {
            var order = ControlActions.For(device, extended: false).Select(a => a.Action).ToList();
            Assert.Equal(order.IndexOf(GameAction.Aim) + 1, order.IndexOf(GameAction.FlipShoulder));
        }
        Assert.Equal(ActionMode.Toggle, s.Mode(GameAction.FlipShoulder));
        Assert.True(s.ModesDefault);
        Assert.Equal([GameAction.FlipShoulder], s.ActionsFor(BindDevice.Keyboard, "Key:C"));   // C was free
        Assert.Null(BindingSet.Reserved(BindDevice.Keyboard, "Key:C"));
        Assert.Equal(InputButtons.None, Sample(s, BindDevice.Keyboard, ["Key:C"]).Buttons);
        // Only an action with a mode takes one.
        Assert.False(s.SetMode(GameAction.Aim, ActionMode.Hold));
        Assert.Equal(ActionMode.Toggle, s.Mode(GameAction.Aim));
    }

    [Fact]
    public void Orbital_strike_is_a_warfront_pad_action_on_dpad_left_that_shares_it_with_the_flip()
    {
        var s = Fresh();
        var info = ControlActions.Info(GameAction.OrbitalStrike);
        Assert.True(!info.Keyboard && info.Controller && info.ExtendedOnly && !info.HasMode);
        Assert.Equal("Pad:DpadLeft", s.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0));
        Assert.DoesNotContain(ControlActions.For(BindDevice.Controller, extended: false), a => a.Action == GameAction.OrbitalStrike);
        Assert.DoesNotContain(ControlActions.For(BindDevice.Keyboard, extended: true), a => a.Action == GameAction.OrbitalStrike);   // B stays a fixed order key
        Assert.True(ControlActions.MayShare(GameAction.FlipShoulder, GameAction.OrbitalStrike) && ControlActions.MayShare(GameAction.OrbitalStrike, GameAction.FlipShoulder));
        Assert.False(ControlActions.MayShare(GameAction.FlipShoulder, GameAction.Melee));
        // No conflict between the two; any other action is one.
        Assert.Null(s.FindConflict(BindDevice.Controller, GameAction.OrbitalStrike, 0, "Pad:DpadLeft"));
        Assert.Null(s.FindConflict(BindDevice.Controller, GameAction.FlipShoulder, 0, "Pad:DpadLeft"));
        Assert.NotNull(s.FindConflict(BindDevice.Controller, GameAction.Melee, 0, "Pad:DpadLeft"));
        // Rebinding the flip to a free input leaves the strike on D-pad left.
        var free = Fresh();
        Assert.True(free.Assign(BindDevice.Controller, GameAction.FlipShoulder, 0, "Pad:Guide"));
        Assert.Equal(("Pad:Guide", "Pad:DpadLeft"), (free.Get(BindDevice.Controller, GameAction.FlipShoulder, 0), free.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0)));
        // Review S1: a Swap with a used input never leaves Reload and the strike both on D-pad left (the next load would clear one): the strike follows the flip to RB, they share it there, nothing is lost.
        Assert.True(s.Assign(BindDevice.Controller, GameAction.FlipShoulder, 0, "Pad:RightShoulder", ConflictChoice.Swap));
        Assert.Equal(("Pad:RightShoulder", "Pad:DpadLeft", "Pad:RightShoulder"), (s.Get(BindDevice.Controller, GameAction.FlipShoulder, 0), s.Get(BindDevice.Controller, GameAction.Reload, 0), s.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0)));
        var reloaded = BindingSet.FromJson(s.ToJson(), out var reloadNotes);
        Assert.Empty(reloadNotes);
        foreach (var a in ControlActions.All)
            Assert.Equal(s.Get(BindDevice.Controller, a.Action, 0), reloaded.Get(BindDevice.Controller, a.Action, 0));
        // The mirror: a Swap of the strike onto Melee's X hands D-pad left to Melee and takes the flip along to X.
        var mirror = Fresh();
        Assert.True(mirror.Assign(BindDevice.Controller, GameAction.OrbitalStrike, 0, "Pad:X", ConflictChoice.Swap));
        Assert.Equal(("Pad:X", "Pad:DpadLeft", "Pad:X"), (mirror.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0), mirror.Get(BindDevice.Controller, GameAction.Melee, 0), mirror.Get(BindDevice.Controller, GameAction.FlipShoulder, 0)));
        BindingSet.FromJson(mirror.ToJson(), out var mirrorNotes);
        Assert.Empty(mirrorNotes);
        // Every two-step sequence of Swaps or Replaces (4 actions x 10 pad inputs x 2 choices, twice) keeps the table legal and loses nothing at the next load (recheck R4).
        var inputs = new[] { "Pad:A", "Pad:B", "Pad:X", "Pad:Y", "Pad:LeftShoulder", "Pad:RightShoulder", "Pad:DpadLeft", "Pad:DpadUp", "Pad:LT", "Pad:RT" };
        var targets = new[] { GameAction.FlipShoulder, GameAction.OrbitalStrike, GameAction.Reload, GameAction.Melee };
        var steps = (from t in targets from i in inputs from c in new[] { ConflictChoice.Swap, ConflictChoice.Replace } select (t, i, c)).ToList();
        foreach (var first in steps)
            foreach (var second in steps)
            {
                var t = Fresh();
                t.Assign(BindDevice.Controller, first.t, 0, first.i, first.c);
                t.Assign(BindDevice.Controller, second.t, 0, second.i, second.c);
                AssertNoForbiddenDoubles(t, BindDevice.Controller);
                var back2 = BindingSet.FromJson(t.ToJson(), out var n);
                Assert.True(n.Count == 0, $"{first} then {second}: {string.Join(" ", n)}");
                foreach (var a in ControlActions.All) Assert.Equal(t.Get(BindDevice.Controller, a.Action, 0), back2.Get(BindDevice.Controller, a.Action, 0));
            }
        // Giving D-pad left to a third action with Replace clears both (the player's choice).
        var both = Fresh();
        Assert.True(both.Assign(BindDevice.Controller, GameAction.Melee, 0, "Pad:DpadLeft", ConflictChoice.Replace));
        Assert.Null(both.Get(BindDevice.Controller, GameAction.FlipShoulder, 0));
        Assert.Null(both.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0));
        // The shared default survives a save and a load.
        var back = BindingSet.FromJson(Fresh().ToJson(), out var notes);
        Assert.Empty(notes);
        Assert.Equal(("Pad:DpadLeft", "Pad:DpadLeft"), (back.Get(BindDevice.Controller, GameAction.FlipShoulder, 0), back.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0)));
        Assert.True(back.IsDefault(BindDevice.Controller));
    }

    [Fact]
    public void The_mode_is_saved_with_the_bindings_and_reset_on_either_tab()
    {
        var s = Fresh();
        Assert.True(s.SetMode(GameAction.FlipShoulder, ActionMode.Hold));
        Assert.False(s.ModesDefault);
        string json = s.ToJson();
        Assert.Contains("\"modes\"", json);
        Assert.Contains("\"FlipShoulder\": \"Hold\"", json);
        var back = BindingSet.FromJson(json, out var notes);
        Assert.Empty(notes);
        Assert.Equal(ActionMode.Hold, back.Mode(GameAction.FlipShoulder));
        Assert.Equal(ActionMode.Hold, back.Clone().Mode(GameAction.FlipShoulder));
        // The file is kept while a mode differs, even with default bindings.
        string dir = Path.Combine(Path.GetTempPath(), "controls-mode-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Null(back.Save(dir));
            Assert.True(File.Exists(Path.Combine(dir, BindingSet.FileName)));
            Assert.Equal(ActionMode.Hold, BindingSet.Load(dir, out _).Mode(GameAction.FlipShoulder));
            foreach (var device in new[] { BindDevice.Keyboard, BindDevice.Controller })
            {
                var r = back.Clone();
                r.ResetDevice(device);
                Assert.Equal(ActionMode.Toggle, r.Mode(GameAction.FlipShoulder));
                Assert.True(r.ModesDefault);
            }
            var reset = back.Clone();
            reset.SetMode(GameAction.FlipShoulder, ActionMode.Toggle);
            Assert.Null(reset.Save(dir));
            Assert.False(File.Exists(Path.Combine(dir, BindingSet.FileName)));   // all default again: the file goes
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        // An unknown mode is Toggle, with a note.
        var bad = BindingSet.FromJson("""{ "version": 3, "modes": { "FlipShoulder": "Sometimes" } }""", out var badNotes);
        Assert.Equal(ActionMode.Toggle, bad.Mode(GameAction.FlipShoulder));
        Assert.Single(badNotes);
    }

    [Fact]
    public void An_old_controls_file_gets_c_and_dpad_left_where_free_and_toggle()
    {
        // A version 2 file (before the flip): the new actions take their defaults where the file leaves them free; the mode is Toggle.
        var v2 = BindingSet.FromJson("""{ "version": 2, "keyboard": { "Reload": ["Key:K", null] }, "controller": { "Jump": ["Pad:A"] } }""", out var notes);
        Assert.Empty(notes);
        Assert.Equal("Key:C", v2.Get(BindDevice.Keyboard, GameAction.FlipShoulder, 0));
        Assert.Equal("Pad:DpadLeft", v2.Get(BindDevice.Controller, GameAction.FlipShoulder, 0));
        Assert.Equal("Pad:DpadLeft", v2.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0));
        Assert.Equal(ActionMode.Toggle, v2.Mode(GameAction.FlipShoulder));
        // A file that gave C or D-pad left to another action keeps them there; the new actions stay unbound, with a note each.
        var taken = BindingSet.FromJson("""{ "version": 2, "keyboard": { "Grenade": ["Key:C", null] }, "controller": { "Weapon1": ["Pad:DpadLeft"] } }""", out var takenNotes);
        Assert.Equal("Key:C", taken.Get(BindDevice.Keyboard, GameAction.Grenade, 0));
        Assert.Null(taken.Get(BindDevice.Keyboard, GameAction.FlipShoulder, 0));
        Assert.Equal("Pad:DpadLeft", taken.Get(BindDevice.Controller, GameAction.Weapon1, 0));
        Assert.Null(taken.Get(BindDevice.Controller, GameAction.FlipShoulder, 0));
        Assert.Null(taken.Get(BindDevice.Controller, GameAction.OrbitalStrike, 0));
        Assert.Equal(3, takenNotes.Count);
        // A real version 2 file written from today's defaults (no FlipShoulder, no OrbitalStrike, no modes) loads as the defaults.
        var json = System.Text.Json.Nodes.JsonNode.Parse(Fresh().ToJson())!.AsObject();
        json["version"] = 2;
        json.Remove("modes");
        foreach (var device in new[] { "keyboard", "controller" }) { json[device]!.AsObject().Remove("FlipShoulder"); json[device]!.AsObject().Remove("OrbitalStrike"); }
        var loaded = BindingSet.FromJson(json.ToJsonString(), out var loadedNotes);
        Assert.Empty(loadedNotes);
        Assert.True(loaded.IsDefault(BindDevice.Keyboard) && loaded.IsDefault(BindDevice.Controller) && loaded.ModesDefault);
    }
}
