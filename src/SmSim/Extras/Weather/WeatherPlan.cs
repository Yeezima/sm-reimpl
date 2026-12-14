namespace SmSim.Extras.Weather;

/// <summary>One thunderstorm strike: when its flash is (seconds since the preset began), a seed for the rumble, whether it is a near one (a short, loud crack) and how long after the flash the sound arrives.</summary>
public readonly record struct WeatherStrike(double Time, uint Seed, bool Near, double SoundDelay)
{
    public double SoundTime => Time + SoundDelay;
}

/// <summary>
/// The W2 presets' timelines as pure functions of the seconds since the preset began (weather W2; presentation only, **ours**, every number an estimate for a playtest; spec/behavior.md "Weather (W2)"). The server
/// and every client derive the same strikes, gusts and wind direction from the same clock, so a reconnecting client sees the storm where it is. Nothing here reaches damage, movement, weapons or the AI.
/// <list type="bullet">
/// <item><b>Thunderstorm</b> (weather-ground-1213, the owner: "the lightning is random and spread out by a random amount of time. sometimes a bunch hit in a short amount of time, sometimes more rarely"): the strikes come in
/// bursts. Each <see cref="BurstSlot"/>-second slot holds at most one burst, starting <see cref="BurstOffsetMin"/> to <see cref="BurstOffsetMax"/> s into it, of 1 to <see cref="BurstMaxStrikes"/> strikes
/// <see cref="BurstGapMin"/> to <see cref="BurstGapMax"/> s apart, so a burst is over by 23 s into its slot and the next burst is at least 8 s after it; the chance of a burst in a slot rises with the intensity to
/// <see cref="BurstChanceAtPeak"/> (no strike below <see cref="StrikeFromIntensity"/>). Strikes are never closer than <see cref="MinStrikeGap"/> s (at most three in any second: the photosensitivity limit). Each strike is a cloud-glow
/// pulse (<see cref="CloudGlow"/>), a split-second flash (<see cref="FullFlash"/>, <see cref="ReducedFlash"/>: the client's overhead light and sky) and a rolling thunder <see cref="SoundDelayMin"/> to <see cref="SoundDelayMax"/> s later.
/// The match's clock is the shared seed: every client sees the same storm.</item>
/// <item><b>Ash Squall</b>: the ash follows the active level (full at once, 0.5 to 1 after); the last seconds of the buildup carry a short "intensifying" cue.</item>
/// <item><b>Ember Wind</b>: sparse embers (<see cref="EmberDensity"/>) on a steady wind.</item>
/// </list>
/// </summary>
public static class WeatherPlan
{
    // ---- thunderstorm strikes (weather-ground-1213: bursts and lulls) and the cloud glow ----

    /// <summary>A slot holds at most one burst (s); the burst starts this far into its slot (s).</summary>
    public const double BurstSlot = 30.0, BurstOffsetMin = 1.0, BurstOffsetMax = 17.0;
    /// <summary>The most strikes in a burst, and the gap between two strikes of a burst (s). The brief's 0.3 s floor is raised to 0.4 s so a burst never flashes more than three times in a second.</summary>
    public const int BurstMaxStrikes = 4;
    public const double BurstGapMin = 0.4, BurstGapMax = 2.0;
    /// <summary>The closest two strikes ever come (s).</summary>
    public const double MinStrikeGap = BurstGapMin;
    /// <summary>The share of bursts with 1, 2, 3 and 4 strikes (cumulative): 35 %, 30 %, 20 %, 15 %.</summary>
    static readonly double[] BurstSizeCumulative = { 0.35, 0.65, 0.85, 1.0 };
    /// <summary>No strike below this intensity; the chance of a burst in a slot at the peak.</summary>
    public const float StrikeFromIntensity = 0.55f, BurstChanceAtPeak = 0.85f;
    /// <summary>The cloud glow pulse: the rise and the fall (s). A pulse at its fullest is <see cref="GlowMaxAlpha"/> of a sky-only additive layer (the client).</summary>
    public const double GlowRise = 0.35, GlowFall = 1.2;
    /// <summary>The faint sky glow's strongest (additive alpha, 0 to 1): a pale blue-white film on the sky behind the world.</summary>
    public const float GlowMaxAlpha = 0.06f;
    /// <summary>The rolling thunder follows its strike by <see cref="SoundDelayMin"/> to <see cref="SoundDelayMax"/> s (uniform; the owner: "a random amount of time after a lightning strike"); a delay under <see cref="NearBelow"/> s is a near strike (a crack).</summary>
    public const double SoundDelayMin = 0.5, SoundDelayMax = 6.0, NearBelow = 1.2;

    /// <summary>The strikes of a slot's burst (none when the slot has no burst), in time order.</summary>
    public static IReadOnlyList<WeatherStrike> BurstOfSlot(long slot, int span = 0)
    {
        if (slot < 0) return Array.Empty<WeatherStrike>();
        ulong h = Mix((ulong)slot * 0x9E3779B97F4A7C15UL + 0x7B0DE5ACE5UL);
        double start = slot * BurstSlot + BurstOffsetMin + Unit(h, 0) * (BurstOffsetMax - BurstOffsetMin);
        float intensity = WeatherClock.At(WeatherId.Thunderstorm, start, span).Intensity;
        if (intensity < StrikeFromIntensity) return Array.Empty<WeatherStrike>();
        float chance = BurstChanceAtPeak * Math.Clamp((intensity - StrikeFromIntensity) / (1f - StrikeFromIntensity), 0f, 1f);
        if (Unit(h, 1) >= chance) return Array.Empty<WeatherStrike>();
        double size = Unit(h, 2);
        int count = 1;
        while (count < BurstMaxStrikes && size >= BurstSizeCumulative[count - 1]) count++;
        var list = new List<WeatherStrike>(count);
        double time = start;
        for (int k = 0; k < count; k++)
        {
            if (k > 0) time += BurstGapMin + Unit(h, 10 + k) * (BurstGapMax - BurstGapMin);
            if (WeatherClock.At(WeatherId.Thunderstorm, time, span).Intensity < StrikeFromIntensity) break;
            ulong hk = Mix(h + (ulong)(k + 1) * 0xA24BAED4963EE407UL);
            double delay = SoundDelayMin + Unit(hk, 3) * (SoundDelayMax - SoundDelayMin);
            list.Add(new WeatherStrike(time, (uint)(hk >> 32), delay < NearBelow, delay));
        }
        return list;
    }

    /// <summary>The strikes whose flash lies in (<paramref name="from"/>, <paramref name="to"/>] seconds into a Thunderstorm, in time order.</summary>
    public static List<WeatherStrike> StrikesIn(double from, double to, int span = 0)
    {
        var list = new List<WeatherStrike>();
        if (!double.IsFinite(from) || !double.IsFinite(to) || to <= from) return list;
        for (long slot = (long)Math.Floor(Math.Max(0, from) / BurstSlot); slot * BurstSlot <= to; slot++)
            foreach (var s in BurstOfSlot(slot, span))
                if (s.Time > from && s.Time <= to) list.Add(s);
        return list;
    }

    /// <summary>The strikes whose sound arrives in (<paramref name="from"/>, <paramref name="to"/>], in the order the sounds arrive (a later strike's thunder may come before an earlier one's).</summary>
    public static List<WeatherStrike> ThunderIn(double from, double to, int span = 0)
    {
        var list = new List<WeatherStrike>();
        if (!double.IsFinite(from) || !double.IsFinite(to) || to <= from) return list;
        foreach (var s in StrikesIn(from - SoundDelayMax - 1, to, span)) if (s.SoundTime > from && s.SoundTime <= to) list.Add(s);
        list.Sort((a, b) => a.SoundTime.CompareTo(b.SoundTime));
        return list;
    }

    /// <summary>The cloud glow (0 to 1) at <paramref name="elapsed"/> seconds into a Thunderstorm: the pulses of the strikes in the last seconds, a smoothstep rise then fall, the strongest if two overlap. Never above 1.</summary>
    public static float CloudGlow(double elapsed, int span = 0)
    {
        if (!double.IsFinite(elapsed) || elapsed < 0) return 0f;
        float best = 0f;
        foreach (var s in StrikesIn(elapsed - GlowRise - GlowFall, elapsed + GlowRise, span))
        {
            double t = elapsed - s.Time + GlowRise;   // the pulse starts one rise before the flash's peak
            if (t < 0 || t > GlowRise + GlowFall) continue;
            float v = t < GlowRise ? Smooth(t / GlowRise) : Smooth(1.0 - (t - GlowRise) / GlowFall);
            if (v > best) best = v;
        }
        return best;
    }

    // ---- the flash (weather-ground-1213: a split second of bright light over the map per strike; the full setting brighter) ----

    /// <summary>
    /// The full setting's flash pulse (the owner 2026-12-13: "a bright white light is added directly above the map for a split second while the lightning is active"): a rise of <see cref="FlashRise"/> s and a fall of
    /// <see cref="FlashFall"/> s, one pulse per strike, over before the next strike can come (<see cref="MinStrikeGap"/>). At its fullest it lifts the exposure by <see cref="FlashExposure"/>, the sun by <see cref="FlashSun"/>
    /// and the shade by <see cref="FlashAmbient"/>, the sky glow to <see cref="FullGlowMaxAlpha"/>, and the client's overhead light to its full energy.
    /// </summary>
    public const double FlashRise = 0.04, FlashFall = 0.22;
    public const float FlashExposure = 0.09f, FlashSun = 1.0f, FlashAmbient = 0.20f, FullGlowMaxAlpha = 0.30f;
    /// <summary>The reduced setting's (the default) softer pulse: a rise of <see cref="ReducedRise"/> s and a fall of <see cref="ReducedFall"/> s, the client's overhead light at a lower energy, no exposure lift.</summary>
    public const double ReducedRise = 0.06, ReducedFall = 0.30;

    /// <summary>The full-flash pulse (0 to 1) at <paramref name="elapsed"/> seconds into a Thunderstorm: peaks at the strike's own time.</summary>
    public static float FullFlash(double elapsed, int span = 0) => Pulse(elapsed, span, FlashRise, FlashFall);

    /// <summary>The reduced setting's pulse (0 to 1): the same strikes, a softer edge.</summary>
    public static float ReducedFlash(double elapsed, int span = 0) => Pulse(elapsed, span, ReducedRise, ReducedFall);

    static float Pulse(double elapsed, int span, double rise, double fall)
    {
        if (!double.IsFinite(elapsed) || elapsed < 0) return 0f;
        float best = 0f;
        foreach (var s in StrikesIn(elapsed - fall, elapsed + rise, span))
        {
            double t = elapsed - s.Time + rise;
            if (t < 0 || t > rise + fall) continue;
            float v = t < rise ? Smooth(t / rise) : Smooth(1.0 - (t - rise) / fall);
            if (v > best) best = v;
        }
        return best;
    }

    // ---- wind ----

    /// <summary>The wind's heading (radians, the direction the air moves toward, a flat angle in the world's x-z plane) per preset: fixed, so every client and every frame agree, the same for the ash, the embers and the rain's slant.</summary>
    public static float WindYaw(WeatherId id) => id switch
    {
        WeatherId.AshSquall => 0.9f,
        WeatherId.EmberWind => 0.9f,
        WeatherId.Thunderstorm => 2.2f,
        _ => 0.4f,
    };

    /// <summary>The wind's strength (0 to 1) at <paramref name="intensity"/> (the phase's) with slow gusts: the preset's own curve, a gust factor of 0.85 to 1.15 with a period of about 11 s. The audio's loudness and the particles' speed follow it.</summary>
    public static float Wind(WeatherId id, float intensity, double elapsed)
    {
        float i = Math.Clamp(float.IsFinite(intensity) ? intensity : 0f, 0f, 1f);
        float baseLevel = id switch
        {
            WeatherId.AshSquall => i,                // the weather finish: the crosswind follows the active level (0.5 to 1; was intensity squared)
            WeatherId.Thunderstorm => 0.15f + 0.85f * i,   // wind rises through the buildup
            WeatherId.EmberWind => 0.25f + 0.25f * i,
            _ => 0f,
        };
        if (baseLevel <= 0f) return 0f;
        return Math.Clamp(baseLevel * Gust(elapsed), 0f, 1f);
    }

    /// <summary>The slow gust factor (0.85 to 1.15, two sines, about 11 s) the wind's strength and the wind bed's wobble share.</summary>
    public static float Gust(double elapsed)
    {
        if (!double.IsFinite(elapsed)) elapsed = 0;
        return 1f + 0.15f * (float)(Math.Sin(elapsed * 0.57) * 0.6 + Math.Sin(elapsed * 1.31 + 1.7) * 0.4);
    }

    /// <summary>The wind bed's gust wobble (dB): 40 % of the gust's own amplitude in dB, at most about +-0.6 dB, the same at full and at the lull.</summary>
    public const float GustDbShare = 0.4f;

    /// <summary>
    /// Repair 3: the procedural wind bed of the Ash Squall and the Thunderstorm (dB). Its level follows the preset's <b>intensity</b> by <see cref="FollowDb"/> (so the lull sits as far under full as the hiss: storm 0.6 -4.8 dB, squall 0.55
    /// -5.4 dB), plus the gust wobble (<see cref="GustDbShare"/>; it cancels between two readings at the same moment of the gust). Before this, the bed followed the wind strength, whose storm curve (0.15 + 0.85 x intensity) and a gust
    /// clamped at 1 at the peak left the storm's lull only about 2 dB down. Ember Wind keeps its W2 law (the caller's choice); 0 intensity is silent.
    /// </summary>
    public static float WindBedDb(float intensity, double elapsed, float loudestDb, float silentDb)
    {
        float i = Math.Clamp(float.IsFinite(intensity) ? intensity : 0f, 0f, 1f);
        if (i <= 0f) return silentDb;
        float wobble = GustDbShare * 20f * MathF.Log10(Gust(elapsed));
        return Math.Clamp(FollowDb(i, loudestDb, silentDb) + wobble, silentDb, loudestDb);   // never above the cap on a gust crest
    }

    // ---- what is drawn, by preset ----

    /// <summary>Falling rain's share (0 to 1) of the rain rig's full count: Rain and the Thunderstorm follow their intensity (the weather finish: full at once, 0.5 to 1 after; the storm's rain no longer waits for the buildup).</summary>
    public static float RainShare(WeatherId id, float intensity)
    {
        float i = Math.Clamp(float.IsFinite(intensity) ? intensity : 0f, 0f, 1f);
        return id switch
        {
            WeatherId.Rain => i,
            WeatherId.Thunderstorm => i,
            _ => 0f,
        };
    }

    /// <summary>The Ash Squall's flecks (0 to 1 of the full count): the weather finish makes them follow the active level (full at once, 0.5 to 1 after: no near-empty warning or opening any more).</summary>
    public static float AshShare(WeatherState s)
    {
        if (s.Id != WeatherId.AshSquall) return 0f;
        return Math.Clamp(float.IsFinite(s.Intensity) ? s.Intensity : 0f, 0f, 1f);
    }

    /// <summary>The level a followed loop has at the active floor's share (0.5) under its loudest (dB; repair 2: the lulls, 0.55 to 0.65, then sit 4 to 6 dB down).</summary>
    public const float FollowFloorDb = -6f;

    /// <summary>
    /// A loop's gain (dB) that follows a visual share (the weather finish: "weather audio follows the visual intensity"; repair 2: linear in dB across the active range): <paramref name="loudestDb"/> at a share of 1, <see cref="FollowFloorDb"/>
    /// under it at the active floor (0.5), so each preset's lull (rain 0.65: -4.2 dB, storm 0.6: -4.8 dB, ash 0.55: -5.4 dB) is 4 to 6 dB down; below the floor the amplitude falls with the share toward
    /// <paramref name="silentDb"/>, never below it.
    /// </summary>
    public static float FollowDb(float share, float loudestDb, float silentDb)
    {
        float v = Math.Clamp(float.IsFinite(share) ? share : 0f, 0f, 1f);
        if (v <= 0f) return silentDb;
        float floor = WeatherClock.ActiveFloor;
        float db = v >= floor ? loudestDb + FollowFloorDb * (1f - (v - floor) / (1f - floor)) : loudestDb + FollowFloorDb + 20f * MathF.Log10(v / floor);
        return Math.Max(silentDb, db);
    }

    /// <summary>Ember Wind's embers (0 to 1 of a deliberately small full count): sparse and steady, a little more with the phase's intensity.</summary>
    public static float EmberDensity(WeatherId id, float intensity)
        => id == WeatherId.EmberWind ? 0.5f + 0.5f * Math.Clamp(float.IsFinite(intensity) ? intensity : 0f, 0f, 1f) : 0f;

    /// <summary>The Ash Squall's intensifying cue is on: the last <see cref="WarningSeconds"/> seconds of its buildup only (it ends when the peak begins; the client shows a short text cue beside the visible and audible ones).</summary>
    public const double WarningSeconds = 30.0;
    public static bool Warning(WeatherState s)
        => s.Id == WeatherId.AshSquall && s.Phase == WeatherPhase.Buildup && s.PhaseSeconds >= WeatherCatalog.Of(WeatherId.AshSquall).Duration(WeatherPhase.Buildup) - WarningSeconds;

    // ---- helpers ----

    static float Smooth(float x) { x = Math.Clamp(x, 0f, 1f); return x * x * (3f - 2f * x); }
    static float Smooth(double x) => Smooth((float)x);

    /// <summary>A uniform number in [0, 1) from a hash and a lane.</summary>
    static double Unit(ulong h, int lane) => (Mix(h + (ulong)lane * 0xD6E8FEB86659FD93UL) >> 11) * (1.0 / (1UL << 53));

    static ulong Mix(ulong z)
    {
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }
}
