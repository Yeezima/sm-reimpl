using System.Numerics;
using SmClient.Looks;
using SmSim;
using Xunit.Abstractions;

namespace SmNet.Tests;

/// <summary>
/// Death screen round 2 (owner 2026-12-05: "only allies with teleport homer should be added to the list - not all teammates"): the Classic spawn list's ally rows come from
/// <see cref="SpawnChoiceRules.Options"/>, which offers an ally only when the scoreboard marks him a living Teleport Homer carrier (the server's own rule: World.SpawnOptions /
/// IsHomerCarrierFor, pinned in PvpDeploySpawnTests). The install's own tip (locale 121975) says the same: respawn on teammates who have the Teleport Homer perk equipped.
/// </summary>
public class SpawnListHomerTests(ITestOutputHelper output)
{
    static Scoreboard Board(int homers, int plain, int points)
    {
        var rows = new List<ScoreEntry> { new(1, Team.SpaceMarines, 0, 0, 0, Name: "Self") };
        int id = 2;
        for (int i = 0; i < homers; i++, id++) rows.Add(new ScoreEntry(id, Team.SpaceMarines, 0, 0, 0, Name: $"Carrier {i}", Homer: true));
        for (int i = 0; i < plain; i++, id++) rows.Add(new ScoreEntry(id, Team.SpaceMarines, 0, 0, 0, Name: $"Plain {i}"));
        rows.Add(new ScoreEntry(id, Team.Chaos, 1, 0, 0, Name: "Enemy carrier", Homer: true));
        var cps = Enumerable.Range(0, points).Select(i => new ControlPointInfo(((char)('a' + i)).ToString(), new Vector3(i, 0f, 0f), 5f, 5f)).ToArray();
        return new Scoreboard(1, true, 41, 0f, false, [.. rows], points > 0 ? new SeizeGroundInfo(20f, 10f, 1, 1f, cps) : null);
    }

    static SpawnListModel List(Scoreboard board, int points, int held, Func<IReadOnlyList<SpawnChoice>, SpawnChoice> pick)
    {
        ControlPointView[] cps = [.. Enumerable.Range(0, points).Select(i => new ControlPointView(i < held ? Team.SpaceMarines : Team.Chaos, Team.None, 0f, false))];
        var options = SpawnChoiceRules.Options(board, ContentExtras.None, 1, Team.SpaceMarines, cps);
        string Name(int id) => board.Players.First(r => r.PlayerId == id).Name;
        return SpawnListRules.Build(options, points > 0, cps, Name, pick(options), 2f, 0f, 5f);
    }

    [Fact]
    public void Only_allies_carrying_Teleport_Homer_get_a_row_and_the_picked_row_always_survives()
    {
        // An 8 v 8 Annihilation side: two carriers, five teammates without the perk, an enemy carrier.
        var list = List(Board(2, 5, 0), 0, 0, o => o[^1]);
        Assert.Equal(["Default Spawn", "Carrier 0", "Carrier 1"], list.Rows.Select(r => r.Label));
        Assert.DoesNotContain(list.Rows, r => r.Label.StartsWith("Plain", StringComparison.Ordinal) || r.Label == "Enemy carrier");
        Assert.True(list.Rows[^1].Picked);
        // Every row laid out at 16:9 and 4:3, with the error and the cursor hint; the picked row is always among them.
        foreach (var (w, h) in new[] { (1920, 1080), (1024, 768), (1280, 1024) })
            foreach (bool old in new[] { false, true })
            {
                var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                foreach (int homers in new[] { 0, 2, 7 })
                    foreach (var (points, held) in new[] { (0, 0), (3, 2), (5, 5) })
                    {
                        var l = List(Board(homers, 7 - homers, points), points, held, o => o[^1]);
                        var input = new ClassicDeathInputs { List = l, PickKey = "E", ArmoryKey = "ESC", Error = "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE", HintKey = "SPACE", Hint = DeathCursor.ShowCursorWords };
                        var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate, oldPositions: old);
                        int picked = l.Rows.Select((x, i) => (x, i)).Single(x => x.x.Picked).i;
                        Assert.Contains(r.Of(ClassicItemKind.Row), i => i.Index == picked);
                    }
            }
    }

    /// <summary>Round 2 review: how many rows survive at 16:9 and 4:3 (100 %, the aligned places, the hint shown, with and without the loadout error). With carriers only every row fits in most cases; 16:9 loses rows only with seven carriers (or four with five points and an error); 4:3 loses rows when points and carriers come together.</summary>
    [Fact]
    public void The_surviving_row_counts_at_16_by_9_and_4_by_3_are_pinned()
    {
        var lines = new List<string>();
        foreach (var (w, h) in new[] { (1920, 1080), (1024, 768) })
            foreach (bool error in new[] { false, true })
            foreach (int homers in new[] { 0, 2, 4, 7 })
                foreach (int points in new[] { 0, 3, 5 })
                {
                    var (vw, vh) = DeathScreenLayout.VirtualSize(w, h);
                    var l = List(Board(homers, 7 - homers, points), points, points, o => o[0]);
                    var input = new ClassicDeathInputs { List = l, PickKey = "E", ArmoryKey = "ESC", Error = error ? "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE" : "", HintKey = "SPACE", Hint = DeathCursor.ShowCursorWords };
                    var r = ClassicDeathLayout.Compute(vw, vh, input, DeathScreenLayoutTests.Estimate);
                    int shown = r.Of(ClassicItemKind.Row).Count();
                    lines.Add($"{w}x{h} error {error} carriers {homers} points {points}: {shown}/{l.Rows.Count}");
                    Assert.True(Pinned(w, error, homers, points, l.Rows.Count) == shown, lines[^1]);
                }
        output.WriteLine(string.Join("\n", lines));
    }

    /// <summary>
    /// The pinned counts (the aligned places at 100 %, the cursor hint shown): every row, except the cases listed (carriers left out from the last up, never the picked one; the list keeps its
    /// floor and the owner's centred place: "just keep it where it is").
    /// </summary>
    static int Pinned(int w, bool error, int homers, int points, int rows) => Short.TryGetValue((w, error, homers, points), out int n) ? n : rows;

    static readonly Dictionary<(int W, bool Error, int Homers, int Points), int> Short = new()
    {
        [(1920, false, 7, 3)] = 10, [(1920, false, 7, 5)] = 10,
        [(1920, true, 4, 5)] = 8, [(1920, true, 7, 3)] = 8, [(1920, true, 7, 5)] = 8,
        [(1024, false, 2, 5)] = 7, [(1024, false, 4, 3)] = 7, [(1024, false, 4, 5)] = 7, [(1024, false, 7, 3)] = 7, [(1024, false, 7, 5)] = 7,
        [(1024, true, 2, 3)] = 5, [(1024, true, 2, 5)] = 6, [(1024, true, 4, 3)] = 5, [(1024, true, 4, 5)] = 6, [(1024, true, 7, 0)] = 7, [(1024, true, 7, 3)] = 5, [(1024, true, 7, 5)] = 6,
    };
}
