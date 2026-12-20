using System.Text.RegularExpressions;

namespace SmFormats.Tests;

/// <summary>
/// The fresh-session workflow's entry points stay wired (fixture FX-ROUTING, 2026-12-18): the game <c>CLAUDE.md</c> names the routing
/// index <c>operations/routing.md</c>, and every project skill (.claude/skills/&lt;name&gt;/SKILL.md) names its SOP in
/// <c>metadata.sop</c> as <c>operations/sop/&lt;file&gt;.md</c>, with the six stage skills mapped to their own SOP. A dispatched session
/// that loads a skill without its SOP link, or an entry point without the routing index, would run its stage without the procedure.
/// Text only: nothing is started.
/// </summary>
[Trait("Category", "Guard")]   // the fast guard set: guards.cmd (dotnet test --filter Category=Guard)
public sealed class WorkflowEntryTests
{
    /// <summary>The stage skills and the SOP file each one must name (agent-coordination operations/routing.md).</summary>
    static readonly Dictionary<string, string> ExpectedSop = new(StringComparer.Ordinal)
    {
        ["sm-dispatch"] = "operations/sop/intake-dispatch.md",
        ["sm-implement"] = "operations/sop/implementation.md",
        ["sm-mcl-qa"] = "operations/sop/mcl-qa.md",
        ["sm-review"] = "operations/sop/independent-review.md",
        ["sm-integrate"] = "operations/sop/integration.md",
        ["sm-release-evidence"] = "operations/sop/release-evidence.md",
    };

    const string RoutingIndex = "operations/routing.md";

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }

    /// <summary>Every problem with the entry point text; empty when it names the routing index.</summary>
    internal static List<string> EntryProblems(string claudeMd)
    {
        var problems = new List<string>();
        if (!Regex.IsMatch(claudeMd, @"(?<![\w./-])" + Regex.Escape(RoutingIndex) + @"(?!\.?[\w/-])"))
            problems.Add("CLAUDE.md does not name the routing index " + RoutingIndex);
        return problems;
    }

    /// <summary>
    /// Every problem with one skill's SOP link; empty when <c>metadata.sop</c> is <c>operations/sop/&lt;file&gt;.md</c> and, for a stage
    /// skill, names that stage's SOP.
    /// </summary>
    internal static List<string> SopProblems(string folder, string text)
    {
        var problems = new List<string>();
        var m = Regex.Match(text.Replace("\r\n", "\n"), @"\A---\n(?<fm>.*?)\n---(\n|\z)", RegexOptions.Singleline);
        if (!m.Success) { problems.Add("no YAML front matter, so no metadata.sop"); return problems; }
        string? sop = MetadataSop(m.Groups["fm"].Value.Split('\n'));
        if (string.IsNullOrWhiteSpace(sop)) { problems.Add("metadata.sop is missing or empty"); return problems; }
        if (!Regex.IsMatch(sop, @"\Aoperations/sop/[a-z0-9]+(-[a-z0-9]+)*\.md\z"))
            problems.Add("metadata.sop '" + sop + "' is not of the form operations/sop/<file>.md");
        if (ExpectedSop.TryGetValue(folder, out string? expected) && !string.Equals(sop, expected, StringComparison.Ordinal))
            problems.Add("metadata.sop '" + sop + "' of " + folder + " should be " + expected);
        return problems;
    }

    /// <summary>The <c>sop</c> scalar under the top-level <c>metadata:</c> mapping, unquoted; null when absent.</summary>
    static string? MetadataSop(string[] lines)
    {
        int i = Array.FindIndex(lines, l => Regex.IsMatch(l, @"\Ametadata:\s*\z"));
        if (i < 0) return null;
        for (int j = i + 1; j < lines.Length && (lines[j].Length == 0 || char.IsWhiteSpace(lines[j][0])); j++)
        {
            var m = Regex.Match(lines[j], @"\A\s+sop:(?<v>.*)\z");
            if (!m.Success) continue;
            string v = m.Groups["v"].Value.Trim();
            return v.Length >= 2 && (v[0] == '"' && v[^1] == '"' || v[0] == '\'' && v[^1] == '\'') ? v[1..^1] : v;
        }
        return null;
    }

    [Fact]
    public void The_game_entry_point_names_the_routing_index()
    {
        List<string> problems = EntryProblems(File.ReadAllText(Path.Combine(Root(), "CLAUDE.md")));
        Assert.True(problems.Count == 0, string.Join("; ", problems));
    }

    [Fact]
    public void Every_project_skill_names_its_sop()
    {
        string dir = Path.Combine(Root(), ".claude", "skills");
        Assert.True(Directory.Exists(dir), "missing .claude/skills");
        string[] folders = Directory.GetDirectories(dir).Select(Path.GetFileName).Select(n => n!).Order(StringComparer.Ordinal).ToArray();
        foreach (string name in ExpectedSop.Keys) Assert.Contains(name, folders);
        foreach (string folder in folders)
        {
            string path = Path.Combine(dir, folder, "SKILL.md");
            Assert.True(File.Exists(path), "missing " + folder + "/SKILL.md");
            List<string> problems = SopProblems(folder, File.ReadAllText(path));
            Assert.True(problems.Count == 0, folder + ": " + string.Join("; ", problems));
        }
    }

    [Fact]
    public void A_well_formed_synthetic_entry_and_skill_pass()
    {
        Assert.Empty(EntryProblems(GoodEntry));
        Assert.Empty(SopProblems("sm-implement", GoodSkill));
        Assert.Empty(SopProblems("sm-other", GoodSkill.Replace("name: sm-implement", "name: sm-other").Replace("implementation.md", "other-stage.md")));
    }

    const string GoodEntry = "# CLAUDE.md\nA session with a packet reads `operations/routing.md` in the coordination repository.\n";
    const string GoodSkill = "---\nname: sm-implement\ndescription: Use when x.\nmetadata:\n  version: \"1\"\n  sop: operations/sop/implementation.md\n---\n# Body\n";

    public static TheoryData<string, string> BadEntries => new()
    {
        { "# CLAUDE.md\nNo routing here.\n", "operations/routing.md" },
        { GoodEntry.Replace("operations/routing.md", "operations/routing.txt"), "operations/routing.md" },
        { GoodEntry.Replace("operations/routing.md", "operations/routing.md.bak"), "operations/routing.md" },
        { GoodEntry.Replace("operations/routing.md", "old/operations/routing.md"), "operations/routing.md" },
    };

    [Theory]
    [MemberData(nameof(BadEntries))]
    public void The_entry_check_rejects_a_synthetic_entry_without_the_routing_index(string text, string fragment) =>
        Assert.Contains(EntryProblems(text), p => p.Contains(fragment, StringComparison.Ordinal));

    public static TheoryData<string, string, string> BadSkills => new()
    {
        { "sm-implement", GoodSkill.Replace("  sop: operations/sop/implementation.md\n", ""), "metadata.sop" },
        { "sm-implement", GoodSkill.Replace("operations/sop/implementation.md", "implementation.md"), "operations/sop/" },
        { "sm-implement", GoodSkill.Replace("operations/sop/implementation.md", "operations/sop/review.txt"), "operations/sop/" },
        { "sm-implement", GoodSkill.Replace("operations/sop/implementation.md", "operations/sop/mcl-qa.md"), "implementation.md" },
        { "sm-review", GoodSkill.Replace("name: sm-implement", "name: sm-review"), "independent-review.md" },
        { "sm-implement", GoodSkill.Replace("metadata:\n  version: \"1\"\n  sop: operations/sop/implementation.md\n", "sop: operations/sop/implementation.md\n"), "metadata.sop" },
        { "sm-implement", "# No front matter\n", "metadata.sop" },
    };

    [Theory]
    [MemberData(nameof(BadSkills))]
    public void The_sop_check_rejects_a_synthetic_skill_with_a_bad_sop_link(string folder, string text, string fragment) =>
        Assert.Contains(SopProblems(folder, text), p => p.Contains(fragment, StringComparison.Ordinal));
}
