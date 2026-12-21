namespace SmSim;

/// <summary>
/// Added content (docs/added-content.md): a whole system, faction, mode or mechanic SM1 multiplayer did not have, removable in one piece.
/// The owner's rule (2026-10-28): the added content stays separable from the faithful reproduction at any time; the first meta milestone is
/// a 95 % or more faithful reproduction of SM1. A match runs one set of these flags (<see cref="SimConfig.Extras"/>, in the config hash), so a
/// server and a client with another set refuse each other. <see cref="None"/> is the faithful game.
/// </summary>
[Flags]
public enum ContentExtras : uint
{
    /// <summary>The faithful game: no added content.</summary>
    None = 0,
    /// <summary>The Ork Boy as a playable class (docs/ork-faction-design.md; the one sanctioned addition).</summary>
    Orks = 1,
    /// <summary>Gore: severing, exploding bodies and blood beyond the data (paused on branch <c>gore/g1-sim</c>; the flag is reserved).</summary>
    Gore = 2,
    /// <summary>
    /// Loyalist barks (the owner, 2026-10-29): loyalist Space Marines bark lines of the owner's own voice pack at charges, kills, melee and firing,
    /// and the T key shouts FOR THE EMPEROR for everyone to hear, at any time, without an animation (docs/added-content.md section 7).
    /// </summary>
    LoyalistBarks = 4,
    /// <summary>
    /// Musou (experimental; the owner, 2026-10-31: "This game mode should be labeled Musou"; 2026-11-01: this war is the mode, called Musou Mode): Musou Mode,
    /// played on the player's own PC. A mode, not an addition to the existing ones: not in <see cref="ContentExtrasInfo.All"/> (so <c>extended</c>
    /// and its config hash are unchanged), and <c>--content musou</c> only alone (never combined with another flag).
    /// </summary>
    Musou = 8,
    /// <summary>
    /// The autocannon in Classic PvP (the owner, 2026-11-11: "add the autocannon to classic pvp mode with everything the same except: no aoe blast radius / simply higher single shot
    /// damage to be the same as the stalker - with the original games headshot bonus value"): Musou's arsenal autocannon as a Devastator and Havoc heavy weapon in Annihilation and
    /// Seize Ground, with the Stalker Bolter's shot damage and head multipliers, no blast, its data's ammunition and its original sounds (<c>SmContent.Extras.Musou.Arsenal.Arsenal.WithClassicAutocannon</c>).
    /// In <see cref="ContentExtrasInfo.All"/>, so <c>extended</c> has it (and its config hash changed with it, 2026-11-11); <c>--content autocannon</c> alone; never with Musou.
    /// </summary>
    Autocannon = 16,
    /// <summary>
    /// Warfront (experimental; docs/added-content.md section 11): the persistent campaign built on Musou Mode's battle. Its profile <c>warfront</c> is
    /// <c>Musou | Warfront</c> (Warfront rides on Musou's whole simulation), not in <see cref="ContentExtrasInfo.All"/> and never combined with another flag.
    /// Its own version (<c>WarfrontRules.Version</c>, <c>Extras/Warfront</c>) is hashed only when this flag is set.
    /// </summary>
    Warfront = 32,
    /// <summary>
    /// Weather for Classic PvP hosting (weather W3; owner 2026-11-21): the Host panel's Weather choice, the server's <c>--weather</c>, and the developer tools' preview. Presentation only. Its own switch so a server can run faithful
    /// gameplay plus weather (<c>--content weather</c>); in <see cref="ContentExtrasInfo.All"/>, so <c>extended</c> has it. Its bit is NOT hashed and not part of the join check (owner 2026-11-21: weather never decides who can join). Never with Musou; Warfront has its own weather.
    /// </summary>
    Weather = 64,
    /// <summary>
    /// Executions (owner-approved brief 2026-11-25, docs/added-content.md section 13): the dedicated Execute action (<see cref="InputButtons.Execute"/>), the paired finisher and, in Warfront, its reward.
    /// In <see cref="ContentExtrasInfo.All"/> (Classic PvP Extended: a finisher after a lethal melee kill) and in <see cref="ContentProfiles.WarfrontProfile"/> (a tap on a regular Ork); never in
    /// Musou Mode's profile or the faithful game. Its version (<c>ExecutionRules.Version</c>, <c>Extras/Executions</c>) is hashed only when this flag is set; the extended and Warfront hashes moved with it.
    /// </summary>
    Executions = 128,
    /// <summary>
    /// First shot (owner-approved player feel batch 2026-11-29, item 1; docs/added-content.md section 14): a fresh legal trigger press fires on the tick that accepts it (no raise wait), the plasma
    /// pistol's press starts its charge at once, the pistols' swing cancel covers the plasma pistol and fires on the cancel tick, and a fresh press during a ground sprint ends the sprint and fires
    /// (<see cref="SimConfig.InstantFirstShot"/>, <c>Extras/FirstShot</c>). In <see cref="ContentExtrasInfo.All"/> (Classic PvP Extended) and <see cref="ContentProfiles.WarfrontProfile"/>; never in
    /// Musou Mode's profile or the faithful game. Its version (<c>FirstShot.Version</c>) is hashed only when this flag is set; the extended and Warfront hashes moved with it. Restore switch <c>--old-first-shot</c>. Its <c>--content</c> list name is <c>tap</c> (three letters, so the server's refusal of <c>extended</c> still fits its 200 characters).
    /// </summary>
    FirstShot = 256,
    /// <summary>
    /// Melee overhaul (owner-approved brief melee-1221 v1, M1; docs/added-content.md section 26): the whole melee action runs 1.5x as fast (the melee clock: wind-up, contact, recovery, combo windows)
    /// and every melee hit pushes its target through the reaction push (light, heavy, finisher, charge and the pound/stomp blasts at their own distances; <c>Extras/MeleeOverhaul</c>). In
    /// <see cref="ContentExtrasInfo.All"/> (Classic PvP Extended) and <see cref="ContentProfiles.WarfrontProfile"/>; never in Musou Mode's profile or the faithful game. Its version and tunables are hashed
    /// only when this flag is set; the extended and Warfront hashes moved with it (2026-12-21). Restore switch <c>--old-melee</c>. No <c>--content</c> list name (a new one would push the server's refusal of <c>extended</c> past its 200 characters, the laser sight's precedent): it runs only in the two profiles.
    /// </summary>
    MeleeOverhaul = 512,
}

/// <summary>The build-wide facts about <see cref="ContentExtras"/> (C# 14 static extension members: <c>ContentExtras.WireVersion</c>, <c>ContentExtras.Compiled</c>).</summary>
public static class ContentExtrasInfo
{
    extension(ContentExtras)
    {
        /// <summary>
        /// The version of everything the added content puts on the wire or in the simulation that the faithful game does not have. Hashed with
        /// the flags (<see cref="SimConfig.Hash"/>) when any flag is set; raise it for an extras-only change, so <c>Protocol.Version</c> stays the
        /// faithful wire's version.
        /// </summary>
        public static uint WireVersion => 2;   // 2: the extras envelope (message kind 16) and the action key (input bit 13), loyalist barks

        /// <summary>
        /// True when this build compiled the <c>Extras/</c> folders (the <c>SmExtras</c> build property, true by default; <c>-p:SmExtras=false</c>
        /// builds the faithful game alone and runs only the faithful profile).
        /// </summary>
        public static bool Compiled =>
#if SM_EXTRAS
            true;
#else
            false;
#endif

        /// <summary>
        /// True when this build compiled the <c>Extras/Warfront/</c> folders (the <c>SmWarfront</c> build property, true by default and only with
        /// <c>SmExtras</c>; <c>-p:SmWarfront=false</c> builds everything else and refuses <c>--content warfront</c>).
        /// </summary>
        public static bool WarfrontCompiled =>
#if SM_WARFRONT
            true;
#else
            false;
#endif

        /// <summary>
        /// The added content that reads <see cref="InputButtons.ExtraAction"/> (input bit 13): a server whose match runs none of it drops the bit
        /// from every input it receives.
        /// </summary>
        public static ContentExtras ActionKeyUsers => ContentExtras.LoyalistBarks | ContentExtras.Musou;   // Musou Mode: the FOR THE EMPEROR key alone (owner, 2026-11-02)

        /// <summary>
        /// The added content that reads the client-to-server extras commands (message kind 17, docs/added-content.md section 4): a server whose match runs none
        /// of it drops every command, and a client sends none.
        /// </summary>
        public static ContentExtras CommandUsers => ContentExtras.Musou;

        /// <summary>
        /// Whether a match with these <paramref name="extras"/> reads client-to-server extras commands: Musou Mode's flags (<see cref="CommandUsers"/>) and, since weather W3, any profile with the weather flag (Classic PvP's weather
        /// developer-tools command, tag 43, the only tag it reads: every other tag is dropped by <c>GameServer.ExtrasCommand</c> unless <see cref="CommandUsers"/> is set). The faithful game and a partial list read none.
        /// </summary>
        public static bool ReadsCommands(ContentExtras extras) => (extras & ContentExtras.CommandUsers) != 0 || extras.HasFlag(ContentExtras.Weather);

        /// <summary>
        /// Every added content of the <c>extended</c> profile. <see cref="ContentExtras.Musou"/> is a mode of its own and not in it (its profile is
        /// <c>musou</c> alone); <see cref="Known"/> has every flag.
        /// </summary>
        public static ContentExtras All => ContentExtras.Orks | ContentExtras.Gore | ContentExtras.LoyalistBarks | ContentExtras.Autocannon | ContentExtras.Weather | ContentExtras.Executions | ContentExtras.FirstShot | ContentExtras.MeleeOverhaul;   // melee overhaul M1 (2026-12-21; the extended hash moved with it); first shot (2026-11-30; the extended hash moved with it); executions X1 (2026-11-25; the extended hash moved with it); weather W3 (2026-11-21; the extended hash moved with it); the Classic autocannon since 2026-11-11 (the extended hash moved with it)

        /// <summary>Every flag this source tree knows: <see cref="All"/> and <see cref="ContentExtras.Musou"/>.</summary>
        public static ContentExtras Known => ContentExtras.All | ContentExtras.Musou;
    }
}

/// <summary>
/// The named content profiles of <c>--content</c> on the server and the client: <c>faithful</c> (no added content), <c>extended</c> (every
/// added content this build compiled), or a comma-separated list of flags (<c>orks,gore</c>).
/// </summary>
public static class ContentProfiles
{
    public const string Faithful = "faithful";
    public const string Extended = "extended";
    /// <summary>Musou Mode's profile (<see cref="ContentExtras.Musou"/> alone).</summary>
    public const string Musou = "musou";
    /// <summary>Warfront's profile (<see cref="ContentExtras.Musou"/> | <see cref="ContentExtras.Warfront"/>, never combined with another flag).</summary>
    public const string Warfront = "warfront";

    /// <summary>Musou Mode's family of servers: the Musou profile and the Warfront profile (which rides on Musou's whole simulation). Clients and the host panel recognise a Musou-style server by this, not by one name.</summary>
    public static bool IsMusouFamily(string? profile) => profile is Musou or Warfront;

    /// <summary>The flags of <see cref="Warfront"/>: Musou's simulation, the campaign and, since executions X1 (2026-11-25; the Warfront hash moved with it), <see cref="ContentExtras.Executions"/>.</summary>
    public static ContentExtras WarfrontProfile => ContentExtras.Musou | ContentExtras.Warfront | ContentExtras.Executions | ContentExtras.FirstShot | ContentExtras.MeleeOverhaul;   // melee overhaul M1 (2026-12-21; the Warfront hash moved with it); first shot (2026-11-30; the Warfront hash moved with it)

    /// <summary>
    /// The profile a server or client runs without <c>--content</c> (the owner's default, 2026-10-28: he plays the Ork and gore). A one-line change
    /// for tester or release builds that ship the faithful game. A build without extras always runs <see cref="Faithful"/>.
    /// </summary>
    public const string DefaultName = Extended;

    /// <summary>
    /// Whether a match of <paramref name="extras"/> is Classic PvP's (Annihilation, Seize Ground): neither Musou Mode nor Warfront (whose profile carries <see cref="ContentExtras.Musou"/> too). The one
    /// shared test (batch 8, fidelity close-out review polish) behind <see cref="World.ClassicPvp"/>, the PvP table's reward lines and the pickup icons.
    /// </summary>
    public static bool ClassicPvp(ContentExtras extras) => !extras.HasFlag(ContentExtras.Musou);

    /// <summary>The flags of <see cref="DefaultName"/> in this build (<see cref="ContentExtras.None"/> in a build without extras).</summary>
    public static ContentExtras Default => ContentExtras.Compiled && TryParse(DefaultName, out var extras, out _) ? extras : ContentExtras.None;

    /// <summary>The flag names of a list (lower case, as <c>--content</c> takes them).</summary>
    static readonly (string Name, ContentExtras Flag)[] Flags =
        [("orks", ContentExtras.Orks), ("gore", ContentExtras.Gore), ("loyalist-barks", ContentExtras.LoyalistBarks), ("autocannon", ContentExtras.Autocannon), ("weather", ContentExtras.Weather), ("executions", ContentExtras.Executions), ("tap", ContentExtras.FirstShot), (Musou, ContentExtras.Musou)];

    /// <summary>
    /// Parses a <c>--content</c> value: <c>faithful</c>, <c>extended</c>, <c>musou</c> or flags such as <c>orks,gore</c> (case and spaces ignored). False
    /// with a one-line <paramref name="error"/> for an empty or unknown name, for <c>musou</c> with any other flag (a mode of its own), and for any added
    /// content in a build without extras.
    /// </summary>
    public static bool TryParse(string? text, out ContentExtras extras, out string error)
    {
        extras = ContentExtras.None;
        error = "";
        string value = (text ?? "").Trim().ToLowerInvariant();
        if (value == Faithful) return true;
        if (value == Extended) extras = ContentExtras.All;
        else if (value.Split(',', StringSplitOptions.TrimEntries).Contains(Warfront))
        {
            if (value != Warfront)
            {
                error = $"--content '{text}': {Warfront} is a mode of its own and takes no other added content; use --content {Warfront}";
                return false;
            }
            extras = WarfrontProfile;
            if (!ContentExtras.Compiled || !ContentExtras.WarfrontCompiled)
            {
                extras = ContentExtras.None;
                error = $"--content '{text}': this build has no Warfront (built with -p:SmExtras=false or -p:SmWarfront=false); only --content {Faithful} runs";
                return false;
            }
            return true;
        }
        else
        {
            var parts = value.Split(',', StringSplitOptions.TrimEntries);
            if (value.Length == 0 || parts.Any(p => p.Length == 0))
            {
                error = $"--content '{text}': expected {Expected}";
                return false;
            }
            foreach (string part in parts)
            {
                int i = Array.FindIndex(Flags, f => f.Name == part);
                if (i < 0)
                {
                    extras = ContentExtras.None;
                    error = $"--content '{text}': unknown added content '{part}'; expected {Expected}";
                    return false;
                }
                extras |= Flags[i].Flag;
            }
            if (extras.HasFlag(ContentExtras.Musou) && extras != ContentExtras.Musou)
            {
                extras = ContentExtras.None;
                error = $"--content '{text}': {Musou} is a mode of its own and takes no other added content; use --content {Musou}";
                return false;
            }
        }
        if (extras != ContentExtras.None && !ContentExtras.Compiled)
        {
            error = $"--content '{text}': this build has no added content (built with -p:SmExtras=false); only --content {Faithful} runs";
            extras = ContentExtras.None;
            return false;
        }
        return true;
    }

    /// <summary>What <c>--content</c> takes, for messages.</summary>
    public static string Expected => $"{Faithful}, {Extended}, {Musou}, {Warfront} or a list of {string.Join(", ", Flags.Where(f => f.Flag != ContentExtras.Musou).Select(f => f.Name))} (such as orks,gore)";

    /// <summary>The profile's name for messages and logs: <c>faithful</c>, <c>extended</c> (every flag of <c>All</c>), <c>musou</c> or the flag list (<c>orks</c>).</summary>
    public static string Name(ContentExtras extras)
    {
        if (extras == ContentExtras.None) return Faithful;
        if (extras == ContentExtras.All) return Extended;
        if (extras == WarfrontProfile) return Warfront;
        var names = Flags.Where(f => extras.HasFlag(f.Flag)).Select(f => f.Name).ToList();
        if (extras.HasFlag(ContentExtras.Warfront)) names.Add(Warfront);   // not exactly the profile (a stray flag set): still named, so a refusal is not misleading
        uint unknown = (uint)(extras & ~(ContentExtras.Known | ContentExtras.Warfront));
        if (unknown != 0) names.Add($"0x{unknown:X}");
        return string.Join(",", names);
    }

    /// <summary>
    /// The profile and extras wire version for a log line or refusal: "faithful", "extended (orks,gore,loyalist-barks,autocannon,executions; extras wire 2)" (extended names its flags, not the weather one:
    /// weather is not part of the join check), or a list as its name alone, "orks,gore (extras wire 2)" (2026-11-11: no longer repeated, so the server's refusal of any profile fits its 200 characters).
    /// </summary>
    public static string Describe(ContentExtras extras) =>
        extras == ContentExtras.None ? Faithful
        : extras == ContentExtras.All ? $"{Name(extras)} ({string.Join(",", Flags.Where(f => extras.HasFlag(f.Flag) && f.Flag != ContentExtras.Weather).Select(f => f.Name))}; extras wire {ContentExtras.WireVersion})"
        : $"{Name(extras)} (extras wire {ContentExtras.WireVersion})";
}

public sealed partial record SimConfig
{
    /// <summary>
    /// The added content this match runs (<see cref="ContentExtras"/>; <see cref="ContentExtras.None"/>, the default, is the faithful game). Hashed
    /// only when not None, so a faithful config hashes byte for byte as before the switch existed.
    /// </summary>
    public ContentExtras Extras { get; init; }

    /// <summary>
    /// The Extended bolter's restore switch (b4, owner 2026-12-05; <c>--old-bolter-perks</c> on the server and every client, given to <c>GameplayTuning.LoadForMatch</c>): read where the match
    /// tuning loads, it keeps the data's standard bolters and bolter perks in the Extended profile. Not hashed itself: its whole effect is the weapons it leaves as the data made them (in the
    /// hash), so a config with it hashes as the Extended config did before the change. Setting it after the load changes nothing.
    /// </summary>
    public bool OldBolterPerks { get; init; }

    /// <summary>
    /// Hook for added content (docs/added-content.md): writes the extras' own config into the hash after the flags and
    /// <see cref="ContentExtras.WireVersion"/>; called only when <see cref="Extras"/> is not None. Implemented in an <c>Extras/</c> folder.
    /// </summary>
    partial void ExtrasHash(BinaryWriter w);

    /// <summary>
    /// sim/air-jumps (owner, 2026-11-06: "only in musou mode should the assault marine/raptor have extra/infinite jumps. in classic pvp mode the assault marine/raptor
    /// class should not be able to jump full height during an existing jump. they should only be able to hop with space bar + WASD"): whether a jump-pack class with a dash
    /// may start a full jump while airborne (a Space hold while falling, after a jump's apex, after an air hop or in a charge held in the air: feel/melee-cancels, protocol 54).
    /// False in Classic PvP (and every non-Musou match): in the air only the hop (the dash, sim/movement-fixes C) starts. Set by added content through
    /// <see cref="ExtrasAirJumps"/> (Musou Mode: true). Not hashed itself: Musou's own hash block covers it, and a Classic match never sets it.
    /// </summary>
    public bool JumpPackAirJumps
    {
        get
        {
            bool allowed = false;
            ExtrasAirJumps(ref allowed);   // EXTRAS-HOOK
            return allowed;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="allowed"/> when an extra lets the jump-pack classes jump again in the air (<see cref="JumpPackAirJumps"/>).</summary>
    partial void ExtrasAirJumps(ref bool allowed);

    /// <summary>
    /// Whether the Aim key puts class <paramref name="classIndex"/> in aim mode (zoom) although he holds no weapon (owner, 2026-11-12: "Add a zoom to the librarian - he should have the same zoom as the other classes").
    /// Always false in Classic PvP (every class there has a weapon): aim mode needs a ranged weapon in hand, as ever. Set by added content through <see cref="ExtrasAimWithoutWeapon"/>.
    /// </summary>
    public bool AimsWithoutWeapon(int classIndex)
    {
        bool aims = false;
        ExtrasAimWithoutWeapon(classIndex, ref aims);   // EXTRAS-HOOK
        return aims;
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="aims"/> when a weaponless class zooms with the Aim key (<see cref="AimsWithoutWeapon"/>).</summary>
    partial void ExtrasAimWithoutWeapon(int classIndex, ref bool aims);

    /// <summary>
    /// musou/no-spread (owner, 2026-11-06: "in musou mode only completely remove bullet spread"): every shot goes exactly along its aim (no scatter, no bloom, no melee flinch scatter) and the
    /// reticle stays closed. False in Classic PvP (and every non-Musou match). Set by added content through <see cref="ExtrasNoBulletSpread"/>; not hashed itself (Musou's block covers it).
    /// </summary>
    public bool NoBulletSpread
    {
        get
        {
            bool off = false;
            ExtrasNoBulletSpread(ref off);   // EXTRAS-HOOK
            return off;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="off"/> when an extra removes the bullet spread (<see cref="NoBulletSpread"/>).</summary>
    partial void ExtrasNoBulletSpread(ref bool off);

    /// <summary>
    /// musou/melee-spam (owner, 2026-11-12: "In Musou mode only, a player should be able to spam melee attacks with no cooldown or delay"): light melee attacks have no cooldown, wait or combo window (a press
    /// before the swing's hit queues the next swing for the hit's tick, a press after it swings at once). False in Classic PvP. Set by added content through <see cref="ExtrasMeleeSpam"/>; Musou's block covers it.
    /// </summary>
    public bool MeleeSpam
    {
        get
        {
            bool on = false;
            ExtrasMeleeSpam(ref on);   // EXTRAS-HOOK
            return on;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="on"/> when an extra lets light melee attacks be spammed (<see cref="MeleeSpam"/>).</summary>
    partial void ExtrasMeleeSpam(ref bool on);

    /// <summary>
    /// First shot (player feel batch 2026-11-29, item 1; <see cref="ContentExtras.FirstShot"/>): a fresh legal trigger press fires on the tick that accepts it (no raise wait), the pistols' swing cancel
    /// covers the plasma pistol and fires on its tick, and a fresh press that really fires ends a ground sprint (<see cref="SmSim.FirstShot"/>). False in the faithful game, Musou Mode and with the restore
    /// switch <see cref="OldFirstShot"/>. Set by added content through <see cref="ExtrasInstantFirstShot"/>; not hashed itself (the first-shot block covers it).
    /// </summary>
    public bool InstantFirstShot
    {
        get
        {
            bool on = false;
            ExtrasInstantFirstShot(ref on);   // EXTRAS-HOOK
            return on;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="on"/> when an extra fires the first shot on the accepting tick (<see cref="InstantFirstShot"/>).</summary>
    partial void ExtrasInstantFirstShot(ref bool on);

    /// <summary>
    /// Vent anywhere (plasma-vent-1206, owner 2026-12-05; <see cref="SmSim.Vent"/>): a plasma vent starts and runs on through every move (evade, roll, hop, jump-pack phases, the charge and the
    /// ledge charge), Fire does not end it (no shot until it ends), a held trigger blocks its start, and only <see cref="Vent.AnywhereStops"/> stop it; the client shows no vent pose. True in Classic PvP
    /// Extended and Warfront; false in the faithful game, Musou Mode alone and with the restore switch <see cref="OldVent"/>. Set by added content through <see cref="ExtrasVentAnywhere"/>; hashed in
    /// the first-shot block (<c>SimConfig.Extras.cs</c>) when on.
    /// </summary>
    public bool VentAnywhere
    {
        get
        {
            bool on = false;
            ExtrasVentAnywhere(ref on);   // EXTRAS-HOOK
            return on;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="on"/> when an extra lets the plasma vent run through every move (<see cref="VentAnywhere"/>).</summary>
    partial void ExtrasVentAnywhere(ref bool on);

    /// <summary>
    /// sim/sprint-melee-charge (owner 2026-11-15, decided for Musou the same day): true when added content keeps a light press while sprinting a swing (Musou Mode's input), so the sprint charge
    /// (<see cref="SprintMeleeCharge"/>) is Classic PvP only. False in Classic PvP. Set through <see cref="ExtrasSprintMeleeKept"/>.
    /// </summary>
    public bool SprintMeleeKept
    {
        get
        {
            bool on = false;
            ExtrasSprintMeleeKept(ref on);   // EXTRAS-HOOK
            return on;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="on"/> when an extra keeps the light press while sprinting a swing (<see cref="SprintMeleeKept"/>).</summary>
    partial void ExtrasSprintMeleeKept(ref bool on);

    /// <summary>
    /// night batch 2026-11-06 (owner: "in classic pvp mode return the maximum jump pack fuel capacity to exactly the same as the original game"): whether the jump pack
    /// holds the owner's capacity (<c>JumpPackTuning.OwnerCapacity</c>, 300) instead of the data's <c>max_power</c> (100, <see cref="JumpPackSpec.DataMaxPower"/>). False in Classic PvP
    /// (and every non-Musou match); set by added content through <see cref="ExtrasJumpPackOwnerCapacity"/> (Musou Mode: true, as before). Not hashed itself (Musou's block covers it).
    /// </summary>
    public bool JumpPackOwnerCapacity
    {
        get
        {
            bool owner = false;
            ExtrasJumpPackOwnerCapacity(ref owner);   // EXTRAS-HOOK
            return owner;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="owner"/> when an extra keeps the owner's jump-pack capacity (<see cref="JumpPackOwnerCapacity"/>).</summary>
    partial void ExtrasJumpPackOwnerCapacity(ref bool owner);

    /// <summary>
    /// sim/descent-recharge (protocol 62; the owner 2026-11-06: "ensure that a assault marine/raptor in classic pvp can jump twice before regenerating fuel. he should be able to jump a 3rd
    /// time shortly after ... make it match the game data of the original game"): the jump pack also recharges in a jump's hang and fall (after the apex, the pack no longer lifting), at the
    /// data's <c>recharge_rate</c>. With the data's <c>max_power</c> 100 and costs (35 a short jump, 55 a full one) two full jumps fit back to back and a third short one follows about 1.8 s
    /// after the second landing. When the original recharges is not in the data (an interpretation; spec "Fuel: recharge in the descent"). Classic PvP only: true wherever the pack holds
    /// the data's capacity (<see cref="JumpPackOwnerCapacity"/> false); Musou Mode keeps its ground-only recharge. Not hashed itself (follows the hashed content flags).
    /// </summary>
    public bool JumpPackDescentRecharge => !JumpPackOwnerCapacity;

    /// <summary>
    /// executions X1 (owner-approved brief 2026-11-25): whether armour above the body's <c>ShieldMax</c> (an execution's overshield, Warfront only) is kept by the regeneration step instead of being
    /// clamped back to the maximum: it never decays and only damage takes it. False in Musou Mode and faithful Classic PvP; true in Classic Extended for the added overshield item (stims-1213 T5). Set by added content through
    /// <see cref="ExtrasKeepsOvershield"/>; not hashed itself (the executions block covers it).
    /// </summary>
    public bool KeepsOvershield
    {
        get
        {
            bool keeps = false;
            ExtrasKeepsOvershield(ref keeps);   // EXTRAS-HOOK
            return keeps;
        }
    }

    /// <summary>Hook for added content (docs/added-content.md): sets <paramref name="keeps"/> when an extra keeps armour above its maximum (<see cref="KeepsOvershield"/>).</summary>
    partial void ExtrasKeepsOvershield(ref bool keeps);
}
