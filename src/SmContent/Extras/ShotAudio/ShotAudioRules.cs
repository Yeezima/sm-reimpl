using System.Numerics;
using SmSim;

namespace SmContent.Extras.ShotAudio;

/// <summary>
/// audio-1220 W1 (c), added content (owner card 2026-12-20, "Extended, from SM1 sounds"; every value ours, provisional, for the owner's ear): two sounds SM1 multiplayer did not have, built at run time
/// from SM1's own banks (pitch, filter and a second layer; no outside audio files), Classic PvP Extended only. Engine-free rules, tested.
/// <list type="bullet">
/// <item><b>Bolt fly-by</b>: another player's bolter-family shot (<see cref="ImpactSounds.BolterHitEvents"/>) whose trace passes within <see cref="FlyByRadius"/> of the listener's head, past him
/// (<see cref="FlyBy"/>), plays the data's melee whoosh pitched up and high-passed, with a thinner second layer, at the closest point of the trace (so it is heard on the side it passes). Louder the
/// nearer it passes; an ally's bolt <see cref="AllyFlyByDb"/> quieter than an enemy's.</item>
/// <item><b>Armour crack</b>: a shot that strikes the armour of the own player, or of an ally within <see cref="CrackAllyRadius"/>, plays the data's armour-break crack (<c>play_armor_break</c>'s
/// one-shot layer only, never its own-player warning loop) short and bright, with a low body layer.</item>
/// </list>
/// Gate <see cref="On"/>: Classic PvP with the Extended profile's blood flag (<see cref="ContentExtras.Gore"/>), as the Extended armour crunch: no flag of its own, so no config hash moves.
/// Rollback: <c>--old-bolt-flyby</c>, <c>--old-armour-crack</c> (each off).
/// </summary>
public static class ShotAudioRules
{
    /// <summary>Classic PvP with the Extended profile's blood flag: never Faithful, Musou Mode or Warfront.</summary>
    public static bool On(ContentExtras extras) => ContentProfiles.ClassicPvp(extras) && extras.HasFlag(ContentExtras.Gore);

    // ---- the bolt fly-by ----

    /// <summary>The original event the fly-by is built from (In_Game_Default, loaded in every Classic match): the melee whoosh, positioned case.</summary>
    public const string FlyByEvent = "play_sm_melee_whoosh";
    /// <summary>The farthest the trace may pass from the listener's head (m).</summary>
    public const float FlyByRadius = 3f;
    /// <summary>The nearest to the shooter's eye the closest point may be (m): a shot fired from beside the listener is his gunfire, not a fly-by.</summary>
    public const float FlyByMinFromShooter = 4f;
    /// <summary>How far past the closest point the shot must go on (m): a shot that ends at the listener is an impact, not a fly-by.</summary>
    public const float FlyByMinOvershoot = 1f;
    /// <summary>The level at <see cref="FlyByRadius"/> relative to a pass through the head (dB; linear in between).</summary>
    public const float FlyByEdgeDb = -9f;
    /// <summary>An ally's bolt is this much quieter (dB): the threat is the enemy's.</summary>
    public const float AllyFlyByDb = -6f;
    /// <summary>The main layer: the whoosh 900 cents up, high-passed, cut short (hold 0.05 s, fade 0.08 s).</summary>
    public static readonly VoiceOffset FlyByShape = new(0f, 900f, 0f, HighPass: true, TailDb: -30f, TailHold: 0.05f, TailFade: 0.08f);
    /// <summary>The second layer: the same whoosh 1900 cents up, 6 dB under, shorter (the thin "zip").</summary>
    public static readonly VoiceOffset FlyByLayer = new(-6f, 1900f, 0f, HighPass: true, TailDb: -30f, TailHold: 0.03f, TailFade: 0.05f);
    /// <summary>Shortest time between two fly-bys of one shooter (s): a heavy bolter's stream is not a wall of whooshes.</summary>
    public const double FlyByCooldown = 0.06;

    /// <summary>A fly-by's place and level: the closest point of the trace (game space), the distance from the head there (m) and the gain (dB).</summary>
    public readonly record struct FlyByHit(Vector3 Closest, float Distance, float GainDb);

    /// <summary>
    /// Whether a shot traced from <paramref name="from"/> (the shooter's eye) to <paramref name="end"/> flies by <paramref name="ear"/> (the listener's head): the closest point lies within
    /// <see cref="FlyByRadius"/>, at least <see cref="FlyByMinFromShooter"/> from the shooter, and the shot goes on at least <see cref="FlyByMinOvershoot"/> past it. Null otherwise.
    /// </summary>
    public static FlyByHit? FlyBy(Vector3 from, Vector3 end, Vector3 ear, bool ally)
    {
        var seg = end - from;
        float len2 = seg.LengthSquared();
        if (!float.IsFinite(len2) || len2 < 1e-6f) return null;
        float t = Vector3.Dot(ear - from, seg) / len2;
        if (t <= 0f || t >= 1f) return null;
        var closest = from + seg * t;
        float d = Vector3.Distance(closest, ear);
        if (d > FlyByRadius) return null;
        float len = MathF.Sqrt(len2);
        if (t * len < FlyByMinFromShooter || (1f - t) * len < FlyByMinOvershoot) return null;
        float gain = FlyByEdgeDb * (d / FlyByRadius) + (ally ? AllyFlyByDb : 0f);
        return new FlyByHit(closest, d, gain);
    }

    /// <summary>Whether a weapon's hit event is a bolt's (the bolter family and the Stalker; the Classic autocannon plays as the Stalker).</summary>
    public static bool IsBolt(string? hitEvent) => hitEvent is not null && ImpactSounds.BolterHitEvents.Contains(hitEvent);

    // ---- the armour crack ----

    /// <summary>The original event the crack is built from: the armour break (its one-shot layer; posted <c>unswitched_only</c> on a positioned emitter, so its own-player loop never starts).</summary>
    public const string CrackEvent = "play_armor_break";
    /// <summary>How near the own player an ally's armour hit must be to crack (m).</summary>
    public const float CrackAllyRadius = 15f;
    /// <summary>The crack: 4 dB under the break, 500 cents up, cut short (hold 0.05 s, fade 0.08 s).</summary>
    public static readonly VoiceOffset CrackShape = new(-4f, 500f, 0f, TailDb: -30f, TailHold: 0.05f, TailFade: 0.08f);
    /// <summary>The body under it: the same break 700 cents down, 9 dB under, low-passed (+25).</summary>
    public static readonly VoiceOffset CrackLayer = new(-9f, -700f, 25f, TailDb: -30f, TailHold: 0.08f, TailFade: 0.10f);
    /// <summary>
    /// An ally's crack falls off with his distance from the own player (dB): 0 beside him, <see cref="CrackAllyEdgeDb"/> at <see cref="CrackAllyRadius"/>, linear (the break's layer has no attenuation
    /// of its own in the data and plays flat, so the distance is ours). The own player's crack: 0.
    /// </summary>
    public const float CrackAllyEdgeDb = -9f;

    /// <summary>The crack's distance gain (dB): 0 on the own player, linear to <see cref="CrackAllyEdgeDb"/> at <see cref="CrackAllyRadius"/> for an ally.</summary>
    public static float CrackGainDb(bool ownVictim, float allyDistance) =>
        ownVictim ? 0f : CrackAllyEdgeDb * Math.Clamp(allyDistance / CrackAllyRadius, 0f, 1f);

    /// <summary>Shortest time between two cracks on one player (s).</summary>
    public const double CrackCooldown = 0.1;

    /// <summary>
    /// Whether a shot's hit cracks: a body or head hit that struck armour (<paramref name="armoured"/>: the server's armour bit), on the own player, or on an ally (not the own player) within
    /// <see cref="CrackAllyRadius"/> of him.
    /// </summary>
    public static bool Cracks(bool bodyHit, bool armoured, bool ownVictim, bool allyVictim, float allyDistance) =>
        bodyHit && armoured && (ownVictim || (allyVictim && allyDistance <= CrackAllyRadius));

    /// <summary>A per-key cooldown (fly-by per shooter, crack per victim).</summary>
    public sealed class Cooldown(double seconds)
    {
        readonly Dictionary<int, double> _last = new();

        public bool Admit(int key, double now)
        {
            if (_last.TryGetValue(key, out double at) && now - at >= 0 && now - at < seconds) return false;
            _last[key] = now;
            if (_last.Count > 64) foreach (var k in _last.Where(kv => now - kv.Value > 5).Select(kv => kv.Key).ToList()) _last.Remove(k);
            return true;
        }
    }
}
