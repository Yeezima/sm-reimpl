using System.Collections;
using System.Globalization;
using System.Reflection;
using SmContent;
using SmSim;

namespace SmTool;

/// <summary>
/// <c>smtool perks &lt;game-dir|auto&gt;</c> (M43): every perk the classes offer with its upgrade string, the classes that may take
/// it and its simulation status (<see cref="Perks.StatusOf"/>), then every perk variant the content loader read (weapons, equipment,
/// jump packs, melee combos) as the fields that differ from the base spec, and the player-blueprint upgrades. Read-only.
/// </summary>
static class PerkCommands
{
    public static int List(string gameDir)
    {
        if (gameDir == "auto") gameDir = GameInstall.Locate();
        var tuning = GameplayTuning.Load(gameDir);
        var c = tuning.Config;
        foreach (var note in tuning.Notes.Where(n => n.Contains("perk", StringComparison.OrdinalIgnoreCase))) Console.WriteLine("note: " + note);
        Console.WriteLine($"{c.Perks.Count} perks: {c.Perks.Count(p => Perks.StatusOf(c, p).Activity == PerkActivity.Active)} active, {c.Perks.Count(p => Perks.StatusOf(c, p).Activity == PerkActivity.Partial)} partly, {c.Perks.Count(p => Perks.StatusOf(c, p).Activity == PerkActivity.Inert)} inert");
        foreach (var p in c.Perks)
        {
            int index = c.Perks.ToList().IndexOf(p);
            var classes = Enumerable.Range(0, c.Classes.Count).Where(k => Loadouts.ValidPerk(c, k, index)).Select(k => c.Classes[k].Name);
            var status = Perks.StatusOf(c, p);
            Console.WriteLine($"  {p.Name} [{p.UpgradeString ?? "-"}] {p.Kind} lvl {p.Level} ({string.Join(", ", classes)}): {status.Activity}{(status.Note.Length > 0 ? " - " + status.Note : "")}");
            // perks/finish: the values line the class creator shows under the locale text (PerkValues, from the same specs the simulation picks).
            foreach (var line in PerkValues.Text(c, p).Split('\n', StringSplitOptions.RemoveEmptyEntries)) Console.WriteLine("      values: " + line);
        }
        void Show<T>(string what, T spec, IReadOnlyList<UpgradeVariant<T>> variants) where T : class
        {
            foreach (var v in variants)
            {
                var a = Flatten(spec); var b = Flatten(v.Spec);
                var diff = b.Where(kv => !a.TryGetValue(kv.Key, out var x) || x != kv.Value).Select(kv => $"{kv.Key}: {a.GetValueOrDefault(kv.Key, "-")} -> {kv.Value}")
                    .Concat(a.Keys.Where(k => !b.ContainsKey(k)).Select(k => $"{k}: {a[k]} -> -")).ToList();
                Console.WriteLine($"{what} + {string.Join(" + ", v.Upgrades)}: {diff.Count} field(s)");
                foreach (var d in diff.Take(40)) Console.WriteLine("    " + d);
                if (diff.Count > 40) Console.WriteLine($"    ... {diff.Count - 40} more");
            }
        }
        foreach (var w in c.Weapons) Show(w.Name, w, w.Variants);
        foreach (var t in c.Thrown) Show(t.Name, t, t.Variants);
        foreach (var j in c.JumpPacks) Show(j.Name, j, j.Variants);
        foreach (var combo in c.Classes.SelectMany(k => k.MeleeChoices).DistinctBy(m => m.Wargear)) Show(combo.Wargear, combo, combo.Variants);
        // perks/inert-2: the combat stims' base values (their perk variants are listed above with the other thrown items).
        foreach (var t in c.Thrown.Where(t => t.Stim is not null))
            Console.WriteLine($"stims {t.Name}: {t.Count} carried, {t.Cooldown} s apart; effect {t.Stim!.UseRelease:F3} s after the press for {t.Stim.Lifetime} s (use {t.Stim.UseDuration:F3} s); " +
                $"health-only damage taken ranged x{t.Stim.ReceivedRanged}, melee x{t.Stim.ReceivedMelee}, explosive x{t.Stim.ReceivedExplosive}, world x{t.Stim.ReceivedWorld}; melee dealt x{t.Stim.MeleeDamage}; reaction immunity {t.Stim.ReactionImmune}");
        foreach (var u in c.PlayerUpgrades)
            Console.WriteLine($"player + {u.Upgrade}: received ranged x{u.ReceivedRanged}, melee x{u.ReceivedMelee}, explosive x{u.ReceivedExplosive}; health regen +{u.HealthRegenRate}/s, delay {u.HealthRegenDelay:+0.##;-0.##;0} s; shield regen delay {u.ShieldRegenDelay:+0.##;-0.##;0} s"
                + (u.Shield is { } s ? $"; shield {s.Max} (delay {s.RegenDelay}, rate {s.RegenRate})" : "")
                + string.Concat(u.DeathBlasts.Select(b => $"; death blast after {u.DeathBlastDelay} s: r {b.Radius}, {b.Damage.Damage} + {b.Damage.ShieldDamage} {b.Damage.Type}, {b.Reactions.Count} reaction(s)"))
                + string.Concat(u.ShieldBreakBlasts.Select(b => $"; armour-break blast: r {b.Radius}, {b.Damage.Damage} + {b.Damage.ShieldDamage} {b.Damage.Type}, {b.Reactions.Count} reaction(s)")));
        return 0;
    }

    /// <summary>A spec's public values as path → text (records and lists recursively; variant lists left out).</summary>
    static Dictionary<string, string> Flatten(object spec)
    {
        var map = new Dictionary<string, string>();
        void Walk(object? o, string path, int depth)
        {
            if (o is null) { map[path] = "null"; return; }
            var type = o.GetType();
            if (o is string s) { map[path] = s; return; }
            if (type.IsPrimitive || type.IsEnum || o is decimal) { map[path] = Convert.ToString(o, CultureInfo.InvariantCulture) ?? ""; return; }
            if (depth > 8) { map[path] = o.ToString() ?? ""; return; }
            if (o is IEnumerable list)
            {
                int i = 0;
                foreach (var item in list) Walk(item, $"{path}[{i++}]", depth + 1);
                if (i == 0) map[path] = "[]";
                return;
            }
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (p.GetIndexParameters().Length > 0 || p.Name is "Variants" or "EqualityContract" || p.PropertyType.IsGenericType && p.PropertyType.Name.StartsWith("IReadOnlyList") && p.PropertyType.GenericTypeArguments[0].Name.StartsWith("UpgradeVariant")) continue;
                object? value;
                try { value = p.GetValue(o); } catch { continue; }
                Walk(value, path.Length == 0 ? p.Name : path + "." + p.Name, depth + 1);
            }
        }
        Walk(spec, "", 0);
        return map;
    }
}

/// <summary>
/// <c>smtool bot-loadouts &lt;game-dir|auto&gt;</c> (2026-11-07; the Classic bot overhaul M0, 2026-12-01): every Classic PvP bot preset (<see cref="BotLoadouts.ClassicAll"/>) resolved against every
/// class of its role, in the Faithful and the Extended match config, by wargear name, with anything that does not match or is not legal and each perk's status in the simulation
/// (<see cref="Perks.StatusOf"/>: active, partial, inert). Also whether a preset's indices are the same on both sides' class of the role (a bot the server balances onto the other side carries
/// its indices over by position). Read-only. Exit 1 when an Extended preset has a problem (other than a perk the profile hides: the Extended bolter's two, b4 2026-12-05) or a named perk is inert.
/// </summary>
static class BotLoadoutCommands
{
    public static int List(string gameDir)
    {
        if (gameDir == "auto") gameDir = GameInstall.Locate();
        int bad = 0;
        foreach (var (label, extras) in new[] { ("faithful", ContentExtras.None), ("extended", ContentExtras.All) })
        {
            var c = GameplayTuning.LoadForMatch(gameDir, extras).Config;
            Console.WriteLine($"== {label}: {BotLoadouts.ClassicAll(c).Count} presets");
            for (int k = 0; k < c.Classes.Count; k++)
                foreach (var preset in BotLoadouts.Classic(c, c.Classes[k].Role))
                {
                    var pick = BotLoadouts.Resolve(c, k, preset);
                    // b4 (2026-12-05): a preset whose only problem is a perk the profile hides (the Extended bolter's Bolter Targeter and Kraken Bolts) is never drawn there, as intended: not a problem.
                    bool hiddenOnly = !pick.Legal && pick.Problems.All(p => p.StartsWith("perk '", StringComparison.Ordinal)
                        && c.Perks.Any(q => p.StartsWith($"perk '{q.Name}'", StringComparison.OrdinalIgnoreCase)));
                    if (!pick.Legal && !hiddenOnly && extras != ContentExtras.None) bad++;
                    string perks = string.Join(", ", new[] { preset.Perk1, preset.Perk2 }.Select(name =>
                    {
                        var perk = c.Perks.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                        if (perk is null) return $"{name} missing";
                        var status = Perks.StatusOf(c, perk);
                        if (status.Activity == PerkActivity.Inert && !(hiddenOnly && !Loadouts.PerkChoices(c, k).Any(i => c.Perks[i] == perk))) bad++;   // a hidden perk is inert by design
                        return $"{name} {status.Activity}{(status.Note.Length > 0 ? " (" + status.Note + ")" : "")}";
                    }));
                    string twin = "";
                    int other = BotLoadouts.ClassForRole(c, c.Classes[k].Role, c.Classes[k].Side == Team.Chaos ? Team.SpaceMarines : Team.Chaos);
                    if (pick.Legal && other >= 0 && other != k && BotLoadouts.Resolve(c, other, preset) is { Legal: true } o && o.Choice(-1) != pick.Choice(-1)) twin = $"; indices differ from class {other}'s";
                    Console.WriteLine($"class {k} {preset.NameFor(c.Classes[k].Side)}: {BotLoadouts.Describe(c, pick)}; perk status: {perks}{twin}{(hiddenOnly ? " (a perk this profile hides: never drawn here)" : "")}");
                }
        }
        Console.WriteLine(bad == 0 ? "all Extended presets legal (a preset naming a hidden perk is skipped), no inert perk" : $"{bad} problem(s)");
        return bad == 0 ? 0 : 1;
    }
}
