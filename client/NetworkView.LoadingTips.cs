using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SmContent;
using SmSim;

namespace SmClient;

/// <summary>
/// survey-extras (2026-12-08; the SM1 survey's item 54): the original's loading tips on the loading screen. The records and the cycle time (6 s) are the install's
/// (<see cref="LoadTips"/>: <c>global.oppc</c> <c>load_tip_settings</c>), the text its <c>ucs.pc</c>, both read in the background when the screen is made; a binding token
/// (<c>%SPRINT%</c>) shows the player's own key. Classic PvP shows the versus, generic multiplayer and global tips; Warfront and Musou Mode the generic and global ones.
/// Where the line sits (low in the middle, under the stage caption) and the order are ours. <c>--no-loading-tips</c> hides it; <c>--log-loading-tips</c> prints each tip shown.
/// </summary>
public partial class NetworkView
{
    Label? _loadingTipLabel;
    Task<(IReadOnlyList<string> Texts, float Cycle)>? _loadingTipsLoad;
    IReadOnlyList<string>? _loadingTips;
    LoadTipCycle? _loadingTipCycle;
    float _loadingTipSeconds = LoadTips.DefaultCycleSeconds;
    int _loadingTipShown = -1;
    double _loadingTipClock;
    Vector2 _loadingTipSizeFor = new(-1f, -1f);

    static readonly bool NoLoadingTips = Array.IndexOf(OS.GetCmdlineUserArgs(), "--no-loading-tips") >= 0;
    static readonly bool LogLoadingTips = Array.IndexOf(OS.GetCmdlineUserArgs(), "--log-loading-tips") >= 0;

    /// <summary>The mode the tips are chosen for: the client's content profile (a Warfront or Musou profile is not the original's versus play).</summary>
    static LoadTipMode LoadingTipMode()
    {
        try { return (ContentArg() & (ContentExtras.Warfront | ContentExtras.Musou)) != 0 ? LoadTipMode.Other : LoadTipMode.Versus; }
        catch (ArgumentException) { return LoadTipMode.Versus; }
    }

    void AddLoadingTip(Font font)
    {
        if (NoLoadingTips || _loadingLayer is null || _gameDir.Length == 0) return;
        _loadingTipLabel = new Label
        {
            Name = "Tip", Text = "", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, MouseFilter = Control.MouseFilterEnum.Ignore,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
        };
        _loadingTipLabel.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _loadingTipLabel.AddThemeFontOverride("font", font);
        _loadingTipLabel.AddThemeColorOverride("font_color", new Color(0.88f, 0.88f, 0.88f));
        _loadingTipLabel.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.6f));
        _loadingLayer.AddChild(_loadingTipLabel);
        _loadingTipSizeFor = new Vector2(-1f, -1f);
        string gameDir = _gameDir;
        var mode = LoadingTipMode();
        _loadingTipsLoad = Task.Run(() =>
        {
            var tips = LoadTips.Load(gameDir);
            string localePath = System.IO.Path.Combine(gameDir, "data", "locale", "english", "ucs.pc");
            if (tips is null || !System.IO.File.Exists(localePath)) return ((IReadOnlyList<string>)Array.Empty<string>(), LoadTips.DefaultCycleSeconds);
            return (tips.Texts(mode, SmFormats.Locale.LocaleTable.Open(localePath)), tips.CycleSeconds);
        });
    }

    /// <summary>Per frame while the loading screen is up: takes the loaded tips once, then shows the cycle's tip (the binding tokens expanded with the current keys).</summary>
    void UpdateLoadingTip()
    {
        if (_loadingTipLabel is null) return;
        _loadingTipClock += Mathf.Min(GetProcessDeltaTime(), 0.25);
        if (_loadingTips is null)
        {
            if (_loadingTipsLoad is not { IsCompleted: true } load) return;
            _loadingTips = load.IsCompletedSuccessfully ? load.Result.Texts : Array.Empty<string>();
            if (load.IsCompletedSuccessfully) _loadingTipSeconds = load.Result.Cycle;
            if (!load.IsCompletedSuccessfully) GD.PrintErr("loading tips: " + (load.Exception?.GetBaseException().Message ?? "cancelled"));
            _loadingTipCycle = new LoadTipCycle(_loadingTips.Count, new Random());
            if (LogLoadingTips) GD.Print($"LOADING TIPS {_loadingTips.Count} tips for {LoadingTipMode()}, cycle {_loadingTipSeconds:0.#} s");
        }
        int index = _loadingTipCycle!.At(_loadingTipClock, _loadingTipSeconds);
        if (index < 0 || index == _loadingTipShown) return;
        _loadingTipShown = index;
        var bindings = ControlsInput.Bindings;
        _loadingTipLabel.Text = LoadTips.Expand(_loadingTips[index], token => ControlActions.TextTokenKey(bindings, token));
        if (LogLoadingTips) GD.Print($"LOADING TIP t {_loadingTipClock:F1} #{index}: {_loadingTipLabel.Text.Replace('\n', ' ')}");
    }

    /// <summary>
    /// The tip's size and place for the window: 20 px at 1080 high, in the middle 60 % of the width, its bottom 8 % above the window's; again whenever the width or the height
    /// changes (review 2026-12-08: a width-only resize left the old margins).
    /// </summary>
    void SizeLoadingTip()
    {
        if (_loadingTipLabel is null) return;
        var size = GetViewport().GetVisibleRect().Size;
        if (size == _loadingTipSizeFor) return;
        _loadingTipSizeFor = size;
        float width = size.X, height = size.Y;
        _loadingTipLabel.AddThemeFontSizeOverride("font_size", Mathf.Max(12, Mathf.RoundToInt(height / 1080f * 20f)));
        _loadingTipLabel.AddThemeConstantOverride("shadow_outline_size", Mathf.Max(2, Mathf.RoundToInt(height / 1080f * 6f)));
        _loadingTipLabel.OffsetLeft = Mathf.RoundToInt(width * 0.2f);
        _loadingTipLabel.OffsetRight = -Mathf.RoundToInt(width * 0.2f);
        _loadingTipLabel.OffsetBottom = -Mathf.RoundToInt(height * 0.08f);
    }
}
