using System.Text.RegularExpressions;

namespace SmFormats.Tests;

/// <summary>
/// The project's agent definitions (.claude/agents, audit item 9, 2026-12-11): the five specialists keep the model and effort of lead protocol sections 8 and 9
/// (agent-coordination operations/lead-protocol.md: Opus Medium implements, a Sonnet Medium tester verifies and writes no test code, Fable High reviews; the
/// plan is the Opus High lead's level), and each runs the PreToolUse guard (.claude/hooks/agent_guard.py) in its mode. Text only: nothing is started.
/// </summary>
public sealed class ProjectAgentsTests
{
    public static TheoryData<string, string, string, string> Agents => new()
    {
        // name, model, effort, guard mode
        { "swarm-developer", "opus", "medium", "base" },
        { "swarm-tester", "sonnet", "medium", "tester" },
        { "swarm-reviewer", "fable", "high", "readonly" },
        { "swarm-architect", "opus", "high", "readonly" },
        { "swarm-designer", "opus", "medium", "base" },
    };

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }

    /// <summary>The YAML frontmatter between the leading <c>---</c> lines, or null.</summary>
    static string? Frontmatter(string text)
    {
        var m = Regex.Match(text.Replace("\r\n", "\n"), @"\A---\n(?<fm>.*?)\n---\n", RegexOptions.Singleline);
        return m.Success ? m.Groups["fm"].Value : null;
    }

    static string? Field(string frontmatter, string key)
    {
        var m = Regex.Match(frontmatter, "^" + Regex.Escape(key) + @":\s*(?<v>.*)$", RegexOptions.Multiline);
        return m.Success ? m.Groups["v"].Value.Trim() : null;
    }

    static string[] Tools(string frontmatter) =>
        Field(frontmatter, "tools") is { } t ? t.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];

    [Theory]
    [MemberData(nameof(Agents))]
    public void Each_agent_names_its_model_effort_and_guard_mode(string name, string model, string effort, string mode)
    {
        string path = Path.Combine(Root(), ".claude", "agents", name + ".md");
        Assert.True(File.Exists(path), "missing " + name + ".md");
        string? fm = Frontmatter(File.ReadAllText(path));
        Assert.NotNull(fm);
        Assert.Equal(name, Field(fm!, "name"));
        Assert.False(string.IsNullOrWhiteSpace(Field(fm!, "description")));
        Assert.Equal(model, Field(fm!, "model"));
        Assert.Equal(effort, Field(fm!, "effort"));
        Assert.Contains("PreToolUse:", fm);
        Assert.Contains("\"$CLAUDE_PROJECT_DIR/.claude/hooks/agent_guard.py\" " + mode + "'", fm);
        Assert.DoesNotContain("Agent", Tools(fm!));   // no recursive teams
    }

    [Fact]
    public void Read_only_roles_get_no_powershell_and_the_tester_reports_by_message()
    {
        string dir = Path.Combine(Root(), ".claude", "agents");
        foreach (string name in new[] { "swarm-reviewer", "swarm-architect" })
        {
            var tools = Tools(Frontmatter(File.ReadAllText(Path.Combine(dir, name + ".md")))!);
            Assert.DoesNotContain("PowerShell", tools);
            Assert.Contains("Bash", tools);    // read-only git only (the guard's readonly mode)
            Assert.Contains("Write", tools);   // the notes folder
        }
        Assert.Contains("SendMessage", Tools(Frontmatter(File.ReadAllText(Path.Combine(dir, "swarm-tester.md")))!));
        Assert.Null(Field(Frontmatter(File.ReadAllText(Path.Combine(dir, "swarm-developer.md")))!, "tools"));   // all tools
    }

    [Fact]
    public void The_guard_script_has_the_three_modes_and_its_self_test()
    {
        string guard = File.ReadAllText(Path.Combine(Root(), ".claude", "hooks", "agent_guard.py"));
        foreach (string mode in new[] { "\"base\"", "\"tester\"", "\"readonly\"" }) Assert.Contains(mode, guard);
        Assert.Contains("--self-test", guard);
        Assert.Contains("return 2", guard);   // exit code 2 refuses the tool call
    }
}
