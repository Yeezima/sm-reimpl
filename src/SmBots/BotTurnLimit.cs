using System;
using System.Collections.Generic;
using SmSim;

namespace SmBots;

/// <summary>
/// The Classic PvP bots' close-range turn limit (bot rollback R2, 2026-12-06; the owner: "Make bots have limited rotation. If an assault jumps right in front of them, or dashes
/// across them, they take a slowish human reaction time to turn and adjust"; pick "Moderate", card "Scale cap with skill steps"; **ours, every value an estimate**, a test aid, not
/// the original AI). While an enemy is within <see cref="CloseRange"/> m the bot's view turns toward the brain's wanted aim at no more than <see cref="CapDegreesPerSecond"/> for
/// its skill step (about 160 deg/s at step 1, 200 at step 3, 240 at step 5). When that enemy's bearing jumps (it swings round the bot faster than <see cref="JumpRate"/> deg/s
/// and ends at least <see cref="JumpOffAim"/> deg off the bot's view, as a jump over or a dash across does) the view holds still for a seeded
/// <see cref="PauseMin"/>-<see cref="PauseMax"/> s (<see cref="PauseMinTop"/>-<see cref="PauseMaxTop"/> s at the top step) before it re-tracks at the cap; a new pause needs
/// <see cref="Rearm"/> s after the last one ends. No enemy that close: the wanted aim passes unchanged. Pure and seeded, one per bot.
/// </summary>
public sealed class BotTurnLimit
{
    /// <summary>Metres (3D, eye to body positions as the snapshots give them) within which an enemy turns the limit on.</summary>
    public const float CloseRange = 10f;

    /// <summary>The turn cap per skill step 1..5, degrees per second: 160, 180, 200, 220, 240 (the owner's card: about 160 low, about 200 mid, about 240 at step 5).</summary>
    public static readonly IReadOnlyList<float> CapDegreesPerSecond = [160f, 180f, 200f, 220f, 240f];

    /// <summary>The re-track pause below the top step, seconds (the owner's "Moderate": 0.25-0.4 s).</summary>
    public const float PauseMin = 0.25f, PauseMax = 0.40f;

    /// <summary>The re-track pause at the top skill step, seconds (0.15-0.25 s).</summary>
    public const float PauseMinTop = 0.15f, PauseMaxTop = 0.25f;

    /// <summary>The close enemy's bearing rate round the bot, degrees per second, at or above which its move counts as a jump or a dash across (ours: a sprint across at 5 m is about 60).</summary>
    public const float JumpRate = 150f;

    /// <summary>Degrees the close enemy's bearing must be off the bot's view after the jump for a pause (a target still in the crosshair needs no reaction).</summary>
    public const float JumpOffAim = 30f;

    /// <summary>Metres (flat; 3D while the enemy is in a jump-pack move) under which the close enemy's bearing swing is the bot's own point-blank motion, not a jump across: no pause (R2d, review polish 2; ours, estimate). The cap still applies.</summary>
    public const float PauseMinDistance = 1.5f;

    /// <summary>The distance compared with <see cref="PauseMinDistance"/>: flat, or 3D while the enemy is in a jump-pack move, so an enemy jumping over the bot is not point-blank while the bot's own dive or an enemy on a ledge above stays exempt (review 2 polish 2).</summary>
    public static float PauseDistance(System.Numerics.Vector3 me, System.Numerics.Vector3 enemy, bool enemyInJump) =>
        enemyInJump ? System.Numerics.Vector3.Distance(me, enemy) : new System.Numerics.Vector2(enemy.X - me.X, enemy.Y - me.Y).Length();

    /// <summary>Seconds after a pause ends before another can start (so a target that keeps dashing round the bot is still tracked between pauses).</summary>
    public const float Rearm = 0.6f;

    /// <summary>Seconds without a step after which the next one starts fresh (the bot was dead or out of play: its view is wherever the brain puts it).</summary>
    public const float FreshAfter = 0.25f;

    const float Deg = MathF.PI / 180f;

    readonly Random _random;
    bool _has;
    float _yaw, _pitch;
    double _lastAt;
    int _target = int.MinValue;
    float _bearing;
    bool _hasBearing;
    float _pause, _rearm;

    public BotTurnLimit(int seed) { _random = new Random(seed); }

    /// <summary>Pauses started so far (for the bot's log).</summary>
    public int Pauses { get; private set; }

    /// <summary>Whether the view is held in a re-track pause now.</summary>
    public bool Paused => _pause > 0f;

    /// <summary>The cap at <paramref name="step"/>, radians per second.</summary>
    public static float CapRadiansPerSecond(int step) => CapDegreesPerSecond[BotSkillSteps.Clamp(step) - BotSkillSteps.Min] * Deg;

    /// <summary>The pause range at <paramref name="step"/>, seconds.</summary>
    public static (float Min, float Max) PauseRange(int step) => BotSkillSteps.Clamp(step) >= BotSkillSteps.Max ? (PauseMinTop, PauseMaxTop) : (PauseMin, PauseMax);

    /// <summary>An angle wrapped into -pi..pi.</summary>
    public static float Wrap(float a)
    {
        a %= MathF.Tau;
        if (a > MathF.PI) a -= MathF.Tau;
        else if (a < -MathF.PI) a += MathF.Tau;
        return a;
    }

    /// <summary>
    /// One input tick at <paramref name="now"/> (seconds) of <paramref name="dt"/> s: the view to send for the brain's wanted <paramref name="wantYaw"/>, <paramref name="wantPitch"/>.
    /// <paramref name="closeTarget"/> and <paramref name="closeBearing"/> (yaw from the bot to it): the nearest enemy within <see cref="CloseRange"/>, or null when none;
    /// <paramref name="closeDistance"/> its distance (flat; 3D while it is in a jump-pack move) (under <see cref="PauseMinDistance"/>: no pause).
    /// </summary>
    public (float Yaw, float Pitch) Step(double now, float dt, float wantYaw, float wantPitch, int? closeTarget, float closeBearing, int step, float closeDistance = float.MaxValue)
    {
        if (!_has || now - _lastAt > FreshAfter) { _has = true; _yaw = wantYaw; _pitch = wantPitch; _hasBearing = false; _pause = 0f; _rearm = 0f; }
        _lastAt = now;
        if (closeTarget is not { } id)
        {
            _hasBearing = false; _pause = 0f; _rearm = 0f;
            _yaw = wantYaw; _pitch = wantPitch;
            return (wantYaw, wantPitch);
        }
        // A jump or dash across: the same enemy's bearing swung fast and ended well off the view.
        if (_hasBearing && id == _target && _pause <= 0f && _rearm <= 0f && dt > 0f && closeDistance >= PauseMinDistance
            && MathF.Abs(Wrap(closeBearing - _bearing)) / dt >= JumpRate * Deg && MathF.Abs(Wrap(closeBearing - _yaw)) >= JumpOffAim * Deg)
        {
            var (lo, hi) = PauseRange(step);
            _pause = lo + (hi - lo) * (float)_random.NextDouble();
            Pauses++;
        }
        _target = id; _bearing = closeBearing; _hasBearing = true;
        if (_pause > 0f)
        {
            _pause -= dt;
            if (_pause <= 0f) { _pause = 0f; _rearm = Rearm; }
            return (_yaw, _pitch);
        }
        if (_rearm > 0f) _rearm = MathF.Max(0f, _rearm - dt);
        float dy = Wrap(wantYaw - _yaw), dp = wantPitch - _pitch;
        float angle = MathF.Sqrt(dy * dy + dp * dp), most = CapRadiansPerSecond(step) * dt;
        if (angle <= most) { _yaw = wantYaw; _pitch = wantPitch; }
        else { float k = most / angle; _yaw = Wrap(_yaw + dy * k); _pitch += dp * k; }
        return (_yaw, _pitch);
    }
}
