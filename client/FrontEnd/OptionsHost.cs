using System;
using System.Linq;
using Godot;
using SmClient.Customizer.Model;

namespace SmClient.FrontEnd;

/// <summary>
/// Applies the Options menu's settings to the engine (ui/menu-rebuild, ours, client only). Only what differs from the last applied state is touched, and the starting state is
/// <see cref="GameOptions.Default"/>, so a player who changed nothing (and every test run on a fresh profile) leaves the engine as the command line and the project set it. Bots apply nothing
/// (<c>--bot</c>: their 30 fps cap stays); a <c>--test-window</c>, <c>--ui-selftest</c> or headless run never changes the window (hard rule: test runs do not disturb the desktop). One node for the app, on the root:
/// the brightness pass (a full-screen shader, hidden at the default, so it costs nothing then) and the mute when the window loses focus.
/// </summary>
public sealed partial class OptionsHost : CanvasLayer
{
    public const int BrightnessLayer = 120;
    const string BrightnessShader = """
        shader_type canvas_item;
        uniform sampler2D screen : hint_screen_texture, filter_nearest, repeat_disable;
        uniform float gamma = 1.0;
        void fragment() { COLOR = vec4(pow(texture(screen, SCREEN_UV).rgb, vec3(1.0 / gamma)), 1.0); }
        """;

    static OptionsHost? _current;
    static GameOptions _applied = GameOptions.Default;
    static readonly bool Bot = OS.GetCmdlineUserArgs().Contains("--bot");
    /// <summary>perf-batch1-1209 L1: <c>--vsync-fifo</c>, the switch back for one run: vsync on is FIFO (the vsync before), whatever the Options row says.</summary>
    public static readonly bool ForceFifo = OS.GetCmdlineUserArgs().Contains("--vsync-fifo");
    static bool _startApplied;
    static readonly bool WindowLocked = DisplayServer.GetName().Equals("headless", StringComparison.OrdinalIgnoreCase) || OS.GetCmdlineUserArgs().Contains("--test-window") || OS.GetCmdlineUserArgs().Contains("--ui-selftest");

    readonly ColorRect _brightness = new() { Name = "Brightness", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
    readonly ShaderMaterial _material = new() { Shader = new Shader { Code = BrightnessShader } };
    bool _unfocused;

    OptionsHost()
    {
        Name = "OptionsHost";
        Layer = BrightnessLayer;
        ProcessMode = ProcessModeEnum.Always;
        _brightness.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _brightness.Material = _material;
        AddChild(_brightness);
    }

    static SceneTree? Tree => Engine.GetMainLoop() as SceneTree;

    /// <summary>The brightness pass is drawn (test read).</summary>
    public static bool BrightnessActive => _current?._brightness.Visible == true;

    /// <summary>Applies what changed since the last call; safe to call before the tree is ready.</summary>
    public static void Apply(GameOptions options)
    {
        Start();   // perf-batch1-1209 repair (finding 3): before the bot's return, so --vsync-fifo and the frame pacing line hold for bots too
        if (Bot) return;
        var before = _applied;
        _applied = options;
        var root = Tree?.Root;
        if (root is null) return;
        SmClient.Customizer.FocusGlow.Ensure(root);   // ui/focus-glow: the focused control's soft white glow, every menu
        // musou/perf-pass: the upscaler decides the scaling and, when FSR 2 is on, stands in for the anti-aliasing, so either change applies both (RenderQuality.Apply).
        RenderQuality.RenderScale = options.RenderScale;
        bool upscale = options.Upscale != before.Upscale && RenderQuality.ChooseUpscale(options.Upscale);
        bool aa = options.Aa != before.Aa && RenderQuality.Choose(options.Aa);
        if (upscale || aa) { GD.Print(RenderQuality.Apply(root)); VisualOverhaul.ApplyViewport(root); }
        else if (options.RenderScale != before.RenderScale) RenderQuality.ApplyScaling(root, options.RenderScale);
        if (options.Shadows != before.Shadows) MapLightingView.ApplyShadowChoice(options.Shadows);
        if (options.GrimeFast != before.GrimeFast) AshfallGrime.SetFolded(options.GrimeFast);   // musou/perf-pass, the owner's "option in Graphics" (AshfallGrime.Folded.cs)
        HudReadout.Choice = options.Readout;   // polish pass P1: the match's performance readout, saved by F3 (HudReadout.cs; --readout wins)
        if (options.MasterVolume != before.MasterVolume) SoundSystem.ApplyMasterVolume(options.MasterVolume);   // sound/mix-and-reloads: with the 10 % master boost
        if (options.Brightness != 1f && _current is null) Ensure(root);
        _current?.ShowBrightness(options.Brightness);
        if (options.MuteUnfocused) Ensure(root);
        _current?.ApplyMute();
        if (!WindowLocked) ApplyWindow(root, options, before);
        ApplyFpsCap();   // after the vsync mode: the menu cap follows it (perf-batch1-1209, owner card 35)
    }

    /// <summary>
    /// perf-batch1-1209 L1, once per run: the project starts in Mailbox; <c>--vsync-fifo</c> (any window, test runs and bots included: it moves nothing) puts FIFO back
    /// (<c>--disable-vsync</c> stays off), and one "frame pacing:" line names the frame queue, the swapchain and the vsync mode requested (the engine does not report the mode the
    /// driver gave: without Mailbox support it runs FIFO). Called from the first <see cref="Apply"/> and from the app's start (<c>ModelViewer._Ready</c>), so bots and a
    /// <c>--connect</c> without a profile (which never apply the options) get it too.
    /// </summary>
    public static void Start()
    {
        if (_startApplied) return;
        _startApplied = true;
        _ = CommandLineCap;   // read Godot's own --max-fps before this host first writes the cap
        if (ForceFifo && DisplayServer.WindowGetVsyncMode() == DisplayServer.VSyncMode.Mailbox) DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Enabled);
        GD.Print($"frame pacing: frame queue {ProjectSettings.GetSetting("rendering/rendering_device/vsync/frame_queue_size")}, swapchain {ProjectSettings.GetSetting("rendering/rendering_device/vsync/swapchain_image_count")}, vsync requested {DisplayServer.WindowGetVsyncMode()}{(ForceFifo ? " (--vsync-fifo)" : "")}");
    }

    static bool _inMatch;
    /// <summary>The frame cap this host last put in force (starts at the defaults' 0, "not touched", so a run that never changes it leaves the engine and Godot's own <c>--max-fps</c> alone).</summary>
    static int _capInForce;

    /// <summary>
    /// perf-batch1-1209 (owner card 35): a match starts (true: <c>ModelViewer.StartNetwork</c>, a <c>--connect</c> or <c>--play-demo</c> launch) or ends (false: back to the front end).
    /// The frame cap follows (<see cref="ApplyFpsCap"/>): the player's FPS CAP in a match, the menu cap outside one.
    /// </summary>
    public static void SetInMatch(bool inMatch)
    {
        if (_inMatch == inMatch) return;
        _inMatch = inMatch;
        ApplyFpsCap();
        // perf-1221 P1: a player's client runs AboveNormal in a match and Normal in the front end (never a bot's or a headless client's; --no-priority keeps it)
        if (SmClient.ProcessPriority.SetInMatch(inMatch, Bot, DisplayServer.GetName() == "headless", OS.GetCmdlineUserArgs()) is { } note) GD.Print(note);
    }

    /// <summary>The frame cap the rule gives now for the FPS CAP <paramref name="fpsCap"/> (<see cref="GameOptions.FpsCapInForce"/>, with the vsync mode requested and the main window's screen's refresh rate).</summary>
    public static int FpsCapInForce(int fpsCap)
    {
        bool mailbox = DisplayServer.WindowGetVsyncMode() == DisplayServer.VSyncMode.Mailbox;
        return GameOptions.WithCommandLineCap(GameOptions.FpsCapInForce(fpsCap, _inMatch, mailbox, mailbox && !_inMatch ? DisplayServer.ScreenGetRefreshRate() : -1.0), CommandLineCap);
    }

    static int _commandLineCap = -1;
    /// <summary>
    /// Godot's own <c>--max-fps</c> (a harness's cap, 0 = none), read once before this host first writes <see cref="Engine.MaxFps"/> (<see cref="Start"/>, or the first cap applied).
    /// perf-batch1 re-review finding 1: the menu cap and a join used to overwrite it (a run with <c>--max-fps 60</c> through the front end played its match uncapped); it now stays in force.
    /// </summary>
    static int CommandLineCap => _commandLineCap >= 0 ? _commandLineCap : _commandLineCap = Math.Max(0, Engine.MaxFps);

    /// <summary>perf-batch1-1209 (owner card 35): puts the rule's frame cap in force when it differs from the last one put (bots keep their own cap: nothing).</summary>
    static void ApplyFpsCap()
    {
        if (Bot) return;
        int cap = FpsCapInForce(_applied.FpsCap);
        if (cap == _capInForce) return;
        _capInForce = cap;
        Engine.MaxFps = cap;
    }

    /// <summary>perf-batch1-1209 L1: the vsync mode for the options: off Disabled; on Mailbox in the low-latency mode (not under <c>--vsync-fifo</c>), else Enabled (FIFO).</summary>
    public static DisplayServer.VSyncMode VsyncModeFor(GameOptions o) =>
        !o.Vsync ? DisplayServer.VSyncMode.Disabled : o.VsyncLowLatency && !ForceFifo ? DisplayServer.VSyncMode.Mailbox : DisplayServer.VSyncMode.Enabled;

    static void Ensure(Window root)
    {
        if (_current is not null && IsInstanceValid(_current)) return;
        _current = new OptionsHost();
        root.CallDeferred(Node.MethodName.AddChild, _current);
    }

    void ShowBrightness(float brightness)
    {
        _material.SetShaderParameter("gamma", brightness);
        _brightness.Visible = !Mathf.IsEqualApprox(brightness, 1f);
    }

    static void ApplyWindow(Window root, GameOptions now, GameOptions before)
    {
        if (now.Vsync != before.Vsync || now.VsyncLowLatency != before.VsyncLowLatency) DisplayServer.WindowSetVsyncMode(VsyncModeFor(now));   // perf-batch1-1209 L1
        if (now.Window != before.Window)
            root.Mode = now.Window switch
            {
                WindowChoice.Fullscreen => Window.ModeEnum.ExclusiveFullscreen,
                WindowChoice.Borderless => Window.ModeEnum.Fullscreen,   // Godot's "fullscreen" is a borderless window over the desktop
                _ => Window.ModeEnum.Windowed,
            };
        bool sizeChanged = now.WindowWidth != before.WindowWidth || now.WindowHeight != before.WindowHeight || now.Window != before.Window;
        if (sizeChanged && now.Window == WindowChoice.Windowed && now.WindowWidth > 0 && now.WindowHeight > 0)
        {
            root.Size = new Vector2I(now.WindowWidth, now.WindowHeight);
            root.MoveToCenter();
        }
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut) { _unfocused = true; ApplyMute(); }
        else if (what == NotificationWMWindowFocusIn) { _unfocused = false; ApplyMute(); }
    }

    void ApplyMute() => AudioServer.SetBusMute(0, _unfocused && _applied.MuteUnfocused);
}
