using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace SmClient.Customizer.Model;

/// <summary>How the game window is shown: a normal window, borderless over the desktop, or exclusive fullscreen.</summary>
public enum WindowChoice { Windowed, Borderless, Fullscreen }

/// <summary>The anti-aliasing choice of the Options menu; <see cref="Default"/> leaves <c>--aa</c> (and its default) alone.</summary>
public enum AaChoice { Default, Off, Msaa, MsaaSmaa, Taa }

/// <summary>
/// The upscaler of the Options menu (musou/perf-pass, ours): <see cref="Off"/> renders the 3D picture at the render scale with plain (bilinear) scaling, as before; the others use Godot's built-in
/// AMD FSR 2.2 at its preset scale (Native AA 1.0, Quality 0.67, Balanced 0.59, Performance 0.5), which is also the picture's anti-aliasing. Forward+ renderer only.
/// </summary>
public enum UpscaleChoice { Off, Fsr2Native, Fsr2Quality, Fsr2Balanced, Fsr2Performance }

/// <summary>The upscaler's preset scales (AMD's recommended values, as Godot's documentation gives them; engine-free).</summary>
public static class Upscaling
{
    /// <summary>The 3D picture's scale of a FSR 2 preset (null: <see cref="UpscaleChoice.Off"/>, the render scale applies).</summary>
    public static float? Scale(UpscaleChoice choice) => choice switch
    {
        UpscaleChoice.Fsr2Native => 1f, UpscaleChoice.Fsr2Quality => 0.67f, UpscaleChoice.Fsr2Balanced => 0.59f, UpscaleChoice.Fsr2Performance => 0.5f, _ => null,
    };

    public static string Name(UpscaleChoice choice) => choice switch
    {
        UpscaleChoice.Fsr2Native => "FSR 2 NATIVE AA", UpscaleChoice.Fsr2Quality => "FSR 2 QUALITY", UpscaleChoice.Fsr2Balanced => "FSR 2 BALANCED", UpscaleChoice.Fsr2Performance => "FSR 2 PERFORMANCE", _ => "OFF",
    };

    /// <summary>A command line's <c>--fsr</c> value (off, native, quality, balanced, performance; null when not known).</summary>
    public static UpscaleChoice? Parse(string? text) => text?.ToLowerInvariant() switch
    {
        "off" or "none" => UpscaleChoice.Off, "native" or "nativeaa" or "aa" => UpscaleChoice.Fsr2Native, "quality" => UpscaleChoice.Fsr2Quality,
        "balanced" => UpscaleChoice.Fsr2Balanced, "performance" => UpscaleChoice.Fsr2Performance, _ => null,
    };
}

/// <summary>The shadow choice of the Options menu; <see cref="Default"/> keeps what the lighting preset asks for.</summary>
public enum ShadowChoice { Default, Low, Medium, High }

/// <summary>Which volume slider a sound follows.</summary>
public enum SoundCategory { Effects, Music, Voice }

/// <summary>polish pass P1 (2026-11-10, ours): the match's performance readout (F3 cycles it; saved, no Options row): off, frames a second and the frame time, or those plus the network's numbers.</summary>
public enum ReadoutChoice { Off, Fps, Network }

/// <summary>
/// The Options menu's settings (ui/menu-rebuild, client only: ours; no simulation, protocol or config-hash meaning): saved in <c>frontend.json</c> under <c>"options"</c>. Every default is
/// the behaviour the client had without the menu, so a player who changes nothing plays as before. Engine-free; <c>OptionsHost</c> applies them to Godot.
/// </summary>
public sealed record GameOptions(
    int WindowWidth = 0, int WindowHeight = 0, WindowChoice Window = WindowChoice.Windowed, bool Vsync = true, int FpsCap = 0, float RenderScale = 1f,
    ShadowChoice Shadows = ShadowChoice.Default, AaChoice Aa = AaChoice.Default, float Brightness = 1f,
    float MasterVolume = 1f, float MusicVolume = 1f, float EffectsVolume = 1f, float VoiceVolume = 1f, bool MuteUnfocused = false,
    bool InvertY = false, float AimSensitivity = 1f, float PadLookSensitivity = 1f, bool InvertPadY = false, float PadAimSensitivity = 1f,
    LightingPresetChoice Lighting = LightingPresetChoice.FaithfulRemaster, UpscaleChoice Upscale = UpscaleChoice.Off, bool GrimeFast = false,
    float CameraShake = 1f, float ScreenFlashes = 1f, ReadoutChoice Readout = ReadoutChoice.Off, CrosshairOptions? CrosshairSaved = null,
    bool VsyncLowLatency = true, string Nickname = "", bool NicknameAsked = false)
{
    // batch 11 (owner cards 38 and 39, 2026-12-09; ours): Nickname: the name other players see in Warfront and Classic PvP (OPTIONS, INTERFACE, NICKNAME; sent in the Hello, protocol 99; a change applies at the next
    // join), printable ASCII, trimmed, 24 at most (SmSim.PlayerNameText); "" shows the player number ("P<id>"). NicknameAsked: the first-start NICKNAME prompt was shown (asked once; NicknamePromptRule).
    // Kept here rather than in the customization profile: it is a per-PC setting saved, applied and reverted with the other Options rows (APPLY / REVERT), and the profile holds loadouts and looks.

    // perf-batch1-1209 (ours, latency fix L1): VsyncLowLatency: with vsync on, Mailbox (the newest finished frame is shown at each refresh: no tearing, no queued frames; where the driver
    // lacks it the engine falls back to standard vsync, FIFO); off: FIFO, the vsync before. The project's default (display/window/vsync/vsync_mode) is Mailbox, so a player who changed nothing gets it
    // without the menu touching the engine; --vsync-fifo forces FIFO for a run. (L2/L3, the GPU frame queue 1 and swapchain 2, were measured and not adopted: spec/behavior.md.)

    public static GameOptions Default => new();

    /// <summary>crosshair-1201: the CROSSHAIR tab's settings (null while all are at their defaults, so the saved file and the equality with <see cref="Default"/> stay as before).</summary>
    public CrosshairOptions Crosshair => CrosshairSaved ?? CrosshairOptions.Default;

    /// <summary>The options with the crosshair settings replaced.</summary>
    public GameOptions WithCrosshair(CrosshairOptions crosshair) => this with { CrosshairSaved = crosshair == CrosshairOptions.Default ? null : crosshair };

    public static readonly int[] FpsCaps = [0, 30, 60, 90, 120, 144, 165, 240];

    /// <summary>
    /// perf-batch1-1209 (owner card 35 "Cap menus only", ours): the frame cap in force (0 = none). In a match (the in-match pause menu included) the FPS CAP <paramref name="fpsCap"/>. Outside a
    /// match (main menu, Options, Armoury, lobby, server browser) with LOW LATENCY vsync in force (<paramref name="mailbox"/>: Mailbox does not pace frames to the refresh rate as FIFO does)
    /// the lower of the FPS CAP and the monitor's refresh rate <paramref name="refreshHz"/> (rounded), so the menus stop at the refresh rate as under standard vsync. A refresh rate the
    /// engine cannot read (0, -1, not finite) leaves the FPS CAP. With vsync off or STANDARD nothing changes.
    /// </summary>
    public static int FpsCapInForce(int fpsCap, bool inMatch, bool mailbox, double refreshHz)
    {
        if (inMatch || !mailbox || !double.IsFinite(refreshHz) || refreshHz < 1) return fpsCap;
        int hz = (int)Math.Round(refreshHz);
        return fpsCap > 0 ? Math.Min(fpsCap, hz) : hz;
    }

    /// <summary>
    /// perf-batch1 re-review finding 1 (test aid only, ours): the cap put in force when Godot's own <c>--max-fps</c> set one before the options applied (<paramref name="commandLineCap"/>,
    /// 0 = none): the lower of the two, so a harness's cap is never lifted by the menu cap or a join. Without one the rule's cap <paramref name="ruleCap"/> unchanged.
    /// </summary>
    public static int WithCommandLineCap(int ruleCap, int commandLineCap) =>
        commandLineCap <= 0 ? ruleCap : ruleCap <= 0 ? commandLineCap : Math.Min(ruleCap, commandLineCap);
    public static readonly (int Width, int Height)[] Resolutions = [(1280, 720), (1366, 768), (1600, 900), (1920, 1080), (2560, 1440), (3840, 2160)];

    public const float MinRenderScale = 0.5f, MaxRenderScale = 1f, RenderScaleStep = 0.05f;
    public const float MinBrightness = 0.5f, MaxBrightness = 1.5f, BrightnessStep = 0.05f;
    public const float VolumeStep = 0.05f;
    public const float MinLook = 0.25f, MaxLook = 3f, LookStep = 0.05f;
    /// <summary>Accessibility (combat feel, 2026-11-09, ours): the camera shake and the screen-wide flashes as a share of the game's own, 0 (none) to 1 (as before), in steps of 5 %.</summary>
    public const float AccessibilityStep = 0.05f;

    /// <summary>A value limited to its range and snapped to its step; a non-finite one is <paramref name="fallback"/>.</summary>
    public static float Snap(float value, float min, float max, float step, float fallback)
    {
        if (!float.IsFinite(value)) return fallback;
        float v = MathF.Round(Math.Clamp(value, min, max) / step) * step;
        return MathF.Round(Math.Clamp(v, min, max) * 1000f) / 1000f;
    }

    /// <summary>
    /// What F11 does (ours): from a window to <paramref name="lastFull"/> (the fullscreen choice the player used last; Fullscreen when there is none), from fullscreen or borderless back to the window.
    /// Only the window mode changes: the window size, and every other option, stay as they are.
    /// </summary>
    public GameOptions WithFullscreenToggled(WindowChoice lastFull) => this with
    {
        Window = Window != WindowChoice.Windowed ? WindowChoice.Windowed : lastFull == WindowChoice.Windowed ? WindowChoice.Fullscreen : lastFull,
    };

    /// <summary>The options with every value in its range (what a damaged file or a hand edit gets).</summary>
    public GameOptions Clamped() => this with
    {
        WindowWidth = WindowWidth is >= 640 and <= 15360 ? WindowWidth : 0, WindowHeight = WindowHeight is >= 480 and <= 8640 ? WindowHeight : 0,
        FpsCap = FpsCaps.Contains(FpsCap) ? FpsCap : 0,
        RenderScale = Snap(RenderScale, MinRenderScale, MaxRenderScale, RenderScaleStep, 1f), Brightness = Snap(Brightness, MinBrightness, MaxBrightness, BrightnessStep, 1f),
        MasterVolume = Snap(MasterVolume, 0f, 1f, VolumeStep, 1f), MusicVolume = Snap(MusicVolume, 0f, 1f, VolumeStep, 1f),
        EffectsVolume = Snap(EffectsVolume, 0f, 1f, VolumeStep, 1f), VoiceVolume = Snap(VoiceVolume, 0f, 1f, VolumeStep, 1f),
        AimSensitivity = Snap(AimSensitivity, MinLook, MaxLook, LookStep, 1f), PadLookSensitivity = Snap(PadLookSensitivity, MinLook, MaxLook, LookStep, 1f), PadAimSensitivity = Snap(PadAimSensitivity, MinLook, MaxLook, LookStep, 1f),
        Lighting = Enum.IsDefined(Lighting) ? Lighting : LightingPresetChoice.FaithfulRemaster,
        Upscale = Enum.IsDefined(Upscale) ? Upscale : UpscaleChoice.Off,
        CameraShake = Snap(CameraShake, 0f, 1f, AccessibilityStep, 1f), ScreenFlashes = Snap(ScreenFlashes, 0f, 1f, AccessibilityStep, 1f),
        Readout = Enum.IsDefined(Readout) ? Readout : ReadoutChoice.Off,
        CrosshairSaved = CrosshairSaved?.Clamped() is { } xh && xh != CrosshairOptions.Default ? xh : null,
        Nickname = SmSim.PlayerNameText.Clean(Nickname),   // batch 11: a hand edit or an old build's file is cleaned like a typed name
    };

    /// <summary>Reads the <c>"options"</c> object of <c>frontend.json</c>; missing or wrong values are their defaults.</summary>
    public static GameOptions Read(JsonNode? node)
    {
        if (node is not JsonObject o) return Default;
        float F(string name, float fallback) => o[name] is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? (float)d : fallback;
        int I(string name) => o[name] is JsonValue v && v.TryGetValue<int>(out var i) ? i : 0;
        bool B(string name, bool fallback) => o[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : fallback;
        T E<T>(string name, T fallback) where T : struct, Enum => o[name] is JsonValue v && v.TryGetValue<string>(out var s) && Enum.TryParse<T>(s, true, out var e) && Enum.IsDefined(e) ? e : fallback;
        return new GameOptions(I("windowWidth"), I("windowHeight"), E("window", WindowChoice.Windowed), B("vsync", true), I("fpsCap"), F("renderScale", 1f), E("shadows", ShadowChoice.Default), E("antiAliasing", AaChoice.Default),
            F("brightness", 1f), F("masterVolume", 1f), F("musicVolume", 1f), F("effectsVolume", 1f), F("voiceVolume", 1f), B("muteUnfocused", false),
            B("invertY", false), F("aimSensitivity", 1f), F("padLookSensitivity", 1f), B("invertPadY", false), F("padAimSensitivity", 1f),
            E("lightingPreset", LightingPresetChoice.FaithfulRemaster), E("upscaling", UpscaleChoice.Off), B("ashfallGrimeFast", false),
            F("cameraShake", 1f), F("screenFlashes", 1f), E("performanceReadout", ReadoutChoice.Off), o["crosshair"] is JsonObject xh ? CrosshairOptions.Read(xh) : null,
            B("vsyncLowLatency", true), o["nickname"] is JsonValue nv && nv.TryGetValue<string>(out var ns) ? ns : "", B("nicknameAsked", false)).Clamped();   // batch 11: an old file has neither (empty, not asked)
    }

    /// <summary>The object saved in <c>frontend.json</c>.</summary>
    public JsonObject Write()
    {
        var o = WriteBase();
        if (CrosshairSaved is { } xh) o["crosshair"] = xh.Write();   // crosshair-1201
        return o;
    }

    JsonObject WriteBase() => new()
    {
        ["windowWidth"] = WindowWidth, ["windowHeight"] = WindowHeight, ["window"] = Window.ToString(), ["vsync"] = Vsync, ["fpsCap"] = FpsCap, ["renderScale"] = Math.Round(RenderScale, 3),
        ["shadows"] = Shadows.ToString(), ["antiAliasing"] = Aa.ToString(), ["brightness"] = Math.Round(Brightness, 3),
        ["masterVolume"] = Math.Round(MasterVolume, 3), ["musicVolume"] = Math.Round(MusicVolume, 3), ["effectsVolume"] = Math.Round(EffectsVolume, 3), ["voiceVolume"] = Math.Round(VoiceVolume, 3), ["muteUnfocused"] = MuteUnfocused,
        ["invertY"] = InvertY, ["aimSensitivity"] = Math.Round(AimSensitivity, 3), ["padLookSensitivity"] = Math.Round(PadLookSensitivity, 3), ["invertPadY"] = InvertPadY, ["padAimSensitivity"] = Math.Round(PadAimSensitivity, 3),
        ["lightingPreset"] = Lighting.ToString(), ["upscaling"] = Upscale.ToString(), ["ashfallGrimeFast"] = GrimeFast,
        ["cameraShake"] = Math.Round(CameraShake, 3), ["screenFlashes"] = Math.Round(ScreenFlashes, 3), ["performanceReadout"] = Readout.ToString(),
        ["vsyncLowLatency"] = VsyncLowLatency,   // perf-batch1-1209 L1
        ["nickname"] = Nickname, ["nicknameAsked"] = NicknameAsked,   // batch 11
    };

    /// <summary>A slider value (0 to 1) as decibels: 1 is 0 dB, 0 is silence (-80 dB).</summary>
    public static float VolumeDb(float linear) => linear <= 0.0005f ? -80f : Math.Max(-80f, 20f * MathF.Log10(linear));

    /// <summary>survey-extras (2026-12-08): the original's menu music and stinger events (the same list as <c>SmContent.MusicCues.MusicEvents</c>; this model has no SmContent reference).</summary>
    public static readonly string[] MusicEvents = ["Play_FE_Music", "play_menu_music", "stop_fe_music", "play_mp_point_captured_friendly", "play_mp_point_captured_enemy", "play_level_up"];

    /// <summary>The slider a posted sound event follows: speech is voice, the match's countdown and result stingers are the game's music (its only music in a match), the rest effects.</summary>
    public static SoundCategory CategoryOf(string soundEvent)
    {
        if (soundEvent.StartsWith("speech/", StringComparison.Ordinal)) return SoundCategory.Voice;
        if (Array.IndexOf(MusicEvents, soundEvent) >= 0) return SoundCategory.Music;   // survey-extras: the menu music and the in-game stingers (SmContent.MusicCues.MusicEvents)
        return soundEvent.StartsWith("play_mp_", StringComparison.OrdinalIgnoreCase)
               && (soundEvent.Contains("victory", StringComparison.OrdinalIgnoreCase) || soundEvent.Contains("loss", StringComparison.OrdinalIgnoreCase) || soundEvent.Contains("countdown", StringComparison.OrdinalIgnoreCase))
            ? SoundCategory.Music : SoundCategory.Effects;
    }
}

/// <summary>What the running client's sound and look code read (set by <c>CustomizerServices</c> from the saved <see cref="GameOptions"/>); engine-free.</summary>
public static class LiveOptions
{
    public static GameOptions Current { get; set; } = GameOptions.Default;

    /// <summary>The gain in decibels of a sound's category (0 at the default).</summary>
    public static float GainDb(SoundCategory category) => GameOptions.VolumeDb(category switch
    {
        SoundCategory.Music => Current.MusicVolume, SoundCategory.Voice => Current.VoiceVolume, _ => Current.EffectsVolume,
    });

    /// <summary>The sign of a mouse look's vertical movement (-1 with Invert Y).</summary>
    public static float MouseVertical => Current.InvertY ? -1f : 1f;

    /// <summary>The factor on the mouse look: <see cref="GameOptions.AimSensitivity"/> while aiming.</summary>
    public static float MouseAim(bool aiming) => aiming ? Current.AimSensitivity : 1f;

    /// <summary>The factor on the right stick's turn rates.</summary>
    public static float PadLook => Current.PadLookSensitivity;

    /// <summary>The factor on the right stick's turn rates: <see cref="GameOptions.PadAimSensitivity"/> on top of the look factor while aiming down sights (1 = as before).</summary>
    public static float PadLookAim(bool aiming) => aiming ? Current.PadLookSensitivity * Current.PadAimSensitivity : Current.PadLookSensitivity;

    /// <summary>The share of the camera shakes and kicks drawn (the Options menu's camera shake; 1 = the game's own).</summary>
    public static float CameraShake => Current.CameraShake;

    /// <summary>The share of the screen-wide flashes drawn (the Options menu's screen flashes; 1 = the game's own).</summary>
    public static float ScreenFlashes => Current.ScreenFlashes;

    /// <summary>The sign of the right stick's vertical turn (-1 with Invert gamepad Y).</summary>
    public static float PadVertical => Current.InvertPadY ? -1f : 1f;
}

/// <summary>The fixed join targets of the front end (ui/menu-rebuild, the owner's menu).</summary>
public static class JoinTargets
{
    /// <summary>JOIN SERVER connects here and nowhere else: the address cannot be changed in the UI.</summary>
    public const string PublicServer = "64.177.51.188:27015";
}
