using System.Numerics;

namespace SmSim;

public sealed partial record SimConfig
{
    /// <summary>
    /// sprint-ramp-1213 (<see cref="SmSim.SprintRamp"/>): the sprint's climb past its normal top speed, or null (no ramp: every synthetic config, Musou Mode's own loader, the restore switch
    /// <c>--old-sprint-ramp</c> / <c>SM_OLD_SPRINT_RAMP=1</c>). The content loader sets <see cref="SprintRampSpec.Owner"/> with the owner's feel changes. Hashed only while
    /// <see cref="SmSim.SprintRamp.Active"/>, so null and Musou Mode hash as before the rule.
    /// </summary>
    public SprintRampSpec? SprintRamp { get; init; }
}

/// <summary>
/// The sprint ramp's tuning (sprint-ramp-1213): the top speed as a factor on the body's <see cref="SimConfig.SprintSpeed"/> and the seconds of unbroken sprinting that reach it.
/// </summary>
/// <param name="TopFactor">Top sprint speed over <see cref="SimConfig.SprintSpeed"/> (owner 2026-12-13: 1.5, 9 to 13.5 m/s with the owner's 0.9 movement).</param>
/// <param name="Seconds">Seconds from the ramp's start (the body at sprint speed) to the top (owner 2026-12-13: "about 2 s").</param>
public sealed record SprintRampSpec(float TopFactor, float Seconds)
{
    /// <summary>The owner's ramp (2026-12-13): 1.5 times sprint speed over 2 s.</summary>
    public static SprintRampSpec Owner { get; } = new(1.5f, 2f);

    /// <summary>Whether the values are usable: a finite factor of at least 1 and a finite time above 0.</summary>
    public bool Valid => float.IsFinite(TopFactor) && TopFactor >= 1f && float.IsFinite(Seconds) && Seconds > 0f;

    /// <summary>Writes the ramp for a config hash (with the rule's version).</summary>
    internal void Write(BinaryWriter w, IReadOnlyList<BodySpec> bodies)
    {
        w.Write(SmSim.SprintRamp.Version); w.Write(TopFactor); w.Write(Seconds); w.Write(SmSim.SprintRamp.StartFraction);
        for (int i = 0; i < bodies.Count; i++) if (bodies[i].NoSprintRamp) { w.Write("no-ramp-body"); w.Write(i); }   // review S1: the bodies left out (the Dreadnought)
    }
}

/// <summary>
/// The sprint ramp (sprint-ramp-1213; owner 2026-12-13: "increase player sprint speed by 1.5x but make the speed ramp up over time instead of instant acceleration. keep the the initial
/// acceleration the same as vanilla"; a <b>deliberate change from the original</b>, the curve and the reset rules are ours). Pure and shared by the server and the client's prediction; the state
/// is one counter, <see cref="PlayerState.SprintRampTicks"/>, on the wire in the own record (protocol 100).
/// <list type="bullet">
/// <item>Start: today's sprint start is untouched (the ground rule reaches sprint speed in about 0.2 s). The counter goes from 0 to 1 on a sprinting tick whose start-of-tick ground speed is at least
/// <see cref="StartFraction"/> × the tick's own sprint wish (the sprint speed straight ahead, 7.42 m/s on a W + A / W + D diagonal with the owner's speeds) and above the sprint gate, moving along
/// the sprint (not reversed against it). A body with its own sprint rules (<see cref="BodySpec.NoSprintRamp"/>: the Dreadnought) never starts it.</item>
/// <item>Climb: each further sprinting tick adds 1, up to <see cref="MaxTicks"/> (60 at 30 Hz). The forward sprint speed is <see cref="SimConfig.SprintSpeed"/> × <see cref="Factor"/>: a quadratic
/// ease-out, 1 + (top − 1) × (1 − (1 − t / max)²). The strafe part of the wish is not raised.</item>
/// <item>Reset to 0 (the extra speed drops at once: the ground rule pulls the body back to sprint speed in about 2 ticks): the sprint ends (Sprint or W let go, aim), the body slows below
/// <see cref="SprintStop.Threshold"/> (stopped by a wall, a body or a real drop), a real shot fired, a melee attack, a grenade throw, an evade, a charge, a hit reaction, a jump-pack phase, death or
/// respawn, or a sudden flick (owner 2026-12-13, "Only a sudden flick"): the tick's travel direction (the stick's wish at today's speeds) points more than 90 degrees away from the body's
/// start-of-tick ground velocity, a turn the body's momentum cannot follow. A gentle mouse turn or A/D strafing never resets it.</item>
/// <item>Brief air (ours): in plain locomotion in the air (a curb or step the motor does not follow) with the sprint held the counter is kept, neither raised nor reset; a real drop loses its
/// horizontal speed (the walk-off rule), so the speed gate resets it on landing.</item>
/// <item>Kept (lead ruling, 2026-12-13): a blocked trigger press (the faithful sprint does not fire), a reload, a weapon switch, a vent and a stim's use.</item>
/// </list>
/// On in every content profile except Musou Mode alone (<see cref="Active"/>: Faithful, Extended, Orks and Warfront on). Restore switch <c>--old-sprint-ramp</c> on the server and every client, or
/// <c>SM_OLD_SPRINT_RAMP=1</c> in their environment (<see cref="SimConfig.SprintRamp"/> null): today's sprint bit for bit (factor exactly 1, counter always 0, config hash as before).
/// </summary>
public static class SprintRamp
{
    /// <summary>The rule's version in the config hash: raise it on any rule change.</summary>
    public const int Version = 2;   // 2: the start gate follows the stick's own sprint wish (diagonals ramp), bodies with their own sprint rules left out (review S1, S2)
    /// <summary>
    /// The fraction of the tick's own sprint wish (<see cref="Travel"/>'s length: the sprint speed straight ahead, less on a diagonal) the start-of-tick ground speed must reach for the ramp to start
    /// (ours: today's start runs to its end first; review S2, 2026-12-13: relative to the stick's direction, so W + A / W + D ramp as W does).
    /// </summary>
    public const float StartFraction = 0.99f;
    /// <summary>The largest counter the wire carries (one byte).</summary>
    public const int MaxWireTicks = byte.MaxValue;

    /// <summary>Whether the rule is on under <paramref name="c"/>: a valid spec, and not Musou Mode alone (the Warfront profile carries the Musou bit too and is on).</summary>
    public static bool Active(SimConfig c) => c.SprintRamp is { Valid: true } && ((c.Extras & ContentExtras.Musou) == 0 || (c.Extras & ContentExtras.Warfront) != 0);

    /// <summary>Ticks from the ramp's start to the top: ceil(Seconds × TickRate), 1..<see cref="MaxWireTicks"/> (60 at 30 Hz); 0 when off.</summary>
    public static int MaxTicks(SimConfig c) => Active(c) ? (int)Math.Clamp(MathF.Ceiling(c.SprintRamp!.Seconds / c.TickSeconds - 1e-3f), 1f, MaxWireTicks) : 0;

    /// <summary>The factor on <see cref="SimConfig.SprintSpeed"/> after <paramref name="ticks"/> of the ramp: exactly 1 at 0 or when off, the top factor from <see cref="MaxTicks"/> on.</summary>
    public static float Factor(SimConfig c, int ticks)
    {
        if (ticks <= 0 || !Active(c)) return 1f;
        int max = MaxTicks(c);
        float x = Math.Min(ticks, max) / (float)max;
        float eased = 1f - (1f - x) * (1f - x);
        return 1f + (c.SprintRamp!.TopFactor - 1f) * eased;
    }

    /// <summary>The top sprint speed of <paramref name="playerClass"/>'s body (m/s; the client's sprint clip rate), or 0 when off or for a body left out (<see cref="BodySpec.NoSprintRamp"/>).</summary>
    public static float TopSpeed(SimConfig c, int playerClass) => Active(c) && !LeftOut(c, playerClass) ? c.For(playerClass).SprintSpeed * c.SprintRamp!.TopFactor : 0f;

    /// <summary>Whether <paramref name="playerClass"/>'s body has its own sprint rules and takes no ramp (<see cref="BodySpec.NoSprintRamp"/>: the Musou Dreadnought, also in Warfront).</summary>
    public static bool LeftOut(SimConfig c, int playerClass)
    {
        var classes = c.Classes;
        int body = playerClass >= 0 && playerClass < classes.Count ? classes[playerClass].Body : -1;
        return body >= 0 && body < c.Bodies.Count && c.Bodies[body].NoSprintRamp;
    }

    /// <summary>
    /// The counter after this tick (see the class). <paramref name="s"/>: the state before the move (its ground velocity is the start-of-tick momentum); <paramref name="input"/>: the movement input
    /// the tick applies (sanitized: Sprint and the stick as the move sees them); <paramref name="sprinting"/>: an eligible sprint tick (on the ground in plain locomotion, Sprint applied, stick forward, and
    /// no shot, melee attack or throw this tick); <paramref name="airKeep"/>: plain locomotion in the air with the sprint held (the counter is kept).
    /// </summary>
    public static int Next(SimConfig c, PlayerState s, PlayerInput input, bool sprinting, bool airKeep)
    {
        if (!Active(c)) return 0;
        int ticks = Math.Clamp(s.SprintRampTicks, 0, MaxTicks(c));
        if (airKeep) return ticks;
        if (!sprinting || LeftOut(c, s.Class)) return 0;
        var body = c.For(s.Class);
        var velocity = new Vector2(s.Velocity.X, s.Velocity.Y);
        float speed = velocity.Length();
        if (!float.IsFinite(speed)) return 0;
        var travel = Travel(input, body);
        if (Vector2.Dot(travel, velocity) < 0f) return 0;   // a sudden flick: the wish more than 90 degrees from the momentum
        if (ticks == 0) return speed >= StartFraction * travel.Length() && speed >= SprintStop.Threshold(body) ? 1 : 0;   // review S2: the stick's own sprint top (a diagonal's too)
        if (!(speed >= SprintStop.Threshold(body))) return 0;
        return Math.Min(ticks + 1, MaxTicks(c));
    }

    /// <summary>The tick's travel direction: the stick's wish at today's speeds (strafe speed sideways, sprint speed forward), turned by the view's yaw (not normalised).</summary>
    public static Vector2 Travel(PlayerInput input, SimConfig body)
    {
        var forward = new Vector2(-MathF.Sin(input.Yaw), MathF.Cos(input.Yaw));
        var right = new Vector2(forward.Y, -forward.X);
        var stick = new Vector2(input.MoveX, input.MoveY);
        if (stick.LengthSquared() > 1f) stick = Vector2.Normalize(stick);
        return right * (stick.X * body.StrafeSpeed) + forward * (stick.Y * body.SprintSpeed);
    }
}
