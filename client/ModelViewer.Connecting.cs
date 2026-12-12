using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.FrontEnd;
using SmClient.Looks;

namespace SmClient;

/// <summary>
/// classic-ui-m4: the CONNECTING page (approved board 03) over a real join from the online pages. It is made with the networked view (<see cref="OnJoin"/>, not for a rotation rejoin; a profile follow of the player's own join or RETRY shows it again), stands over the
/// loading screen while the client waits for the server's first answer, gives way once the server answers (the map's loading screen, then the match), and shows a failed join's reason with RETRY
/// (one new attempt with the same request) and BACK. CANCEL (and Esc / B while connecting) drops the attempt and returns to the page that started it with nothing said; a late answer cannot reach
/// a dropped view. Bots and <c>--old-online-menu</c> never see it. Ours.
/// </summary>
public partial class ModelViewer
{
    CanvasLayer? _connectingLayer;
    ConnectingPage? _connectingPage;
    bool _ownJoinRun;   // re-review RN1: the networked view comes from the player's own join or RETRY (a profile follow of it too), not a rotation rejoin
    bool _failedMouseFreed;   // re-review RN4: the failed page frees the mouse once, on entering the failed state

    /// <summary>The page's layer: over the loading screen (100), under the blink (127).</summary>
    public const int ConnectingLayer = 105;   // not 110: the menus' focus glow's number (review N7)

    /// <summary>The CONNECTING page while it is up (the capture aids read it).</summary>
    public ConnectingPage? Connecting => _connectingPage;

    void ShowConnectingPage(JoinRequest request)
    {
        DropConnectingPage();
        _failedMouseFreed = false;
        if (request.Online is not { } online || _launchArgs.ContainsKey("bot")) return;
        _connectingLayer = new CanvasLayer { Name = "ConnectingLayer", Layer = ConnectingLayer };
        // The menus' own backdrop behind the frame (the loading screen's text must not show through): the same video or still as every menu page, black under it.
        var black = ConnectingPage.Blocker();   // review C2: a click beside the buttons must not reach the match (it would capture the mouse); re-review RR1: nor a sideways wheel
        black.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _connectingLayer.AddChild(black);
        var backdrop = UiKit.MenuBackground();
        backdrop.MouseFilter = Control.MouseFilterEnum.Ignore;
        backdrop.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        _connectingLayer.AddChild(backdrop);
        _connectingPage = new ConnectingPage(online, CancelJoin, RetryJoin, BackAtBlink) { Name = "ConnectingPage" };
        _connectingLayer.AddChild(_connectingPage);
        AddChild(_connectingLayer);
        UiSounds.Current?.Attach(_connectingLayer);
        Input.MouseMode = Input.MouseModeEnum.Visible;
        GD.Print($"CONNECTING: shown for a {online.Origin} join");
        _connectingShownAt = _elapsed;
    }

    /// <summary>
    /// <c>--connect-input-test</c> (review B1 test aid): 4 s after a join reached the match, one mouse motion (200 px right) and, 0.3 s later, one left click (released 0.1 s later) go
    /// through Godot's input queue; the log says the mouse mode, the view's yaw and its own shots before and after (<c>CONNECTINPUT</c> lines). With the mouse captured the motion turns
    /// and the click fires; with it free the motion does nothing and the click only captures the mouse.
    /// </summary>
    void InputTestAfterJoin(NetworkView view)
    {
        if (!_launchArgs.ContainsKey("connect-input-test") || _inputTestStarted) return;
        _inputTestStarted = true;
        var tree = GetTree();
        tree.CreateTimer(4.0).Timeout += () =>
        {
            if (!IsInstanceValid(view)) return;
            var before = view.JoinInputProbe;
            GD.Print($"CONNECTINPUT before: mouse {Input.MouseMode}, yaw {before.Yaw:F3}, shots {before.Shots}");
            Input.ParseInputEvent(new InputEventMouseMotion { Relative = new Vector2(200f, 0f), Position = new Vector2(400f, 300f) });
            tree.CreateTimer(0.3).Timeout += () =>
            {
                Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, Position = new Vector2(400f, 300f) });
                tree.CreateTimer(0.1).Timeout += () => Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false, Position = new Vector2(400f, 300f) });
                tree.CreateTimer(1.5).Timeout += () =>
                {
                    if (!IsInstanceValid(view)) return;
                    var after = view.JoinInputProbe;
                    GD.Print($"CONNECTINPUT after: mouse {Input.MouseMode}, yaw {after.Yaw:F3} (turned {Mathf.Abs(after.Yaw - before.Yaw) > 0.001f}), shots {after.Shots} (fired {after.Shots > before.Shots})");
                };
            };
        };
    }
    bool _inputTestStarted;

    double _connectingShownAt;
    static bool _cancelAidUsed;

    /// <summary><c>--connect-cancel-after &lt;s&gt;</c> (test aid): CANCEL pressed that long after the page showed, once per run.</summary>
    void CancelAid(ConnectingPage page)
    {
        if (_cancelAidUsed || page.Phase != ConnectPhase.Connecting || _launchArgs.GetValueOrDefault("connect-cancel-after") is not { } after
            || !double.TryParse(after, System.Globalization.CultureInfo.InvariantCulture, out double s) || _elapsed - _connectingShownAt < s) return;
        _cancelAidUsed = true;
        GD.Print("CONNECTING: the test aid presses CANCEL");
        page.Cancel.EmitSignal(BaseButton.SignalName.Pressed);
    }

    void DropConnectingPage()
    {
        _connectingLayer?.QueueFree();
        _connectingLayer = null; _connectingPage = null;
    }

    /// <summary>
    /// Per frame: the page follows the join: up while connecting; hidden once the server has answered (the map's loading screen shows the load); up again with the reason when the join fails
    /// after all (a refusal after the Challenge, such as a full server or the rules); gone once connected.
    /// </summary>
    void UpdateConnectingPage()
    {
        if (_connectingPage is not { } page || _connectingLayer is not { } layer) return;
        var n = _network;
        if (n is { ConnectionFailed: false, JoinStatus: SmNet.ClientStatus.Connected })
        {
            DropConnectingPage();
            string mouse = n.CaptureMouseForJoin();   // review B1: the mouse back to the match, as the join captured it before M4
            GD.Print($"CONNECTING: connected; the page is gone; {mouse}");
            return;
        }
        switch (OnlineRules.PageFor(n is not null, n?.ConnectionFailed == true, n is not null && n.JoinStatus is null or SmNet.ClientStatus.Connecting, n?.ServerAnswered == true))
        {
            case OnlineRules.Show.Connecting:
                layer.Visible = true;
                _failedMouseFreed = false;
                if (page.Phase != ConnectPhase.Connecting) page.ShowConnecting();
                CancelAid(page);
                break;
            case OnlineRules.Show.Failed:
                if (page.Phase != ConnectPhase.Failed || !layer.Visible) GD.Print($"CONNECTING: failed ({n!.JoinStatus}, {n.RejectedBecause})");
                layer.Visible = true;
                page.ShowFailed(OnlineRules.FailureTitle(n!.JoinStatus, n.RejectedBecause, n.LocalJoinError), n.FailureText);
                if (!_failedMouseFreed) { Input.MouseMode = Input.MouseModeEnum.Visible; _failedMouseFreed = true; }   // re-review RN4: once, so PadHost may hide the cursor again
                break;
            default:
                if (layer.Visible)
                {
                    layer.Visible = false;
                    string mouse = n?.CaptureMouseForJoin() ?? "no view";   // review B1: the loading screen and the match have the mouse, as before M4
                    GD.Print($"CONNECTING: the server answered; the map's loading screen takes over; {mouse}");
                }
                break;
        }
        if (_backHint is not null && layer.Visible) _backHint.Visible = false;   // the page has its own BACK
    }

    /// <summary>CANCEL (and Esc / B while connecting): the attempt is dropped and the page that started it comes back, nothing said.</summary>
    void CancelJoin()
    {
        GD.Print("CONNECTING: cancelled");
        AtBlink(() => { if (_fromFrontEnd && _network is not null) BackToFrontEnd(""); }, MenuBuilt);   // review N1: whatever the client reached meanwhile (a connected one leaves properly)
    }

    /// <summary>RETRY on a failed join: one new attempt with the same request (the loadout as it is now).</summary>
    void RetryJoin()
    {
        GD.Print("CONNECTING: retry");
        AtBlink(() =>
        {
            if (!_fromFrontEnd || FrontEndLaunch.Current is not { } request || _network is not { ConnectionFailed: true }) return;
            DropNetwork();
            OnJoin(request with { Plan = request.Services.PlanFor() ?? request.Plan });
        });
    }

    /// <summary>Esc or B while the page is up: CANCEL while connecting, BACK once failed (true: handled).</summary>
    bool ConnectingBack()
    {
        if (_connectingPage is null) return false;
        // Review C3: while still connecting (the page up, or hidden during the map load) Esc cancels without a message; a failed join goes Back with its reason.
        if (_network is { ConnectionFailed: true }) BackAtBlink(); else CancelJoin();
        return true;
    }

    /// <summary>The screenshot gate of a networked view: with <c>--connect-failed-shot</c> only the failed page a second after it showed, else the view's own.</summary>
    bool NetworkShotReady(NetworkView view) => _launchArgs.ContainsKey("connect-failed-shot") ? ConnectFailedShotReady : view.ReadyForScreenshot;

    /// <summary><c>--connect-failed-shot</c> (capture aid): the screenshot is taken once the page shows a failed join for a second.</summary>
    bool ConnectFailedShotReady => _launchArgs.ContainsKey("connect-failed-shot") && _connectingPage is { Phase: ConnectPhase.Failed } && (_failedShotAt ??= _elapsed) + 1.0 < _elapsed;
    double? _failedShotAt;
}
