using System.Text.RegularExpressions;

namespace SmNet.Tests;

/// <summary>
/// hit-signatures part S, a source-text guard (the pattern of <see cref="ExtrasBoundaryTests"/>): in the core client (<c>client/*.cs</c> outside <c>Extras/</c>), every call of
/// <c>PostPlayerHitSound(</c>, <c>PostDataMeleeHit(</c> or <c>PostMeleeHit(</c> passes what the hit struck, or is one of the marked old-rule paths (<c>--old-hit-sound-state</c>, Musou Mode,
/// Warfront: a line naming <c>PartS</c> or <c>OldHitSoundState</c>, or marked <c>HIT-PATH-W</c>). So a future path cannot quietly bring the "unknown = armour" fallback back.
/// </summary>
public class HitSoundPathTests
{
    static readonly Regex Call = new(@"\b(PostPlayerHitSound|PostDataMeleeHit|PostMeleeHit)\(", RegexOptions.Compiled);
    static readonly Regex Declaration = new(@"^\s*(string\?|void)\s+(PostPlayerHitSound|PostDataMeleeHit|PostMeleeHit)\(", RegexOptions.Compiled);
    static readonly Regex StruckArgument = new(@"\bstruck\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    static readonly Regex StruckNull = new(@"\bstruck\s*:\s*null\b", RegexOptions.Compiled);

    /// <summary>
    /// Whether one source line's hit sound call is allowed: the code (comments stripped) passes a struck value that is not a bare <c>struck: null</c> (review F8, 2026-12-02), or the line is
    /// a marked old-rule path (<c>HIT-PATH-W</c>, or code naming <c>PartS</c> / <c>OldHitSoundState</c>).
    /// </summary>
    internal static bool CallAllowed(string line)
    {
        string code = line.Split("//")[0];
        if (line.Contains("HIT-PATH-W", StringComparison.Ordinal) || code.Contains("PartS", StringComparison.Ordinal) || code.Contains("OldHitSoundState", StringComparison.Ordinal)) return true;
        return StruckArgument.IsMatch(code) && !StruckNull.IsMatch(code);
    }

    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx not found above the test assembly");
    }

    [Trait("Category", "Guard")]   // guards.cmd
    [Fact]
    public void Every_core_hit_sound_call_passes_what_was_struck_or_is_a_marked_old_path()
    {
        string client = Path.Combine(RepoRoot(), "client");
        var bad = new List<string>();
        int calls = 0;
        foreach (var file in Directory.EnumerateFiles(client, "*.cs", SearchOption.TopDirectoryOnly))
        {
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                string code = line.Split("//")[0];
                if (!Call.IsMatch(code) || Declaration.IsMatch(code) || code.TrimStart().StartsWith("///")) continue;
                calls++;
                if (!CallAllowed(line)) bad.Add($"{Path.GetFileName(file)}:{i + 1}: {line.Trim()}");
            }
        }
        Assert.True(calls >= 8, $"expected the hit sound calls of the core client, found {calls}");
        Assert.True(bad.Count == 0, "core hit sound calls that pass no HitStruck and are not a marked old-rule path:\n" + string.Join("\n", bad));
    }

    [Fact]
    public void A_bare_null_struck_or_a_struck_only_in_a_comment_fails_the_guard()
    {
        Assert.False(CallAllowed("            PostMeleeHit(me, victim, at, false, false, \"x\", struck: null);"));
        Assert.False(CallAllowed("            PostDataMeleeHit(me, false, 0, false, \"P1\", at, \"x\", struck:null, path: \"M2\");"));
        Assert.False(CallAllowed("            PostPlayerHitSound(evt, at);   // what the hit struck"));
        Assert.True(CallAllowed("            PostMeleeHit(me, victim, at, false, false, \"x\", struck: PartS ? ReportStruck(hits) : null);"));
        Assert.True(CallAllowed("            PostDataMeleeHit(me, false, 0, false, \"P1\", at, \"x\", armoured, struck, \"M1\");"));
        Assert.True(CallAllowed("            PostPlayerHitSound(evt, at);   // HIT-PATH-W"));
    }

    [Fact]
    public void An_own_shot_books_its_armour_prediction_only_when_it_is_hit_scan()
    {
        // Review F2 (2026-12-02): the own shot's effects (every delivery) pass the delivery's rule, so a projectile or cone shot reads the armour book without booking.
        string fx = File.ReadAllText(Path.Combine(RepoRoot(), "client", "NetworkView.Fx.cs"));
        Assert.Contains("OwnHitArmoured(victim, book: HitStruckRules.OwnShotBooks(weapon.Delivery))", fx);
        string feedback = File.ReadAllText(Path.Combine(RepoRoot(), "client", "NetworkView.HitFeedback.cs"));
        Assert.Contains("(book ? HitStruckRules.ArmourVisual(OwnShotStruck(victim)) : OwnShotLook(victim))", feedback);
    }

    [Fact]
    public void The_old_rule_stays_for_Musou_and_Warfront()
    {
        // Path W keeps PostPlayerHitSound(..., bool? armoured) and PostDataMeleeHit(..., bool? armoured) exactly as they were.
        string root = RepoRoot();
        string feedback = File.ReadAllText(Path.Combine(root, "client", "NetworkView.HitFeedback.cs"));
        Assert.Contains("void PostPlayerHitSound(string hitSound, SoundEmitter at, VoiceOffset offset = default, bool? armoured = null)", feedback);
        string melee = File.ReadAllText(Path.Combine(root, "client", "NetworkView.MeleeHitSound.cs"));
        Assert.Contains("string target, Vector3 at, string source, bool? armoured = null", melee);
    }
}
