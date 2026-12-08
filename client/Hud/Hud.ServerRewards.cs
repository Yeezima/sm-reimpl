using SmContent;

namespace SmClient;

// W4b fidelity close-out (protocol 98): a server reward's line (ServerRewardTable), drawn as every reward line is (the movie's icon frame, the install's name, the experience).
public sealed partial class Hud
{
    /// <summary>Adds the reward line of a server reward (<see cref="ServerRewardTable"/>); the newest on top, at most four lines as ever.</summary>
    public void AddServerReward(RewardSpec spec)
    {
        _events.Add(new EventLine("+ " + spec.Name, _time, spec));
        while (_events.Count > 4) _events.RemoveAt(0);
    }
}
