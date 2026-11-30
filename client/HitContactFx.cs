using System;
using System.Collections.Generic;
using System.Linq;

namespace SmClient;

/// <summary>
/// hit-signatures treatment A, "original signature" (owner 2026-11-30, both treatments built for his pick; <c>--hit-signature a</c>): the data's own armour contact effects, drawn at a
/// player hit's contact, derived from the loaded systems (no file of ours). The bolter family's: the <c>Impact armor</c> combo of <c>bolter_dmg_body_tough_mp</c> alone (its flash rings,
/// outward flash beam, spark combo and light; the <c>Impact blood</c> combo and the hidden <c>mixed explosion</c> are left out), at the data's x0.3 for 0.3 s. A melee hit container's
/// armour entry (the chainsword's <c>chainsword_mp_ceramite_armor</c>): its hidden and smoke-only roots left out ("spark-only": the sparkler, the one-frame flashes, the sparks; the owner's
/// 2026-11-13 no-smoke rule; smoke nested in a mixed root is the player's no-smoke rule's, <c>--smoke on</c> draws it). Original asset loaded; the selection and the place are ours.
/// </summary>
public static class HitContactFx
{
    public const string BolterSource = "bolter_dmg_body_tough_mp";
    public const string BolterName = "hitsig_bolter_armour_contact";
    public const string BolterCombo = "Impact armor";
    /// <summary>The data's scale (the container's <c>play_fx</c>) and lifetime of the bolter's body hit (s).</summary>
    public const float BolterScale = 0.3f, BolterLifetime = 0.3f;
    public const string SparkPrefix = "hitsig_contact_";

    /// <summary>The name of a melee armour effect's spark-only derivative.</summary>
    public static string SparkName(string source) => SparkPrefix + source;

    /// <summary>The bolter's armour contact: the source's <see cref="BolterCombo"/> root only; null when the source has none.</summary>
    public static CSystem? BolterArmour(CSystem source)
    {
        var roots = source.Roots.Where(r => r.Name.Equals(BolterCombo, StringComparison.OrdinalIgnoreCase) && !r.Hide).ToArray();
        return roots.Length == 0 ? null : new CSystem { Name = BolterName, Roots = roots, Lifetime = BolterLifetime, HasStreamer = source.HasStreamer };
    }

    /// <summary>A melee armour effect without its hidden and smoke-only roots (and roots whose every sprite is a lingering smoke cloud); null when nothing is left.</summary>
    public static CSystem? SparkOnly(CSystem source)
    {
        var roots = source.Roots.Where(r => !r.Hide && !r.SmokeOnly && !AllSmokeCloud(r)).ToArray();
        if (roots.Length == 0) return null;
        float life = roots.Max(r => r.Life);
        return new CSystem { Name = SparkName(source.Name), Roots = roots, Lifetime = source.Lifetime is null ? null : life > 0f ? life : source.Lifetime, HasStreamer = source.HasStreamer };
    }

    static bool AllSmokeCloud(CNode root)
    {
        var sprites = root.AllNodes().OfType<CSprite>().ToList();
        return sprites.Count > 0 && sprites.All(s => s.Smoke || s.Material.Name.StartsWith("lingering_smoke_cloud", StringComparison.OrdinalIgnoreCase));
    }
}
