using Godot;
using SmNet;

namespace SmClient;

/// <summary>
/// What the front end needs to know about the connection (a partial of <see cref="NetworkView"/> in its own file, so the networked view's files stay untouched):
/// whether it is still connecting or has failed, so a Join that goes nowhere has a way back to the menu (<c>ModelViewer.BackToFrontEnd</c>).
/// </summary>
public partial class NetworkView
{
    /// <summary>The client is still waiting for the server's answer.</summary>
    public bool StillConnecting => _error == "" && _client?.Status == ClientStatus.Connecting;

    /// <summary>The join failed or the server is gone (a load error, a rejection, no answer or a disconnect); <see cref="FailureText"/> says what.</summary>
    public bool ConnectionFailed => !Left && ProfileSwitchWanted is null && (_error != "" || _client?.Status is ClientStatus.Rejected or ClientStatus.Disconnected or ClientStatus.NoAnswer);   // host rules M2: a join stopped to follow the server's profile is no failure (no back hint, no Musou retry)

    /// <summary>classic-ui-m4: the server has answered the join (its Challenge came): the CONNECTING page gives way to the map's loading screen.</summary>
    public bool ServerAnswered => _client?.ServerContent is not null;

    /// <summary>classic-ui-m4: the client's state for the CONNECTING page's failure words (null before the client is made), and whether the failure is a local error (a load error).</summary>
    public ClientStatus? JoinStatus => _client?.Status;
    public bool LocalJoinError => _error != "";

    /// <summary>
    /// classic-ui-m4 review B1: the mouse back to the match once the CONNECTING page goes (it freed the mouse for its buttons), under the same conditions as the view's own capture when it
    /// starts (never for a bot, a test window, a replay or an error).
    /// </summary>
    /// <returns>A text for the log: whether the view's start conditions want the capture (true for a player's join), and whether the test window (<c>--test-window</c>, every test run) kept the mouse free.</returns>
    public string CaptureMouseForJoin()
    {
        bool wanted = !_bot && _demoPlayback is null && _error == "";
        if (wanted && !ModelViewer.TestWindow) Input.MouseMode = Input.MouseModeEnum.Captured;
        return $"capture wanted {wanted}, test window {ModelViewer.TestWindow}, mouse {Input.MouseMode}";
    }

    /// <summary>classic-ui-m4 review B1 test aid (<c>--connect-input-test</c>): the view's own yaw and its own basic shots, to show a mouse motion turns and a first click fires.</summary>
    public (float Yaw, int Shots) JoinInputProbe => (_yaw, _ownBasicShots);

    /// <summary>Why the server refused the join (null: not refused).</summary>
    public RejectReason? RejectedBecause => _client is { Status: ClientStatus.Rejected } c ? c.RejectedBecause : null;

    /// <summary>One line for the menu after a failed join; empty while all is well.</summary>
    public string FailureText => ConnectionFailed ? StatusLine().Text : "";
}
