using SmNet;

namespace SmClient;

/// <summary>
/// lighting-1130 timing harness (test aid; <see cref="PresentTrace"/>): what the trace needs to know from the networked view to tag a frame as
/// loading or gameplay. Read only; nothing in the game uses it.
/// </summary>
public partial class NetworkView
{
    /// <summary>Connected, no error and the loading screen gone: the frame is a gameplay frame (a bot client shows no loading screen, so the connection is asked too).</summary>
    public bool PerfInWorld => _error == "" && _client is { Status: ClientStatus.Connected } && !LoadingShown;
}
