using SmTool;

namespace SmFormats.Tests;

/// <summary>
/// melee-1221 repair g2 (review-1 R4): <c>smtool cloth-dump --out</c> and <c>--still-dir</c> write decoded original data, so they refuse a path inside the game install or inside a git checkout,
/// like the other dump commands. Temporary folders only (no install data).
/// </summary>
public class ClothDumpOutputTests
{
    [Fact]
    public void Outputs_inside_the_install_or_a_checkout_are_refused()
    {
        string root = Path.Combine(Path.GetTempPath(), "sm-cloth-dump-guard-" + Guid.NewGuid().ToString("N"));
        string install = Path.Combine(root, "Game"), repo = Path.Combine(root, "repo"), outside = Path.Combine(root, "private");
        try
        {
            Directory.CreateDirectory(install);
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            Directory.CreateDirectory(outside);
            Assert.NotNull(DumpOutputGuard.Refuses(Path.Combine(install, "cloth.txt"), install, file: true));
            Assert.NotNull(DumpOutputGuard.Refuses(Path.Combine(install, "stills"), install, file: false));
            Assert.NotNull(DumpOutputGuard.Refuses(install, install, file: false));
            Assert.NotNull(DumpOutputGuard.Refuses(Path.Combine(repo, "out", "cloth.txt"), install, file: true));
            Assert.NotNull(DumpOutputGuard.Refuses(Path.Combine(repo, "stills"), install, file: false));
            Assert.Null(DumpOutputGuard.Refuses(Path.Combine(outside, "cloth.txt"), install, file: true));
            Assert.Null(DumpOutputGuard.Refuses(Path.Combine(outside, "stills"), install, file: false));
            Assert.Null(DumpOutputGuard.Refuses(Path.Combine(root, "Game-copy", "stills"), install, file: false));   // a sibling that starts with the same letters is outside
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Cloth_dump_checks_both_outputs_before_it_reads_the_install()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        Assert.NotNull(d);
        string text = File.ReadAllText(Path.Combine(d!.FullName, "src", "SmTool", "ClothDumpCommand.cs"));
        int outCheck = text.IndexOf("DumpOutputGuard.Refuses(outPath", StringComparison.Ordinal);
        int stillCheck = text.IndexOf("DumpOutputGuard.Refuses(stillDir", StringComparison.Ordinal);
        int firstRead = text.IndexOf("CharacterModel.LoadMarineRig", StringComparison.Ordinal);
        Assert.True(outCheck > 0 && stillCheck > 0, "cloth-dump does not guard --out and --still-dir");
        Assert.True(outCheck < firstRead && stillCheck < firstRead, "cloth-dump guards its outputs only after reading the install");
    }
}
