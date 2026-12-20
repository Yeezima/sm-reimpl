using System.Net;
using SmContent;
using SmNet;
using SmServer;
using SmSim;

// smserver: headless dedicated server (UDP). Usage: smserver [--port 27015] [--game-dir <dir>] [--map <name>|none]
//   [--mode annihilation|seize|ffa] [--score-limit <points>] [--time-limit <minutes, 0 none>] [--friendly-fire on|off] [--countdown <seconds, 0 none>]
// The content fingerprint comes from the server's own install, so clients with a different install are refused.
// --map picks a multiplayer map (default mp_tdm_09, Manufactorum, the alpha map, when installed; "none" for the flat placeholder ground).
// --mode: Annihilation (team deathmatch, the default), seize (Seize Ground: control points from the map, M16) or ffa (no
// teams, as before M15). The limits and friendly fire are host options in the original; their defaults here are provisional
// (spec/behavior.md, M15 and M16).
// Flags without a value (protocol 22): --no-custom-emblems (no emblem is pulled, kept or served; everyone sees the fallback badge).
// Hardening (server/hardening): --max-per-ip, --join-interval, --idle-kick, --ban-file; unknown flags and flags without their value
// are refused with exit code 2 (ServerCommandLine, GameServer.CommandLine.cs); --help lists every option.
if (!ServerCommandLine.TryParse(args, out var cli, out var cliError))
{
    Console.Error.WriteLine($"smserver: {cliError}");
    Console.Error.WriteLine("smserver --help lists the options.");
    return ServerCommandLine.UsageError;
}
if (cli.Help) { Console.WriteLine(ServerCommandLine.Usage); return 0; }
#if SM_EXTRAS
// weather W3 (added content, the extended profile): --weather names a preset or random; a mistake is refused here, before a rotation starts its children.
if (ServerWeather.KeyError(cli.Weather) is { } weatherError)
{
    Console.Error.WriteLine($"smserver: --weather '{cli.Weather}': {weatherError}");
    return ServerCommandLine.UsageError;
}
// remove-spear-claw (owner 2026-11-23): --old-arsenal-spear-claw brings the lightning claw and the power spear back; set as the environment variable before any supervisor starts a child, so stages and rotations inherit it.
ServerArsenal.Apply(cli.OldArsenalSpearClaw);
// armour-pieces-1125 repair (finding 4): the piece-library restore switches, set as environment variables so stages and rotation children inherit them.
if (SmContent.CustomizationCatalog.ApplyPieceSwitches(cli.NoPredefinedPieces, cli.NoExtraPieces) is { } piecesNote) Console.WriteLine(piecesNote);
#endif
if (cli.Maps is not null)
{
    // classic-maps-all: a rotation. This process only supervises; each match runs in a child server on one map of the list (RotationSupervisor.cs).
    if (cli.Map is not null || cli.RotationChild) { Console.Error.WriteLine("smserver: --maps replaces --map; give one of them"); return ServerCommandLine.UsageError; }
    if (cli.Content.HasFlag(ContentExtras.Musou)) { Console.Error.WriteLine("smserver: --maps is Classic PvP only; Musou Mode plays its own map (leave --maps out with --content musou)"); return ServerCommandLine.UsageError; }
    string rotationInstall;
    try { rotationInstall = GameInstall.Locate(cli.GameDir); }
    catch (DirectoryNotFoundException) { Console.Error.WriteLine($"smserver: game not found. {GameInstall.NotFoundMessage}"); return 1; }
    if (!RotationSupervisor.TryPlan(rotationInstall, cli, out var rotation, out var rotationError)) { Console.Error.WriteLine($"smserver: {rotationError}"); return 1; }
    // devtools-mode-pick (protocol 96): a rotation child's mode pick changes the rotation's mode; its list is planned again for that mode (RotationSupervisor.PlanForMode).
    return RotationSupervisor.Run(args, rotation, newMode =>
    {
        try { return RotationSupervisor.PlanForMode(MapCatalog.Read(rotationInstall), cli, newMode); }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException) { Console.WriteLine($"rotation: the map list is unreadable ({e.Message}); the picked map alone is played in the new mode until the next pick"); return null; }
    }, ServerCommandLine.HostRules(cli));   // host rules M2: the rotation's own rules (their shuffled-rotation rule)
}
// devtools-god-custommap: a dev-tools server that plays a map file (a Mapmaker play test) is supervised too, outside --content faithful (ServerCommandLine.DevSupervises).
if (ServerCommandLine.DevSupervises(cli, ContentExtras.Compiled))
{
    // devtools-map-pick: a developer-tools server runs under its supervisor too, so the tools can switch its map (the supervisor starts the picked map as a rotation does); the player sees one server.
    return RotationSupervisor.RunDev(args);
}
// playtest-stop-cleanup-1129: a supervised child whose supervisor is already gone (a play test's Stop landed while it was starting) leaves before it loads anything, so no fallback child is started for it.
if (cli.DevSupervised && RotationSupervisor.SupervisorGone()) { Console.WriteLine("supervisor gone before the map loaded: this server exits"); return 0; }
#if SM_WARFRONT
// Warfront: this process only supervises; each stage (one deployment's hub and battlefield) runs in a child server (WarfrontSupervisor.cs).
if (cli.Content.HasFlag(ContentExtras.Warfront) && !cli.WarfrontStage && !cli.WarfrontPrebuild) return WarfrontSupervisor.Run(args, cli);
#endif
bool customEmblems = cli.CustomEmblems;
var unlocks = cli.Unlocks;
int port = cli.Port;
// --bind 127.0.0.1 keeps a test server on this machine only (no firewall prompt for a new server copy); the default
// listens on every interface, as a dedicated server must.
var bind = cli.Bind;
string? gameDir = cli.GameDir;
string? mapName = cli.Map;
// --pickup-test <seconds> (test aid, fidelity gap 1): every that many seconds one drop of each type lies 2.5 m in front of every living
// player (beside the drops of real deaths), for screenshots and pickup checks.
float pickupTest = cli.PickupTestSeconds;
// Host rules M1 (decision 2026-12-01): --rules (a share code) with --score-limit, --time-limit, --friendly-fire and --countdown laid over it. The set goes to every client in
// the Challenge and into the config hash; the match flow's part (limits, players per side, countdown, friendly fire, Seize timers) is applied to the match rules here.
var hostRules = ServerCommandLine.HostRules(cli);
bool teams = cli.Teams;
var mode = cli.Mode;
var rules = ServerCommandLine.MatchRulesFor(cli, hostRules);   // match flow (ours): "MATCH BEGINS" before play (the countdown rule, 5 s by default); Musou and Warfront: the older flags alone, as before host rules

// --dev-tools (protocol 80): obeyed only on a server that listens on loopback alone; bots the tools add ask for a side, so it keeps requested sides too.
bool devTools = cli.DevTools && System.Net.IPAddress.IsLoopback(bind);
if (cli.DevTools && !devTools) Console.WriteLine($"--dev-tools: IGNORED, this server listens on {(bind.Equals(System.Net.IPAddress.Any) ? "every interface" : bind.ToString())}; the developer tools need --bind 127.0.0.1 (a public server never has them)");
rules = rules with { HonorSideRequests = cli.HonorSideRequests || devTools, RotatesAfterMatch = cli.RotationChild };
if (cli.HonorSideRequests) Console.WriteLine("--honor-side-requests: a joining client's requested side is kept up to the per-side limit; balancing applies only to joins that name no side (test aid, ours)");

string install;
try { install = GameInstall.Locate(gameDir); }
catch (DirectoryNotFoundException)
{
    // Exit code 1: no game install found (one line; GameInstall.NotFoundMessage names every way to point at it).
    Console.Error.WriteLine($"smserver: game not found{(gameDir is null ? "" : $" at --game-dir '{gameDir}'")}. {GameInstall.NotFoundMessage}");
    return 1;
}
ulong fingerprint = ContentFingerprint.Compute(install);
// Movement tuning comes from the install's multiplayer player blueprints; clients load the same, and the config hash
// in the handshake refuses any client whose values differ.
// --content (docs/added-content.md): the added content this server runs; the faithful profile is SM1 alone. The flags are in the config hash,
// so a client with another profile is refused (ConfigMismatch, naming this server's profile).
var contentExtras = cli.Content;
Console.WriteLine($"content: {ContentProfiles.Describe(contentExtras)}{(contentExtras == ContentExtras.None ? " (SM1 multiplayer alone: no added content)" : "")}; " +
    $"build {(ContentExtras.Compiled ? "with" : "without")} added content; clients need --content {ContentProfiles.Name(contentExtras & ~ContentExtras.Weather)} (the weather flag is not part of the join check)");
if (contentExtras.HasFlag(ContentExtras.Warfront))
    Console.WriteLine($"Warfront: enabled (the persistent campaign on Musou Mode; profile {ContentProfiles.Name(contentExtras)}, extras wire {ContentExtras.WireVersion}; its rules version is in the config hash)");
// Musou (added content, experimental): the mode comes from the profile alone (there is no --mode musou). It plays on Annihilation's rules, endless (no score
// or time limit: its own flow ends a round); any other --mode is refused.
if (contentExtras.HasFlag(ContentExtras.Musou))
{
    if (mode != GameMode.Annihilation || !teams)
    {
        Console.Error.WriteLine("smserver: --content musou plays on Annihilation's rules only; leave --mode out (or give --mode annihilation)");
        return ServerCommandLine.UsageError;
    }
    rules = rules with { ScoreLimit = int.MaxValue / 2, TimeLimit = 0f };
    Console.WriteLine("musou: Space Marines only, no score or time limit (experimental)");
}
if (cli.OrkData && !contentExtras.HasFlag(ContentExtras.Orks)) Console.WriteLine("--ork-data: ignored, this profile has no Ork");
// Weather W3: only a profile with the weather flag has Classic weather (WeatherClassic.Carries); a server without --weather is weather capable and shows None. Random draws from a seed printed here (--weather-seed repeats a run).
uint weatherSeed = cli.WeatherSeed ?? (uint)Random.Shared.NextInt64(0, uint.MaxValue);
#if SM_EXTRAS
bool weatherCarried = ServerWeather.Carried(contentExtras);
#else
bool weatherCarried = false;
#endif
if (cli.Weather is not null && !weatherCarried) Console.WriteLine($"--weather {cli.Weather}: ignored, this profile has no weather (Classic weather needs --content weather or extended)");
else if (weatherCarried) Console.WriteLine($"weather: capable (presentation only), preset {cli.Weather ?? "none"}{(cli.Weather is "random" ? $", random seed {weatherSeed}, map load {cli.WeatherDraw}" : "")}; developer tools (F6) can preview any preset on a loopback server");
// Ork O5: the Ork Boy plays (class 6) when the profile has it, in the owner's Tactical parity unless --ork-data (test aid; clients need the same flag).
var tuning = GameplayTuning.LoadForMatch(install, contentExtras, cli.OrkData, cli.OldBolterPerks, cli.OldStimLifetime, cli.OldTuning);   // tuning-panel: --old-tuning loads no promoted default   // b4: --old-bolter-perks (the Extended bolter's restore switch; clients need it too); stims-1213: --old-stim-lifetime (likewise)
if (!contentExtras.HasFlag(ContentExtras.Orks))
    Console.WriteLine("ork: not in this profile (no Ork class; an Ork request falls back to the default class)");
else if (tuning.Config.Classes.Any(c => c.Race == Race.Orks))
    Console.WriteLine($"ork: the Ork Boy plays, {GameplayTuning.MatchOrk(cli.OrkData)} balance{(cli.OrkData ? " (--ork-data: the data's values, a test aid; clients need --ork-data too)" : " (the owner's Tactical parity)")}; it joins the side it asks for under the balance rule");
else
{
    // O5 review: a failed Ork read leaves the six classes (MpClasses.WithOrk) but must not pass unnoticed.
    string why = string.Join(" | ", tuning.Notes.Where(n => n.Contains("ork:", StringComparison.Ordinal)));
    Console.WriteLine("**************************************************************************************************");
    Console.WriteLine($"WARNING: the Ork Boy could not be loaded; this server runs WITHOUT the Ork ({(why.Length > 0 ? why : "no note")}).");
    Console.WriteLine("WARNING: clients whose install loads the Ork have another config hash and are refused (ConfigMismatch).");
    Console.WriteLine("**************************************************************************************************");
}
var config = tuning.Config;
// Host rules M1: the simulation's part (respawn time, max armour, armour regeneration, perks; the whole set in the config hash). Clients apply the same set from the Challenge.
config = RuleSet.Apply(config, hostRules);
Console.WriteLine($"host rules: {hostRules.Describe()}{(hostRules.IsDefault ? "" : $" (share code {RuleShareCode.Encode(hostRules)}; clients take them from the server)")}");
// sim/player-collision (protocol 43): players' capsules block each other; --no-player-collision (test aid) lets them pass as before (config hash).
if (cli.NoPlayerCollision) config = config with { PlayerBodies = false };
// anim/melee-interaction: --no-charge-lock (test aid) restores the M29 charge contact and stop (config hash).
if (cli.NoChargeLock) config = config with { ChargeLock = false };
// fix/charge-player-collision: --old-body-contact (test aid) restores the protocol 56 body and charge contact rules (config hash).
if (cli.OldBodyContact) config = config with { SolidBodies = false };
// feel/charge-clash: --no-charge-clash (test aid) restores the protocol 58 stop (config hash).
if (cli.NoChargeClash) config = config with { ChargeClash = false };
// charge-cancel / charge-ally-bump (protocol 66): --old-charge-cancel and --old-ally-bump (restore switches) bring back the protocol 65 rules (config hash).
if (cli.OldChargeCancel) config = config with { ChargeBackCancel = false };
if (cli.OldAllyBump) config = config with { ChargeAllyBump = false };
// charge-responsive (protocol 69): --old-charge-after-melee and --old-charge-cancel-delay (restore switches; config hash).
if (cli.OldChargeAfterMelee) config = config with { ChargeAfterMelee = false };
if (cli.OldChargeCancelDelay) config = config with { ChargeInstantCancel = false };
// charge-melee-chain (protocol 70): --old-charge-melee-chain and --musou-melee-cooldown (restore switches; config hash).
if (cli.OldChargeMeleeChain) config = config with { ChargeMeleeChain = false };
if (cli.OldLedgeHop) config = config with { LedgeHopCarry = false };   // sim/ledge-charge-hop (protocol 85): restore switch, config hash
if (cli.OldLedgeChargeAir) config = config with { LedgeChargeHalfAir = false };   // sim/ledge-charge-air (protocol 90): restore switch, config hash
if (cli.OldSpawnTimes) config = config with { ClassicSpawnTimes = false };   // death screen M3b (2026-12-01): restore switch, config hash
if (cli.OldHopRules) config = config with { HopRules = false };   // sim/hop-rules (protocol 72): restore switch, config hash
if (cli.OldMelee) config = config with { OldMelee = true };   // melee overhaul M1 (2026-12-21): restore switch, hashed only under the overhaul's flag
if (cli.OldFirstShot) config = config with { OldFirstShot = true };   // first shot (player feel item 1, 2026-11-30): restore switch, hashed only under the first-shot flag
if (cli.OldMoveFire) config = config with { OldMoveFire = true };   // move fire (player feel item 1b, 2026-12-01): restore switch, hashed only under the first-shot flag
if (cli.OldMoveFireEvades) config = config with { OldMoveFireEvades = true };   // move fire in Classic's evades (batch 4, 2026-12-05): restore switch, hashed only under the first-shot flag in Classic
if (cli.OldVent) config = config with { OldVent = true };   // vent anywhere (plasma-vent-1206): restore switch; with it the first-shot block's vent line is absent (the hash as before)
if (cli.OldLascannonReload) config = config with { LascannonTapReload = false };   // sim/lascannon-tap-reload (protocol 78): restore switch, config hash
if (cli.OldSprintRamp) config = config with { SprintRamp = null };   // sprint-ramp-1213 (owner 2026-12-13): restore switch, config hash (hashed only while the rule is on)
if (cli.OldCameraRayShots) config = config with { BarrelShots = false };   // barrel-shots-1213 (owner 2026-12-13): restore switch, config hash (hashed only while the rule is on)
if (cli.OldLascannonShotFirst) config = config with { LascannonShotFirst = false };   // sim/lascannon-shot-first (2026-11-17): restore switch, config hash
if (cli.OldCannonHold) config = config with { PlasmaCannonAutoRelease = false };   // sim/plasma-cannon-auto-release (protocol 84): restore switch, config hash
if (cli.OldKickPush) config = config with { KickPushCut = false };   // sim/kick-push (2026-11-14): restore switch, config hash
if (cli.OldSprintMelee) config = config with { SprintMeleeCharge = false };   // sim/sprint-melee-charge (protocol 77): restore switch, config hash
if (cli.OldLedgeCancel) config = config with { LedgeChargeCancel = false };   // sim/ledge-charge-cancel (protocol 77): restore switch, config hash
if (cli.OldStabRelease) config = config with { StabRelease = false };   // sim/stab-release (2026-11-20): restore switch, config hash
if (cli.OldStompRelease) config = config with { StompRelease = false };   // sim/stomp-release (2026-11-14): restore switch, config hash
if (cli.MusouMeleeCooldown) config = config with { MusouMeleeCooldown = true };
if (cli.MusouUncappedMeleeHeal) config = config with { MusouUncappedMeleeHeal = true };   // musou/melee-heal-cap (owner 2026-11-12): restore switch, config hash
Console.WriteLine(config.ChargeAfterMelee ? "charge after melee: a charge starts once the attack under way has hit (owner 2026-11-12)" : "charge after melee: OLD (--old-charge-after-melee, restore switch; clients need it too): the charge waits for the attack's end");
if (config.Extras.HasFlag(ContentExtras.FirstShot)) Console.WriteLine(config.InstantFirstShot ? "first shot: a legal press fires on its tick, a fresh press that fires ends a sprint (Extended/Warfront, 2026-11-30)" : "first shot: OLD (--old-first-shot, restore switch; clients need it too): the raise wait, the no-fire sprint and the old pistol cancel");
if (config.Extras.HasFlag(ContentExtras.MeleeOverhaul)) Console.WriteLine(config.MeleeClockScale != 1f ? $"melee overhaul: the whole melee action x{config.MeleeClockScale:0.##}, every melee hit pushes (Extended/Warfront, 2026-12-21)" : "melee overhaul: off (--old-melee): the original melee speed and knockback");
if (config.Extras.HasFlag(ContentExtras.FirstShot) && config.InstantFirstShot) Console.WriteLine(config.MoveFire ? "move fire: pistols fire during rolls, hops and dashes, every weapon during the charge and tackle, no movement spread (Extended/Warfront, 2026-12-01)" : "move fire: OLD (--old-move-fire, restore switch; clients need it too): the first-shot rules alone on the move");
if (config.MoveFire && (config.Extras & ContentExtras.Musou) == 0) Console.WriteLine(config.MoveFireNoEvadeShot ? "move fire in evades: no shot in the roll, heavy hop, Ork side hop or ledge charge, fire ends no hop; the jump-pack hop keeps pistol fire (Classic, 2026-12-05)" : "move fire in evades: OLD (--old-move-fire-evades, restore switch; clients need it too): pistols fire in every evade");
if (config.Extras.HasFlag(ContentExtras.FirstShot)) Console.WriteLine(config.VentAnywhere ? "vent anywhere: plasma vents through every move, Fire waits for the vent, no vent pose (Extended/Warfront, 2026-12-06)" : "vent anywhere: OLD (--old-vent, restore switch; clients need it too): the faithful ground-only vent");
Console.WriteLine(config.ChargeInstantCancel ?"charge cancel: S from the charge's second tick (owner 2026-11-12)" : "charge cancel: OLD delay (--old-charge-cancel-delay, restore switch; clients need it too): S from the rush's stick branch");
// stims-classic (protocol 68): --old-stim-use (restore switch) brings back the 9-tick stim press and the hit cancel (config hash).
if (cli.OldStimUse) config = config with { StimReliable = false };
// musou/no-aerial-tackle (owner 2026-11-12): --musou-aerial-tackle (restore switch) keeps the aerial tackle in Musou Mode (config hash).
if (cli.AerialTackleRestored) config = config with { AerialTackleRestored = true };
// musou/ork-swing-commit (owner 2026-11-12): --musou-ork-swing-tracking (restore switch) keeps the Orks' wind-up facing the target to the blow (config hash).
if (cli.MusouOrkSwingTracking) config = config with { MusouOrkSwingTracking = true };
Console.WriteLine(SmSim.SprintRamp.Active(config) ? "sprint ramp: the sprint climbs to 1.5x over 2 s of unbroken sprinting (owner 2026-12-13)" : config.SprintRamp is not null ? "sprint ramp: not in Musou Mode" : "sprint ramp: OLD (--old-sprint-ramp or SM_OLD_SPRINT_RAMP=1, restore switch; clients need it too): today's sprint");
Console.WriteLine(SmSim.BarrelShots.Active(config) ? "barrel shots: every gun shot leaves the barrel toward the crosshair's aim point; cover at the barrel takes it (owner 2026-12-13; the crosshair picks who, the barrel picks cover; measured muzzle table, no Ork rows)" : config.BarrelShots ? "barrel shots: not in Musou Mode (camera-ray shots)" : "barrel shots: OLD (--old-camera-ray-shots, restore switch; clients need it too): shots leave from the camera ray near the eye");
Console.WriteLine(config.StimReliable ? "stim use: reliable (the press kept 0.5 s, no hit cancel before the release; owner 2026-11-12)" : "stim use: OLD (--old-stim-use, restore switch; clients need --old-stim-use too): the press kept 0.3 s, a hit before the release cancels");
Console.WriteLine(config.ChargeBackCancel ? "charge cancel: S (the stick held back) from the rush's stick branch; a Grenade press ends no charge phase (owner 2026-11-11)" : "charge cancel: OLD (--old-charge-cancel, restore switch; clients need --old-charge-cancel too): a Grenade press ends the charge from its branch, S does not");
Console.WriteLine(config.ChargeAllyBump ? "ally slide: a charge passes an ally it cannot harm, no contact and no collision stop (owner 2026-11-11; the slide ours)" : "ally slide: OLD (--old-ally-bump, restore switch; clients need --old-ally-bump too): the collision stop on an ally");
Console.WriteLine(config.SolidBodies ? $"solid bodies: on (no move closer than {SolidBodies.GuardDistance(config, false):0.##} m between bodies as they stand, {SolidBodies.GuardDistance(config, true):0.##} m with a charger; the charge's contact swept, stopped where it meets; ours)" : "solid bodies: OFF (--old-body-contact, test aid; clients need --old-body-contact too)");
Console.WriteLine(config.ChargeClash && config.ChargeLock ? "charge clash: on (a stunned victim is carried by the charger's collision-stop shove, the pair locked at the capsules' touch; ours, the shove from the data)" : "charge clash: OFF (--no-charge-clash, test aid; clients need --no-charge-clash too)");
Console.WriteLine(config.ChargeLock ? "charge lock: on (contact with the blocking body too; charger turned to the victim, victim at 0.9 m; ours)" : "charge lock: OFF (--no-charge-lock, test aid; clients need --no-charge-lock too)");
Console.WriteLine(config.PlayerBodies
    ? $"player collision: on (capsules r {config.CapsuleRadius} m, h {config.CapsuleHeight} m block each other; push apart {PlayerCollision.SeparationSpeed} m/s, slide off a head {PlayerCollision.SlideOffSpeed} m/s; ours)"
    : "player collision: OFF (--no-player-collision, test aid; clients need --no-player-collision too)");
Console.WriteLine($"tuning from {tuning.Source}: run {config.RunSpeed}, strafe {config.StrafeSpeed}, back {config.BackSpeed}, sprint {config.SprintSpeed} m/s; placeholders: {string.Join(", ", tuning.Placeholders)}");
foreach (var note in tuning.Notes) Console.WriteLine("note: " + note);
#if SM_WARFRONT
// Warfront map warm-up child (dedicated only): builds every map's cache with the config a stage would have, binds nothing, then exits.
if (cli.WarfrontPrebuild) return WarfrontPrebuildRun.Run(config);
#endif
// Fidelity gap 1: what a death drops (weights, reach, lifetime, amounts per weapon and item).
foreach (var t in config.Pickups?.Types ?? [])
    Console.WriteLine($"drop {t.Blueprint} ({t.Kind}): weight {t.Weight} of {config.Pickups!.TotalWeight}, reach {t.Radius} m, lifetime {t.Lifetime} s; " +
        string.Join(", ", config.Weapons.Select((w, i) => (w.Name, A: t.WeaponAmount(i))).Concat(config.Thrown.Select((x, i) => (x.Name, A: t.ThrownAmount(i)))).Where(x => x.A > 0).Select(x => $"{x.Name} +{x.A}")));
Console.WriteLine($"melee {tuning.Melee?.Weapon ?? "placeholder"}: reach {config.MeleeRange} m, cone Â±{config.MeleeConeDegrees}Â°, vertical Â±{config.MeleeVerticalReach} m");
for (int i = 0; i < config.MeleeSteps.Count; i++)
{
    var m = config.MeleeSteps[i];
    string clip = tuning.Melee is { } mt && i < mt.Animations.Count ? $" ({mt.Animations[i]})" : "";
    Console.WriteLine($"  step {i + 1}{clip}: {m.Duration:F3} s, hit {m.HitTime:F3}, combo {m.ComboOpen:F3}-{m.ComboClose:F3}, ranged {m.RangedAt:F3}, move {m.MoveAt:F3}; damage {m.Damage}/{m.SecondaryDamage}, lunge {m.Lunge} m");
}
// Classes and their loadouts (SmContent.MpClasses); without them the config's single default class is used.
var classes = config.Classes;
int defaultClass = Math.Max(0, classes.Select(c => c.Name).ToList().IndexOf("sm - tactical"));
Console.WriteLine($"classes: {classes.Count} ({(tuning.Classes is null ? "placeholder default" : "from the install")}), default {classes[defaultClass].Name}; weapon switch {config.WeaponSwitchTime} s; weapon held up {config.ReadyHold} s after a shot (M32: the owner's rough estimate, unverified)");
for (int i = 0; i < classes.Count; i++)
{
    var c = classes[i];
    string Weapon(int index) => index >= 0 && index < config.Weapons.Count ? config.Weapons[index].Name : "none";
    var info = tuning.Classes?.Classes.FirstOrDefault(k => k.Key == c.Name);
    string role = info is null ? "" : $" [{info.Race}, {info.Role}]";
    Console.WriteLine($"  {i}: {c.Name}{role}: primary {Weapon(c.Primary)}, pistol {Weapon(c.Pistol)}, melee {(c.Melee.Count == 0 ? "none" : $"{c.Melee.Count} steps")}");
    string Choices(WeaponSlot slot) => string.Join(", ", Loadouts.Choices(config, i, slot).Select((w, k) => $"{k} {Weapon(w)}"));
    Console.WriteLine($"     choices: primary [{Choices(WeaponSlot.Ranged)}], pistol [{Choices(WeaponSlot.Pistol)}], melee [{string.Join(", ", c.MeleeChoices.Select((m, k) => $"{k} {m.Wargear} ({m.Steps.Count} steps)"))}], " +
        $"equipment [{string.Join(", ", c.EquipmentChoices.Select((t, k) => $"{k} {config.Thrown[t].Name}"))}]");
}
Console.WriteLine($"throw: release {config.ThrowRelease:F3} s, ends {config.ThrowDuration:F3} s ({(tuning.Classes?.Throw is { } tt ? $"from {tt.Animation}" : "placeholder")})");
// feel/locks-sprint-stop: the owner's shorter action locks (an estimate for review) and the sprint stop.
Console.WriteLine($"action locks: move / jump / evade gates x {config.ActionLockScale:0.##} (estimate, owner's request); sprint stop: " +
    (SprintStop.On(config) ? $"{config.SprintStopTime:F3} s, {SprintStop.Distance(config.SprintSpeed, config):F2} m from {config.SprintSpeed:0.##} m/s (above {SprintStop.Threshold(config):0.##} m/s)" : "off"));
foreach (var t in config.Thrown)
{
    Console.WriteLine($"  thrown {t.Name}{(t.PlayerName is { } shown ? $" (shown as \"{shown}\")" : "")}: {t.SpawnCount} at spawn (initial {t.InitialCount}) of {t.Count}, cooldown {t.Cooldown} s; {(t.Stim is { } st ? StimText(st) : Describe(t.Projectile, config.BlindViewHalfAngle))}");
    if (t.Stim is not null)
        foreach (var v in t.Variants) Console.WriteLine($"    with {string.Join(" + ", v.Upgrades)}: {v.Spec.Count} carried; {(v.Spec.Stim is { } vs ? StimText(vs) : "no stim")}");
    if (t.Projectile.Rigid is { } r)
        Console.WriteLine($"    rigid: ground â‰¤{r.GroundAngle}Â° (keeps h {r.GroundHorizontalReduction} v {r.GroundVerticalReduction}), entity keeps h {r.EntityHorizontalReduction} v {r.EntityVerticalReduction}, " +
            $"wall keeps [{string.Join(" ", r.WallHorizontalReduction.Select(q => $"{q.Distance}Â° from the surface:{q.Value}"))}], no collision for {r.DelayBeforeCollision} s, stop at max bounce {t.Projectile.StopAtMaxBounce}; ground fuse {t.Projectile.GroundLifetime} s");
}
for (int i = 0; i < config.JumpPacks.Count; i++)
{
    var j = config.JumpPacks[i];
    string users = string.Join(", ", classes.Where(c => c.JumpPack == i).Select(c => c.Name));
    Console.WriteLine($"  jump pack {j.Name} ({users}): height by hold [{string.Join(" ", j.HeightMap.Select(q => $"{q.Distance}s:{q.Value}m"))}], " +
        $"cost by hold [{string.Join(" ", j.PowerCost.Select(q => $"{q.Distance}s:{q.Value}"))}] of {j.MaxPower} power (+{j.RechargeRate}/s on the ground); " +
        $"gravity rise {j.JumpingGravity}, hang {j.HangGravity} for {j.HangTime} s, fall {j.FallingGravity}; forward {j.ForwardSpeed} m/s, air gain {j.MoveGain}/{j.DriftGain}");
    Console.WriteLine($"    timing: lift-off {j.TakeOffDelay:F3} s; landing move/jump locks {JumpPack.MoveLock(j, true, config):F3}/{JumpPack.JumpLock(j, true, config):F3} s (moving), " +
        $"{JumpPack.MoveLock(j, false, config):F3}/{JumpPack.JumpLock(j, false, config):F3} s (idle; Ã— the lock scale {config.ActionLockScale}: data {j.LandMoveLock:F3}/{j.LandJumpLock:F3}, {j.LandIdleMoveLock:F3}/{j.LandIdleJumpLock:F3}); pound recovery {j.PoundRecovery:F3} s");
    if (j.HoldTiers) Console.WriteLine($"    three jumps by the hold (feel/jump-pack-2, owner's decision): with a dash, Space let go by the dash's decision tick = the dash, let go before the hold reaches {j.MaxHold:F3} s = the small jump (one apex), held to it = the full jump");
    else if (j.ReleaseCut) Console.WriteLine($"    middle jump (M45): letting go of Space while rising cuts the rise after {j.ReleaseCutDelay:F3} s (decay {j.ReleaseCutDecay:F3} s)");
    string Blast(SplashSpec? s) => s is null ? "none" : $"r {s.Radius} m: {s.Damage.Damage} + {s.Damage.ShieldDamage} shield, fall-off [{string.Join(" ", s.FallOff.Select(q => $"{q.Distance}:{q.Value}"))}], LOS {s.LineOfSight}, ignore self {s.IgnoreSelf}, {s.TargetFilter}";
    Console.WriteLine($"    ground pound {(j.PoundEnabled ? "on melee in flight" : "off")}: after {j.PoundDelay} s, speed {j.PoundSpeed} m/s within {j.PoundLimitAngle}Â° of down, gravity {j.PoundGravity}; blast {Blast(j.Pound)}" +
        (j.PoundReactions.Count > 0 ? $"; reactions {string.Join(", ", j.PoundReactions.Select(r => $"{r.Reaction} from {r.Intensity}"))}" : ""));
    foreach (var l in j.Landings) Console.WriteLine($"    landing from a drop of {l.MinDrop} m: blast {Blast(l.Blast)}");
}
foreach (var w in config.Weapons)
{
    Console.WriteLine($"  weapon {w.Name}: {w.Slot}, {w.Trigger}, damage {w.Damage}, cooldown {w.ShotCooldown} s, clip {w.ClipSize}/{w.ReserveSize}{(w.AmmoPerShot > 1 && w.Projectile is null ? $" ({w.AmmoPerShot} rounds per shot)" : "")}, reload {w.ReloadTime} s, range {w.MaxRange} m, fall-off {w.FallOffStart}-{w.FallOffEnd} m to x{w.FallOffEndMultiplier}, head x{w.HeadMultiplier}, body x{w.BodyMultiplier}, shield head x{w.ShieldHeadMultiplier}, body x{w.ShieldBodyMultiplier}");
    Console.WriteLine($"    raise (M31): {(w.AlwaysReady ? "always ready, never waits" : w.RaiseDelay > 0f ? $"{w.RaiseDelay:F3} s ({Combat.RaiseTicksOf(w, config)} ticks) when down" : "no data, never waits")}");
    if (w.Pierce is { } pierce)
        Console.WriteLine($"    pierces props (M39): {Pierce(pierce)}");
    foreach (var s in w.Charge?.Stages.Where(s => s.Shot?.Pierce is not null) ?? [])
        Console.WriteLine($"    charged {s.Name} pierces props (M39): {Pierce(s.Shot!.Pierce!)}");
    if (w.Heat is { } heat)
        Console.WriteLine($"    heat: {heat.PerShot}/shot, overheat {heat.Overheat}, high {heat.HighHeat}, recovery {heat.Recovery}, cool {heat.CoolRate}/s after {heat.CoolDelay} s ({heat.CoolDelayAfterOverheat} s after an overheat)");
    if (w.Projectile is { } basic)
        Console.WriteLine($"    projectile: {Describe(basic)}; {w.AmmoPerShot} ammo per shot{(Shots.RemoteDetonated(w) ? $"; remote detonation (reload), delays [{string.Join(", ", w.DetonationDelays)}] s" : "")}");
    if (w.Cone is { } cone)
        Console.WriteLine($"    cone: length {cone.Length} m, angle {cone.Angle}Â° (half {cone.Angle / 2}Â°), apex {cone.StartLength} m behind; {cone.Damage.Damage} + {cone.Damage.ShieldDamage} shield; " +
            $"fall-off [{string.Join(" ", cone.FallOff.Select(q => $"{q.Distance}:{q.Value}"))}], coverage [{string.Join(" ", cone.CoverageFallOff.Select(q => $"{q.Distance}:{q.Value}"))}]");
    if (w.Recharge is { } recharge)
        Console.WriteLine($"    recharging clip: {recharge.PerSecond}/s after {recharge.Delay} s ({recharge.RoundTime} s per round)");
    if (w.Charge is { } charge)
    {
        Console.WriteLine($"    charge on Fire, held (tap: the basic shot; {charge.Ability}): needs {charge.AmmoToStart} ammo, min time x{charge.MinTimeMultiplier}, reload {(charge.ReloadCancels ? "cancels" : "ignored")}");
        for (int k = 0; k < charge.Stages.Count; k++)
        {
            var st = charge.Stages[k];
            string shot = st.Shot is not { } x ? "no shot"
                : x.Delivery == DeliveryKind.Raycast ? $"ray {x.Damage?.Damage} (range {x.MaxRange} m)"
                : $"projectile {Describe(x.Projectile!)}";
            if (st.Shot is { } y) shot += $", {y.AmmoCost} ammo, +{y.HeatPerShot} heat, delay {y.FireDelay} s, cooldown {y.ShotCooldown} s";
            Console.WriteLine($"      stage {k + 1} {st.Name} from {st.MinTime} s: +{st.HeatPerSecond} heat/s, move x{st.MoveSpeedMultiplier}; {shot}");
        }
    }
}

static string Pierce(PierceSpec p) =>
    $"{p.Points} points, {p.PropCost} per prop" + (p.Exit is { } e
        ? $"; past each: cone {e.Length} m, {e.Angle}Â°, {e.Damage.Damage} damage (head x{e.Damage.HeadMultiplier}, body x{e.Damage.BodyMultiplier}){(p.ExitHitsAllies ? ", allies too" : "")}"
        : "; nothing is hit past a prop");

// perks/inert-2: combat stims in the startup listing.
static string StimText(StimSpec s) =>
    $"combat stims (nothing thrown): use {s.UseRelease:F3} s to the effect, {s.UseDuration:F3} s in all; lasts {s.Lifetime} s; health-only damage taken ranged x{s.ReceivedRanged}, melee x{s.ReceivedMelee}, " +
    $"explosive x{s.ReceivedExplosive}; melee damage dealt x{s.MeleeDamage}; {(s.ReactionImmune ? "no hit reactions" : "reactions as usual")}";

static string Describe(ProjectileSpec p, float blindView = 180f)
{
    string blast = p.AllSplashes.Any()
        ? string.Join("; ", p.AllSplashes.Select(s => s.BlindOnly
            ? $"blinding blast r {s.Radius} m: blind {s.Blindness} s (line of sight to the eye; " + (blindView < 180f ? $"only players facing it, within {blindView}Â° of their view: owner's change from SM1, which blinds by distance" : "whatever the facing: SM1's rule") + "; no damage, no reaction)"
            : $"blast r {s.Radius} m: {s.Damage.Damage} + {s.Damage.ShieldDamage} shield{(s.Lingers ? $" every {s.Period} s for {s.Lifetime} s" : "")}"))
        : "no blast";
    string direct = p.DetonateDamage is { } d ? $", direct {d.Damage} on detonation" : "";
    return $"{p.Blueprint.Split('\\', '/')[^1]} speed {p.Speed} m/s, lifetime {p.Lifetime} s, {(p.DetonateOnCollision ? "detonates on impact" : p.Sticky ? "sticky" : "rests")}, " +
        $"{p.MaxBounces} bounces{(p.MaxActive > 0 ? $", max {p.MaxActive} active" : "")}; {blast}{direct}";
}
var available = MapContent.Available(install);
// Added content may compose its map (docs/added-content.md section 8: Musou's tfw_war, also its default map: Ashfall Citadel, generated in code; tfw_war_m09: Manufactorum from the install, the restore switch).
var generatedMap = GameServer.GeneratedMap(contentExtras, install, ref mapName, out string? mapError);
if (cli.CustomMap is { } customFile)
{
    // Mapmaker (added content): a custom map file replaces the install's map; its name on the wire is cm_<name>.
    if (cli.Map is not null) { Console.Error.WriteLine("smserver: --custom-map replaces --map; give one of them"); return ServerCommandLine.UsageError; }
    if (contentExtras.HasFlag(ContentExtras.Musou)) { Console.Error.WriteLine("smserver: --custom-map is Classic PvP only (not with --content musou)"); return ServerCommandLine.UsageError; }
    string? customName = null;
    generatedMap = GameServer.CustomMap(customFile, ref customName, out mapError, install);
    mapName = customName;
}
if (mapError is not null)
{
    Console.Error.WriteLine($"smserver: {mapError}");
    return ServerCommandLine.UsageError;
}
mapName ??= available.Contains("mp_tdm_09") ? "mp_tdm_09" : "none";
GameMap? map = generatedMap;
IReadOnlyList<MapBlocker> mapBlockers = [];
if (map is not null) Console.WriteLine($"map {mapName} (composed by added content): {map.Collision.Character.TriangleCount} character triangles, {map.Spawns.Count} spawns; map hash {map.Hash:X16}");
else if (mapName != "none")
{
    if (!available.Contains(mapName)) { Console.Error.WriteLine($"unknown map '{mapName}'; installed: {string.Join(", ", available)}"); return 1; }
    var content = MapContent.Load(install, mapName);
    mapBlockers = content.Blockers;
    var collision = content.ToCollisionWorld();
    map = new GameMap(mapName, collision, content.SpawnPoints(), content.Hash, content.SimControlPoints(), content.SimStartAreas(), content.SimBlockers());
    Console.WriteLine($"map {mapName} ({content.Region}): {collision.Character.TriangleCount} character and {collision.Weapons.TriangleCount} weapon triangles, {content.Spawns.Count} spawns; map hash {content.Hash:X16}");
    Console.WriteLine($"  characters collide with layers {string.Join(" + ", MapContent.CharacterLayers)}, shots with layer {MapContent.WeaponLayer}");
    if (content.Props.Count > 0)
        Console.WriteLine($"  props (solid for characters and shots; pierced by {string.Join(", ", config.Weapons.Where(w => w.Pierce is not null || w.Charge?.Stages.Any(s => s.Shot?.Pierce is not null) == true).Select(w => w.Name).DefaultIfEmpty("no weapon"))}): " +
            string.Join(", ", content.Props.GroupBy(p => p.Definition).Select(g => $"{g.Count()} {g.Key}")));
    foreach (var k in content.KillRegions)
        Console.WriteLine($"  kill region {k.Name}: centre {k.Position.X:0.##},{k.Position.Y:0.##},{k.Position.Z:0.##}, box {k.Scale.X:0.##} x {k.Scale.Y:0.##} x {k.Scale.Z:0.##} m, turned {k.Yaw * 180f / MathF.PI:0.#} deg");
    for (int i = 0; i < content.ControlPoints.Count; i++)
    {
        var p = content.ControlPoints[i];
        Console.WriteLine($"  point {Letter(i)} = {p.Name}: centre {p.Position.X:0.##},{p.Position.Y:0.##},{p.Position.Z:0.##}, radius {p.Scale.X / 2f:0.##} m, height {p.Scale.Z:0.##} m (marker scale {p.Scale.X:0.##} x {p.Scale.Y:0.##} x {p.Scale.Z:0.##})");
    }
    foreach (var a in content.StartAreas)
        Console.WriteLine($"  start area {a.Side} = {a.Name}: centre {a.Position.X:0.##},{a.Position.Y:0.##},{a.Position.Z:0.##}, {(a.Shape == 3 ? "cylinder" : "box")} {a.Scale.X:0.##} x {a.Scale.Y:0.##} x {a.Scale.Z:0.##} m, facing {a.Yaw * 180f / MathF.PI:0.#} deg");
    foreach (var b in content.Blockers)
        Console.WriteLine($"  spawn-room blocker {b.Side} = {b.Name}: centre {b.Position.X:0.##},{b.Position.Y:0.##},{b.Position.Z:0.##}, box {b.Scale.X:0.##} x {b.Scale.Y:0.##} x {b.Scale.Z:0.##} m, turned {b.Yaw * 180f / MathF.PI:0.#} deg; " +
            $"solid for {(b.Side == Team.SpaceMarines ? Team.Chaos : Team.SpaceMarines)}, shots pass");
    foreach (var note in content.Notes) Console.WriteLine("note: " + note);
}
if (mode == GameMode.SeizeGround && (map?.ControlPoints?.Count ?? 0) == 0)
{
    Console.Error.WriteLine($"Seize Ground needs a map with control points; '{mapName}' has none");
    return 1;
}
// Annihilation: the sides and the scripts' rule names from the install; limits and friendly fire provisional host options.
var modes = GameModes.Load(install);
Console.WriteLine($"teams: {string.Join(", ", modes.Teams.Select(t => $"{t.Key} = {t.Side} ({t.Blueprint.Split('\\', '/')[^1]})"))}; " +
    $"class sides: {string.Join(", ", classes.Select(c => $"{c.Name} {c.Side}"))}");
Console.WriteLine($"deathmatch script {GameModes.ObjectivesScript}: {modes.ScriptMarkersFound.Count}/{GameModes.ScriptMarkers.Count} rule names found ({string.Join(", ", modes.ScriptMarkersFound)})");
Console.WriteLine($"Seize Ground script names: {modes.SeizeGroundMarkersFound.Count}/{GameModes.SeizeGroundMarkers.Count} found");
foreach (var note in modes.Notes) Console.WriteLine("note: " + note);
MatchRules? match = teams ? rules : null;
Console.WriteLine(match is null
    ? "mode: free-for-all (no teams, no score limit)"
    : match.Mode == GameMode.SeizeGround
    ? $"mode: Seize Ground (domination): a neutral point is owned after {match.CaptureTime} s with only one side on it, the other side's point turns neutral after {match.NeutraliseTime} s " +
      $"(domination captureDuration / decapDuration), contested points freeze; each owned point scores {match.PointScore} every {match.ScoreInterval} s (scoreSpeed; interval provisional); deaths do not score; " +
      $"score limit {match.ScoreLimit} (provisional), time limit {(match.TimeLimit > 0f ? $"{match.TimeLimit / 60f:0.##} min" : "none")} (provisional), friendly fire {(match.FriendlyFire ? "on" : "off")}, " +
      $"respawn {config.RespawnTime} s (placeholder) in the side's start area, restart {match.RestartDelay} s after the end (ours)"
    : $"mode: Annihilation (team deathmatch): each death scores 1 for the other side (suicides and team kills too); score limit {match.ScoreLimit} (provisional), " +
      $"time limit {(match.TimeLimit > 0f ? $"{match.TimeLimit / 60f:0.##} min" : "none")} (provisional), friendly fire {(match.FriendlyFire ? "on" : "off")} (provisional default off), " +
      $"respawn {config.RespawnTime} s (placeholder), restart {match.RestartDelay} s after the end (ours), at most {match.MaxPerSide} per side, warm-up until both sides have a player, then a {(match.CountdownTime > 0f ? $"{match.CountdownTime:0.##} s" : "no")} match-begins countdown without attacks (ours); " +
      $"spawns: {(map is null ? "placeholder circle" : SpawnsPerSide(map))}");
UdpServerTransport transport;
try { transport = new UdpServerTransport(new IPEndPoint(bind, port)); }
catch (System.Net.Sockets.SocketException e) when (e.SocketErrorCode is System.Net.Sockets.SocketError.AddressAlreadyInUse or System.Net.Sockets.SocketError.AccessDenied)
{
    // Exit code 3: the port is taken (another server, on this address or every interface); nothing was started.
    Console.Error.WriteLine($"smserver: UDP port {port} on {bind} is already in use ({e.SocketErrorCode}); stop the other server or pick another --port");
    return 3;
}
catch (System.Net.Sockets.SocketException e) when (e.SocketErrorCode == System.Net.Sockets.SocketError.AddressNotAvailable)
{
    Console.Error.WriteLine($"smserver: cannot listen on {bind}: no network interface of this machine has that address; use one of its addresses, 127.0.0.1, or leave --bind out");
    return 3;
}
using var listening = transport;
if (!bind.Equals(IPAddress.Any)) Console.WriteLine($"listening on {bind} only (--bind)");
var clock = new SystemClock();
// Custom appearances (protocol 22): the catalogue's ranges, read without the locale or a blueprint scan.
IAppearanceRules? appearanceRules = null;
try
{
    var catalogue = CustomizationCatalog.LoadLimits(install);
    var marine = catalogue.LimitsFor(CustomizationCatalog.SpaceMarine);
    var chaosLimits = catalogue.LimitsFor(CustomizationCatalog.Chaos);
    appearanceRules = new CatalogAppearanceRules(marine, chaosLimits);
    string Sizes(AppearanceLimits l) => $"{l.PredefinedSets} sets, pieces per slot [{string.Join(" ", l.PiecesPerSlot)}], {l.Palette} colours, {l.Badges} badges";
    Console.WriteLine($"appearances: Space Marines {Sizes(marine)}; Chaos {Sizes(chaosLimits)}; Orks {Races.OrkLooks} looks (no armour, colour or emblem); custom emblems {(customEmblems ? "on" : "off (--no-custom-emblems)")}; unlocks {unlocks.ToString().ToLowerInvariant()}");
}
catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException)
{
    Console.WriteLine($"appearances: catalogue unreadable ({e.Message}); codes are checked for their structure only");
}
string? buildHint = ServerCommandLine.BuildHint(install);
DevToolsSetup? devSetup = null;
IClock serverClock = devTools ? new ScalableClock(clock) : clock;   // dev-tools: the server's tick clock can be slowed or paused (protocol 80); the plain clock otherwise
if (devTools)
{
    var (botExe, botProject) = ProcessBotLauncher.Locate(cli.DevBotExe, cli.DevBotProject, AppContext.BaseDirectory);
    IReadOnlyList<string>? pickable = null;   // devtools-map-pick: the maps the tools may switch to, only under the supervisor (it starts the next map)
    bool supervised = (cli.RotationChild || cli.DevSupervised) && !contentExtras.HasFlag(ContentExtras.Musou);
    // devtools-god-custommap: the mode the supervisor was started in; this match plays another only when a picked map could not run it (Annihilation); a pick returns to it where the map offers it.
    GameMode? homeMode = supervised && RotationSupervisor.HomeModeFromEnvironment() is { } home && home != mode ? home : null;
    IReadOnlyCollection<string>? homeMaps = null;
    Dictionary<GameMode, IReadOnlyList<MapEntry>>? modeMaps = null;   // devtools-mode-pick (protocol 96): each Classic mode's pickable maps, for the mode pick
    if (supervised)
    {
        try
        {
            var catalog = MapCatalog.Read(install);
            pickable = DevMapPicks.For(catalog, mode).Select(m => m.Name).ToList();
            if (homeMode is { } h) homeMaps = DevMapPicks.For(catalog, h).Select(m => m.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            modeMaps = new() { [GameMode.Annihilation] = DevMapPicks.For(catalog, GameMode.Annihilation), [GameMode.SeizeGround] = DevMapPicks.For(catalog, GameMode.SeizeGround) };
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException) { Console.WriteLine($"developer tools: the map list is unreadable ({e.Message}); the map picker is off"); }
    }
    string? currentMapFile = cli.CustomMap is { } playedFile ? Path.GetFullPath(playedFile) : null;
    devSetup = new DevToolsSetup(bind, botExe is null ? null : new ProcessBotLauncher(botExe, botProject, port, ContentProfiles.Name(contentExtras), ProcessBotLauncher.DefaultLogFolder(), currentMapFile, cli.OldBolterPerks, cli.OldCameraRayShots, cli.OldStimLifetime, cli.OldTuning), serverClock as ScalableClock, pickable,
        Supervised: supervised, HomeMode: homeMode, HomeModeMaps: homeMaps, GameDir: install, CurrentMapFile: currentMapFile, ModeMaps: modeMaps,
        RestoreBots: supervised ? cli.DevRestoreBots : null);   // protocol 97 (devtools-bot-controls): the bots of the match before a change of map come back
    if (homeMode is { } fallenFrom) Console.WriteLine($"developer tools: this match plays Annihilation because its map cannot run {(fallenFrom == GameMode.SeizeGround ? "Seize Ground" : fallenFrom.ToString())}, the server's mode; a map pick returns to it where the map offers it");
    Console.WriteLine($"developer tools: ON (--dev-tools, loopback only; F6 in the client): invincible, freeze bots, infinite ammunition and jump pack, indefinite match, end / restart / skip match, map pick{(devSetup.Maps is { Count: > 0 } picks ? $" ({picks.Count} maps)" : supervised ? " (off: the map list is unreadable)" : " (off: needs the supervisor)")}, mode pick{(devSetup.ModeMaps is not null ? "" : supervised ? " (off: the map list is unreadable)" : " (off: needs the supervisor)")}, map file pick{(devSetup.CanChangeMap && contentExtras != ContentExtras.None && ContentExtras.Compiled ? "" : " (off)")}, god mode (one player), teleport, instant respawn, kill me / kill bots, add / remove / kick bots (counts, queue of 3 starting, kept through every change of map), bot difficulty, time scale and pause; bots {(botExe is null ? "unavailable: no Godot executable found (--dev-bot-exe)" : $"run {Path.GetFileName(botExe)}{(botProject is null ? "" : " with the client project")}, logs in " + ProcessBotLauncher.DefaultLogFolder())}; requests from other addresses are ignored");
}
#if SM_WARFRONT
WarfrontRunFiles.MaxHumans = cli.WarfrontMaxHumans ?? 4;
WarfrontRunFiles.Dedicated = cli.WarfrontDedicated;
WarfrontRunFiles.ApplyFactionSetting(cli.WarfrontFaction);   // Chaos Warfront C1: the army of the next new run (alternate by default)
// Chaos Warfront C1: a stage records its run's army before the World exists; C2 builds the stage's rules from it (a Chaos stage's type table and faction; an Orks stage's config is unchanged).
if (cli.WarfrontStage && contentExtras.HasFlag(ContentExtras.Warfront))
{
    Console.WriteLine(WarfrontSupervisor.TimeStamp(WarfrontRunFiles.RecordStageFaction(WarfrontRunFiles.Dir)));   // timestamped like the supervisor's faction lines (C2 review, lead 39)
    config = WarfrontStageArmy.Apply(config, out string? armyNote);
    if (armyNote is not null) Console.WriteLine(armyNote);
}
#endif
var server = new GameServer(config, fingerprint, transport, serverClock, new ServerOptions
{
    DefaultClass = defaultClass, Match = match, AppearanceRules = appearanceRules, CustomEmblems = customEmblems, Unlocks = unlocks,
    MaxPlayersPerAddress = cli.MaxPerIp, JoinInterval = cli.JoinInterval, IdleKick = cli.IdleKick, BanFile = cli.BanFile, BuildHint = buildHint, LimitLoopback = cli.LimitLoopback,
    BotDamageScale = cli.BotDamageScale,   // test aid (fix/hitboxes-grenades-bots)
    NameSeed = cli.NameSeed,               // names/bot-lore
    MaxSpectators = cli.MaxSpectators,     // protocol 46 (observer tooling)
    SnapshotRate = cli.SnapshotRate ?? new ServerOptions().SnapshotRate,   // net/responsive: 30 Hz (--snapshot-rate 20: before)
    RttRewindBound = !cli.OldRewindBound,  // SEC-1 (protocol 98): the round trip bounds the rewind (--old-rewind-bound: before)
    ThrownDetonationWireSeconds = cli.OldGrenadeReliability ? 0f : ServerOptions.DefaultThrownDetonationWireSeconds,   // grenade-reliability-1214 (--old-grenade-reliability: 3 ticks, before)
    DevTools = devSetup,                   // protocol 80: null unless --dev-tools on a loopback bind
    TuningCarryFile = devTools ? cli.TuningCarryFile : null,   // tuning-panel: the supervisor's carry-over file (loopback --dev-tools only)
    Weather = cli.Weather, WeatherSeed = weatherSeed, WeatherDraw = cli.WeatherDraw,   // weather W3: the extended profile's host choice (GameServer.WeatherCreated); ignored by every other profile
    MapVoteChoices = ServerCommandLine.MapVoteChoicesFor(cli, contentExtras),   // W4b: the rotation's next-map vote (--map-vote on; off by default); never in faithful
}, map: map);
if (server.MapVoteChoices is { } voteMaps) Console.WriteLine($"map vote (--map-vote on; our rules): when the match ends, players vote for the next map: {string.Join(", ", voteMaps)} (no vote: {voteMaps[0]}, the rotation's next)");
else if (cli.RotationChild && cli.VoteMaps is not null && cli.MapVote && contentExtras == ContentExtras.None) Console.WriteLine("map vote: off in the faithful profile, whatever --map-vote says");
if (SmSim.CancelData.ShippedError is { } shippedCancelError) Console.WriteLine("cancel table: " + shippedCancelError);   // logged once, at start
if (cli.CancelTableFile is { } cancelFile)
{
    // cancel-editor: an exported table as the start-up table; only on a loopback-only --dev-tools server (a public server always plays by the shipped table).
    if (!devTools) Console.WriteLine("--cancel-table: IGNORED, it needs --dev-tools on a loopback bind");
    else if (!File.Exists(cancelFile)) { Console.WriteLine($"--cancel-table: file '{cancelFile}' not found"); return 2; }
    else if (SmSim.CancelData.Parse(File.ReadAllText(cancelFile), out string cancelError) is { } cancelTable)
    {
        cancelTable = cancelTable.WithoutUnknownScopes(config, out var droppedScopes);
        if (droppedScopes.Count > 0) Console.WriteLine($"--cancel-table: dropped {droppedScopes.Count} override(s) naming a class or weapon this build does not have: {string.Join(", ", droppedScopes)}");
        server.SetCancelTable(cancelTable);
        Console.WriteLine($"cancel table: {cancelTable.DiffFromShipped().Count} change(s) against the shipped default from {Path.GetFileName(cancelFile)} (hash {cancelTable.Hash:x8})");
    }
    else { Console.WriteLine($"--cancel-table: {cancelError}"); return 2; }
}
if (GameplayTuning.TuningDefaultError is { } tuningDefaultError) Console.WriteLine("tuning default: " + tuningDefaultError);   // tuning-panel: logged once, at start
else if (!config.TuningDefault.IsEmpty) Console.WriteLine($"tuning default: {config.TuningDefault.Count} value(s) from config/tuning-default.json (config hash includes them; --old-tuning / SM_OLD_TUNING=1 loads none)");
if (cli.TuningFile is { } tuningFile)
{
    // tuning-panel (protocol 101): an export of the tuning panel (or the supervisor's carry-over) as the start-up live set; only on a loopback-only --dev-tools server.
    if (!devTools) Console.WriteLine("--tuning: IGNORED, it needs --dev-tools on a loopback bind");
    else if (!File.Exists(tuningFile)) { Console.WriteLine($"--tuning: file '{Path.GetFileName(tuningFile)}' not found"); return 2; }
    else
    {
        bool read = server.LoadTuningText(File.ReadAllText(tuningFile), Path.GetFileName(tuningFile), out string tuningMessage);
        Console.WriteLine(tuningMessage);
        if (!read) return 2;
    }
}
AppDomain.CurrentDomain.ProcessExit += (_, _) => server.StopToolBots();   // the developer tools' bots never outlive the server
Console.WriteLine($"snapshots: {server.SnapshotRate} a second{(cli.SnapshotRate is null ? "" : " (--snapshot-rate)")}");
server.Log += line => Console.WriteLine("note: " + line);
if (contentExtras.HasFlag(ContentExtras.Musou)) Console.WriteLine($"musou: co-op, at most {server.PlayerCap} players on one side against the Orks");   // the owner, 2026-11-06
Console.WriteLine($"names: test bots are named from per-race pools (ours), seed {server.NameSeed}{(cli.NameSeed is null ? " (random; --name-seed fixes it)" : " (--name-seed)")}; other players show as P<id>");
if (cli.BotDamageScale != 1f) Console.WriteLine($"--bot-damage-scale {cli.BotDamageScale:0.###}: every hit a test bot (client --bot) deals is scaled by it (test aid, not the original)");
// Joins and leaves with addresses, refusals, bans, idle kicks, caught faults, skipped ticks (UTC time for the operator).
server.OperatorLog += line => Console.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] {line}");
Console.WriteLine($"guards (ours): {(cli.MaxPerIp > 0 ? $"at most {cli.MaxPerIp} players per IP address" : "no per-address cap")}, " +
    $"{(cli.JoinInterval > TimeSpan.Zero ? $"one join per {cli.JoinInterval.TotalSeconds:0.#} s per address" : "no join rate limit")}, " +
    $"{(cli.IdleKick > TimeSpan.Zero ? $"idle kick after {cli.IdleKick.TotalSeconds:0.#} s" : "no idle kick")}, " +
    $"{(cli.BanFile is { } banFile ? $"bans from {banFile}" : "no ban file")}; loopback {(cli.LimitLoopback ? "limited too (--limit-loopback)" : "exempt from the per-address limits and the idle kick")}; refusals name {buildHint ?? "the content fingerprint only (no Steam manifest found)"}");
if (match is not null)
{
    var middle = server.World.MapMiddle;
    for (int i = 0; i < server.World.StartAreas.Count; i++)
    {
        // Every spawn of this side (first, respawn, round start) is at one of these spots, facing as listed (yaw: 0 = +Y,
        // degrees): out of the spawn room toward its exit (M22). "clear": metres of open view along the facing at eye height.
        var spots = server.World.StartAreaSpots(i);
        var facing = server.World.StartAreaFacings(i);
        string exit = facing.Exit is { } e ? $"exit {e.X:0.#},{e.Y:0.#},{e.Z:0.##}" : "no exit";
        Console.WriteLine($"  {server.World.StartAreas[i].Side} spawn spots: {spots.Count}, ground z {spots.Min(q => q.Z):0.##}..{spots.Max(q => q.Z):0.##}; facing from {facing.Source} ({facing.Note}), {exit}");
        var clear = spots.Select((q, k) => ClearView(map, q, facing.Yaws[k], config.EyeHeight)).ToList();
        Console.WriteLine($"    [{string.Join(" ", spots.Select((q, k) => $"{q.X:0.#},{q.Y:0.#},{q.Z:0.##} facing {facing.Yaws[k] * 180f / MathF.PI:0.#} clear {clear[k]:0.#}"))}]");
        if (middle is { } m)
        {
            var toMiddle = spots.Select(q => MathF.Atan2(-(m.X - q.X), m.Y - q.Y)).ToList();
            var oldClear = spots.Select((q, k) => ClearView(map, q, toMiddle[k], config.EyeHeight)).ToList();
            Console.WriteLine($"    clear view {clear.Min():0.#}..{clear.Max():0.#} m; the old facing at point B ({m.X:0.#},{m.Y:0.#}) was {toMiddle.Min() * 180f / MathF.PI:0.#}..{toMiddle.Max() * 180f / MathF.PI:0.#} deg, clear {oldClear.Min():0.#}..{oldClear.Max():0.#} m");
        }
    }
}
// A spawn inside a kill volume would kill and respawn a player there every tick: warn at start-up.
if (map is not null && map.Collision.KillVolumes.Count > 0)
{
    var places = server.World.Spawns.Select((s, i) => ($"spawn {i + 1}", s.Position))
        .Concat(Enumerable.Range(0, server.World.StartAreas.Count).SelectMany(i => server.World.StartAreaSpots(i).Select(q => ($"{server.World.StartAreas[i].Side} start spot", q))))
        .Concat((map.ControlPoints ?? []).Select((p, i) => ($"point {Letter(i)}", p.Center)));
    int bad = 0;
    foreach (var (what, at) in places)
        if (map.Collision.KillVolumes.Any(k => k.Contains(at) || k.Contains(at + new System.Numerics.Vector3(0, 0, 1f))))
        { Console.Error.WriteLine($"warning: {what} at {at.X:0.#},{at.Y:0.#},{at.Z:0.##} is inside a kill volume"); bad++; }
    Console.WriteLine($"  kill volumes: {map.Collision.KillVolumes.Count}; spawns, start spots and points inside one: {bad}");
}
server.PlayerJoined += p => Console.WriteLine($"{server.Describe(p.PlayerId)} joined{(p.Team != Team.None ? $" the {p.Team}" : "")}: {Loadouts.Describe(config, p)}");
var lastState = MatchState.None;
// Spawn-room blockers: a line when a player first presses against the other side's blocker (and again after leaving it), and a
// warning when one gets inside it (it should not; once per stay, like the contact line).
var blockerNames = mapBlockers.Select(b => (Name: b.Name, Box: b.ToSim())).ToArray();
var pressing = new HashSet<(int Player, int Blocker)>();
var insideBox = new HashSet<(int Player, int Blocker)>();
var overlaps = cli.LogOverlaps ? new OverlapProbe() : null;
// feel/charge-clash: the same probe on the pairs of opponents where either is in a charge phase (the rush, its stop, the dash attack), and on the clash pairs.
var chargeOverlaps = cli.LogOverlaps ? new OverlapProbe() : null;
var clashOverlaps = cli.LogOverlaps ? new OverlapProbe() : null;
var pairFeet = new System.Numerics.Vector3[2];
var stimLog = new StimEffectLog();
server.Stepped += world =>
{
    // --log-overlaps (sim/player-collision test aid): the closest the living players' capsules came, every 10 s.
    if (overlaps is not null)
    {
        overlaps.Add(world.Players.Values, world.Config);
        var living = world.Players.Values.Where(p => p.Alive).OrderBy(p => p.PlayerId).ToList();
        for (int i = 0; i < living.Count; i++)
            for (int j = i + 1; j < living.Count; j++)
            {
                var a = living[i]; var b = living[j];
                if (!World.Hostile(a.Team, b.Team) || (a.Rush == RushPhase.None && b.Rush == RushPhase.None)) continue;
                pairFeet[0] = a.Position; pairFeet[1] = b.Position;
                chargeOverlaps!.Add(pairFeet, world.Config);
                if (world.ClashVictim(a.PlayerId) == b.PlayerId || world.ClashVictim(b.PlayerId) == a.PlayerId) clashOverlaps!.Add(pairFeet, world.Config);
            }
        if (world.Tick % (uint)(10 * world.Config.TickRate) == 0)
        {
            Console.WriteLine($"tick {world.Tick}: overlaps: {overlaps.Summary()}");
            Console.WriteLine($"tick {world.Tick}: charge overlaps (opponents, either charging or in a charge's stop): {chargeOverlaps!.Summary()}; clash pairs: {clashOverlaps!.Summary()}; clashes opened {world.ClashesOpened}");
        }
    }
    // --pickup-test: test drops in front of every living player (the server's own SpawnPickup; the ground under the point as for a death).
    if (pickupTest > 0f && world.Config.Pickups is { } drops && world.Tick % (uint)Math.Max(1, MathF.Round(pickupTest * world.Config.TickRate)) == 0)
        foreach (var p in world.Players.Values.Where(p => p.Alive).ToList())
            for (int t = 0; t < drops.Types.Count; t++)
            {
                float side = (t - (drops.Types.Count - 1) / 2f) * 1.2f, yaw = p.Yaw;
                var at = p.Position + new System.Numerics.Vector3(-MathF.Sin(yaw) * 2.5f + MathF.Cos(yaw) * side, MathF.Cos(yaw) * 2.5f + MathF.Sin(yaw) * side, 0f);
                var ground = map?.Collision.Character.Raycast(at + new System.Numerics.Vector3(0, 0, 1.5f), new System.Numerics.Vector3(0, 0, -1), 4f)?.Point ?? at;
                world.SpawnPickup(t, ground, 0);
            }
    for (int k = 0; k < blockerNames.Length; k++)
    {
        var (name, box) = blockerNames[k];
        float bottom = box.Center.Z - box.Size.Z / 2f, top = box.Center.Z + box.Size.Z / 2f;
        foreach (var p in world.Players.Values)
        {
            bool spans = p.Position.Z < top && p.Position.Z + world.Config.CapsuleHeight > bottom;
            bool against = p.Alive && box.Blocks(p.Team) && spans && box.HorizontalDistance(p.Position) <= world.Config.CapsuleRadius + 0.05f;
            if (against && pressing.Add((p.PlayerId, k)))
                Console.WriteLine($"tick {world.Tick}: player {p.PlayerId} ({p.Team}) held at {name} at {p.Position.X:F2},{p.Position.Y:F2},{p.Position.Z:F2} " +
                    $"({box.HorizontalDistance(p.Position):F3} m from the box, capsule radius {world.Config.CapsuleRadius})");
            else if (!against) pressing.Remove((p.PlayerId, k));
            bool inside = p.Alive && box.Blocks(p.Team) && box.Contains(p.Position + new System.Numerics.Vector3(0, 0, world.Config.CapsuleHeight / 2f));
            if (inside && insideBox.Add((p.PlayerId, k)))   // once per stay inside
                Console.Error.WriteLine($"warning: tick {world.Tick}: player {p.PlayerId} ({p.Team}) is inside {name} at {p.Position.X:F2},{p.Position.Y:F2},{p.Position.Z:F2}");
            else if (!inside) insideBox.Remove((p.PlayerId, k));
        }
    }
    foreach (var k in world.LastKills)
    {
        string how = k.Cause switch
        {
            KillCause.Weapon when k.Index >= 0 && k.Index < world.Config.Weapons.Count => world.Config.Weapons[k.Index].Name,
            KillCause.Thrown when k.Index >= 0 && k.Index < world.Config.Thrown.Count => world.Config.Thrown[k.Index].Name,
            KillCause.Melee => "melee",
            KillCause.JumpPack => "jump pack",
            KillCause.Perk when k.Index >= 0 && k.Index < world.Config.Perks.Count => Perks.NameOf(world.Config.Perks[k.Index]),
            KillCause.World => "the level",
            _ => k.Cause.ToString(),
        };
        string who = k.Killer == 0 ? "" : k.Killer == k.Victim ? " (suicide)" : $" by {server.Describe(k.Killer)}";
        // Protocol 96 (death screen M4): the killer at the kill tick as the victim's KillInfo carries it, so a client's panel can be checked against this line.
        string at = world.KillerAtKillOf(k.Sequence) is { } ka
            ? $"; killer at the kill #{k.Sequence}: {(ka.Alive ? $"health {ka.Health:F2}/{ka.HealthMax:F0} armour {ka.Shield:F2}/{ka.ShieldMax:F0}" : "slain")}, perks {ka.Perk1},{ka.Perk2}, equipment {ka.Equipment}, distance {ka.Distance:F2} m"
            : "";
        Console.WriteLine($"tick {k.Tick}: {server.Describe(k.Victim)} killed{who} with {how}; score marines {world.ScoreOf(Team.SpaceMarines)}, chaos {world.ScoreOf(Team.Chaos)}{at}");
    }
    foreach (var c in world.LastCaptures)
        Console.WriteLine($"tick {c.Tick}: point {Letter(c.Point)} ({world.ControlPoints[c.Point].Name}) {(c.Kind == CaptureKind.Captured ? "captured" : "neutralised")} by {c.Side}; " +
            $"owned: marines {world.OwnedBy(Team.SpaceMarines)}, chaos {world.OwnedBy(Team.Chaos)}; score marines {world.ScoreOf(Team.SpaceMarines)}, chaos {world.ScoreOf(Team.Chaos)}");
    if (world.State != lastState)
    {
        Console.WriteLine($"tick {world.Tick}: match {world.State}" + (world.State == MatchState.Ended
            ? $", winner {(world.Winner == Team.None ? "none (draw)" : world.Winner.ToString())}, marines {world.ScoreOf(Team.SpaceMarines)} - chaos {world.ScoreOf(Team.Chaos)}" : ""));
        lastState = world.State;
    }
    foreach (var shot in world.LastShots.Where(x => x.Stage > 0))
    {
        var weapon = world.Config.Weapons[shot.Weapon];
        Console.WriteLine($"tick {shot.Tick}: player {shot.Shooter} fired {weapon.Name} charged ({weapon.Charge!.Stages[shot.Stage - 1].Name}){(shot.Projectile > 0 ? $", projectile #{shot.Projectile}" : "")}");
    }
    // Jump-pack lines only for pound impacts, sword-slash landings (protocol 30) and landings that hit someone (lift-offs, dives and plain landings are not logged).
    foreach (var j in world.LastJumps.Where(x => x.Kind is JumpEventKind.Impact or JumpEventKind.SlashLand || (x.Kind == JumpEventKind.Land && x.Victims > 0)))
    {
        var who = world.Players.GetValueOrDefault(j.Player);
        string what = j.Kind switch
        {
            JumpEventKind.Launch => $"lifted off ({who.JumpPower:F0} power left)",
            JumpEventKind.Dive => who.JumpSlash ? "started a sword slash" : "started a ground pound",
            JumpEventKind.Land => $"landed after a {j.Drop:F1} m drop",
            JumpEventKind.SlashLand => $"sword slash landed after a {j.Drop:F1} m drop (its cone hits {Loadouts.JumpPack(world.Config, who)?.Slash?.HitTime ?? 0f:F3} s later; the regular landing's blast)",
            _ => $"ground pound impact after a {j.Drop:F1} m drop",
        };
        string dealt = j.Kind is JumpEventKind.Land or JumpEventKind.Impact or JumpEventKind.SlashLand
            ? $": {j.Victims} hit, {j.ShieldDamage:F0} shield + {j.HealthDamage:F0} health damage, {j.Kills} kills" : "";
        Console.WriteLine($"tick {j.Tick}: player {j.Player} {what} at {j.Position.X:F1},{j.Position.Y:F1},{j.Position.Z:F1}{dealt}");
    }
    foreach (var g in world.LastBlindings.GroupBy(b => b.Projectile))
        Console.WriteLine($"tick {world.Tick}: blind grenade #{g.Key} of player {g.First().Source} blinded {string.Join(", ", g.GroupBy(b => b.Target).Select(t => t.Last()).Select(b => $"{b.Target} at {b.Distance:F1} m ({b.Ticks * world.Config.TickSeconds:F1} s)"))}");
    foreach (var line in stimLog.Observe(world.Config, world.Tick, world.Players.Values)) Console.WriteLine(line);   // release-aids-61 (E2 test aid): stim effect start and end
    foreach (var t in world.LastThrows)
        Console.WriteLine($"tick {t.Tick}: player {t.Thrower} threw {world.Config.Thrown[t.Item].Name} (#{t.Projectile}), {world.Players.GetValueOrDefault(t.Thrower).Grenades} left");
    foreach (var g in world.LastHits.Where(h => h.Cone).GroupBy(h => h.Shooter))
        Console.WriteLine($"tick {world.Tick}: player {g.Key} cone hit {string.Join(", ", g.Select(h => $"{h.Target} at {h.Distance:F1} m ({h.ShieldDamage:F0} shield + {h.HealthDamage:F0} health{(h.Killed ? ", killed" : "")})"))}");
    foreach (var d in world.LastDetonations)
        Console.WriteLine($"tick {d.Tick}: projectile #{d.Projectile} ({(d.Thrown ? world.Config.Thrown[d.Weapon].Name : world.Config.Weapons[d.Weapon].Name)}{(d.Stage > 0 ? " charged" : "")}) of player {d.Owner} detonated at " +

            $"{d.Position.X:F1},{d.Position.Y:F1},{d.Position.Z:F1}: {d.Victims} hit, {d.ShieldDamage:F0} shield + {d.HealthDamage:F0} health damage, {d.Kills} kills");
};
Console.WriteLine($"smserver on UDP {port}; protocol {Protocol.Version}; content {fingerprint:X16}; config {config.Hash():X16}; {config.TickRate} Hz");
RotationSupervisor.WriteStarted();   // devtools-god-custommap (review): the supervisor reads a later failure as a match that was up, never as "the picked map could not start"
#if SM_WARFRONT
// Dedicated Warfront stage: SIGTERM (systemd's KillMode=control-group reaches the child too) and Ctrl+C ask for the same save-and-leave as stop.request; the loop below exits 0 after the save.
if (cli.WarfrontDedicated && cli.WarfrontStage)
{
    try { WarfrontRunFiles.TermRegistration = System.Runtime.InteropServices.PosixSignalRegistration.Create(System.Runtime.InteropServices.PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; WarfrontRunFiles.StopSignal = true; }); }
    catch (Exception e) when (e is PlatformNotSupportedException or NotSupportedException) { }
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; WarfrontRunFiles.StopSignal = true; };
}
else
#endif
Console.CancelKeyPress += (_, e) => { e.Cancel = true; Environment.Exit(0); };
var lastReport = TimeSpan.Zero;
TimeSpan? rotationDueAt = null;
long nextSupervisorCheck = 0;   // wall clock: the supervisor check runs every 2 s, however fast or paused the loop is
// hotfix/musou-server-lag: on Windows the loop's 1 ms pause is a high-resolution timer (Thread.Sleep(1) slept 15.6 ms or, with the PC busy, far longer) and the process
// runs above normal priority; pacing only (LoopPacing.cs; SM_OLD_LOOP_PACING=1 restores the old loop for tests).
LoopPacing.Start();
Console.WriteLine($"loop pacing: {LoopPacing.Describe}");
// polish pass P1 (2026-11-10): the server's GC runs its full collections in the background (SustainedLowLatency: no blocking gen2 unless memory runs low), as the human
// client's does since perf/pass-1; before, the default Interactive mode (a blocking gen2 could sit inside a tick). SM_OLD_SERVER_RUNTIME=1 keeps the runtime's default.
if (Environment.GetEnvironmentVariable("SM_OLD_SERVER_RUNTIME") != "1")
{
    try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; }
    catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException or InvalidOperationException) { Console.WriteLine($"gc: latency mode not set ({e.Message}); the runtime's default stays"); }
}
Console.WriteLine($"runtime: {(System.Runtime.GCSettings.IsServerGC ? "server" : "workstation")} GC, {System.Runtime.GCSettings.LatencyMode}; {System.Runtime.JitInfo.GetCompiledMethodCount()} methods jitted so far");
// GameServer.Update isolates packet handlers and ticks itself (hardening M3); a fault anywhere else in the loop is logged and the
// loop goes on. A crash of the process is for a restart supervisor (docs/dedicated-server.md).
while (true)
{
    try
    {
        server.Update();
        if (Environment.TickCount64 >= nextSupervisorCheck && (nextSupervisorCheck = Environment.TickCount64 + 2000) > 0 && RotationSupervisor.SupervisorGone()) { Console.WriteLine("supervisor gone: this server exits too"); return 0; }   // a supervisor killed alone must not leave its child listening
        // classic-maps-all: a rotation child's match is over and its clients were told (protocol 79); it answers no more joins (RotationDue) and leaves a moment later for the supervisor's next map.
        if (!server.RotationDue) rotationDueAt = null;   // a rotation that is no longer due (a player joined an empty restart, say) starts its 0.8 s afresh
        if ((cli.RotationChild || cli.DevSupervised) && server.RotationDue)
        {
            rotationDueAt ??= clock.Now;
            if (clock.Now - rotationDueAt > TimeSpan.FromMilliseconds(800))
            {
                if (server.Picked is { } picked) RotationSupervisor.WritePick(picked);   // devtools-map-pick: the supervisor starts this map next (devtools-god-custommap: or this map file, in this mode; devtools-mode-pick / host rules M2: in the picked mode, with the picked rules and profile, its own from now on)
                else if (server.VotedMap is { } voted) RotationSupervisor.WritePick(new MatchPick(voted, Bots: server.DevBotsForNextMatch(), Voted: true));   // W4b: the vote's winner plays next (then the rotation goes on)
                else if (server.DevBotsForNextMatch() is { } carried) RotationSupervisor.WriteBots(carried);   // protocol 97 round 2: a change of map without a pick (the rotation's next map, SKIP) brings the bots back too
                Console.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] rotation: the match on {mapName} is over; the next map starts{(server.PickedMap is { } p ? $" ({RotationSupervisor.MapLabel(p)}, picked with the developer tools)" : server.VotedMap is { } v ? $" ({v}, the players' vote)" : "")}");
                return ServerCommandLine.RotationExit;
            }
        }
        if (server.RestartDue(out int restartCode))
        {
            // Warfront: the stage change is due (the next stage's map was prepared and the clients told); the supervisor starts it.
            Console.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] stage change: leaving with code {restartCode}");
            return restartCode;
        }
        if (server.FatalError is { } fatal)
        {
            // Exit code 4: the simulation keeps failing (ServerOptions.MaxConsecutiveTickFaults); a supervisor restarts the server.
            Console.Error.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] FATAL: {fatal}; exiting with code 4 for a restart");
            return 4;
        }
        if (clock.Now - lastReport > TimeSpan.FromSeconds(10))
        {
            var w = server.World;
            Console.WriteLine($"tick {w.Tick}, players {server.Players.Count}, rejected {server.Rejected}" + (w.Rules is null ? "" : $"; {w.State}, marines {w.ScoreOf(Team.SpaceMarines)} - chaos {w.ScoreOf(Team.Chaos)}") +
                (w.Rules?.Mode == GameMode.SeizeGround ? $"; points {string.Join(" ", w.Points.Select((p, i) => $"{Letter(i)}:{(p.Owner == Team.None ? "-" : p.Owner == Team.SpaceMarines ? "SM" : "CSM")}"))}" : "") +
                (server.Faults + server.SkippedTicks + server.IdleKicked + server.JoinsDeferred + server.BannedPackets > 0
                    ? $"; faults {server.Faults}, skipped ticks {server.SkippedTicks}, idle kicks {server.IdleKicked}, joins deferred {server.JoinsDeferred}, banned packets {server.BannedPackets}" : ""));
            lastReport = clock.Now;
        }
    }
    catch (Exception e) when (e is not OutOfMemoryException)
    {
        Console.Error.WriteLine($"[{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ssZ}] server loop error: {e}");
        Thread.Sleep(100);   // a fault that repeats every pass must not flood the log at full speed
    }
    LoopPacing.Wait();
}

// Metres of open view from a spot along a facing, at eye height, against the character collision (up to 100 m).
static float ClearView(GameMap? map, System.Numerics.Vector3 spot, float yaw, float eye)
{
    if (map is null) return float.PositiveInfinity;
    var dir = new System.Numerics.Vector3(-MathF.Sin(yaw), MathF.Cos(yaw), 0f);
    return map.Collision.Character.Raycast(spot + new System.Numerics.Vector3(0, 0, eye), dir, 100f)?.Distance ?? 100f;
}

// Per side (M22): a side with a start area spawns there (World.TryStartAreaSpawn); a side without one uses the shared markers.
static string SpawnsPerSide(GameMap map) => string.Join("; ", new[] { Team.SpaceMarines, Team.Chaos }.Select(side =>
    (map.StartAreas ?? []).Any(a => a.Side == side)
        ? $"{side} in its start area (spawn room), facing out of the room toward its exit (M22)"
        : $"{side} at the {map.Spawns.Count} shared tdm markers, farthest from enemies (provisional; no start area)"));

static string Letter(int index) => ((char)('A' + index)).ToString();
