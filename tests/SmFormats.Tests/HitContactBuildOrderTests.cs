namespace SmFormats.Tests;

/// <summary>
/// hit-signatures fix 6 and review finding 3 (2026-12-02): the treatment A contact effects are built at load, before any hit asks for one. The first melee contact of a match once found no
/// effect in every profile because the effects were built only inside <c>HitContact</c>, after its <c>system</c> argument had been looked up. The engine calls need Godot, so this is a
/// source guard on the three places (the pattern of <c>SoundMixPassTests</c>).
/// </summary>
public class HitContactBuildOrderTests
{
    static string Root()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) return d.FullName;
        throw new InvalidOperationException("no SmReimpl.slnx above the test binaries");
    }

    /// <summary>The body of the first member whose declaration contains <paramref name="signature"/> (from its first brace to the matching one).</summary>
    static string Body(string src, string signature)
    {
        int at = src.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(at >= 0, signature);
        int open = src.IndexOf('{', at), depth = 0;
        for (int i = open; i < src.Length; i++)
        {
            if (src[i] == '{') depth++;
            else if (src[i] == '}' && --depth == 0) return src[open..(i + 1)];
        }
        throw new InvalidOperationException("unbalanced braces after " + signature);
    }

    static string Client(string file) => File.ReadAllText(Path.Combine(Root(), "client", file));

    [Fact]
    public void The_contact_effects_are_built_at_load_and_before_a_melee_lookup()
    {
        const string Build = "if (TreatmentA) HitContactBuild();";
        // At load: the weapons' effects (FxReady) and the melee effects (LoadMeleeFx, after the melee data is in).
        string fxReady = Body(Client("NetworkView.Fx.cs"), "bool FxReady()");
        Assert.Contains(Build, fxReady);
        Assert.True(fxReady.IndexOf(Build, StringComparison.Ordinal) > fxReady.IndexOf("_fx.Preload(", StringComparison.Ordinal), "FxReady builds after the effects are preloaded");
        string melee = Body(Client("NetworkView.MeleeFx.cs"), "bool LoadMeleeFx()");
        int data = melee.IndexOf("_meleeFx = loaded.Data;", StringComparison.Ordinal), build = melee.IndexOf(Build, StringComparison.Ordinal);
        Assert.True(data >= 0 && build > data, "LoadMeleeFx builds after _meleeFx is set (HitContactBuild's melee part needs it)");
        // The guard: a melee strike's lookup builds first (a no-op once built), then looks up.
        string core = Client("NetworkView.HitSignatureCore.cs");
        string lookup = Body(core, "string? MeleeContactSystem(PlayerState attacker");
        int guard = lookup.IndexOf(Build, StringComparison.Ordinal), of = lookup.IndexOf("MeleeContactSystemOf(", StringComparison.Ordinal);
        Assert.True(guard >= 0 && of > guard, "MeleeContactSystem builds before MeleeContactSystemOf");
        // Review finding 10: the per-strike lookup does not probe the effect player before the melee derivatives are built.
        Assert.Contains("!_contactMeleeBuilt", Body(core, "string? MeleeContactSystemOf(string wargear"));
        // Review finding 5: the melee contact sources load inside their own try.
        Assert.Contains("HitContactMeleeLoadSafe(", melee);
        Assert.Contains("catch (Exception", Body(core, "List<string> HitContactMeleeLoadSafe("));
    }
}
