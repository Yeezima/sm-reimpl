using System.Globalization;

namespace SmContent;

/// <summary>
/// sound/louder-farther (owner, 2026-11-08: "the sound of all game sounds ... should be clearly hearable and relatively much louder from much further away"; "the game in general is too
/// quiet. make everything much louder"; both modes). An **ours** rule on top of the data's mix, client presentation only: every voice is <see cref="GainDb"/> louder, and every distance curve
/// of the banks (an attenuation's dry volume and low-pass, its end, and the <c>distance</c> RTPC) is read at the listener's distance divided by <see cref="RangeScale"/>, so a sound 30 m away
/// sounds as the data has it at 12 m. The relative levels between sounds and the curves' shapes stay the data's. Measured before the rule (smtool audio-mix): a remote bolter shot is -26 dB at the
/// voice at 5 m, -42 at 30 m and -61 at 60 m; the -60 dB culling threshold (<see cref="VoiceAudibility.VolumeThreshold"/>) is tested on the boosted level.
/// Then (owner, 2026-11-08, second note: "sounds should scale down to 20% of their normal sound when turned down by distance"): the dry volume curve never takes a voice more than
/// <see cref="FloorFraction"/> of its amplitude below its level at 0 m (<see cref="FloorDb"/>, about -14 dB), and a positioned voice past its curve's end is no longer cut: it plays at the floor.
/// Client <c>--loudness-gain &lt;dB&gt;</c>, <c>--loudness-range &lt;x&gt;</c>, <c>--loudness-floor &lt;fraction&gt;</c> (0 = no floor), <c>--loudness-original</c> (0 dB, x1, no floor: the data's
/// levels and ranges); <c>smtool audio-mix --loudness</c>.
/// </summary>
public readonly record struct SoundLoudness(float GainDb, float RangeScale, float FloorFraction = 0f, float MeleeHitGainDb = 0f)
{
    /// <summary>Added to every voice, dB (ours; about 2.8 times the amplitude). Refine in a playtest.</summary>
    public const float DefaultGainDb = 9f;

    /// <summary>The distance curves are read at the distance over this (ours: x2.5, a sound is heard as if 2.5 times nearer). Refine in a playtest.</summary>
    public const float DefaultRangeScale = 2.5f;

    /// <summary>The share of a voice's amplitude at 0 m that distance can take it down to (the owner's 20 %, read as amplitude: -14 dB). Refine in a playtest.</summary>
    public const float DefaultFloorFraction = 0.2f;

    /// <summary>
    /// Added to every melee weapon's on-hit sound on top of <see cref="GainDb"/> (owner, 2026-11-08: "raise melee weapon on hit sounds by 2X"): 2x the amplitude, +6.02 dB. All modes; swings' data
    /// hit events on players and on Musou enemies, the Musou enemies' melee hits, the generated hit sound; not the charge's body smash. <c>--melee-hit-gain &lt;dB&gt;</c>.
    /// </summary>
    public static readonly float DefaultMeleeHitGainDb = 20f * MathF.Log10(2f);

    public static SoundLoudness Default => new(DefaultGainDb, DefaultRangeScale, DefaultFloorFraction, DefaultMeleeHitGainDb);

    /// <summary>The data's levels and ranges (the behaviour before the rule).</summary>
    public static SoundLoudness Original => new(0f, 1f, 0f, 0f);

    /// <summary>The post offset of a melee weapon's on-hit sound (<see cref="MeleeHitGainDb"/>).</summary>
    public VoiceOffset MeleeHit => new(MeleeHitGainDb);

    /// <summary>
    /// For a sound played outside the banks' curves (a Godot player): inverse distance, full within <paramref name="unitSize"/> times <see cref="RangeScale"/>, never under the floor; dB.
    /// </summary>
    public float InverseDistanceDb(float distance, float unitSize)
    {
        float unit = unitSize * RangeScale;
        float db = distance <= unit || unit <= 0f ? 0f : 20f * MathF.Log10(unit / distance);
        return Floored ? MathF.Max(db, FloorDb) : db;
    }

    /// <summary>The floor in dB below the curve's value at 0 m (negative infinity: none).</summary>
    public float FloorDb => FloorFraction > 0f ? 20f * MathF.Log10(FloorFraction) : float.NegativeInfinity;

    /// <summary>Whether distance has a floor (then nothing positioned is cut at its curve's end).</summary>
    public bool Floored => FloorFraction > 0f;

    /// <summary>The distance at which the data's curves are read for a listener <paramref name="distance"/> m away.</summary>
    public float CurveDistance(float distance) => RangeScale > 0f ? distance / RangeScale : distance;

    /// <summary>The curve end to test audibility against: the data's, or 0 (none) with a floor.</summary>
    public float MaxDistanceOf(SmFormats.Audio.WwiseAttenuation? attenuation) => Floored ? 0f : attenuation?.MaxDistance ?? 0f;

    public override string ToString() => $"{GainDb:+0.#;-0.#;0} dB, range x{RangeScale:0.##}, floor {(Floored ? $"{FloorFraction * 100f:0.#} % ({FloorDb:0.#} dB)" : "none")}, melee hits {MeleeHitGainDb:+0.#;-0.#;0} dB";

    /// <summary>
    /// The rule from command-line arguments: <c>--loudness-original</c> = <see cref="Original"/>; otherwise <see cref="Default"/> with <c>--loudness-gain &lt;dB&gt;</c>,
    /// <c>--loudness-range &lt;x&gt;</c> (positive) and <c>--loudness-floor &lt;fraction&gt;</c> (0 to 1) replacing its parts. A bad value is reported through <paramref name="error"/> and the default kept.
    /// </summary>
    public static SoundLoudness FromArgs(IReadOnlyList<string> args, Action<string>? error = null)
    {
        if (args.Contains("--loudness-original")) return Original;
        var rule = Default;
        for (int i = 0; i < args.Count; i++)
        {
            string? value = i + 1 < args.Count ? args[i + 1] : null;
            if (args[i] == "--loudness-gain")
            {
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float g) && float.IsFinite(g) && Math.Abs(g) <= 40f) rule = rule with { GainDb = g };
                else error?.Invoke($"--loudness-gain: '{value}' is not a level in dB (-40 to 40); using {rule.GainDb:0.#}");
            }
            else if (args[i] == "--loudness-range")
            {
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float r) && float.IsFinite(r) && r >= 0.1f && r <= 20f) rule = rule with { RangeScale = r };
                else error?.Invoke($"--loudness-range: '{value}' is not a factor (0.1 to 20); using {rule.RangeScale:0.##}");
            }
            else if (args[i] == "--melee-hit-gain")
            {
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float m) && float.IsFinite(m) && Math.Abs(m) <= 40f) rule = rule with { MeleeHitGainDb = m };
                else error?.Invoke($"--melee-hit-gain: '{value}' is not a level in dB (-40 to 40); using {rule.MeleeHitGainDb:0.#}");
            }
            else if (args[i] == "--loudness-floor")
            {
                if (float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && float.IsFinite(f) && f >= 0f && f <= 1f) rule = rule with { FloorFraction = f };
                else error?.Invoke($"--loudness-floor: '{value}' is not a fraction (0 to 1); using {rule.FloorFraction:0.##}");
            }
        }
        return rule;
    }

    /// <summary>
    /// A voice's mix at <paramref name="distance"/> m under this rule: <see cref="VoiceMixer.Evaluate"/> at <see cref="CurveDistance"/>, the dry volume curve held at or above
    /// its value at 0 m plus <see cref="FloorDb"/>, plus <see cref="GainDb"/>.
    /// </summary>
    public VoiceMix Evaluate(SoundVoice voice, SoundModifiers? modifiers, ulong emitter, double now, float? distance, IReadOnlyDictionary<uint, float>? parameters,
        RtpcVolumeCap cap = RtpcVolumeCap.Peak)
    {
        float? curveDistance = distance is float d ? CurveDistance(d) : null;
        var mix = VoiceMixer.Evaluate(voice, modifiers, emitter, now, curveDistance, parameters, cap);
        float lift = 0f;
        if (Floored && curveDistance is float cd && voice.Attenuation is { } att)
        {
            float at = att.VolumeAt(cd), floor = att.VolumeAt(0f) + FloorDb;
            if (at < floor) lift = floor - at;
        }
        return mix with { VolumeDb = mix.VolumeDb + lift + GainDb };
    }

    // ---- audio-1220 W2: Classic PvP's measured loudness pass and the data's bus actions (owner 2026-12-20 cards "Measured loudness pass (Recommended)"; ours) ----

    /// <summary>
    /// Classic PvP's make-up gain on every voice (dB, ours, audio-1220): the data's master bus takes 7 dB off every voice and the loudness rule's <see cref="DefaultGainDb"/> gives back 9 under its
    /// distance floor, a recorded 2-minute bot fight on the base (mp_tdm_01) already measured -15.9 LUFS integrated with a true peak of 0.0 dBFS, so the make-up is 0 (a hook, provisional) until the
    /// measurement decides; it would sit ahead of the sound bus's hard limiter. Faithful and Extended alike; Musou Mode, Warfront and the menus none; <c>--old-classic-loudness</c> none.
    /// </summary>
    public const float ClassicMakeUpDb = 0f;

    /// <summary>The share of a data bus Set action's volume or low-pass value Classic PvP applies (ours, audio-1220: half as deep; a grenade's deafening low-pass of 60 to 80 units became 30 to 40).</summary>
    public const float ClassicBusDepth = 0.5f;

    /// <summary>
    /// Seconds a data bus Set action may hold in Classic PvP after its own delay and fade before it is reset (ours, audio-1220): the data resets most of them from a later event, and one whose reset
    /// never comes (or comes late) no longer leaves the whole mix muffled or ducked until the next life.
    /// </summary>
    public const float ClassicBusHoldSeconds = 1.5f;

    /// <summary>The fade (seconds) of the reset <see cref="ClassicBusActions"/> adds after <see cref="ClassicBusHoldSeconds"/>.</summary>
    public const float ClassicBusReleaseSeconds = 0.5f;

    /// <summary>
    /// What a data bus Set/Reset action becomes in Classic PvP (audio-1220 W2): a Set's volume or low-pass value at <see cref="ClassicBusDepth"/> of the data's (pitch and mute as they are), followed
    /// by a Reset of the same property and target <see cref="ClassicBusHoldSeconds"/> after it has faded in (over <see cref="ClassicBusReleaseSeconds"/>); a Reset as it is. Only bus targets are passed here.
    /// </summary>
    public static IEnumerable<SoundPropertyAction> ClassicBusActions(SoundPropertyAction a)
    {
        if (a.Reset) { yield return a; yield break; }
        float value = a.Property is SoundProperty.Volume or SoundProperty.Lpf ? a.Value * ClassicBusDepth : a.Value;
        yield return a with { Value = value };
        yield return a with { Reset = true, Value = 0f, Delay = a.Delay + a.Fade + ClassicBusHoldSeconds, Fade = ClassicBusReleaseSeconds };
    }

    // ---- audio-1220 W2 g3 (lead 64 decision 2026-12-20, option 1; ours): the own player's flat voices on a limiter of their own, and Classic's -1.5 dB ceilings ----

    /// <summary>
    /// The bus the own player's flat voices take in Classic PvP's loudness pass (ours, audio-1220): a sibling of the sound bus with its own reverb (following the map's) and its own hard
    /// limiter, straight into Master. Measured on the branch before it (a recorded bot fight): the own player's stacked flat gunfire drove the sound bus up to +11.6 dBFS ahead of its
    /// limiter, which then took up to 12 dB off every other sound, the enemy's killing fire included (the "silence before death"). On its own bus the own fire's peaks only limit the own fire.
    /// </summary>
    public const string OwnBusName = "SmSfxOwn";

    /// <summary>
    /// Whether a voice takes <see cref="OwnBusName"/>: in the Classic loudness pass (<paramref name="classicLoudness"/>: a Classic PvP match without <c>--old-classic-loudness</c>) the own
    /// player's flat voice that is not low-passed (<paramref name="lpfLevel"/> 0) and not on the on-hit high-pass buses (<paramref name="hitFilter"/>: the hit confirm keeps those). Every other
    /// voice keeps its bus.
    /// </summary>
    public static bool OnOwnBus(bool classicLoudness, bool own, bool positioned, int lpfLevel, bool hitFilter) =>
        classicLoudness && own && !positioned && lpfLevel == 0 && !hitFilter;

    /// <summary>
    /// The hard limiters' ceiling in the Classic loudness pass (dBFS, ours, audio-1220): on the sound bus, the own bus and Master. The limiters are sample-peak; the recorded fights reached a true
    /// peak of 0.0 dBFS with sample peaks at -0.3, so 1.5 dB keeps the true peak at or under -1 dBFS (the lead's target, about -16 LUFS integrated).
    /// </summary>
    public const float ClassicCeilingDb = -1.5f;

    /// <summary>The sound bus's (and the own bus's) hard limiter ceiling: <see cref="ClassicCeilingDb"/> in the Classic loudness pass, else -0.5 dBFS as before.</summary>
    public static float SfxCeilingDb(bool classicLoudness) => classicLoudness ? ClassicCeilingDb : -0.5f;

    /// <summary>
    /// Master's hard limiter ceiling in the Classic loudness pass: the lower of <paramref name="ceilingDb"/> (the one in force without the pass: -0.3 dB less a positive bus volume, or the
    /// clip guard's) and <see cref="ClassicCeilingDb"/> less a positive <paramref name="busDb"/> (Godot applies the bus volume after the effects). Outside the pass <paramref name="ceilingDb"/>.
    /// </summary>
    public static float MasterCeilingDb(float ceilingDb, float busDb, bool classicLoudness) =>
        classicLoudness ? Math.Min(ceilingDb, ClassicCeilingDb - Math.Max(0f, busDb)) : ceilingDb;
}
