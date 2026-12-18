using System.Text.RegularExpressions;

namespace SmFormats.Tests;

/// <summary>
/// The project's skills (.claude/skills/&lt;name&gt;/SKILL.md, fresh-session workflow 2026-12-18): each one has YAML front matter with
/// <c>name</c> equal to its folder name (lowercase letters, digits and hyphens, 1-64 characters, no leading, trailing or double hyphen),
/// a non-empty <c>description</c> of at most 1024 characters that starts with "Use when", and <c>metadata.version</c> directly under
/// <c>metadata:</c>. Block-scalar descriptions and a flow-mapping <c>metadata</c> are valid YAML this line check does not read; they are
/// reported as unsupported by name. A malformed skill is not offered by the Skill tool, so a dispatched stage would silently run without
/// it. Text only: nothing is started.
/// </summary>
public sealed class ProjectSkillsTests
{
    /// <summary>The stage skills the dispatch routing index names (agent-coordination operations/routing.md).</summary>
    static readonly string[] Expected = ["sm-dispatch", "sm-implement", "sm-integrate", "sm-mcl-qa", "sm-release-evidence", "sm-review"];

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }

    static string SkillsDir() => Path.Combine(Root(), ".claude", "skills");

    /// <summary>Every problem with one skill's SKILL.md text; empty when the skill is well formed.</summary>
    internal static List<string> Problems(string folder, string text)
    {
        var problems = new List<string>();
        var m = Regex.Match(text.Replace("\r\n", "\n"), @"\A---\n(?<fm>.*?)\n---(\n|\z)", RegexOptions.Singleline);
        if (!m.Success) { problems.Add("no YAML front matter between leading --- lines"); return problems; }
        string[] lines = m.Groups["fm"].Value.Split('\n');

        string? name = TopLevel(lines, "name");
        if (string.IsNullOrEmpty(name)) problems.Add("name is missing or empty");
        else
        {
            if (name.Length > 64 || !Regex.IsMatch(name, @"\A[a-z0-9]+(-[a-z0-9]+)*\z"))
                problems.Add("name '" + name + "' must be 1-64 lowercase letters, digits and single inner hyphens");
            if (!string.Equals(name, folder, StringComparison.Ordinal))
                problems.Add("name '" + name + "' differs from its folder '" + folder + "'");
        }

        string? description = TopLevel(lines, "description");
        if (string.IsNullOrWhiteSpace(description)) problems.Add("description is missing or empty");
        else if (BlockScalar.IsMatch(description))
            problems.Add("description: block scalar not supported (write the description on its own line as a plain or quoted scalar)");
        else
        {
            if (description.Length > 1024) problems.Add("description is " + description.Length + " characters, more than 1024");
            if (!description.StartsWith("Use when", StringComparison.Ordinal)) problems.Add("description does not start with \"Use when\"");
        }

        string? metadata = TopLevel(lines, "metadata");
        if (metadata is not null && metadata.StartsWith('{'))
            problems.Add("metadata: flow mapping not supported (write metadata: then one indented key: value per line)");
        else if (string.IsNullOrWhiteSpace(Nested(lines, "metadata", "version"))) problems.Add("metadata.version is missing or empty");
        return problems;
    }

    /// <summary>A YAML block scalar indicator (<c>&gt;</c> or <c>|</c>, optional chomping and indentation, optional comment).</summary>
    static readonly Regex BlockScalar = new(@"\A[>|]([+-]?[1-9]?|[1-9][+-])\s*(#.*)?\z");

    /// <summary>A top-level scalar (no indentation), unquoted; null when absent.</summary>
    static string? TopLevel(string[] lines, string key)
    {
        foreach (string line in lines)
        {
            var m = Regex.Match(line, @"\A" + Regex.Escape(key) + @":(?<v>.*)\z");
            if (m.Success) return Unquote(m.Groups["v"].Value.Trim());
        }
        return null;
    }

    /// <summary>
    /// A scalar exactly one level under a top-level mapping key (<c>parent:</c> then <c>key: value</c> at the indentation of the
    /// mapping's first child); a key nested deeper does not count. Null when absent.
    /// </summary>
    static string? Nested(string[] lines, string parent, string key)
    {
        int i = Array.FindIndex(lines, l => Regex.IsMatch(l, @"\A" + Regex.Escape(parent) + @":\s*\z"));
        if (i < 0) return null;
        int indent = -1;
        for (int j = i + 1; j < lines.Length && (lines[j].Length == 0 || char.IsWhiteSpace(lines[j][0])); j++)
        {
            if (lines[j].Trim().Length == 0) continue;
            int lead = lines[j].Length - lines[j].TrimStart().Length;
            if (indent < 0) indent = lead;
            if (lead != indent) continue;
            var m = Regex.Match(lines[j], @"\A\s+" + Regex.Escape(key) + @":(?<v>.*)\z");
            if (m.Success) return Unquote(m.Groups["v"].Value.Trim());
        }
        return null;
    }

    static string Unquote(string v) =>
        v.Length >= 2 && (v[0] == '"' && v[^1] == '"' || v[0] == '\'' && v[^1] == '\'') ? v[1..^1] : v;

    [Fact]
    public void Every_project_skill_is_well_formed()
    {
        string dir = SkillsDir();
        Assert.True(Directory.Exists(dir), "missing .claude/skills");
        string[] folders = Directory.GetDirectories(dir).Select(Path.GetFileName).Select(n => n!).Order(StringComparer.Ordinal).ToArray();
        foreach (string name in Expected) Assert.Contains(name, folders);
        foreach (string folder in folders)
        {
            string path = Path.Combine(dir, folder, "SKILL.md");
            Assert.True(File.Exists(path), "missing " + folder + "/SKILL.md");
            List<string> problems = Problems(folder, File.ReadAllText(path));
            Assert.True(problems.Count == 0, folder + ": " + string.Join("; ", problems));
        }
    }

    const string Good = "---\nname: sm-sample\ndescription: Use when a test needs a well-formed skill.\nmetadata:\n  version: \"1\"\n  sop: x.md\n---\n# Body\n";

    [Fact]
    public void A_well_formed_synthetic_skill_passes() => Assert.Empty(Problems("sm-sample", Good));

    public static TheoryData<string, string, string> BadSkills => new()
    {
        // folder, SKILL.md text, expected fragment of a problem
        { "sm-sample", "# No front matter\n", "front matter" },
        { "sm-sample", "---\nname: sm-sample\ndescription: Use when x.\nmetadata:\n  version: \"1\"\n", "front matter" },
        { "sm-sample", Good.Replace("name: sm-sample", "name: sm-other"), "folder" },
        { "Sm-Sample", Good.Replace("name: sm-sample", "name: Sm-Sample"), "name" },
        { "sm--sample", Good.Replace("name: sm-sample", "name: sm--sample"), "name" },
        { "-sm-sample", Good.Replace("name: sm-sample", "name: -sm-sample"), "name" },
        { "sm-sample-", Good.Replace("name: sm-sample", "name: sm-sample-"), "name" },
        { new string('a', 65), Good.Replace("name: sm-sample", "name: " + new string('a', 65)), "name" },
        { "sm-sample", Good.Replace("name: sm-sample\n", ""), "name" },
        { "sm-sample", Good.Replace("description: Use when a test needs a well-formed skill.", "description:"), "description" },
        { "sm-sample", Good.Replace("description: Use when a test needs a well-formed skill.\n", ""), "description" },
        { "sm-sample", Good.Replace("Use when a test", "Covers a test"), "Use when" },
        { "sm-sample", Good.Replace("Use when a test needs a well-formed skill.", Description(1025)), "1024" },
        { "sm-sample", Good.Replace("  version: \"1\"\n", ""), "metadata.version" },
        { "sm-sample", Good.Replace("metadata:\n  version: \"1\"\n  sop: x.md\n", "version: \"1\"\n"), "metadata.version" },
        { "sm-sample", Good.Replace("  version: \"1\"", "  version:"), "metadata.version" },
        // P1: version deeper than one level under metadata is not metadata.version
        { "sm-sample", Good.Replace("  version: \"1\"\n", "  extra:\n    version: \"1\"\n"), "metadata.version" },
    };

    /// <summary>A description of exactly <paramref name="length"/> characters that starts with "Use when".</summary>
    static string Description(int length) => "Use when " + new string('x', length - "Use when ".Length);

    public static TheoryData<string, string> GoodSkills => new()
    {
        // folder, SKILL.md text: well formed, at the limits (P3) or with metadata.version after a deeper sibling (P1)
        { new string('a', 64), Good.Replace("name: sm-sample", "name: " + new string('a', 64)) },
        { "sm-sample", Good.Replace("Use when a test needs a well-formed skill.", Description(1024)) },
        { "sm-sample", Good.Replace("metadata:\n  version", "metadata:\n  extra:\n    deep: 1\n  version") },
    };

    [Theory]
    [MemberData(nameof(GoodSkills))]
    public void The_validator_accepts_a_well_formed_skill_at_the_limits(string folder, string text) => Assert.Empty(Problems(folder, text));

    public static TheoryData<string, string, string> UnsupportedForms => new()
    {
        // SKILL.md text, expected fragment, fragment that must not appear (the misleading message P2 replaces)
        { Good.Replace("description: Use when", "description: >\n  Use when"), "block scalar not supported", "Use when" },
        { Good.Replace("description: Use when", "description: >-\n  Use when"), "block scalar not supported", "Use when" },
        { Good.Replace("description: Use when", "description: |\n  Use when"), "block scalar not supported", "Use when" },
        { Good.Replace("description: Use when", "description: |-\n  Use when"), "block scalar not supported", "Use when" },
        { Good.Replace("metadata:\n  version: \"1\"\n  sop: x.md\n", "metadata: {version: \"1\", sop: x.md}\n"), "flow mapping not supported", "metadata.version" },
        { Good.Replace("metadata:\n  version: \"1\"\n  sop: x.md\n", "metadata: { version: \"1\" }\n"), "flow mapping not supported", "metadata.version" },
    };

    [Theory]
    [MemberData(nameof(UnsupportedForms))]
    public void The_validator_names_an_unsupported_yaml_form(string text, string fragment, string misleading)
    {
        List<string> problems = Problems("sm-sample", text);
        Assert.Contains(problems, p => p.Contains(fragment, StringComparison.Ordinal));
        Assert.DoesNotContain(problems, p => p.Contains(misleading, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(BadSkills))]
    public void The_validator_rejects_a_malformed_synthetic_skill(string folder, string text, string fragment)
    {
        List<string> problems = Problems(folder, text);
        Assert.Contains(problems, p => p.Contains(fragment, StringComparison.Ordinal));
    }
}
