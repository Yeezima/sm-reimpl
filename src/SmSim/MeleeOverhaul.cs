using System.Numerics;

namespace SmSim;

/// <summary>
/// Melee overhaul M1's core seams (owner-approved brief melee-1221 v1; <see cref="ContentExtras.MeleeOverhaul"/>, docs/added-content.md section 26). The rules live in
/// <c>Extras/MeleeOverhaul/</c> behind the hooks declared here; a build without added content compiles these seams and gets the faithful values (a clock scale of 1, no push).
/// </summary>
public enum MeleeHitClass : byte
{
    /// <summary>
    /// A light strike (every strike of the light combo but its last). The jump-pack sword slash is not classed: it pushes nothing (review-1 R13, documented as is: its cone never calls
    /// <see cref="World.MeleePush"/>; ours).
    /// </summary>
    Light = 0,
    /// <summary>A heavy strike (the heavy combo, the heavy classes' kick) that does not end its string.</summary>
    Heavy = 1,
    /// <summary>A heavy string's last strike (<see cref="MeleeStep.StringEnd"/>).</summary>
    Finisher = 2,
    /// <summary>The charge's hit (the bull rush and the dash attack).</summary>
    Charge = 3,
    /// <summary>A melee blast: the heavy classes' stomp and the jump pack's ground pound.</summary>
    Blast = 4,
    /// <summary>The light string's last strike (repair g2; the owner's card 2026-12-21: it pushes 2 m, without a reaction like every light strike).</summary>
    LightFinisher = 5,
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

    /// <summary>Whether a light strike's push (<see cref="LightPush"/>) is refused on <paramref name="target"/>: where added content blocks reactions (an executor and a reserved target while the move runs).</summary>
    bool LightPushBlocked(int target)
    {
        bool blocked = false;
        ExtrasReactionBlocked(target, ref blocked);   // EXTRAS-HOOK: executions: the move's alignment is not pushed apart
        return blocked;
    }

    /// <summary>Hook for added content (docs/added-content.md): changes the reaction <paramref name="entry"/> of a melee hit of class <paramref name="hit"/> (melee overhaul: the push).</summary>
    partial void ExtrasMeleePush(MeleeHitClass hit, float intensity, ref ReactionEntry entry);
}

/// <summary>
/// A push without a reaction (melee overhaul M1 g2; lead 65's ruling of 2026-12-21: the owner's 2026-11-01 rule stands, a light melee hit staggers, stuns and interrupts nothing). A light strike's
/// push rides the victim's own record (<see cref="PlayerState.PushYaw"/>, <see cref="PlayerState.PushDistance"/>, <see cref="PlayerState.PushTicks"/>: protocol 17's bytes) with no
/// <see cref="PlayerState.Reaction"/>: each tick moves the body its share of the distance left through the capsule controller on top of whatever it does (a combo, a hop, a charge, shooting), walls
/// stop it and ledges drop it; the action, its velocity and its clock run on untouched. Only added content starts one (<see cref="World.MeleePush"/> for a light class): the faithful game never
/// carries a push without a reaction, so this changes nothing there. Integers in, so server and client compute the same floats.
/// </summary>
public static class LightPush
{
    /// <summary>Whether <paramref name="s"/> carries a push without a reaction (a reaction's push is its own, <see cref="Reaction.Move"/>).</summary>
    public static bool Active(PlayerState s) => s.Alive && s.Reaction == ReactionKind.None && s.PushTicks > 0 && s.PushDistance > 0;

    /// <summary>
    /// Whether <paramref name="s"/> is in a state a light push never moves (repair g2; the owner's card 2026-12-21, "No push on them"): bracing (<see cref="Brace.ReactionImmune"/>, every brace
    /// phase), the heavy classes' in-place stomp (<see cref="MeleeStep.InPlace"/>, the owner's 2026-10-31 rule that it keeps the body where it stands), the evade's or the charge's hyper armour
    /// (<see cref="Evade.HyperArmour"/>, <see cref="Rush.HyperArmour"/>) and jump-pack flight (ascent, hang, fall, dive: the phases <see cref="Reaction.CanReact"/> refuses). A push is not started
    /// there, and one under way is dropped on the tick the player enters such a state.
    /// </summary>
    public static bool Protected(PlayerState s, SimConfig c) =>
        Brace.ReactionImmune(s)
        || (s.MeleeStep > 0 && Combat.MeleeStepOf(c, s) is { InPlace: true })
        || Evade.HyperArmour(s, c) || Rush.HyperArmour(s, c)
        || s.Jump is JumpPhase.Ascent or JumpPhase.Hang or JumpPhase.Fall or JumpPhase.Dive;

    /// <summary>
    /// <paramref name="s"/> with a push of <paramref name="entry"/>'s Backward metres (1/16 m steps, at most <see cref="Reaction.MaxPushDistance"/>) along <paramref name="push"/> (its horizontal
    /// part; no direction, no push) over its Duration rounded up to whole ticks (at least one), replacing any push without a reaction under way. Nothing else of the state changes; a state in a
    /// reaction keeps that reaction's push (unchanged), and a <see cref="Protected"/> state takes none.
    /// </summary>
    public static PlayerState Start(PlayerState s, SimConfig c, ReactionEntry entry, Vector2 push)
    {
        if (!s.Alive || s.Reaction != ReactionKind.None || Protected(s, c)) return s;
        int distance = float.IsFinite(entry.Backward) && entry.Backward > 0f ? (int)MathF.Round(MathF.Min(entry.Backward, Reaction.MaxPushDistance) * 16f) : 0;
        if (distance <= 0 || push.LengthSquared() < 1e-12f || !float.IsFinite(push.X) || !float.IsFinite(push.Y)) return s;
        float duration = float.IsFinite(entry.Duration) && entry.Duration > 0f ? entry.Duration : 0f;
        int ticks = Math.Clamp((int)MathF.Ceiling(duration / c.TickSeconds - 1e-3f), 1, Reaction.MaxTicks);
        return s with { PushYaw = Reaction.YawByte(push), PushDistance = distance, PushTicks = ticks };
    }

    /// <summary>
    /// One tick of the push on <paramref name="moved"/> (the state after the tick's own movement): the distance left / the ticks left (whole 1/16 m, the last tick takes the rest) along the
    /// push's yaw, as a horizontal sweep through the capsule controller (on the ground the walk's step-up and walk-off; in the air no gravity of its own). The tick's velocity, facing and
    /// action are kept; the body only leaves the ground where the sweep walked off a ledge. The push counts down and clears with its last tick; a player that has become <see cref="Protected"/>
    /// is not moved and the push is dropped.
    /// </summary>
    internal static PlayerState Move(PlayerState moved, SimConfig c, CollisionWorld? world)
    {
        if (!Active(moved)) return moved;
        if (Protected(moved, c)) return moved with { PushYaw = 0, PushDistance = 0, PushTicks = 0 };   // repair g2: brace, stomp, hyper armour or flight refuse the light push
        int units = moved.PushTicks <= 1 ? moved.PushDistance : moved.PushDistance / moved.PushTicks;
        float yaw = moved.PushYaw * (2f * MathF.PI / 256f);
        var velocity = new Vector2(-MathF.Sin(yaw), MathF.Cos(yaw)) * (units / 16f / c.TickSeconds);
        var lastPush = PlayerCollision.LastPush;
        PlayerState swept = moved.Grounded
            ? Movement.Glide(moved with { Velocity = Vector3.Zero }, moved.Yaw, velocity, c, world)
            : Movement.Fly(moved with { Velocity = Vector3.Zero }, moved.Yaw, velocity, 0f, 0f, c, world);
        PlayerCollision.LastPush = lastPush;   // the tick's own move's player push stays the one reported
        bool grounded = moved.Grounded ? swept.Grounded : moved.Grounded;
        var keptVelocity = moved.Grounded && !swept.Grounded
            ? new Vector3(moved.Velocity.X, moved.Velocity.Y, swept.Velocity.Z)   // pushed off a ledge: it drops from there
            : moved.Velocity;
        int ticksLeft = moved.PushTicks - 1;
        return moved with
        {
            Position = swept.Position, Grounded = grounded, Velocity = keptVelocity,
            PushTicks = ticksLeft, PushDistance = ticksLeft > 0 ? moved.PushDistance - units : 0, PushYaw = ticksLeft > 0 ? moved.PushYaw : 0,
        };
    }
}
