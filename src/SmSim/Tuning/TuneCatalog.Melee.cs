using System.Runtime.CompilerServices;

namespace SmSim;

/// <summary>
/// tuning-panel M3a (plan m3-architect.md, task M3a): the Melee &amp; actions tab (ids 700..899). Four lists and one general item:
/// <list type="bullet">
/// <item>Strikes (<c>strike/{target}/...</c>): one composite target per strike of every melee wargear a class may choose (<see cref="TuneTargets"/>: <c>sm_mp_melee_chainsword#light1</c>, <c>#heavy1</c>),
/// in class and choice order. An edit reaches every class's copy of that wargear (the content copy gives each class its own arrays), the class default fields (<see cref="ClassLoadout.Melee"/>,
/// <see cref="ClassLoadout.MeleeHeavy"/>, <see cref="ClassLoadout.MeleeRush"/>) where that wargear is the class's first choice and the default still equals it, and every perk copy whose same field still has
/// the base's value (<see cref="TuneCarry"/>); a perk copy's own value is edited under its <c>@upgrade</c> key.</item>
/// <item>Charges (<c>charge/{target}/...</c>): the bull rush of each melee wargear that has one (targets: the wargear names).</item>
/// <item>Jump-pack attacks (<c>jumpattack/{target}/...</c>): the ground pound, the sword slash and the dash attack of each jump pack (<see cref="SimConfig.JumpPacks"/>).</item>
/// <item>General (<c>melee/...</c>): the world's melee reach and cone, the lunge, the lock-on, and the six constants of <see cref="TuneMeleeConstants"/> (the ledge-hop ease on the Movement tab).</item>
/// </list>
/// Melee and jump hit times and durations are <see cref="TuneRow.Advanced"/> (they move the simulation, not the animation; owner card 2026-12-19). Combo windows and branch times stay with the F8 cancel
/// editor and are not offered. A swing in progress re-reads its step each tick, so "next action" is approximate for a strike already under way. Ranges are ours (generous editing bounds, not balance limits).
/// </summary>
public sealed partial class TuneCatalog
{
    /// <summary>The first id of this family's rows (ids 700..899).</summary>
    public const ushort MeleeFirstId = 700;

    /// <summary>This family's rows.</summary>
    internal static IEnumerable<TuneRow> MeleeRows() => MeleeFamily.Rows();

    /// <summary>The Melee &amp; actions rows' helpers (nested, so the other M3 families' helper names never collide with these).</summary>
    static class MeleeFamily
    {
        const ushort Base = TuneEntry.BaseVariant;

        /// <summary>One part of a melee wargear a strike row edits (a charge row: the wargear alone).</summary>
        readonly record struct Part(string Wargear, bool Heavy, int Step);

        /// <summary>The melee wargear of a class list: names in class and choice order, the first copy of each, and the strikes.</summary>
        sealed class Index
        {
            public required string[] Combos { get; init; }
            public required Dictionary<string, MeleeCombo> First { get; init; }
            public required string[] Strikes { get; init; }
            public required Part[] Parts { get; init; }
        }

        static readonly ConditionalWeakTable<IReadOnlyList<ClassLoadout>, Index> IndexCache = new();
        static readonly ConditionalWeakTable<IReadOnlyList<JumpPackSpec>, string[]> PackNameCache = new();

        static bool Nameable(string? name) => !string.IsNullOrEmpty(name) && name.IndexOfAny([TuneTargets.Part, '@', '/', '+']) < 0;

        static Index Of(SimConfig c) => IndexCache.GetValue(c.Classes, classes =>
        {
            var combos = new List<string>();
            var first = new Dictionary<string, MeleeCombo>(StringComparer.Ordinal);
            foreach (var k in classes)
                foreach (var m in k.MeleeChoices)
                    if (Nameable(m.Wargear) && first.TryAdd(m.Wargear, m)) combos.Add(m.Wargear);
            var strikes = new List<string>();
            var parts = new List<Part>();
            foreach (var name in combos)
            {
                var m = first[name];
                for (int i = 0; i < m.Steps.Count; i++) { strikes.Add(TuneTargets.Compose(name, $"light{i + 1}")); parts.Add(new Part(name, false, i)); }
                for (int i = 0; i < m.Heavy.Count; i++) { strikes.Add(TuneTargets.Compose(name, $"heavy{i + 1}")); parts.Add(new Part(name, true, i)); }
            }
            return new Index { Combos = combos.ToArray(), First = first, Strikes = strikes.ToArray(), Parts = parts.ToArray() };
        });

        static IReadOnlyList<string> PackNames(SimConfig c) => PackNameCache.GetValue(c.JumpPacks, l => l.Select(p => p.Name).ToArray());

        static string NameOf<T>(UpgradeVariant<T> v) where T : class => string.Join("+", v.Upgrades);

        // ---- the combo edit: every class's copy of a wargear, and the class default where it is the first choice ----

        /// <summary>
        /// <paramref name="c"/> with <paramref name="edit"/> applied to every class's choice of <paramref name="wargear"/>; where that choice is a class's first (the default the content loader copies into
        /// <see cref="ClassLoadout.Melee"/>, <see cref="ClassLoadout.MeleeHeavy"/> and <see cref="ClassLoadout.MeleeRush"/>), each default field that still equals the choice's takes the edited one.
        /// Copies that the edit leaves as they were stay the same instances.
        /// </summary>
        static SimConfig EditWargear(SimConfig c, string wargear, Func<MeleeCombo, MeleeCombo> edit)
        {
            var classes = c.Classes;
            ClassLoadout[]? changedClasses = null;
            for (int k = 0; k < classes.Count; k++)
            {
                var loadout = classes[k];
                MeleeCombo[]? choices = null;
                for (int i = 0; i < loadout.MeleeChoices.Count; i++)
                {
                    var before = loadout.MeleeChoices[i];
                    if (!string.Equals(before.Wargear, wargear, StringComparison.Ordinal)) continue;
                    var after = edit(before);
                    if (ReferenceEquals(after, before)) continue;
                    choices ??= loadout.MeleeChoices.ToArray();
                    choices[i] = after;
                    if (i != 0) continue;
                    if (!ReferenceEquals(after.Steps, before.Steps) && loadout.Melee.SequenceEqual(before.Steps)) loadout = loadout with { Melee = after.Steps };
                    if (!ReferenceEquals(after.Heavy, before.Heavy) && loadout.MeleeHeavy.SequenceEqual(before.Heavy)) loadout = loadout with { MeleeHeavy = after.Heavy };
                    if (!ReferenceEquals(after.Rush, before.Rush) && Equals(loadout.MeleeRush, before.Rush)) loadout = loadout with { MeleeRush = after.Rush };
                }
                if (choices is null) continue;
                changedClasses ??= classes.ToArray();
                changedClasses[k] = loadout with { MeleeChoices = choices };
            }
            return changedClasses is null ? c : c with { Classes = changedClasses };
        }

        /// <summary>
        /// A row over the melee wargear (<paramref name="strikes"/>: one target per strike; else one per wargear). <paramref name="get"/> reads the field of a combo's part (null: no such field),
        /// <paramref name="set"/> writes it. A base edit reaches every copy (<see cref="EditWargear"/>) and carries to the perk copies that did not change the field.
        /// </summary>
        static TuneRow ComboRow(ushort id, string key, string label, string unit, float min, float max, TuneTiming timing, bool strikes,
            Func<MeleeCombo, Part, float?> get, Func<MeleeCombo, Part, float, MeleeCombo> set)
        {
            Part PartOf(SimConfig c, int t) => strikes ? Of(c).Parts[t] : new Part(Of(c).Combos[t], false, 0);
            MeleeCombo? Spec(SimConfig c, int t, int v)
            {
                var m = Of(c).First[PartOf(c, t).Wargear];
                if (v == Base) return m;
                return v < m.Variants.Count ? m.Variants[v].Spec : null;
            }
            return new TuneRow(id, key, TuneTab.MeleeActions, label, unit, min, max, 0f, timing)
            {
                Get = (c, t, v) => Spec(c, t, v) is { } m ? get(m, PartOf(c, t)) ?? float.NaN : float.NaN,
                Set = (c, t, v, value) =>
                {
                    var p = PartOf(c, t);
                    string? variant = v == Base ? null : NameOf(Of(c).First[p.Wargear].Variants[v]);
                    return EditWargear(c, p.Wargear, m =>
                    {
                        if (variant is null)
                        {
                            if (get(m, p) is not { } before) return m;
                            var changed = set(m, p, value);
                            return changed with { Variants = TuneCarry.Variants(m.Variants, before, value, s => get(s, p) ?? float.NaN, (s, x) => set(s, p, x)) };
                        }
                        int j = -1;
                        for (int i = 0; i < m.Variants.Count; i++) if (NameOf(m.Variants[i]) == variant) { j = i; break; }
                        if (j < 0 || get(m.Variants[j].Spec, p) is null) return m;
                        var variants = m.Variants.ToArray();
                        variants[j] = variants[j] with { Spec = set(variants[j].Spec, p, value) };
                        return m with { Variants = variants };
                    });
                },
                Has = (c, t) => Spec(c, t, Base) is { } m && get(m, PartOf(c, t)) is not null,
                TargetNames = c => strikes ? Of(c).Strikes : Of(c).Combos,
                VariantNames = (c, t) => Of(c).First[PartOf(c, t).Wargear].Variants.Select(NameOf).ToArray(),
            };
        }

        // ---- strikes ----

        static float? OnStep(MeleeCombo m, Part p, Func<MeleeStep, float?> f)
        {
            var list = p.Heavy ? m.Heavy : m.Steps;
            return p.Step < list.Count ? f(list[p.Step]) : null;
        }

        static MeleeCombo SetStep(MeleeCombo m, Part p, Func<MeleeStep, MeleeStep> f)
        {
            var list = p.Heavy ? m.Heavy : m.Steps;
            if (p.Step >= list.Count) return m;
            var copy = list.ToArray();
            copy[p.Step] = f(copy[p.Step]);
            return p.Heavy ? m with { Heavy = Array.AsReadOnly(copy) } : m with { Steps = Array.AsReadOnly(copy) };
        }

        static TuneRow Strike(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<MeleeStep, float?> get, Func<MeleeStep, float, MeleeStep> set) =>
            ComboRow(id, "strike/" + TuneRow.TargetSlot + "/" + field, label, unit, min, max, timing, strikes: true, (m, p) => OnStep(m, p, get), (m, p, v) => SetStep(m, p, s => set(s, v)));

        /// <summary>A relation over the strike of a target (its base or the edited perk copy, every class's copy as the first reads it).</summary>
        static Func<SimConfig, int, int, bool> OnStrike(Func<MeleeStep, SimConfig, bool> rule) => (c, t, v) =>
        {
            var ix = Of(c);
            var p = ix.Parts[t];
            var m = ix.First[p.Wargear];
            if (v != Base) { if (v >= m.Variants.Count) return true; m = m.Variants[v].Spec; }
            var list = p.Heavy ? m.Heavy : m.Steps;
            return p.Step >= list.Count || rule(list[p.Step], c);
        };

        static int Ticks(float seconds, SimConfig c) => (int)MathF.Ceiling(seconds / c.TickSeconds - 1e-3f);

        /// <summary>The strike's hit and the branch times the step carries all fall within its duration (the hit from 0).</summary>
        static bool Timed(MeleeStep m) =>
            m.HitTime >= 0f && m.HitTime <= m.Duration
            && new[] { m.ComboOpen, m.ComboClose, m.RangedAt, m.MoveAt }.All(t => !float.IsFinite(t) || t <= m.Duration + 1e-5f);

        static bool Reacts(MeleeStep m) => m.PrimaryReaction.Kind != ReactionKind.None;

        static IEnumerable<TuneRow> StrikeRows()
        {
            const string Follow = "every class with this weapon, its perk copies unless the perk changed it";
            yield return Strike(700, "damage_primary", "Damage", "health points", 0f, 10000f, TuneTiming.NextAction, m => m.Damage, (m, v) => m with { Damage = v }) with { Note = Follow };
            yield return Strike(701, "damage_armour", "Armour damage", "armour points", 0f, 10000f, TuneTiming.NextAction, m => m.ShieldDamage, (m, v) => m with { ShieldDamage = v }) with
            {
                Note = "comes off the armour only, before the damage",
            };
            yield return Strike(702, "damage_secondary", "Damage to others in reach", "health points", 0f, 10000f, TuneTiming.NextAction, m => m.SecondaryDamage, (m, v) => m with { SecondaryDamage = v });
            yield return Strike(703, "damage_secondary_armour", "Armour damage to others in reach", "armour points", 0f, 10000f, TuneTiming.NextAction, m => m.SecondaryShieldDamage,
                (m, v) => m with { SecondaryShieldDamage = v });
            yield return Strike(704, "heal_primary", "Health back per hit", "health points", 0f, 10000f, TuneTiming.NextAction, m => m.Heal, (m, v) => m with { Heal = v }) with
            {
                Note = "while the attacker is below full health (the heal-on-hit perks set it on their copies)",
            };
            yield return Strike(705, "heal_secondary", "Health back per other target", "health points", 0f, 10000f, TuneTiming.NextAction, m => m.SecondaryHeal, (m, v) => m with { SecondaryHeal = v });
            yield return Strike(706, "reaction_back", "Knockback", "m", 0f, 100f, TuneTiming.NextAction, m => Reacts(m) ? m.PrimaryReaction.Backward : null,
                (m, v) => m with { PrimaryReaction = m.PrimaryReaction with { Backward = v } }) with
            {
                WireMax = Reaction.MaxPushDistance, WireNote = "the push is 1/16 m in a byte of the own record",
                Note = "the primary target's reaction; a light strike that only flinches has none in play (the kick: times the kick push)",
            };
            yield return Strike(707, "reaction_up", "Knockback upward", "m", 0f, 100f, TuneTiming.NextAction, m => Reacts(m) ? m.PrimaryReaction.Up : null,
                (m, v) => m with { PrimaryReaction = m.PrimaryReaction with { Up = v } });
            yield return Strike(708, "reaction_time", "Knockback lasts", "s", 0f, 60f, TuneTiming.NextAction, m => Reacts(m) ? m.PrimaryReaction.Duration : null,
                (m, v) => m with { PrimaryReaction = m.PrimaryReaction with { Duration = v } }) with
            {
                Relation = OnStrike((m, c) => Ticks(m.PrimaryReaction.Duration, c) <= Reaction.MaxTicks), RelationNote = $"at most {Reaction.MaxTicks} ticks (the own record's reaction field)",
            };
            yield return Strike(709, "reach_lunge", "Lunge factor", "x", 0f, 10f, TuneTiming.NextAction, m => m.LungeFactor, (m, v) => m with { LungeFactor = v }) with
            {
                Note = "on this strike's forward step, on top of the general lunge scale",
            };
            yield return Strike(710, "reach_steer", "Steering rate", "deg/s", 0f, 3600f, TuneTiming.NextAction, m => m.Steers ? m.SteerRate : null, (m, v) => m with { SteerRate = v }) with
            {
                Min = 0.01f, Note = "the hammer slam's turn toward the view",
            };
            yield return Strike(711, "stomp_radius", "Stomp radius", "m", 0f, 100f, TuneTiming.NextAction, m => m.Stomp?.Radius, (m, v) => m with { Stomp = m.Stomp! with { Radius = v } });
            yield return Strike(712, "stomp_damage", "Stomp damage", "health points", 0f, 10000f, TuneTiming.NextAction, m => m.Stomp?.Damage.Damage,
                (m, v) => m with { Stomp = m.Stomp! with { Damage = m.Stomp.Damage with { Damage = v } } });
            yield return Strike(713, "stomp_armour", "Stomp armour damage", "armour points", 0f, 10000f, TuneTiming.NextAction, m => m.Stomp?.Damage.ShieldDamage,
                (m, v) => m with { Stomp = m.Stomp! with { Damage = m.Stomp.Damage with { ShieldDamage = v } } });
            const string Timing = "moves the simulation, not the animation";
            yield return Strike(714, "hit_time", "Hit lands at", "s from the start", 0f, 60f, TuneTiming.NextAction, m => m.HitTime, (m, v) => m with { HitTime = v }) with
            {
                Advanced = true, Relation = OnStrike((m, _) => Timed(m)), RelationNote = "the hit within the strike's duration", Note = Timing,
            };
            yield return Strike(715, "duration", "Strike lasts", "s", 0.01f, 60f, TuneTiming.NextAction, m => m.Duration, (m, v) => m with { Duration = v }) with
            {
                Advanced = true, Relation = OnStrike((m, _) => Timed(m)), RelationNote = "the hit and every branch time (combo window, fire, move) within the duration", Note = Timing,
            };
        }

        // ---- charges ----

        static TuneRow Charge(ushort id, string field, string label, string unit, float min, float max, Func<RushSpec, float?> get, Func<RushSpec, float, RushSpec> set) =>
            ComboRow(id, "charge/" + TuneRow.TargetSlot + "/" + field, label, unit, min, max, TuneTiming.NextAction, strikes: false,
                (m, _) => m.Rush is { } r ? get(r) : null, (m, _, v) => m.Rush is { } r ? m with { Rush = set(r, v) } : m);

        static IEnumerable<TuneRow> ChargeRows()
        {
            yield return Charge(740, "damage_primary", "Damage", "health points", 0f, 10000f, r => r.Primary.Damage, (r, v) => r with { Primary = r.Primary with { Damage = v } }) with
            {
                Note = "the player the charge connects with",
            };
            yield return Charge(741, "damage_armour", "Armour damage", "armour points", 0f, 10000f, r => r.Primary.ShieldDamage, (r, v) => r with { Primary = r.Primary with { ShieldDamage = v } });
            yield return Charge(742, "damage_secondary", "Damage to others in reach", "health points", 0f, 10000f, r => r.Secondary.Damage, (r, v) => r with { Secondary = r.Secondary with { Damage = v } });
            yield return Charge(743, "damage_secondary_armour", "Armour damage to others in reach", "armour points", 0f, 10000f, r => r.Secondary.ShieldDamage,
                (r, v) => r with { Secondary = r.Secondary with { ShieldDamage = v } });
            yield return Charge(744, "reaction_back", "Knockback", "m", 0f, 100f, r => r.PrimaryReaction.Kind != ReactionKind.None ? r.PrimaryReaction.Backward : null,
                (r, v) => r with { PrimaryReaction = r.PrimaryReaction with { Backward = v } }) with
            {
                WireMax = Reaction.MaxPushDistance, WireNote = "the push is 1/16 m in a byte of the own record",
            };
            yield return Charge(745, "reach_range", "Reach of the others' hit", "m", 0f, 100f, r => r.Range, (r, v) => r with { Range = v });
            yield return Charge(746, "cooldown", "Time between charges", "s", 0f, 60f, r => r.MinInterval, (r, v) => r with { MinInterval = v });
            yield return Charge(747, "hyper_armour_until", "Hyper armour until", "s into the rush", 0f, 10f, r => r.HyperArmourUntil, (r, v) => r with { HyperArmourUntil = v }) with
            {
                Note = "hits put the charger in no reaction until then",
            };
            yield return Charge(748, "steer_side", "Side steer", "deg", 0f, 90f, r => r.SideSteer, (r, v) => r with { SideSteer = v }) with { Note = "W with A or D at the press" };
            yield return Charge(749, "contact_margin", "Contact margin", "m", 0f, 5f, r => r.ContactMargin, (r, v) => r with { ContactMargin = v }) with
            {
                Note = "a player counts as hit within the two bodies' radii plus this",
            };
            yield return Charge(750, "rush_end", "Rush ends at", "s", 0.01f, 60f, r => r.Rush.End, (r, v) => r with { Rush = r.Rush with { End = v } }) with
            {
                Advanced = true, Note = "moves the simulation, not the animation",
                Relation = (c, t, v) =>
                {
                    var m = Of(c).First[Of(c).Combos[t]];
                    if (v != Base) { if (v >= m.Variants.Count) return true; m = m.Variants[v].Spec; }
                    return m.Rush is not { } r || Ticks(r.Rush.End, c) <= Rush.MaxTicks;
                },
                RelationNote = $"at most {Rush.MaxTicks} ticks (the own record's charge field)",
            };
        }

        // ---- jump-pack attacks ----

        static TuneRow PackAttack(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<JumpPackSpec, float?> get, Func<JumpPackSpec, float, JumpPackSpec> set) =>
            ItemRow(id, "jumpattack/" + TuneRow.TargetSlot + "/" + field, TuneTab.MeleeActions, label, unit, min, max, timing,
                c => c.JumpPacks, (c, l) => c with { JumpPacks = l }, p => p.Variants, (p, l) => p with { Variants = l }, PackNames, get, set);

        static JumpPackSpec WithPound(JumpPackSpec p, Func<SplashSpec, SplashSpec> f) => p with { Pound = f(p.Pound!) };
        static JumpPackSpec WithSlash(JumpPackSpec p, Func<SlashSpec, SlashSpec> f) => p with { Slash = f(p.Slash!) };
        static JumpPackSpec WithDash(JumpPackSpec p, Func<RushSpec, RushSpec> f) => p with { DashAttack = p.DashAttack! with { Charge = f(p.DashAttack.Charge) } };

        static SplashSpec? PoundOf(JumpPackSpec p) => p.PoundEnabled ? p.Pound : null;
        static float? Pounds(JumpPackSpec p, float value) => p.PoundEnabled ? value : null;

        static IEnumerable<TuneRow> PackAttackRows()
        {
            const TuneTiming A = TuneTiming.NextAction;
            yield return PackAttack(770, "pound_radius", "Ground pound radius", "m", 0f, 100f, A, p => PoundOf(p)?.Radius, (p, v) => WithPound(p, s => s with { Radius = v }));
            yield return PackAttack(771, "pound_damage", "Ground pound damage", "health points", 0f, 10000f, A, p => PoundOf(p)?.Damage.Damage,
                (p, v) => WithPound(p, s => s with { Damage = s.Damage with { Damage = v } }));
            yield return PackAttack(772, "pound_armour", "Ground pound armour damage", "armour points", 0f, 10000f, A, p => PoundOf(p)?.Damage.ShieldDamage,
                (p, v) => WithPound(p, s => s with { Damage = s.Damage with { ShieldDamage = v } }));
            yield return PackAttack(773, "pound_gravity", "Ground pound dive gravity", "m/s²", 0f, 1000f, A, p => Pounds(p, p.PoundGravity), (p, v) => p with { PoundGravity = v });
            yield return PackAttack(774, "pound_speed", "Ground pound dive start speed", "m/s", 0f, 1000f, A, p => Pounds(p, p.PoundSpeed), (p, v) => p with { PoundSpeed = v });
            yield return PackAttack(775, "pound_angle", "Ground pound lean limit", "deg from straight down", 0f, 90f, A, p => Pounds(p, p.PoundLimitAngle), (p, v) => p with { PoundLimitAngle = v });
            yield return PackAttack(776, "slash_damage", "Slash damage", "health points", 0f, 10000f, A, p => p.Slash?.Damage.Damage, (p, v) => WithSlash(p, s => s with { Damage = s.Damage with { Damage = v } }));
            yield return PackAttack(777, "slash_armour", "Slash armour damage", "armour points", 0f, 10000f, A, p => p.Slash?.Damage.ShieldDamage,
                (p, v) => WithSlash(p, s => s with { Damage = s.Damage with { ShieldDamage = v } }));
            yield return PackAttack(778, "slash_range", "Slash reach", "m", 0f, 100f, A, p => p.Slash?.Range, (p, v) => WithSlash(p, s => s with { Range = v }));
            yield return PackAttack(779, "slash_heal", "Slash health back per hit", "health points", 0f, 10000f, A, p => p.Slash?.Heal, (p, v) => WithSlash(p, s => s with { Heal = v }));
            yield return PackAttack(780, "dash_damage", "Dash attack damage", "health points", 0f, 10000f, A, p => p.DashAttack?.Charge.Primary.Damage,
                (p, v) => WithDash(p, r => r with { Primary = r.Primary with { Damage = v } }));
            yield return PackAttack(781, "dash_armour", "Dash attack armour damage", "armour points", 0f, 10000f, A, p => p.DashAttack?.Charge.Primary.ShieldDamage,
                (p, v) => WithDash(p, r => r with { Primary = r.Primary with { ShieldDamage = v } }));
            const string Timing = "moves the simulation, not the animation";
            yield return PackAttack(790, "pound_delay", "Ground pound possible after", "s from the lift-off", 0f, 60f, A, p => Pounds(p, p.PoundDelay), (p, v) => p with { PoundDelay = v }) with
            {
                Advanced = true, Note = Timing,
            };
            yield return PackAttack(791, "pound_recovery", "Ground pound recovery", "s from the impact", 0f, 60f, A, p => Pounds(p, p.PoundRecovery), (p, v) => p with { PoundRecovery = v }) with
            {
                Advanced = true, Note = Timing,
            };
            static Func<SimConfig, int, int, bool> SlashTimed() => (c, t, v) =>
            {
                var p = c.JumpPacks[t];
                if (v != Base) { if (v >= p.Variants.Count) return true; p = p.Variants[v].Spec; }
                return p.Slash is not { } s || (s.HitTime >= 0f && s.HitTime <= s.Recovery);
            };
            yield return PackAttack(792, "slash_hit_time", "Slash hit lands at", "s from the impact", 0f, 60f, A, p => p.Slash?.HitTime, (p, v) => WithSlash(p, s => s with { HitTime = v })) with
            {
                Advanced = true, Note = Timing, Relation = SlashTimed(), RelationNote = "the slash's hit before its recovery ends",
            };
            yield return PackAttack(793, "slash_clip", "Slash clip length", "s", 0.01f, 60f, A, p => p.Slash?.ClipLength, (p, v) => WithSlash(p, s => s with { ClipLength = v })) with
            {
                Advanced = true, Note = "the client's clip timing only",
            };
            yield return PackAttack(794, "slash_recovery", "Slash recovery", "s from the impact", 0f, 60f, A, p => p.Slash?.Recovery, (p, v) => WithSlash(p, s => s with { Recovery = v })) with
            {
                Advanced = true, Note = Timing, Relation = SlashTimed(), RelationNote = "the slash's hit before its recovery ends",
            };
        }

        // ---- general ----

        static TuneRow General(ushort id, string field, string label, string unit, float min, float max, TuneTiming timing, Func<SimConfig, float> get, Func<SimConfig, float, SimConfig> set,
            TuneTab tab = TuneTab.MeleeActions) =>
            new(id, "melee/" + field, tab, label, unit, min, max, 0f, timing) { Get = (c, _, _) => get(c), Set = (c, _, _, v) => set(c, v) };

        static SimConfig WithLock(SimConfig c, Func<MeleeLockSpec, MeleeLockSpec> f) => c with { MeleeLock = f(c.MeleeLock) };
        static SimConfig WithConstants(SimConfig c, Func<TuneMeleeConstants, TuneMeleeConstants> f) => c with { Tunables = c.Tunables with { Melee = f(c.Tunables.Melee) } };

        /// <summary>Every kick strike of the config (every class's choices and their perk copies).</summary>
        static IEnumerable<MeleeStep> Kicks(SimConfig c) =>
            c.Classes.SelectMany(k => k.MeleeChoices.Concat(k.MeleeChoices.SelectMany(m => m.Variants.Select(v => v.Spec))).SelectMany(m => m.Steps.Concat(m.Heavy)).Concat(k.Melee).Concat(k.MeleeHeavy))
                .Where(m => m.Kick);

        static IEnumerable<TuneRow> GeneralRows()
        {
            const TuneTiming L = TuneTiming.Live, A = TuneTiming.NextAction;
            yield return General(800, "reach_range", "Melee reach", "m", 0f, 50f, L, c => c.MeleeRange, (c, v) => c with { MeleeRange = v });
            yield return General(801, "reach_cone", "Melee cone", "deg (half-angle)", 0f, 180f, L, c => c.MeleeConeDegrees, (c, v) => c with { MeleeConeDegrees = v });
            yield return General(802, "reach_vertical", "Melee height reach", "m", 0f, 50f, L, c => c.MeleeVerticalReach, (c, v) => c with { MeleeVerticalReach = v });
            yield return General(803, "lunge_scale", "Lunge scale", "x", 0f, 10f, A, c => c.MeleeLungeScale, (c, v) => c with { MeleeLungeScale = v }) with
            {
                Note = "every strike's forward step",
            };
            yield return General(804, "lock_range", "Lock-on reach", "m", 0f, 100f, L, c => c.MeleeLock.Range, (c, v) => WithLock(c, l => l with { Range = v }));
            yield return General(805, "lock_cone", "Lock-on cone", "deg (half-angle)", 0f, 180f, L, c => c.MeleeLock.HalfAngle, (c, v) => WithLock(c, l => l with { HalfAngle = v }));
            yield return General(806, "lock_burst", "Locked lunge top speed", "m/s", 0f, 1000f, L, c => c.MeleeLock.BurstSpeed, (c, v) => WithLock(c, l => l with { BurstSpeed = v }));
            yield return General(807, "track_reach", "Slow strikes: extra reach", "m", 0f, 50f, L, c => c.MeleeLock.TrackReach, (c, v) => WithLock(c, l => l with { TrackReach = v })) with
            {
                Note = "the hammer's and maul's slow strikes reach a locked target this far past the melee reach",
            };
            yield return General(808, "track_cone", "Slow strikes: cone", "deg (half-angle)", 0f, 180f, L, c => c.MeleeLock.TrackCone, (c, v) => WithLock(c, l => l with { TrackCone = v }));
            yield return General(820, "kick_push", "Kick push", "x the data's knockback", 0f, 2f, A, c => c.Tunables.Melee.KickPushScale,
                (c, v) => WithConstants(c, m => m with { KickPushScale = v })) with
            {
                Note = "the Devastator's and Havoc's kick (owner 2026-11-14: 0.4; ours); off with --old-kick-push",
                Relation = (c, _, _) => Kicks(c).All(m => !(m.PrimaryReaction.Backward * c.Tunables.Melee.KickPushScale > Reaction.MaxPushDistance)),
                RelationNote = $"every kick's push at most {Reaction.MaxPushDistance} m (1/16 m in a byte)",
            };
            yield return General(821, "stomp_release", "Stomp frees the player at", "s into the stomp", 0f, 10f, A, c => c.Tunables.Melee.StompReleaseAt,
                (c, v) => WithConstants(c, m => m with { StompReleaseAt = v })) with
            {
                Note = "the Devastator's and Havoc's stomp, never before its hit (owner 2026-11-14: 1.2 s); off with --old-stomp-release",
            };
            yield return General(822, "hop_wait_keep", "Hop: melee wait kept", "share", 0f, 1f, A, c => c.Tunables.Melee.HopLockKeep, (c, v) => WithConstants(c, m => m with { HopLockKeep = v })) with
            {
                Note = "a hop cuts the melee wait still running to this share (ours: half); off with --old-hop-rules",
            };
            yield return General(823, "hop_wait_floor", "Hop: least melee wait", "s", 0f, 5f, A, c => c.Tunables.Melee.HopLockFloor, (c, v) => WithConstants(c, m => m with { HopLockFloor = v })) with
            {
                Note = "the hop never cuts the wait below this (ours)",
            };
            yield return General(824, "hop_carry", "Hop cancel: speed kept", "share", 0f, 2f, A, c => c.Tunables.Melee.HopCancelCarry, (c, v) => WithConstants(c, m => m with { HopCancelCarry = v })) with
            {
                Note = "of the hop's horizontal speed, when a melee press cancels the hop (ours, an estimate)",
            };
            yield return General(830, "ledge_hop_ease", "Ledge charge hop: speed ease", "s (time constant)", 0.01f, 10f, L, c => c.Tunables.Melee.LedgeHopEase,
                (c, v) => WithConstants(c, m => m with { LedgeHopEase = v }), TuneTab.Movement) with
            {
                Note = "how fast a hop out of a ledge charge eases down to the hop's speed (ours, an estimate); off with --old-ledge-hop",
            };
        }

        /// <summary>The rows, built once (the same instances every call, as the catalog holds them).</summary>
        static readonly Lazy<TuneRow[]> All = new(() => [.. StrikeRows(), .. ChargeRows(), .. PackAttackRows(), .. GeneralRows()]);

        internal static IEnumerable<TuneRow> Rows() => All.Value;
    }
}
