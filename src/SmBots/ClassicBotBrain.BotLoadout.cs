using System;
using System.Collections.Generic;
using System.Linq;
using SmNet;
using SmSim;

namespace SmBots;

/// <summary>
/// The owner's fixed Classic PvP bot loadouts (2026-11-07 and 2026-12-01; **ours**, test bots; <see cref="BotLoadouts"/>). Decided when the Challenge names the map
/// (<see cref="ClientOptions.ReviseOnMap"/>): only on a Classic PvP map (<c>mp_*</c>), so a Musou Mode or Warfront bot joins exactly as before. Explicit loadout flags win: with
/// <c>--primary</c>, <c>--pistol</c>, <c>--melee</c>, <c>--equipment</c>, <c>--bot-loadout</c>, <c>--perks</c>, <c>--second</c> or <c>--profile</c> no preset is used.
/// <list type="bullet">
/// <item>A bot without <c>--class</c> draws a role evenly (tactical, assault, heavy), takes that role's class for its requested side (none: the Space Marines'; the server may balance it onto the
/// other side's class of the role), then a preset.</item>
/// <item>The draw is over the presets that resolve legally for the class and the match's content only (<see cref="BotLoadouts.LegalFor"/>): Faithful never draws the autocannon's Outrider.</item>
/// <item>Keep rule (<see cref="BotLoadoutMemory"/>): the bot keeps its preset across matches and rotations until it has died three times in a row without a kill; then it draws another (never the
/// current one), sends it as a Setup (the loadout path <c>--bot-change-loadout</c> uses: applied at the next respawn) and reports the new key, so the server renames it at that respawn.</item>
/// <item>Skill step (<see cref="BotSkillSteps"/>): a kill, a point capture or a point defend one step up, any death back to 1 (<see cref="SkillStep"/>; reported to the server for the scoreboard pip).</item>
/// <item>Look (<see cref="BotLooks"/>, decision 2026-12-02-bot-chapters-armour): with each preset a chapter or warband and one whole armour set per side, carried in the Hello at the join and in
/// the keep rule's Setup (the existing appearance path: the server's appearance rules check it and it applies at the respawn, with the rename). At skill step 5 a Space Marine bot wears
/// Legion of the Damned <see cref="BotLooks.LegionChance"/> of the time: a Setup with that look, applied at once through the bot status's look-now flag (<see cref="LookNow"/>), and its next
/// death sends the loadout's own look back (applied at the respawn).</item>
/// </list>
/// <c>--bot-preset none</c> turns presets off; <c>--bot-preset &lt;name&gt;</c> (sniper, breacher, ...; the old a, b and c still work for the original eight) forces that preset of the class's role and
/// turns the keep rule off (tests, screenshots).
/// </summary>
public sealed partial class ClassicBotBrain
{
    string? BotPresetArg => CmdArg("bot-preset");

    /// <summary>The preset this bot plays (null: none), for its log.</summary>
    BotLoadoutPick? _botPreset;

    Random? _presetRandom;

    BotLoadoutMemory? _loadoutMemory;
    /// <summary>The keep rule's and the skill step's state (<see cref="ClassicBotOptions.LoadoutMemory"/>, else the brain's own).</summary>
    public BotLoadoutMemory LoadoutMemory => _loadoutMemory ??= _options.LoadoutMemory ?? new BotLoadoutMemory();

    /// <summary>
    /// The preset draw: <see cref="Random.Shared"/> as the client always drew it (one draw per decision from the process's shared generator), or a generator seeded with
    /// <see cref="ClassicBotOptions.PresetSeed"/> (the same picks for the same seed).
    /// </summary>
    int PresetDraw() => _options.PresetSeed is { } seed ? (_presetRandom ??= new Random(seed)).Next() : Random.Shared.Next();

    /// <summary>The preset this bot plays (null: none, or not yet decided).</summary>
    public BotLoadoutPick? Preset => _botPreset;

    /// <summary>Whether the bot plays a Classic PvP map (<c>mp_*</c>): the skill step and the bot status apply only there.</summary>
    bool OnClassicMap => _world.MapName.StartsWith("mp_", StringComparison.OrdinalIgnoreCase);

    /// <summary>The bot's skill step, 1..5 (<see cref="BotSkillSteps"/>): the memory's on a Classic PvP map, else 1 (no effect).</summary>
    public int SkillStep => OnClassicMap && !NoSkill ? BotSkillSteps.Clamp(LoadoutMemory.Step) : BotSkillSteps.Min;

    /// <summary>
    /// Fable review M2: <c>--bot-no-skill</c> (or <see cref="ClassicBotOptions.NoSkill"/>) keeps the bot at step 1, the pre-M0 aim and reactions (no error scale, no reaction shift, no Legion
    /// of the Damned), for measurement bots (<c>--bot-accuracy</c>) and comparisons. Loadouts, names and the keep rule are unchanged.
    /// </summary>
    bool NoSkill => _options.NoSkill || CmdFlag("bot-no-skill");

    /// <summary>The "bot skill:" log lines' note under <see cref="NoSkill"/>: the memory still counts, but the step reported and used is 1.</summary>
    string NoSkillNote => NoSkill ? " (--bot-no-skill: reported and used as step 1)" : "";

    /// <summary>What the bot reports to the server (protocol 96, <see cref="BotStatus"/>): its preset key ("" none) and skill step (0 off a Classic PvP map).</summary>
    public (string Key, int Step) Status => OnClassicMap ? (_botPreset?.Preset.Key ?? "", SkillStep) : ("", 0);

    /// <summary>The reason of the newest loadout decision (the client's "bot loadout:" log line): join, kept, keep rule, --bot-preset.</summary>
    public string LoadoutReason { get; private set; } = "";

    /// <summary>Bumped on every loadout decision, so the client logs each once.</summary>
    public int LoadoutDecisions { get; private set; }

    bool _presetForced;

    Random? _lookRandom;
    Random LookRandom => _lookRandom ??= new Random(_options.PresetSeed is { } seed ? seed * 31 + 7 : Random.Shared.Next());

    /// <summary>The bot status's look-now flag (protocol 96): set while the bot wears Legion of the Damned, so the server shows the pending look at once rather than at the respawn.</summary>
    public bool LookNow => OnClassicMap && LoadoutMemory.Legion;

    /// <summary>A drawn look as a code (<see cref="ClassicBotOptions.LookCode"/>); the default look without one.</summary>
    AppearanceCode CodeOf(Team side, BotLookPick? pick) => pick is { } p && _options.LookCode?.Invoke(side, p) is { } code ? code : AppearanceCode.Default;

    /// <summary>Draws the look of <paramref name="preset"/> for both sides into the memory (each side's own table; the server keeps the one of the side it puts the bot on).</summary>
    void DrawLooks(BotPreset preset)
    {
        var memory = LoadoutMemory;
        memory.MarineLook = BotLooks.Draw(preset, Team.SpaceMarines, LookRandom);
        memory.ChaosLook = BotLooks.Draw(preset, Team.Chaos, LookRandom);
    }

    /// <summary>The look codes of the memory's looks (Legion of the Damned on the Space Marine side while it is worn).</summary>
    (AppearanceCode Marine, AppearanceCode Chaos) LookCodes()
    {
        var memory = LoadoutMemory;
        return (CodeOf(Team.SpaceMarines, memory.Legion ? BotLookPick.Legion : memory.MarineLook), CodeOf(Team.Chaos, memory.ChaosLook));
    }

    /// <summary>The look for the logs: chapter and set per side.</summary>
    public string LookText => $"marines {Text(LoadoutMemory.Legion ? BotLookPick.Legion : LoadoutMemory.MarineLook)}, chaos {Text(LoadoutMemory.ChaosLook)}";

    static string Text(BotLookPick? p) => p is { } x ? (x.Chapter.Length > 0 ? x.Chapter + " " : "") + x.Set : "default";

    /// <summary><see cref="ClientOptions.ReviseOnMap"/>: on a Classic PvP map, the options with a class (drawn when none was asked) and a preset of its role.</summary>
    public ClientOptions BotPresetOnMap(string map, ClientOptions options)
    {
        if (_config is null || !map.StartsWith("mp_", StringComparison.OrdinalIgnoreCase)) return options;
        int playerClass = options.RequestedClass;
        string classWhy = "--class";
        if (options.RequestedClass == Protocol.ServerDefaultClass)
        {
            // Fable review M1: a kept preset (the keep rule, carried over rotations) keeps its role; only a bot with none draws one.
            bool keptRole = LoadoutMemory.Key is { } keptKey && BotLoadouts.FindAny(_config, keptKey) is { } keptPreset && BotLoadouts.Roles.Contains(keptPreset.Role);
            string role = keptRole ? BotLoadouts.FindAny(_config, LoadoutMemory.Key!)!.Role : BotLoadouts.Roles[BotLoadouts.PickIndex(PresetDraw(), BotLoadouts.Roles.Count)];
            playerClass = BotLoadouts.ClassForRole(_config, role, options.RequestedSide);
            if (playerClass < 0) { GD.Print($"bot preset: no --class and no class of role '{role}'; the server's default loadout is used"); return options; }
            options = options with { RequestedClass = (byte)playerClass };
            classWhy = keptRole ? $"no --class: role {role} of the kept preset" : $"no --class: role {role} drawn";
        }
        if (Loadouts.ClassOf(_config, playerClass) is not { } loadout) return options;
        var legal = BotLoadouts.LegalFor(_config, playerClass);
        if (legal.Count == 0) { GD.Print($"bot preset: none legal for role '{loadout.Role}' ({loadout.Name}); the class default is used"); return options; }
        BotLoadoutPick? pick = null;
        string why;
        if (BotPresetArg is { Length: > 0 } key)
        {
            var forced = BotLoadouts.Find(_config, playerClass, key);
            pick = forced is null ? null : legal.FirstOrDefault(p => ReferenceEquals(p.Preset, forced));
            if (pick is null) GD.PrintErr($"--bot-preset {key}: not a legal preset of {loadout.Name} here ({string.Join(", ", legal.Select(p => p.Preset.Key))}); drawn instead");
            _presetForced = pick is not null;
        }
        var memory = LoadoutMemory;
        if (pick is not null) why = "--bot-preset";
        else if (memory.Key is { } kept && legal.FirstOrDefault(p => string.Equals(p.Preset.Key, kept, StringComparison.OrdinalIgnoreCase)) is { } keptPick) { pick = keptPick; why = "kept (keep rule)"; }
        else { pick = BotLoadouts.PickFrom(legal, PresetDraw())!; why = memory.Key is null ? "join" : $"drawn (kept {memory.Key} is not legal for {loadout.Name})"; }
        bool newPreset = !string.Equals(memory.Key, pick.Preset.Key, StringComparison.OrdinalIgnoreCase) || memory.MarineLook is null;
        _botPreset = pick;
        memory.Key = pick.Preset.Key;
        memory.Legion = false;   // a new join wears the loadout's own look
        if (newPreset) DrawLooks(pick.Preset);   // the look changes only with the loadout (kept across matches and rotations)
        var (marineLook, chaosLook) = LookCodes();
        NoteDecision(why);
        GD.Print($"bot preset ({why}; {classWhy}): {BotLoadouts.Describe(_config, pick)}; look {LookText}");
        static byte B(int i) => i < 0 ? Protocol.DefaultChoice : (byte)i;
        return options with
        {
            SpaceMarineAppearance = marineLook, ChaosAppearance = chaosLook,
            RequestedPrimary = B(pick.Primary), RequestedSecond = B(pick.Second), RequestedPistol = B(pick.Pistol), RequestedMelee = B(pick.Melee),
            RequestedEquipment = B(pick.Equipment), RequestedPerk1 = B(pick.Perk1), RequestedPerk2 = B(pick.Perk2),
        };
    }

    void NoteDecision(string why) { LoadoutReason = why; LoadoutDecisions++; }

    Random? _perkRandom;

    /// <summary>
    /// Batch 4 round 3 (owner card 2026-12-05; <see cref="BotLoadouts.RandomPerk1"/>): on a Classic PvP map a bot whose perk 1 is still the class default (no preset perk, no <c>--perks</c> or
    /// profile: the caller checks those) asks for a random perk 1 of its class instead. Round 4: <c>--bot-default-perk</c> keeps the class default (the behaviour before: fixed-loadout probes);
    /// the draw is seeded by <see cref="ClassicBotOptions.PresetSeed"/>, else <c>--bot-perk-seed &lt;n&gt;</c> (the same pick for the same seed and class), else <see cref="Random.Shared"/>. A bot
    /// with no class asked draws from class 0's list, the server's default class without <c>--default-class</c> (the Tactical; a choice another class does not have is dropped by the server's
    /// check, which then keeps that class's default). Unchanged off a Classic PvP map (Musou Mode and Warfront bots join as before).
    /// </summary>
    public ClientOptions WithRandomPerk1(string map, ClientOptions options)
    {
        if (_config is null || !map.StartsWith("mp_", StringComparison.OrdinalIgnoreCase) || options.RequestedPerk1 != Protocol.DefaultChoice) return options;
        if (CmdFlag("bot-default-perk")) { GD.Print("bot perk: --bot-default-perk: the class default perk 1 is kept"); return options; }
        int playerClass = options.RequestedClass == Protocol.ServerDefaultClass ? 0 : options.RequestedClass;
        int? seed = _options.PresetSeed ?? (int.TryParse(CmdArg("bot-perk-seed"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int s) ? s : null);
        int draw = seed is { } sd ? (_perkRandom ??= new Random(sd * 17 + 3)).Next() : Random.Shared.Next();
        int except = options.RequestedPerk2 == Protocol.DefaultChoice ? -1 : options.RequestedPerk2;
        int k = BotLoadouts.RandomPerk1(_config, playerClass, draw, except);
        if (k < 0) return options;
        GD.Print($"bot perk: random perk 1 '{_config.Perks[Loadouts.PerkChoices(_config, playerClass)[k]].Name}' (choice {k} of class {playerClass}{(options.RequestedClass == Protocol.ServerDefaultClass ? ", the server's default class" : "")}; " +
                 $"{(seed is { } x ? $"seed {x}" : "unseeded")}; not the class default)");
        return options with { RequestedPerk1 = (byte)k };
    }

    /// <summary>The bot's own kills, from its hit reports (<c>HitReport.Kills</c>): each sets the keep count back and moves the skill step up.</summary>
    public void NoteOwnKills(int kills)
    {
        if (!OnClassicMap) return;
        if (_wasAlive == false) { GD.Print($"bot skill: {kills} kill(s) credited after the bot's death ignored"); return; }   // Fable review L7: a late credit never undoes the death it follows
        for (int i = 0; i < kills; i++) LoadoutMemory.NoteKill();
    }

    bool? _wasAlive;
    bool _classChecked;

    /// <summary>
    /// Per frame (the client's live brain only): the death that may change the preset by the keep rule, a class the server moved to the other side (the preset re-resolved for it), and the
    /// point captures and defends that move the skill step. Returns a loadout to send (a Setup, applied at the next respawn), or null.
    /// </summary>
    public BotLoadoutSend? LoadoutFrame(PlayerState me)
    {
        if (_config is null || !OnClassicMap) return null;
        var memory = LoadoutMemory;
        LoadoutChoice? send = null;
        bool died = _wasAlive == true && !me.Alive;
        _wasAlive = me.Alive;
        if (me.Alive && !_classChecked && _botPreset is { } joined)
        {
            _classChecked = true;
            // The server balanced the bot onto the other side's class of the role: the choice indices carried over by position; make sure the preset's own items are asked for.
            if (me.Class != joined.PlayerClass && BotLoadouts.Resolve(_config, me.Class, joined.Preset) is { Legal: true } moved)
            {
                _botPreset = moved;
                if (moved.Choice(-1) != joined.Choice(-1)) { send = moved.Choice(-1); GD.Print($"bot preset: the server moved the bot to class {me.Class}; {joined.Preset.Key} re-sent for it (next respawn)"); }
            }
        }
        bool wasLegion = died && memory.Legion;
        if (died) memory.Legion = false;   // the next death reverts Legion of the Damned, with the loadout's own look
        if (died && memory.NoteDeath() && _botPreset is { } current && !_presetForced)
        {
            var next = BotLoadouts.Pick(_config, me.Class, _presetRandom ??= new Random(_options.PresetSeed ?? Random.Shared.Next()), except: current.Preset.Key);
            if (next is not null)
            {
                memory.Changed(next.Preset.Key);
                _botPreset = next;
                DrawLooks(next.Preset);
                send = next.Choice(-1);
                NoteDecision($"keep rule: {BotLoadoutMemory.KeepDeaths} deaths without a kill, {current.Preset.Key} -> {next.Preset.Key} at the next respawn");
                GD.Print($"bot preset ({LoadoutReason}): {BotLoadouts.Describe(_config, next)}");
            }
        }
        if (wasLegion && send is null && _botPreset is { } kept) { send = kept.Choice(-1); GD.Print("bot look: Legion of the Damned ends with the death; the loadout's own look at the respawn"); }
        NotePoints(me, memory);
        // Skill step 5, a Space Marine: Legion of the Damned (rolled once each time the bot reaches step 5), shown at once (the look-now flag).
        if (SkillStep < BotSkillSteps.Max) _legionRolled = false;
        else if (me.Alive && !_legionRolled && send is null && _botPreset is { } wearing)
        {
            _legionRolled = true;
            if (me.Team == Team.SpaceMarines && LookRandom.NextDouble() < (_options.LegionChance ?? BotLooks.LegionChance))
            {
                memory.Legion = true;
                send = wearing.Choice(-1);
                GD.Print("bot look: skill step 5, Legion of the Damned until the next death");
            }
        }
        if (send is not { } choice) return null;
        var (marine, chaos) = LookCodes();
        return new BotLoadoutSend(choice, marine, chaos);
    }

    bool _legionRolled;

    Team[] _pointOwners = [];
    HashSet<int>[] _pointEnemies = [];

    /// <summary>
    /// Captures and defends, from what the bot sees (the owner, 2026-12-01: "a kill, a point capture or a defend moves the bot one step up"). A capture: a point the bot stands on becomes its side's.
    /// A defend (an **interpretation**, the lead's definition; lead ruling on the Fable review L3: only a death counts): the bot stands on a point its side owns and an enemy who was on it last frame
    /// is now dead while the point stays its side's (one step a frame however many die at once). An enemy who walks off the point counts for nothing, so strafing across its edge cannot farm steps.
    /// </summary>
    void NotePoints(PlayerState me, BotLoadoutMemory memory)
    {
        if (_world.SeizeLayout is not { } layout || layout.Points.Length == 0) return;
        var points = _world.Points;
        int n = Math.Min(layout.Points.Length, points.Count);
        if (_pointOwners.Length != n) { _pointOwners = new Team[n]; _pointEnemies = new HashSet<int>[n]; for (int k = 0; k < n; k++) { _pointOwners[k] = points[k].Owner; _pointEnemies[k] = new(); } return; }
        for (int k = 0; k < n; k++)
        {
            var info = layout.Points[k];
            var owner = points[k].Owner;
            bool inside = me.Alive && me.Team != Team.None && On(info, me.Position);
            var enemies = new HashSet<int>();
            foreach (var o in _world.Others) if (o.Alive && o.Team != me.Team && o.Team != Team.None && On(info, o.Position)) enemies.Add(o.PlayerId);
            if (inside && owner == me.Team && _pointOwners[k] != me.Team) { memory.NoteCapture(); GD.Print($"bot skill: capture of point {info.Name}: step {memory.Step}{NoSkillNote}"); }
            else if (inside && owner == me.Team && _pointOwners[k] == me.Team && _pointEnemies[k].Any(id => !enemies.Contains(id) && DeadNow(id)))
            { memory.NoteDefend(); GD.Print($"bot skill: defend of point {info.Name} (an enemy on it died): step {memory.Step}{NoSkillNote}"); }
            _pointOwners[k] = owner;
            _pointEnemies[k] = enemies;
        }
    }

    /// <summary>Whether player <paramref name="id"/> is in the world and dead (one who left the match or walked away counts as alive for a defend).</summary>
    bool DeadNow(int id)
    {
        foreach (var o in _world.Others) if (o.PlayerId == id) return !o.Alive;
        return false;
    }

    /// <summary>Whether feet at <paramref name="feet"/> stand on the point (its cylinder, as <see cref="ControlPoint.Contains"/>).</summary>
    static bool On(ControlPointInfo info, System.Numerics.Vector3 feet)
    {
        float dx = feet.X - info.Center.X, dy = feet.Y - info.Center.Y;
        return dx * dx + dy * dy <= info.Radius * info.Radius && MathF.Abs(feet.Z - info.Center.Z) <= info.HalfHeight;
    }
}

/// <summary>What the bot sends at a keep-rule change, a class move or a Legion of the Damned look: a Setup with the loadout for its class (class -1: keep it) and both races' looks.</summary>
public readonly record struct BotLoadoutSend(LoadoutChoice Choice, AppearanceCode SpaceMarineLook, AppearanceCode ChaosLook);
