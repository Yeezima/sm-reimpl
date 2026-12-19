namespace SmSim;

/// <summary>
/// tuning-panel M2 (brief tuning-panel v1; architect notes section 1.4): the Equipment tab's Classic rows. Per thrown item (frag grenade, blind grenade, melta bomb, combat stims: the config's
/// <see cref="SimConfig.Thrown"/> by wargear name) the counts, the cooldown, the projectile and its blasts, and a stim's effect; plus the throw's release and duration (global). A perk's copy of the
/// item (Favor of the Armory's counts, Master-Crafted Wargear's projectile) follows a base edit unless the perk changed that field (<see cref="TuneCarry"/>). Items used on oneself that are no stim
/// (added content's stealth field and overshield) get no row here: their rows come from <c>Extras/Tuning/</c> (M3).
/// <para>
/// Both ends hold the same values (the sync), which matters for a stim: <c>Stims.Carry</c> derives the HUD's stim time from its lifetime and the item's cooldown. Wire limits: the counts are a u8 in
/// the own record. Ranges are ours (generous editing bounds).
/// </para>
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of the Equipment tab's rows (ids 600..699).</summary>
    public const ushort EquipmentFirstId = 600;

    static TuneRow Thrown(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<ThrownSpec, float?> get, Func<ThrownSpec, float, ThrownSpec> set) =>
        ItemRow(id, "thrown/" + TuneRow.TargetSlot + "/" + field, TuneTab.Equipment, label, unit, min, max, timing,
            c => c.Thrown, (c, l) => c with { Thrown = l }, t => t.Variants, (t, l) => t with { Variants = l }, ThrownNames,
            t => t.SelfUse is null ? get(t) : null, set);   // a self-use item (added content) has its own rows

    static Func<SimConfig, int, int, bool> OnThrown(Func<ThrownSpec, bool> rule) =>
        (c, t, v) => { var item = c.Thrown[t]; return rule(v == TuneEntry.BaseVariant ? item : item.Variants[v].Spec); };

    static ProjectileSpec? Launched(ThrownSpec t) => t.LaunchesNothing ? null : t.Projectile;
    static SplashSpec? Blast(ThrownSpec t) => Launched(t)?.Splash;
    static SplashSpec? SecondBlast(ThrownSpec t) => Launched(t) is { ExtraSplashes.Count: > 0 } p ? p.ExtraSplashes[0] : null;
    static ThrownSpec WithLaunched(ThrownSpec t, Func<ProjectileSpec, ProjectileSpec> f) => t with { Projectile = f(t.Projectile) };
    static ThrownSpec WithBlast(ThrownSpec t, Func<SplashSpec, SplashSpec> f) => WithLaunched(t, p => WithSplash(p, f));
    static ThrownSpec WithSecondBlast(ThrownSpec t, Func<SplashSpec, SplashSpec> f) => WithLaunched(t, p => p with { ExtraSplashes = Replace(p.ExtraSplashes, 0, f(p.ExtraSplashes[0])) });
    static ThrownSpec WithStim(ThrownSpec t, Func<StimSpec, StimSpec> f) => t with { Stim = f(t.Stim!) };

    static IEnumerable<TuneRow> EquipmentRows()
    {
        // counts and use (ids 600..609)
        static bool Counts(ThrownSpec t) => t.InitialCount < 0 || t.InitialCount <= t.Count;
        yield return Thrown(600, "count", "Most carried", "items", 0f, 255f, TuneTiming.NextSpawn, t => t.Count, (t, v) => t with { Count = (int)v }) with
        {
            Whole = true, WireMax = 255f, WireNote = "a u8 in the own record", Relation = OnThrown(Counts), RelationNote = "carried at spawn at most the most carried",
            Note = "also caps pickups at once",
        };
        yield return Thrown(601, "initial_count", "Carried at spawn", "items", 0f, 255f, TuneTiming.NextSpawn, t => t.SpawnCount, (t, v) => t with { InitialCount = (int)v }) with
        {
            Whole = true, WireMax = 255f, WireNote = "a u8 in the own record", Relation = OnThrown(Counts), RelationNote = "carried at spawn at most the most carried",
        };
        yield return Thrown(602, "cooldown", "Time between uses", "s", 0f, 60f, TuneTiming.NextAction, t => t.Cooldown, (t, v) => t with { Cooldown = v });

        // the projectile (ids 610..619)
        const string InFlight = "from the next throw: a grenade in flight keeps the values it was thrown with";
        yield return Thrown(610, "projectile_speed", "Throw speed", "m/s", 0f, 1000f, TuneTiming.NextAction, t => Launched(t)?.Speed, (t, v) => WithLaunched(t, p => p with { Speed = v })) with { Note = InFlight };
        yield return Thrown(611, "projectile_fuse", "Fuse after landing", "s", 0f, 600f, TuneTiming.NextAction, t => Launched(t)?.GroundLifetime, (t, v) => WithLaunched(t, p => p with { GroundLifetime = v })) with { Note = InFlight };
        yield return Thrown(612, "projectile_lifetime", "Lifetime", "s (0: none)", 0f, 600f, TuneTiming.NextAction, t => Launched(t)?.Lifetime, (t, v) => WithLaunched(t, p => p with { Lifetime = v })) with { Note = InFlight };
        yield return Thrown(613, "projectile_bounces", "Bounces", "bounces", 0f, 255f, TuneTiming.NextAction, t => Launched(t)?.MaxBounces, (t, v) => WithLaunched(t, p => p with { MaxBounces = (int)v })) with { Whole = true };
        yield return Thrown(614, "projectile_aim_angle", "Extra aim angle", "deg up", -90f, 90f, TuneTiming.NextAction, t => Launched(t)?.ExtraAimAngle, (t, v) => WithLaunched(t, p => p with { ExtraAimAngle = v }));

        // the blast (ids 620..629) and a second blast (the melta bomb's, ids 630..634)
        yield return Thrown(620, "splash_radius", "Blast radius", "m", 0f, 100f, TuneTiming.NextAction, t => Blast(t)?.Radius, (t, v) => WithBlast(t, s => s with { Radius = v }));
        yield return Thrown(621, "splash_damage", "Blast damage", "health points", 0f, 10000f, TuneTiming.NextAction, t => Blast(t) is { BlindOnly: false } s ? s.Damage.Damage : null,
            (t, v) => WithBlast(t, s => WithSplashDamage(s, d => d with { Damage = v })));
        yield return Thrown(622, "splash_armour_damage", "Blast armour damage", "armour points", 0f, 10000f, TuneTiming.NextAction, t => Blast(t) is { BlindOnly: false } s ? s.Damage.ShieldDamage : null,
            (t, v) => WithBlast(t, s => WithSplashDamage(s, d => d with { ShieldDamage = v })));
        yield return Thrown(623, "splash_blindness", "Blinds for", "s", 0f, 60f, TuneTiming.NextAction, t => Blast(t) is { } s && (s.BlindOnly || s.Blindness > 0f) ? s.Blindness : null,
            (t, v) => WithBlast(t, s => s with { Blindness = v })) with
        {
            Relation = (c, t, v) => { var item = c.Thrown[t]; var b = Blast(v == TuneEntry.BaseVariant ? item : item.Variants[v].Spec); return b is null || MathF.Round(b.Blindness / c.TickSeconds) <= Reaction.MaxTicks; },
            RelationNote = $"at most {Reaction.MaxTicks} ticks (a player's blindness counter)",
        };
        yield return Thrown(624, "splash_lifetime", "Burns for", "s", 0.01f, 600f, TuneTiming.NextAction, t => Blast(t) is { Lingers: true } s ? s.Lifetime : null, (t, v) => WithBlast(t, s => s with { Lifetime = v }));
        yield return Thrown(625, "splash_period", "Burn damage every", "s", 0.01f, 60f, TuneTiming.NextAction, t => Blast(t) is { Lingers: true } s ? s.Period : null, (t, v) => WithBlast(t, s => s with { Period = v }));
        yield return Thrown(630, "splash2_radius", "Second blast radius", "m", 0f, 100f, TuneTiming.NextAction, t => SecondBlast(t)?.Radius, (t, v) => WithSecondBlast(t, s => s with { Radius = v }));
        yield return Thrown(631, "splash2_damage", "Second blast damage", "health points", 0f, 10000f, TuneTiming.NextAction, t => SecondBlast(t)?.Damage.Damage,
            (t, v) => WithSecondBlast(t, s => WithSplashDamage(s, d => d with { Damage = v })));
        yield return Thrown(632, "splash2_armour_damage", "Second blast armour damage", "armour points", 0f, 10000f, TuneTiming.NextAction, t => SecondBlast(t)?.Damage.ShieldDamage,
            (t, v) => WithSecondBlast(t, s => WithSplashDamage(s, d => d with { ShieldDamage = v })));

        // combat stims (ids 640..649)
        static bool Use(ThrownSpec t) => t.Stim is not { } s || s.UseRelease <= s.UseDuration;
        yield return Thrown(640, "stim_duration", "Stim lasts", "s", 0.05f, 600f, TuneTiming.NextAction, t => t.Stim?.Lifetime, (t, v) => WithStim(t, s => s with { Lifetime = v })) with
        {
            Note = "from the next use; the HUD's stim time is derived from it and the cooldown",
        };
        yield return Thrown(641, "stim_ranged_taken", "Stim: ranged damage to health", "x", 0f, 10f, TuneTiming.Live, t => t.Stim?.ReceivedRanged, (t, v) => WithStim(t, s => s with { ReceivedRanged = v }));
        yield return Thrown(642, "stim_melee_taken", "Stim: melee damage to health", "x", 0f, 10f, TuneTiming.Live, t => t.Stim?.ReceivedMelee, (t, v) => WithStim(t, s => s with { ReceivedMelee = v }));
        yield return Thrown(643, "stim_explosive_taken", "Stim: explosive damage to health", "x", 0f, 10f, TuneTiming.Live, t => t.Stim?.ReceivedExplosive, (t, v) => WithStim(t, s => s with { ReceivedExplosive = v }));
        yield return Thrown(644, "stim_world_taken", "Stim: world damage to health", "x", 0f, 10f, TuneTiming.Live, t => t.Stim?.ReceivedWorld, (t, v) => WithStim(t, s => s with { ReceivedWorld = v }));
        yield return Thrown(645, "stim_melee_dealt", "Stim: melee damage dealt", "x", 0f, 10f, TuneTiming.Live, t => t.Stim?.MeleeDamage, (t, v) => WithStim(t, s => s with { MeleeDamage = v }));
        yield return Thrown(646, "stim_reaction_immune", "Stim: no hit reactions", "0 off, 1 on", 0f, 1f, TuneTiming.Live, t => t.Stim is { } s ? (s.ReactionImmune ? 1f : 0f) : null,
            (t, v) => WithStim(t, s => s with { ReactionImmune = v >= 0.5f })) with { Whole = true };
        yield return Thrown(647, "stim_use_release", "Stim: takes effect after", "s", 0f, 10f, TuneTiming.NextAction, t => t.Stim?.UseRelease, (t, v) => WithStim(t, s => s with { UseRelease = v })) with
        {
            Relation = OnThrown(Use), RelationNote = "takes effect within the use",
        };
        yield return Thrown(648, "stim_use_duration", "Stim: use blocks the weapon for", "s", 0f, 10f, TuneTiming.NextAction, t => t.Stim?.UseDuration, (t, v) => WithStim(t, s => s with { UseDuration = v })) with
        {
            Relation = OnThrown(Use), RelationNote = "takes effect within the use",
        };

        // the throw (global, ids 660..661)
        static bool Throw(SimConfig c) => c.ThrowRelease <= c.ThrowDuration;
        yield return new TuneRow(660, "equipment/throw_release", TuneTab.Equipment, "Throw: grenade leaves the hand after", "s", 0f, 10f, 0f, TuneTiming.NextAction)
        {
            Get = (c, _, _) => c.ThrowRelease, Set = (c, _, _, v) => c with { ThrowRelease = v }, Data = (c, _, _) => c.DataValues.ThrowRelease,
            Relation = (c, _, _) => Throw(c), RelationNote = "the release within the throw",
        };
        yield return new TuneRow(661, "equipment/throw_duration", TuneTab.Equipment, "Throw: blocks the weapon for", "s", 0f, 10f, 0f, TuneTiming.NextAction)
        {
            Get = (c, _, _) => c.ThrowDuration, Set = (c, _, _, v) => c with { ThrowDuration = v }, Data = (c, _, _) => c.DataValues.ThrowDuration,
            Relation = (c, _, _) => Throw(c), RelationNote = "the release within the throw",
        };
    }
}
