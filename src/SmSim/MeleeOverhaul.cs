namespace SmSim;

/// <summary>
/// Melee overhaul M1's core seams (owner-approved brief melee-1221 v1; <see cref="ContentExtras.MeleeOverhaul"/>, docs/added-content.md section 22). The rules live in
/// <c>Extras/MeleeOverhaul/</c> behind the hooks declared here; a build without added content compiles these seams and gets the faithful values (a clock scale of 1, no push).
/// </summary>
public enum MeleeHitClass : byte
{
    /// <summary>A light strike (every strike of the light combo but its last, the jump-pack sword slash).</summary>
    Light = 0,
    /// <summary>A heavy strike (the heavy combo, the heavy classes' kick) that does not end its string.</summary>
    Heavy = 1,
    /// <summary>A string's last strike (<see cref="MeleeStep.StringEnd"/>), light or heavy.</summary>
    Finisher = 2,
    /// <summary>The charge's hit (the bull rush and the dash attack).</summary>
    Charge = 3,
    /// <summary>A melee blast: the heavy classes' stomp and the jump pack's ground pound.</summary>
    Blast = 4,
}

public sealed partial record SimConfig
{
    /// <summary>
    /// Melee overhaul restore switch (<c>--old-melee</c> on the server and every client; ours, 2026-12-21): true keeps the original melee clock and knockback under
    /// <see cref="ContentExtras.MeleeOverhaul"/>, so the extended and Warfront profiles play as before the overhaul. Lives here so a build without added content compiles; read only by the
    /// overhaul's hooks and hashed in its block only when the flag is set.
    /// </summary>
    public bool OldMelee { get; init; }

    /// <summary>
    /// The melee clock's rate (melee overhaul M1): how many seconds of a strike's clip one second of match time plays, on top of the stims' attack speed. Every strike time (the hit, the
    /// combo and branch windows, the move-on and evade times, the clip's end) is on that clock, so the whole action runs this much faster. 1 exactly in the faithful game, Musou Mode alone and
    /// with <see cref="OldMelee"/>. Set by added content through <see cref="ExtrasMeleeClockScale"/>.
    /// </summary>
    public float MeleeClockScale
    {
        get
        {
            float scale = 1f;
            ExtrasMeleeClockScale(ref scale);   // EXTRAS-HOOK
            return scale;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="scale"/> when an extra runs the melee clock faster (<see cref="MeleeClockScale"/>).</summary>
    partial void ExtrasMeleeClockScale(ref float scale);
}

public sealed partial class World
{
    /// <summary>
    /// The reaction a melee hit of <paramref name="hit"/> class gives (melee overhaul M1): <paramref name="entry"/> as the data and the earlier rules made it (a light strike: none), changed
    /// by added content (<see cref="ExtrasMeleePush"/>) to push farther. <paramref name="intensity"/> is a blast's intensity at the target (1 for a strike).
    /// </summary>
    ReactionEntry MeleePush(MeleeHitClass hit, float intensity, ReactionEntry entry)
    {
        ExtrasMeleePush(hit, intensity, ref entry);   // EXTRAS-HOOK
        return entry;
    }

    /// <summary>Hook for added content (docs/added-content.md): changes the reaction <paramref name="entry"/> of a melee hit of class <paramref name="hit"/> (melee overhaul: the push).</summary>
    partial void ExtrasMeleePush(MeleeHitClass hit, float intensity, ref ReactionEntry entry);
}
