using SmContent;
using SmNet;

namespace SmClient;

// W4b fidelity close-out (protocol 98): the rewards only the server decides (capture, uncapture, savior, reinforcement, death from above, long shot) arrive as RewardEvents
// (GameClient.TakeRewards, each once); each becomes a reward line in the HUD's existing style (Hud.AddServerReward: icon, name, experience, as the kill lines). No new UI element.
public sealed partial class NetworkView
{
    /// <summary>Once a frame: the own server rewards received since the last frame into the HUD's reward lines.</summary>
    void NoteServerRewards()
    {
        if (_client is not { Status: ClientStatus.Connected }) return;
        foreach (var reward in _client.TakeRewards())
            if (ServerRewardTable.For(reward.Kind) is { } spec) _hudView?.AddServerReward(spec);
    }
}
