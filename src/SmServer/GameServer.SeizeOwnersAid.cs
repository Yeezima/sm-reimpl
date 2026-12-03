namespace SmServer;

/// <summary>Death screen M3b test aid: gives Seize Ground's control points their owners at the start of play, loopback-bound servers only (captures for screenshots of the spawn list).</summary>
public sealed partial class GameServer
{
    int _seizeOwnersState;   // 0 untouched, 1 done, -1 refused
    /// <summary>The test aid's letters, read once when the server starts (review nit: not every tick); empty: off.</summary>
    static readonly string SeizeOwnersLetters = Environment.GetEnvironmentVariable("SM_SEIZE_OWNERS") ?? "";

    /// <summary>
    /// <c>SM_SEIZE_OWNERS=&lt;letters&gt;</c> (test aid; the server must be bound to 127.0.0.1): once the match is playing, point i takes the owner of letter i (<c>M</c> the Space Marines, <c>C</c> Chaos, <c>-</c> none),
    /// held at full hold (<see cref="SmSim.World.TestSetPointOwner"/>), logged once. Capturing goes on by the game's rules afterwards.
    /// </summary>
    void SeizeOwnersAid()
    {
        if (_seizeOwnersState != 0 || SeizeOwnersLetters is not { Length: > 0 } letters) return;
        if (World.State != SmSim.MatchState.Playing || World.Points.Count == 0) return;
        var args = Environment.GetCommandLineArgs();
        int at = Array.IndexOf(args, "--bind");
        if (at < 0 || at + 1 >= args.Length || !System.Net.IPAddress.TryParse(args[at + 1], out var bound) || !System.Net.IPAddress.IsLoopback(bound))
        {
            _seizeOwnersState = -1;
            Log?.Invoke("test aid SM_SEIZE_OWNERS refused: the server is not bound to 127.0.0.1 (--bind 127.0.0.1)");
            return;
        }
        _seizeOwnersState = 1;
        for (int i = 0; i < letters.Length && i < World.Points.Count; i++)
        {
            var owner = char.ToUpperInvariant(letters[i]) switch { 'M' => SmSim.Team.SpaceMarines, 'C' => SmSim.Team.Chaos, _ => SmSim.Team.None };
            World.TestSetPointOwner(i, owner);
        }
        Log?.Invoke($"test aid SM_SEIZE_OWNERS: points {string.Join(" ", World.Points.Select((p, i) => $"{(char)('A' + i)}={p.Owner}"))}");
    }
}
