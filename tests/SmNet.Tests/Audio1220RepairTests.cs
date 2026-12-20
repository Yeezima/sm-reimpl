using System.Text.RegularExpressions;
using Xunit;

namespace SmNet.Tests;

/// <summary>
/// audio-1220 repair (review S1, S3): source pins for the client wiring the engine-free tests cannot reach. The victim smack opens a hit call of its own class (never a double of the own
/// confirm in a duel); the Classic bus shaping is on exactly in the measured loudness pass, so <c>--old-classic-loudness</c> leaves the data's bus actions (and their 3 to 3.5 s recovery) as they are.
/// </summary>
public class Audio1220RepairTests
{
    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx");
    }

    static string Client(string file) => File.ReadAllText(Path.Combine(Root(), "client", file));

    [Fact]
    public void The_victim_smack_is_audited_as_its_own_class()
    {
        string sound = Client("NetworkView.Sound.cs");
        Assert.Matches(@"HitCall\(HitCallClass\.VictimSmack, ""victim smack"", \$""P\{shot\.Shooter\}""\)", sound);
        Assert.DoesNotMatch(@"HitCall\(HitCallClass\.Confirm, ""victim smack""", sound);
    }

    [Fact]
    public void Classic_bus_shaping_follows_the_loudness_pass_and_its_rollback()
    {
        string coverage = Client("NetworkView.SoundCoverage.cs");
        Assert.Contains("bool loud = classic && !SoundSystem.OldClassicLoudness;", coverage);
        Assert.Contains("_sound.ClassicBusShaping = loud;", coverage);
        Assert.Single(Regex.Matches(coverage, @"ClassicBusShaping\s*=(?!=)"));
        string system = Client("SoundSystem.cs");
        Assert.Contains("public static readonly bool OldClassicLoudness = OS.GetCmdlineUserArgs().Contains(\"--old-classic-loudness\");", system);
        Assert.Matches(@"else if \(ClassicBusShaping && IsBus\(a\.Target\)\)[^\n]*\r?\n\s*\{\r?\n\s*foreach \(var classic in SoundLoudness\.ClassicBusActions\(a\)\)", system);   // shaping off: the data's action as it is
    }
}
