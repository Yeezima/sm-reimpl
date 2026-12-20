using System.Text.RegularExpressions;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// trust-first-1220 G2: class check for capture-feedback-1220 review-1 F1. The simulation's <c>Contested</c> flag (and the last progress) stays latched after a Seize Ground match ends, until the
/// restart. So feedback that reacts to the local player standing on a point (the capture tick, the capture bar, anything added later) must take that point through
/// <c>SeizeSounds.OnPointWhilePlaying</c>, which gives none unless the match is Playing. These are source checks over the client, which the test assembly cannot run.
/// <list type="bullet">
/// <item>Every use of the client's on-point lookup (<c>OnPointIndex</c>) is gated by the match state on the same statement.</item>
/// <item>Every client file that reads a capture point's live <c>.Contested</c> is classified below, so a new HUD or sound consumer of point state cannot appear without someone deciding whether it
/// must go quiet after the match ends.</item>
/// </list>
/// The behaviour of the gate itself (a real world ended during a contest) is tested in <c>SeizeGroundTests</c>.
/// </summary>
public class CaptureFeedbackMatchStateClassTests
{
    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("SmReimpl.slnx not found above the test output");
    }

    /// <summary>The client's C# sources (Godot's generated folder excluded), as repository-relative paths with forward slashes and their text.</summary>
    static IEnumerable<(string Path, string Text)> ClientSources()
    {
        string root = RepoRoot(), client = Path.Combine(root, "client");
        foreach (var f in Directory.EnumerateFiles(client, "*.cs", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
            if (rel.Contains("/.godot/", StringComparison.Ordinal)) continue;
            yield return (rel, File.ReadAllText(f));
        }
    }

    static string WithoutComment(string line) => line.IndexOf("//", StringComparison.Ordinal) is var i and >= 0 ? line[..i] : line;

    [Fact]
    [Trait("Category", "Guard")]
    public void Every_use_of_the_point_the_player_stands_on_is_gated_by_the_match_playing()
    {
        var definition = new Regex(@"\bint\s+OnPointIndex\s*\(", RegexOptions.CultureInvariant);
        var use = new Regex(@"\bOnPointIndex\s*\(", RegexOptions.CultureInvariant);
        var gated = new Regex(@"\bSeizeSounds\.OnPointWhilePlaying\s*\(\s*OnPointIndex\s*\(", RegexOptions.CultureInvariant);
        var failures = new List<string>();
        int uses = 0;
        foreach (var (path, text) in ClientSources())
        {
            var lines = text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string code = WithoutComment(lines[i]);
                if (!use.IsMatch(code) || definition.IsMatch(code)) continue;
                uses += use.Matches(code).Count;
                if (use.Matches(code).Count != gated.Matches(code).Count)
                    failures.Add($"{path}:{i + 1}: {code.Trim()}");
            }
        }
        Assert.True(uses >= 2, $"only {uses} uses of OnPointIndex found: the capture tick and the capture bar both read it (has it been renamed? update this check)");
        Assert.True(failures.Count == 0,
            "feedback from the point the player stands on must go through SeizeSounds.OnPointWhilePlaying(OnPointIndex(me), match.State): the sim's Contested flag stays set over the end screens (review-1 F1)\n"
            + string.Join("\n", failures));
    }

    /// <summary>
    /// The client files that read a capture point's live <c>.Contested</c>, each with why it may: gated (it only draws for the point <c>SeizeSounds.OnPointWhilePlaying</c> gives),
    /// a copy or a demo (not feedback), or <b>shown in every match state</b>: the point's own state display (markers, score panel, labels), which still shows the latched flag over the end screens.
    /// The last group is listed as found on 2026-12-20 and is an open question for the lead, not a ruling that it is right.
    /// </summary>
    static readonly Dictionary<string, string> ContestedReaders = new(StringComparer.Ordinal)
    {
        ["client/Hud/Hud.CaptureBar.cs"] = "gated: draws only for Hud.CapturePoint, which NetworkView sets through OnPointWhilePlaying",
        ["client/NetworkView.cs"] = "copy: fills the HUD's point list from the snapshot",
        ["client/Hud/Hud.ScoreBox.cs"] = "demo: the --hud-capture-demo and score box preview states",
        ["client/Hud/Hud.Panels.cs"] = "shown in every match state: the score panel's point text (open: see trust-first-1220 G2 handoff)",
        ["client/Hud/Hud.PointHud.cs"] = "shown in every match state: the point markers' look (open: see trust-first-1220 G2 handoff)",
        ["client/HudDecorators.cs"] = "shown in every match state: the point labels (open: see trust-first-1220 G2 handoff)",
        ["client/NetworkView.Seize.cs"] = "shown in every match state: the world markers' pulse and the capture log (open: see trust-first-1220 G2 handoff)",
    };

    [Fact]
    [Trait("Category", "Guard")]
    public void Every_client_reader_of_a_points_contested_flag_is_classified()
    {
        var read = new Regex(@"\.Contested\b", RegexOptions.CultureInvariant);
        var found = ClientSources().Where(s => s.Text.Split('\n').Any(l => read.IsMatch(WithoutComment(l)))).Select(s => s.Path).ToHashSet(StringComparer.Ordinal);
        var unclassified = found.Except(ContestedReaders.Keys).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        Assert.True(unclassified.Length == 0,
            "a new client file reads a capture point's Contested flag: decide whether its feedback must go quiet unless the match is Playing (SeizeSounds.OnPointWhilePlaying) and classify it here\n"
            + string.Join("\n", unclassified));
        var stale = ContestedReaders.Keys.Except(found).ToArray();
        Assert.True(stale.Length == 0, "classified files that no longer read Contested (remove them): " + string.Join(", ", stale));
    }
}
