using System.Text.RegularExpressions;
using SmClient;
using SmContent;

namespace SmNet.Tests.Extras.Executions;

/// <summary>
/// heavy-cables-1210 review B1: the bent heavy-weapon cable is a node of its own under the character's skeleton (client/WeaponRig.Cables.cs), outside the weapon's <c>Weapon_*</c> subtree.
/// The overshield shell (client/Extras/Executions/OvershieldShell.cs) skips only names <see cref="OvershieldCoverage.Weapon"/> accepts, so the cable's node must carry that prefix, or the
/// shell draws a rigid glowing copy of the cable in its bind pose.
/// </summary>
public class OvershieldCableTests
{
    [Fact]
    public void TheCableNodeIsSkippedLikeTheWeapon()
    {
        foreach (var role in new[] { "Primary", "Secondary", "Melee" })
            foreach (var visual in new[] { "plasmacannon_mp_basic", "lascannon_mp_basic", "heavybolter_mp_basic" })
            {
                string name = WeaponCables.NodeName(role, visual);
                Assert.True(OvershieldCoverage.Weapon(name), name);
                Assert.False(OvershieldCoverage.Covered(name, armourPiece: false), name);
                Assert.False(OvershieldCoverage.Covered(name, armourPiece: true), name);
            }
    }

    /// <summary>Self-test over the client's sources: the cable node is named only through <see cref="WeaponCables.NodeName"/>, and no node is named "Cable..." anywhere in the client.</summary>
    [Fact]
    public void NoCableNodeEscapesTheShellsSkipRule()
    {
        string client = Path.Combine(RepoRoot(), "client");
        string cables = File.ReadAllText(Path.Combine(client, "WeaponRig.Cables.cs"));
        Assert.Contains("new Skeleton3D { Name = WeaponCables.NodeName(", cables);
        var cableName = new Regex(@"Name\s*=\s*\$?""Cable", RegexOptions.CultureInvariant);
        foreach (var file in Directory.EnumerateFiles(client, "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + ".godot" + Path.DirectorySeparatorChar)) continue;
            Assert.False(cableName.IsMatch(File.ReadAllText(file)), $"{Path.GetRelativePath(client, file)} names a node \"Cable...\": the overshield shell would cover it (use WeaponCables.NodeName)");
        }
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "SmReimpl.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repository root not found");
    }
}
