using System.Text.RegularExpressions;

namespace SmFormats.Tests;

/// <summary>
/// The project's agent definitions (.claude/agents, audit item 9, 2026-12-11): developer, tester and reviewer keep the model and effort of lead protocol sections 8 and 9
/// (agent-coordination operations/lead-protocol.md: Opus Medium implements, a Sonnet Medium tester verifies and writes no test code, Fable High reviews); the architect
/// (Opus High) and designer (Opus Medium) levels are our choice, not named by the protocol. Each runs the PreToolUse guard (.claude/hooks/agent_guard.py) in its mode,
/// and the hook allows the call when the script is missing (review 2026-12-11). No agent can start other agents. Text only: nothing is started; the guard's behaviour
/// is checked by its own self-test (python -I .claude/hooks/agent_guard.py --self-test, run by the CI job).
/// </summary>
[Trait("Category", "Guard")]   // the fast guard set: guards.cmd (dotnet test --filter Category=Guard)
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

    static string[] List(string frontmatter, string key) =>
        Field(frontmatter, key) is { } t ? t.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries) : [];

    static string[] Tools(string frontmatter) => List(frontmatter, "tools");

    static string Fm(string name) => Frontmatter(File.ReadAllText(Path.Combine(Root(), ".claude", "agents", name + ".md")))!;

    /// <summary>The hook line: a missing guard script (or an empty CLAUDE_PROJECT_DIR) allows the call instead of refusing every call (exit 2).</summary>
    static string HookCommand(string mode) =>
        "command: 'f=\"$CLAUDE_PROJECT_DIR/.claude/hooks/agent_guard.py\"; [ -f \"$f\" ] || exit 0; python -I \"$f\" " + mode + "'";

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
        Assert.Contains(HookCommand(mode), fm);
        // No recursive teams: an explicit tool list without Agent, or Agent disallowed.
        string[] tools = Tools(fm!);
        Assert.True(tools.Length > 0 ? !tools.Contains("Agent") && !tools.Contains("Task") : List(fm!, "disallowedTools").Contains("Agent"),
            name + " can start other agents");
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
    public void The_developer_has_every_tool_but_Agent_and_its_guard_sees_every_call()
    {
        string fm = Fm("swarm-developer");
        Assert.Null(Field(fm, "tools"));
        Assert.Contains("Agent", List(fm, "disallowedTools"));
        Assert.Matches(@"(?m)^\s*- matcher: ""\*""\s*$", fm);   // MCP tools (a terminal, file tools) are checked too, not only the built-in ones
        foreach (string name in new[] { "swarm-tester", "swarm-reviewer", "swarm-architect", "swarm-designer" })
        {
            string other = Fm(name);
            Assert.NotEmpty(Tools(other));   // an explicit list of built-in tools: no MCP tool slips past the narrower matcher
            Assert.All(Tools(other), t => Assert.DoesNotContain("mcp__", t));
        }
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
