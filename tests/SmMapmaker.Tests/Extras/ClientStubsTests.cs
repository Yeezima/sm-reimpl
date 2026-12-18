using System.Text.RegularExpressions;

namespace SmMapmaker.Tests;

/// <summary>
/// The Mapmaker project (mapmaker/Mapmaker.csproj) compiles a few client sources as links against the editor stand-ins in
/// mapmaker/addons/sm_mapmaker/ClientStubs.cs. The solution and client builds never compile that project, so a new member used by a linked
/// client file but missing from a stand-in only surfaced at the release's "Building the Mapmaker project" step (2026-12-18: RenderQuality's
/// VistaPriority and WaterAndHazePriority, CS0117). This checks every <c>Stub.Member</c> the linked files use is declared in the stand-ins.
/// </summary>
public class ClientStubsTests
{
    static string RepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) return d.FullName;
        throw new InvalidOperationException("repository root not found");
    }

    [Fact]
    public void EveryStubMemberTheLinkedClientFilesUseIsDeclared()
    {
        var root = RepoRoot();
        var mm = Path.Combine(root, "mapmaker");
        var stubs = File.ReadAllText(Path.Combine(mm, "addons", "sm_mapmaker", "ClientStubs.cs"));
        var classes = Regex.Matches(stubs, @"\bclass\s+(\w+)").Select(m => m.Groups[1].Value).ToArray();
        Assert.Contains("RenderQuality", classes);

        var linked = Regex.Matches(File.ReadAllText(Path.Combine(mm, "Mapmaker.csproj")), @"<Compile\s+Include=""([^""]+)""")
            .Select(m => Path.GetFullPath(Path.Combine(mm, m.Groups[1].Value.Replace('\\', Path.DirectorySeparatorChar))))
            .ToArray();
        Assert.NotEmpty(linked);

        var missing = new List<string>();
        foreach (var file in linked)
        {
            var text = File.ReadAllText(file);
            foreach (var cls in classes)
                foreach (var member in Regex.Matches(text, @"\b" + cls + @"\.(\w+)").Select(m => m.Groups[1].Value).Distinct())
                    if (!Regex.IsMatch(stubs, @"\b" + member + @"\b\s*(=|\(|=>|\{|;)"))
                        missing.Add($"{Path.GetFileName(file)}: {cls}.{member}");
        }
        Assert.True(missing.Count == 0, "ClientStubs.cs lacks: " + string.Join(", ", missing));
    }
}
