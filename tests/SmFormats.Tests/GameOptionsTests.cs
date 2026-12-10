using System.IO;
using SmClient.Customizer.Model;
using Xunit;

namespace SmFormats.Tests;

/// <summary>ui/menu-rebuild: the Options menu's saved settings, their limits, and the rules the sound and look code read. Engine-free.</summary>
public sealed class GameOptionsTests
{
    [Fact]
    public void Defaults_leave_the_game_as_it_was()
    {
        var o = GameOptions.Default;
        Assert.Equal(1f, o.RenderScale);
        Assert.Equal(1f, o.Brightness);
        Assert.Equal(0, o.FpsCap);
        Assert.True(o.Vsync);
        Assert.Equal(WindowChoice.Windowed, o.Window);
        Assert.Equal(AaChoice.Default, o.Aa);
        Assert.Equal(ShadowChoice.Default, o.Shadows);
        Assert.Equal(0f, GameOptions.VolumeDb(1f));
        Assert.Equal(1f, o.CameraShake);     // combat feel (2026-11-09): the game's own shake and flashes by default
        Assert.Equal(1f, o.ScreenFlashes);
    }

    [Fact]
    public void Camera_shake_and_screen_flashes_save_snap_and_clamp()
    {
        string dir = Directory.CreateTempSubdirectory("sm-options").FullName;
        try
        {
            var options = GameOptions.Default with { CameraShake = 0.35f, ScreenFlashes = 0f };
            var settings = FrontEndSettings.Default with { Options = options };
            Assert.Null(settings.Save(dir));
            var back = FrontEndSettings.Load(dir).Options;
            Assert.Equal(0.35f, back.CameraShake, 3);
            Assert.Equal(0f, back.ScreenFlashes);
        }
        finally { Directory.Delete(dir, true); }
        var wild = (GameOptions.Default with { CameraShake = 7f, ScreenFlashes = float.NaN }).Clamped();
        Assert.Equal(1f, wild.CameraShake);
        Assert.Equal(1f, wild.ScreenFlashes);
        Assert.Equal(0.35f, (GameOptions.Default with { CameraShake = 0.36f }).Clamped().CameraShake, 3);
    }

    [Fact]
    public void F11_toggles_between_the_window_and_the_last_fullscreen_choice()
    {
        var window = GameOptions.Default with { WindowWidth = 1600, WindowHeight = 900, FpsCap = 60 };
        var full = window.WithFullscreenToggled(WindowChoice.Fullscreen);
        Assert.Equal(WindowChoice.Fullscreen, full.Window);
        Assert.Equal(window with { Window = WindowChoice.Fullscreen }, full);   // nothing but the mode changes
        Assert.Equal(window, full.WithFullscreenToggled(WindowChoice.Fullscreen));
        Assert.Equal(WindowChoice.Borderless, window.WithFullscreenToggled(WindowChoice.Borderless).Window);
        Assert.Equal(WindowChoice.Windowed, (window with { Window = WindowChoice.Borderless }).WithFullscreenToggled(WindowChoice.Fullscreen).Window);
        Assert.Equal(WindowChoice.Fullscreen, window.WithFullscreenToggled(WindowChoice.Windowed).Window);   // no usable memory: fullscreen
    }

    [Fact]
    public void Options_round_trip_through_frontend_json()
    {
        string dir = Directory.CreateTempSubdirectory("sm-options").FullName;
        try
        {
            var options = new GameOptions(1600, 900, WindowChoice.Borderless, false, 144, 0.75f, ShadowChoice.High, AaChoice.Taa, 1.25f, 0.5f, 0.25f, 0.75f, 0f, true, true, 0.5f, 2f, true);
            var settings = FrontEndSettings.Default with { Options = options };
            Assert.Null(settings.Save(dir));
            Assert.Equal(options, FrontEndSettings.Load(dir).Options);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_file_without_options_reads_the_defaults()
    {
        string dir = Directory.CreateTempSubdirectory("sm-options").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), "{\"host\":\"127.0.0.1:27015\"}");
            Assert.Equal(GameOptions.Default, FrontEndSettings.Load(dir).Options);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void An_old_file_without_the_vsync_mode_reads_low_latency_and_standard_round_trips()
    {
        // perf-batch1-1209 L1: a frontend.json written before VSYNC MODE (no "vsyncLowLatency") loads LOW LATENCY, the new default; STANDARD is saved and read back.
        string dir = Directory.CreateTempSubdirectory("sm-options").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), "{\"options\":{\"vsync\":true,\"fpsCap\":144,\"window\":\"Borderless\"}}");
            var old = FrontEndSettings.Load(dir).Options;
            Assert.True(old.VsyncLowLatency);
            Assert.True(old.Vsync);
            Assert.Equal(144, old.FpsCap);

            var standard = GameOptions.Default with { VsyncLowLatency = false };
            Assert.Null((FrontEndSettings.Default with { Options = standard }).Save(dir));
            var back = FrontEndSettings.Load(dir).Options;
            Assert.False(back.VsyncLowLatency);
            Assert.Equal(standard, back);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    // perf-batch1-1209 (owner card 35): in the menus with LOW LATENCY (Mailbox) the lower of the FPS CAP and the refresh rate; in a match, or with vsync off or STANDARD, the FPS CAP.
    [InlineData(0, false, true, 144.0, 144)]     // menus, UNLIMITED: the refresh rate
    [InlineData(60, false, true, 144.0, 60)]     // menus, a cap under the refresh rate: the cap
    [InlineData(240, false, true, 144.0, 144)]   // menus, a cap over the refresh rate: the refresh rate
    [InlineData(0, false, true, 59.94, 60)]      // a fractional rate is rounded
    [InlineData(0, true, true, 144.0, 0)]        // in a match (the pause menu too): the FPS CAP, uncapped
    [InlineData(120, true, true, 60.0, 120)]
    [InlineData(0, false, false, 144.0, 0)]      // FIFO (STANDARD, --vsync-fifo) or vsync off: unchanged
    [InlineData(90, false, false, 60.0, 90)]
    [InlineData(0, false, true, -1.0, 0)]        // the refresh rate not read (-1, 0, NaN): no menu cap
    [InlineData(60, false, true, 0.0, 60)]
    [InlineData(0, false, true, double.NaN, 0)]
    public void Menus_stop_at_the_refresh_rate_with_low_latency_vsync_and_matches_keep_the_fps_cap(int cap, bool inMatch, bool mailbox, double hz, int expected) =>
        Assert.Equal(expected, GameOptions.FpsCapInForce(cap, inMatch, mailbox, hz));

    [Theory]
    // perf-batch1 re-review finding 1: Godot's own --max-fps (a harness's cap) is never lifted by the menu cap or a join; the lower cap wins; without one the rule is unchanged.
    [InlineData(144, 0, 144)]   // no command-line cap: the rule
    [InlineData(0, 0, 0)]
    [InlineData(0, 60, 60)]     // in a match, uncapped by the rule: the harness's 60 stays (was 0: uncapped)
    [InlineData(144, 60, 60)]   // menus at 144 Hz: the harness's lower 60
    [InlineData(30, 60, 30)]    // a lower FPS CAP still wins
    [InlineData(0, -1, 0)]      // nonsense from the engine counts as none
    public void A_command_line_frame_cap_stays_in_force(int ruleCap, int commandLine, int expected) =>
        Assert.Equal(expected, GameOptions.WithCommandLineCap(ruleCap, commandLine));

    [Fact]
    public void Wrong_values_are_limited()
    {
        var o = new GameOptions(WindowWidth: 5, FpsCap: 7, RenderScale: 9f, Brightness: float.NaN, MasterVolume: -2f, AimSensitivity: 100f).Clamped();
        Assert.Equal(0, o.WindowWidth);
        Assert.Equal(0, o.FpsCap);
        Assert.Equal(1f, o.RenderScale);
        Assert.Equal(1f, o.Brightness);
        Assert.Equal(0f, o.MasterVolume);
        Assert.Equal(GameOptions.MaxLook, o.AimSensitivity);
    }

    [Fact]
    public void Sounds_follow_their_slider()
    {
        Assert.Equal(SoundCategory.Voice, GameOptions.CategoryOf("speech/combat/hit"));
        Assert.Equal(SoundCategory.Music, GameOptions.CategoryOf("play_mp_sm_victory"));
        Assert.Equal(SoundCategory.Music, GameOptions.CategoryOf("play_mp_chaos_loss"));
        Assert.Equal(SoundCategory.Music, GameOptions.CategoryOf("play_mp_countdown"));
        foreach (var music in SmContent.MusicCues.MusicEvents) Assert.Equal(SoundCategory.Music, GameOptions.CategoryOf(music));   // survey-extras: the menu music and the stingers
        Assert.Equal(SmContent.MusicCues.MusicEvents, GameOptions.MusicEvents);   // the model's copy of the list stays the same
        Assert.Equal(SoundCategory.Effects, GameOptions.CategoryOf("play_bolter_fire"));
        Assert.Equal(-80f, GameOptions.VolumeDb(0f));
    }

    [Fact]
    public void Join_server_has_one_fixed_address()
    {
        Assert.Equal("64.177.51.188:27015", JoinTargets.PublicServer);
        Assert.Null(FrontEndSettings.ValidateHost(JoinTargets.PublicServer));
    }

    [Fact]
    public void Performance_readout_is_off_by_default_saves_and_rejects_an_unknown_choice()
    {
        // polish pass P1: F3 cycles the readout (no Options row); the choice is saved as performanceReadout and a damaged file falls back to OFF.
        Assert.Equal(ReadoutChoice.Off, GameOptions.Default.Readout);
        Assert.Equal(ReadoutChoice.Off, GameOptions.Read(null).Readout);
        var o = GameOptions.Default with { Readout = ReadoutChoice.Network };
        Assert.Equal("Network", (string?)o.Write()["performanceReadout"]);
        Assert.Equal(ReadoutChoice.Network, GameOptions.Read(o.Write()).Readout);
        Assert.Equal(ReadoutChoice.Off, GameOptions.Read(new System.Text.Json.Nodes.JsonObject { ["performanceReadout"] = "Sideways" }).Readout);
        Assert.Equal(ReadoutChoice.Off, (GameOptions.Default with { Readout = (ReadoutChoice)9 }).Clamped().Readout);
    }

    [Fact]
    public void Pad_aim_sensitivity_defaults_to_the_old_look_saves_clamps_and_applies_only_while_aiming()
    {
        Assert.Equal(1f, GameOptions.Default.PadAimSensitivity);
        Assert.Equal(1f, GameOptions.Read(null).PadAimSensitivity);
        var o = GameOptions.Default with { PadLookSensitivity = 2f, PadAimSensitivity = 0.5f };
        Assert.Equal(0.5f, GameOptions.Read(o.Write()).PadAimSensitivity, 3);
        Assert.Equal(GameOptions.MaxLook, (GameOptions.Default with { PadAimSensitivity = 99f }).Clamped().PadAimSensitivity);
        var before = LiveOptions.Current;
        try
        {
            LiveOptions.Current = o;
            Assert.Equal(2f, LiveOptions.PadLookAim(false), 3);
            Assert.Equal(1f, LiveOptions.PadLookAim(true), 3);
            LiveOptions.Current = GameOptions.Default;
            Assert.Equal(LiveOptions.PadLook, LiveOptions.PadLookAim(true), 3);   // the default turns as before
        }
        finally { LiveOptions.Current = before; }
    }

    [Fact]
    public void The_nickname_round_trips_and_an_old_file_reads_empty_and_not_asked()
    {
        // batch 11 (owner cards 38 and 39): OPTIONS, INTERFACE's NICKNAME and the first-start prompt's asked flag, saved with the options.
        Assert.Equal("", GameOptions.Default.Nickname);
        Assert.False(GameOptions.Default.NicknameAsked);
        string dir = Directory.CreateTempSubdirectory("sm-options").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), "{\"options\":{\"vsync\":true,\"fpsCap\":60}}");   // a file of an earlier build
            var old = FrontEndSettings.Load(dir).Options;
            Assert.Equal("", old.Nickname);
            Assert.False(old.NicknameAsked);
            Assert.Equal(60, old.FpsCap);

            var named = GameOptions.Default with { Nickname = "~[Ty]~ Brother {7}", NicknameAsked = true };
            Assert.Null((FrontEndSettings.Default with { Options = named }).Save(dir));
            var back = FrontEndSettings.Load(dir).Options;
            Assert.Equal("~[Ty]~ Brother {7}", back.Nickname);
            Assert.True(back.NicknameAsked);
            Assert.Equal(named, back);

            // A hand edit is cleaned like a typed name: printable ASCII, trimmed, 24 at most; a wrong type is empty.
            File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), "{\"options\":{\"nickname\":\"  Gr\\u00e9t\\tchen " + new string('x', 30) + "\",\"nicknameAsked\":true}}");
            var edited = FrontEndSettings.Load(dir).Options;
            Assert.Equal(("Grtchen " + new string('x', 30))[..24], edited.Nickname);
            Assert.True(edited.NicknameAsked);
            File.WriteAllText(Path.Combine(dir, FrontEndSettings.FileName), "{\"options\":{\"nickname\":42,\"nicknameAsked\":\"yes\"}}");
            var wrong = FrontEndSettings.Load(dir).Options;
            Assert.Equal("", wrong.Nickname);
            Assert.False(wrong.NicknameAsked);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_nickname_prompt_is_asked_once_and_never_in_a_test_bot_or_connect_run()
    {
        // batch 11 (plate 3): a plain launch with a window asks once.
        Assert.True(NicknamePromptRule.ShouldAsk(asked: false, headless: false, []));
        Assert.True(NicknamePromptRule.ShouldAsk(false, false, ["game-dir", "content", "profile"]));   // the launcher's and a player's own flags
        Assert.False(NicknamePromptRule.ShouldAsk(asked: true, headless: false, []));                  // asked once
        Assert.False(NicknamePromptRule.ShouldAsk(false, headless: true, []));                          // headless: nobody sees it
        foreach (var quiet in new[] { "bot", "connect", "ui-selftest", "test-window", "screenshot", "quit-after", "menu-screen", "play-demo", "auto-join", "observe" })
            Assert.False(NicknamePromptRule.ShouldAsk(false, false, ["menu", quiet]), quiet);
        // The forcing flag (self-test, captures) shows it anyway.
        Assert.True(NicknamePromptRule.ShouldAsk(true, true, [NicknamePromptRule.ForceFlag, "test-window", "screenshot"]));
        Assert.Equal("nickname-prompt", NicknamePromptRule.ForceFlag);
    }
}
