using System;

namespace SmClient.Looks;

/// <summary>
/// Death screen redesign M2 (lead 43; owner 2026-12-01: "2 seconds before the death screen disappears and the player respawns, a fade to black transition should occur for the entire screen
/// including hud, which fades 1s into spawning"; card answer "Shorter with perk"): the black layer's opacity, engine-free.
/// <list type="bullet">
/// <item><b>Fade out</b> on simulation time: alpha = 1 - clamp(left / FadeOut, 0, 1), from the own record's respawn time left (predicted per tick), run on between ticks so it does not step at
/// 30 Hz. FadeOut = clamp(total - 2, 0.5, 2) where total is the longest time left seen in this death: 5 s gives 2 s, Rapid Deployment's 3 s gives 1 s. The client reads what the server set.</item>
/// <item><b>Black at the respawn:</b> 1 once the time is out, held while still dead (the respawn can land a tick late). A guard: still dead after <see cref="HoldSeconds"/> of black (match end, a
/// held respawn) fades back to the death screen in <see cref="GuardFadeSeconds"/> and stays clear for the rest of that death.</item>
/// <item><b>Fade in</b> on the wall clock: from the first frame alive, linearly over <see cref="FadeInSeconds"/> from wherever it stands (an early respawn at half black takes half the time).</item>
/// <item><b>Cuts</b> (no fade): a death whose whole respawn time is under <see cref="CutSeconds"/> (DEPLOY, a round start, the developer's instant respawn); a death that lasted under it.</item>
/// <item>A longer timer in the middle of a death fades back at most <see cref="BackPerSecond"/> alpha per second; a shorter one follows the formula.</item>
/// <item>Off (alpha 0 at once): <c>--no-death-fade</c>, bots, spectators and observers, the match ended, the connection lost, added content's own death screen.</item>
/// </list>
/// Kind ours (the 2 s and 1 s and the perk rule are the owner's; the guard, cut and smoothing values are estimates in the refine register).
/// </summary>
public sealed class DeathFadeRules
{
    public const float FadeOutMax = 2f, FadeOutMin = 0.5f, FadeOutLead = 2f, FadeInSeconds = 1f;
    public const float HoldSeconds = 1.5f, GuardFadeSeconds = 0.3f, CutSeconds = 0.5f, BackPerSecond = 4f;
    /// <summary>One simulation tick (the respawn time left changes once per tick; between ticks it is run on by the frame time, never further than a tick).</summary>
    public const float TickSeconds = 1f / 30f;

    bool _wasDead, _guarded;
    float _total, _left, _lastReported = float.NaN, _black, _deadFor;
    float _alpha;

    /// <summary>The black layer's opacity now, 0..1.</summary>
    public float Alpha => _alpha;
    /// <summary>The fade-out length of the current death, seconds (0 before a death).</summary>
    public float FadeOut => _total <= 0f ? 0f : FadeOutFor(_total);

    /// <summary>The fade-out length for a death whose whole respawn time is <paramref name="total"/> seconds.</summary>
    public static float FadeOutFor(float total) => Math.Clamp(total - FadeOutLead, FadeOutMin, FadeOutMax);

    /// <summary>
    /// The fade-out formula's opacity for <paramref name="left"/> seconds left of a death of <paramref name="total"/> seconds. It counts from the last tick before the respawn (left one tick):
    /// the own record's time left is never seen at 0 while still dead (the respawn tick brings the player back), so black lands on the last dead frame.
    /// </summary>
    public static float OutAlpha(float left, float total) => 1f - Math.Clamp(MathF.Max(0f, left - TickSeconds) / FadeOutFor(total), 0f, 1f);

    /// <summary>Clears everything at once (connection lost, a mode with its own death screen).</summary>
    public void Reset()
    {
        _wasDead = false; _guarded = false; _total = 0f; _left = 0f; _lastReported = float.NaN; _black = 0f; _deadFor = 0f; _alpha = 0f;
    }

    /// <summary>
    /// One frame: <paramref name="enabled"/> false (switch off, bot, spectator, match ended, disconnected, added content's screen) clears at once; <paramref name="dead"/> and
    /// <paramref name="respawnLeft"/> are the own record's (death screen M3b: the picked spawn row's time left, a control point's 5 s longer); <paramref name="dt"/> the frame's wall time.
    /// <paramref name="fadeTotal"/> (M3b): the time the fade's length is taken from when it is not the time left itself (the spawn room's respawn time: Rapid Deployment's 1 s fade stays 1 s when a
    /// point is picked); null: the time left. Returns the opacity.
    /// </summary>
    public float Step(bool enabled, bool dead, float respawnLeft, float dt, float? fadeTotal = null)
    {
        if (!enabled) { Reset(); return 0f; }
        dt = MathF.Max(0f, dt);
        if (dead)
        {
            if (!_wasDead) { _total = 0f; _guarded = false; _black = 0f; _deadFor = 0f; _lastReported = float.NaN; }
            _wasDead = true;
            _deadFor += dt;
            float reported = MathF.Max(0f, respawnLeft);
            // The time left runs on by the frame time between ticks, kept within one tick below the newest value (never above it): frames and ticks out of step give no stair.
            _left = float.IsNaN(_lastReported) ? reported : Math.Clamp(_left - dt, MathF.Max(0f, reported - TickSeconds), reported);
            _lastReported = reported;
            _total = MathF.Max(_total, fadeTotal is { } ft && float.IsFinite(ft) ? MathF.Max(0f, ft) : reported);
            if (_total < CutSeconds && reported < CutSeconds) { _alpha = 0f; return _alpha; }   // a cut: DEPLOY, round start, instant respawn
            if (_guarded) { _alpha = MathF.Max(0f, _alpha - dt / GuardFadeSeconds); return _alpha; }
            float target = OutAlpha(_left, _total);
            _alpha = target >= _alpha ? target : MathF.Max(target, _alpha - BackPerSecond * dt);
            if (_alpha >= 0.999f) _black += dt; else _black = 0f;
            if (_black > HoldSeconds) _guarded = true;   // still dead long after the black: back to the death screen
            return _alpha;
        }
        if (_wasDead)
        {
            _wasDead = false;
            if (_deadFor < CutSeconds) _alpha = 0f;   // a death too short to fade: a cut
            _total = 0f;
        }
        _alpha = MathF.Max(0f, _alpha - dt / FadeInSeconds);
        return _alpha;
    }
}
