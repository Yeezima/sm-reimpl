using System.Text.RegularExpressions;

namespace SmNet.Tests;

/// <summary>
/// Added content E1 (docs/added-content.md): the source boundary that keeps the added content separable at any time (the owner's rule,
/// 2026-10-28). Every <c>.cs</c> file of <c>src/</c>, <c>client/</c> and <c>tests/</c> is scanned as text:
/// <list type="bullet">
/// <item>no file outside an <c>Extras/</c> folder names an added-content namespace: <c>&lt;Project&gt;</c> dot <c>Extras</c>, or a bare
/// <c>Extras</c> dot <c>&lt;Feature&gt;</c> dot ... (as code inside a project namespace could write it), or <c>using</c> / <c>namespace</c> with it;
/// member access such as <c>SimConfig.Extras</c> or <c>Extras.HasFlag</c> is not a namespace and passes;</item>
/// <item>hook declarations (partial methods named <c>Extras*</c>) only as the pinned (file, hook) pairs of <see cref="Hooks"/>, and every
/// call of one in core code is marked <c>// EXTRAS-HOOK</c>;</item>
/// <item>the <c>SM_EXTRAS</c> symbol in a preprocessor condition only in the files of <see cref="SymbolFiles"/>.</item>
/// </list>
/// This is a text guard that catches mistakes early; the real gate is <c>faithful-build.cmd</c>, which compiles everything without the
/// <c>Extras/</c> folders. A new hook goes on <see cref="Hooks"/>; a file that must test the build symbol goes on <see cref="SymbolFiles"/>.
/// </summary>
public class ExtrasBoundaryTests
{
    /// <summary>The hooks core code may declare: (file relative to the repository with forward slashes, hook name).</summary>
    static readonly HashSet<(string File, string Hook)> Hooks =
    [
        ("src/SmSim/ContentExtras.cs", "ExtrasHash"),
        ("client/FrontEnd/UiSelfTest.cs", "ExtrasSelfTestChecks"),   // release-aids-61: UiSelfTest.ExtrasSelfTestChecks(List<Func<Task>>), added content's own UI self-test checks run after the core ones (Low Poly's row: client/Extras/LowPoly/UiSelfTest.LowPoly.cs)              // SimConfig.ExtrasHash(BinaryWriter), called in SimConfig.Hash
        ("src/SmSim/BarrelShots.cs", "ExtrasAimTargets"),          // barrel-shots-1213 (review B1): World.ExtrasAimTargets(Vector3, Vector3, float, ref float?), in ShotTargets: Musou/Warfront's enemies stop the aim ray (World.MusouCombat.cs)
        ("src/SmSim/ContentExtras.cs", "ExtrasAirJumps"),
        ("src/SmSim/ContentExtras.cs", "ExtrasJumpPackOwnerCapacity"),   // SimConfig.JumpPackOwnerCapacity: Musou keeps the 300 jump-pack capacity
        ("src/SmSim/ContentExtras.cs", "ExtrasAimWithoutWeapon"),  // SimConfig.AimsWithoutWeapon: the Musou Librarian aims (zooms) with no weapon in hand
        ("src/SmSim/ContentExtras.cs", "ExtrasNoBulletSpread"),    // SimConfig.ExtrasNoBulletSpread(ref bool), read by SimConfig.NoBulletSpread (musou/no-spread: Musou Mode's shots have no spread)          // SimConfig.ExtrasAirJumps(ref bool), read by SimConfig.JumpPackAirJumps (sim/air-jumps: Musou Mode keeps the jump-pack air jump)
        ("src/SmContent/GameplayTuning.cs", "ExtrasLoad"),         // GameplayTuning.ExtrasLoad(ref SimConfig, string, List<string>), called in LoadForMatch
        ("src/SmContent/GameplayTuning.cs", "ExtrasPerkText"),     // GameplayTuning.ExtrasPerkText(ref SimConfig, ContentExtras, bool, bool), called in ForPerkText: the Extended bolter on the customizer's perk text (b4 SF1, 2026-12-05); Classic Extended's stims (stims-1213)
        ("src/SmContent/Customization/ProfileView.cs", "ExtrasLookRemoved"),   // ProfileViews.ExtrasLookRemoved(ref CustomizationProfile, string), in RemoveLook: the Musou Librarian's look (musou/loadout-slots review)
        ("src/SmServer/GameServer.Envelope.cs", "ExtrasSend"),     // GameServer.ExtrasSend(), called once a tick after SendPickups (E3's envelope), only with added content
        ("client/NetworkView.Appearance.cs", "ExtrasEnsureModel"),  // NetworkView.ExtrasEnsureModel(CharacterViewer?, int, bool, PlayerState, ref CharacterViewer?), the character a player of an added class wears (Musou: the Dreadnought model)
        ("client/NetworkView.cs", "ExtrasPlace"),                  // NetworkView.ExtrasPlace(CharacterViewer, PlayerState, bool, ref bool), added content poses its own rig (Musou: the Dreadnought)
        ("client/NetworkView.cs", "ExtrasDeadPlace"),        // NetworkView.ExtrasDeadPlace(CharacterViewer, PlayerState, bool, ref bool), TrackDeath for a dead player: added content shows its own corpse (Musou: the Dreadnought)
        ("client/NetworkView.Death.cs", "ExtrasDeath"),            // NetworkView.ExtrasDeath(CharacterViewer, ref bool), added content's own death, no ragdoll (Musou: the Dreadnought)
        ("client/NetworkView.cs", "ExtrasInputGate"),              // NetworkView.ExtrasInputGate(ref PlayerInput), on every live sampled input after ExtrasInput: added content's limits (Musou: the Dreadnought's sprint)
        ("client/NetworkView.MeleeFov.cs", "ExtrasMeleeFovExcluded"),   // NetworkView.ExtrasMeleeFovExcluded(PlayerState, ref bool), a body that keeps its normal field of view in melee (Musou: the Dreadnought)
        ("client/NetworkView.MeleeOrbit.cs", "ExtrasMeleeModeExcluded"),   // NetworkView.ExtrasMeleeModeExcluded(PlayerState, ref bool), a body with no melee mode: no free camera orbit (Musou: the Dreadnought)
        ("client/NetworkView.MeleeOrbit.cs", "ExtrasMeleeModeLocked"),     // NetworkView.ExtrasMeleeModeLocked(PlayerState, ref bool), the own finisher holds the player: Fire, Aim and Reload leave melee mode alone (executions)
        ("client/NetworkView.MeleeFx.cs", "ExtrasStompWarm"),        // NetworkView.ExtrasStompWarm(PlayerState), once after the melee effects load: added content pre-warms its stomp effect so the first stomp does not hitch (Musou/Warfront: the Dreadnought)
        ("client/NetworkView.Camera.cs", "ExtrasFlipPadShared"),   // NetworkView.ExtrasFlipPadShared(ref bool), in ShoulderFrame (camera-flip-1213): in Warfront's war the orbital strike keeps the pad inputs it shares with the shoulder flip (client/Extras/Musou/Tfw/TfwOrders.cs)
        ("client/NetworkView.Camera.cs", "ExtrasRigCamera"),       // NetworkView.ExtrasRigCamera(PlayerState, float, float, ref Vector3, ref Vector3, ref float, ref float), the rig camera's offset, pivot and fov (Musou: the Dreadnought)
        ("client/NetworkView.cs", "ExtrasInput"),                  // NetworkView.ExtrasInput(ref PlayerInput), on every sampled live input (loyalist barks: the FOR THE EMPEROR key)
        ("client/NetworkView.cs", "ExtrasFrame"),                  // NetworkView.ExtrasFrame(PlayerState, IReadOnlyList<PlayerState>, double), once a frame after the sound (loyalist barks: barks and the key's shouts)
        ("client/NetworkView.Match.cs", "ExtrasKill"),             // NetworkView.ExtrasKill(KillView), each kill-feed entry once (loyalist barks: kill barks)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicBlood"),          // classic-hit-effects: the Extended blood spray for a confirmed contact (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicFatalHeadshot"),  // classic-hit-effects: a fatal gunfire headshot, for the Extended wall decal (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicKill"),           // classic-hit-effects: a kill-feed entry, paired with its headshot for the decal (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicPrewarm"),        // classic-hit-effects: the Extended blood shader prepared at the join (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicHeadContact"),    // classic-hit-effects: a drawn head hit, the decal's shot when the lethal mark pairs with none (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicBlast"),          // gore-streak: a drawn detonation (called from NetworkView.Fx.cs FxDetonation), paired with the health marks it causes (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicUnpaired"),       // gore-streak: a health mark no shot, melee or charge explains, drawn as a blast's or a stomp's streak (Extras/Gore)
        ("client/NetworkView.ClassicHitDir.cs", "ExtrasClassicHitDirLook"),     // Classic gore streak off for now (owner 2026-12-06): without the streak the blood spray leaves the hit look, so the original red plays (Extras/Gore)
        // hit-signatures (2026-11-30; docs/added-content.md "Hit signature"): each implemented once in client/Extras/HitSignature/NetworkView.HitSignature.cs, returning at once outside Classic Extended.
        ("client/NetworkView.HitSignatureCore.cs", "ExtrasArmourHitSound"),     // the armour post of a struck hit sound: the Extended armour crunch (shape, alternative original layer)
        ("client/NetworkView.HitSignatureCore.cs", "ExtrasHitContact"),         // a hit's contact (shot or strike): treatment B's contact flash
        ("client/NetworkView.HitSignatureCore.cs", "ExtrasHitBroke"),           // an own hit broke a victim's armour (once per break): treatment B's break tick
        ("client/NetworkView.HitSignatureCore.cs", "ExtrasHitSignatureOn"),     // the start line: whether B and a crunch are live in this match
        ("client/NetworkView.HitSignatureCore.cs", "ExtrasHitSignatureDefault"), // the default treatment when no flag picks one in Classic Extended (off, owner 2026-12-06; B from 2026-12-02)
        ("client/NetworkView.HitSignatureCore.cs", "ExtrasMeleeContactBorrow"),  // a strike with no armour contact effect: Classic Extended borrows a later combo step's (owner 2026-12-02)
        ("client/NetworkView.Scoreboard.cs", "ExtrasScoreboard"),  // NetworkView.ExtrasScoreboard(ref single, ref score, ref assists), the Tab scoreboard (Musou: one column, run points, no assists)
        ("client/ModelViewer.cs", "ExtrasStart"),                  // ModelViewer.ExtrasStart(args), first in _Ready on every path (remove-spear-claw 2026-11-23: --old-arsenal-spear-claw before any config or catalogue)
        ("client/ModelViewer.cs", "ExtrasTestAid"),                // ModelViewer.ExtrasTestAid(args, ref bool), before the game install is located (Ashfall kit gallery: a test view that needs no install)
        ("client/ModelViewer.cs", "ExtrasExecutionTest"),          // ModelViewer.ExtrasExecutionTest(gameDir, args, ref bool), once the install is located (executions X7: --execution-test, the raw-clip test view)
        // Musou (MU0): each returns at once unless World._musou is set (World.StartMusou, only under ContentExtras.Musou).
        ("src/SmSim/Simulation.cs", "ExtrasStep"),                 // World.ExtrasStep(), once a tick after ApplyPerkBlasts, before CountProjectilesOut (Musou: the enemies)
        ("src/SmSim/Simulation.cs", "ExtrasMelee"),                // World.ExtrasMelee(int, PlayerState, MeleeStep), at the end of ResolveMelee (Musou: the cleave)
        ("src/SmSim/Projectiles.cs", "ExtrasBlast"),               // World.ExtrasBlast(int, Vector3, SplashSpec, bool), at the end of ApplyBlast (Musou: blasts on enemies)
        ("src/SmSim/JumpWorld.cs", "ExtrasJump"),                  // World.ExtrasJump(int, JumpEventKind), at the end of ResolveJump (Musou: the air slash's landing heals; owner 2026-11-09)
        ("src/SmSim/JumpWorld.cs", "ExtrasJumpBlast"),             // World.ExtrasJumpBlast(JumpEventKind, ref SplashSpec?), in ResolveJump before the blast is applied (Musou: the pound's and the slash landing's larger blast; owner 2026-11-14)
        ("src/SmSim/Stims.cs", "ExtrasStimBoost"),                // SimConfig.ExtrasStimBoost(ref StimBoost), Musou Mode's combat stims (x3 lifetime, x2 melee, +20 % speed, no ammunition; owner 2026-11-09)
        ("src/SmSim/Stims.cs", "ExtrasFireBoost"),                 // SimConfig.ExtrasFireBoost(ref float rate, ref float cap), Musou Mode's Rapid Fire powerup (2x fire rate while PlayerState.FireBoostLeft runs, with a stim's speed never above 2x; owner 2026-11-10)
        ("src/SmSim/Stims.cs", "ExtrasThrownBlastScale"),          // SimConfig.ExtrasThrownBlastScale(ThrownSpec?, ref float), Musou Mode's frag blast x2 (owner 2026-11-09)
        ("src/SmSim/AerialTackle.cs", "ExtrasAerialTackleOff"),    // SimConfig.AerialTackleOff, read by Rush.CanDashAttack and MeleeCancel.Apply: Musou Mode has no aerial tackle (owner 2026-11-12, temporary)
        ("src/SmSim/ContentExtras.cs", "ExtrasMeleeSpam"),         // SimConfig.MeleeSpam: Musou Mode ignores the melee wait (owner 2026-11-12, melee spam)
        ("src/SmSim/ContentExtras.cs", "ExtrasInstantFirstShot"),  // SimConfig.InstantFirstShot: Extended and Warfront fire the first shot on the accepting tick (player feel item 1, 2026-11-30)
        ("src/SmSim/ContentExtras.cs", "ExtrasVentAnywhere"),      // SimConfig.VentAnywhere: Extended and Warfront vent plasma in every move, no vent pose (plasma-vent-1206, owner 2026-12-05)
        ("src/SmSim/ContentExtras.cs", "ExtrasSprintMeleeKept"),   // SimConfig.SprintMeleeKept: Musou Mode keeps a light press while sprinting a swing (owner 2026-11-15, sprint-melee-charge)
        ("src/SmSim/Stims.cs", "ExtrasEndlessClip"),              // SimConfig.ExtrasEndlessClip(WeaponSpec, ref bool), read by SimConfig.EndlessClip in the shot step: Musou's autocannon spends no round (owner 2026-11-11: "No clip in Musou mode")
        ("src/SmSim/Projectiles.cs", "ExtrasProjectileStop"),      // World.ExtrasProjectileStop(in ProjectileState, Vector3, float, ref float), in Fly before a hit is taken (Musou S4: a shield dome or a contraption stops a projectile)
        ("src/SmSim/Projectiles.cs", "ExtrasProjectileBreach"),    // World.ExtrasProjectileBreach(in ProjectileState, Vector3, float, ref float), right after it (Warfront Chaos C4: a warp breach's sphere stops a human's qualifying explosive; a no-op outside a Chaos battle)
        ("src/SmSim/DamageScale.cs", "ExtrasDamageTaken"),         // World.ExtrasDamageTaken(int target, ref float scale), in DamageTakenScale at every player-damage site (Musou: AI Marines take a tenth)
        // Executions X1 (2026-11-25; docs/added-content.md section 13): each implemented once in Extras/Executions/ (World.ExecutionsHooks.cs, SimConfig.Executions.cs), gated on ContentExtras.Executions.
        ("src/SmSim/Simulation.cs", "ExtrasExecutionInput"),       // World.ExtrasExecutionInput(int, ref PlayerInput), after ExtrasInputFilter: the Execute press; a locked executor's input
        ("src/SmSim/Simulation.cs", "ExtrasExecutionPin"),         // World.ExtrasExecutionPin(int, PlayerState before, ref PlayerState next), before the stepped state is stored: the alignment pin
        ("src/SmSim/Simulation.cs", "ExtrasExecutionStep"),        // World.ExtrasExecutionStep(), after ResolveDeaths and the pickups, before StepMatch: the state machine and the Classic offers
        ("src/SmSim/DamageScale.cs", "ExtrasExecutionDamage"),     // World.ExtrasExecutionDamage(int target, ref float scale), in DamageTakenScale after ExtrasDamageTaken (Warfront: the executor takes nothing during the move)
        // Melee overhaul M1 (2026-12-21; docs/added-content.md section 26): each implemented once in Extras/MeleeOverhaul/ (SimConfig.MeleeOverhaul.cs, World.MeleeOverhaul.cs), gated on ContentExtras.MeleeOverhaul.
        ("src/SmSim/MeleeOverhaul.cs", "ExtrasMeleeClockScale"),   // SimConfig.ExtrasMeleeClockScale(ref float), read by SimConfig.MeleeClockScale (Combat.StepPlayer's melee clock: x1.5)
        ("src/SmSim/MeleeOverhaul.cs", "ExtrasMeleePush"),         // World.ExtrasMeleePush(MeleeHitClass, float, ref ReactionEntry), in World.MeleePush: every melee hit's push
        ("src/SmSim/ReactionWorld.cs", "ExtrasReactionBlocked"),   // World.ExtrasReactionBlocked(int target, ref bool), in TryReact: a locked executor does not react
        ("src/SmSim/ContentExtras.cs", "ExtrasKeepsOvershield"),   // SimConfig.ExtrasKeepsOvershield(ref bool), read by SimConfig.KeepsOvershield (Combat.StepPlayer's armour regeneration: Warfront's overshield never decays)
        // Executions X5a (2026-11-25): the client seams X5 and X6 fill (client/Extras/Executions/NetworkView.Executions.cs, Hud.ExecutionsHooks.cs), each a no-op without ContentExtras.Executions.
        ("client/NetworkView.cs", "ExtrasExecutionPlace"),          // NetworkView.ExtrasExecutionPlace(CharacterViewer, PlayerState, bool, ref bool), after ExtrasPlace: a live executor plays its paired clip (X5)
        ("client/NetworkView.cs", "ExtrasExecutionOrbitLook"),      // NetworkView.ExtrasExecutionOrbitLook(float, float, ref bool), the alive mouse look: a locked executor orbits its camera (X6)
        ("client/NetworkView.cs", "ExtrasExecutionPadLook"),        // NetworkView.ExtrasExecutionPadLook(double, ref bool), before PadLook while alive: the right stick orbits instead (X6)
        ("client/NetworkView.Spectate.cs", "ExtrasExecutionCamera"),   // NetworkView.ExtrasExecutionCamera(PlayerState, float, ref bool), in FollowCamera after DeathCamera: the own executor's orbit (X6)
        ("client/NetworkView.Death.cs", "ExtrasDeathHold"),          // NetworkView.ExtrasDeathHold(int, CharacterViewer, PlayerState, bool, ref bool), in ProcessDeaths: Classic Extended holds a melee victim's death pose (X5)
        ("client/NetworkView.Observer.cs", "ExtrasObserverFrame"),   // NetworkView.ExtrasObserverFrame(IReadOnlyList<PlayerState>, double), in ObserverFrame before ProcessDeaths: an observer draws executions (X5)
        ("client/Hud/Hud.Vitals.cs", "ExtrasArmourTint"),            // Hud.ExtrasArmourTint(ref Color), the armour bar's modulate: Warfront's overshield blue (X6)
        ("client/Hud.cs", "ExtrasHudDraw"),                          // Hud.ExtrasHudDraw(Vector2), in _Draw after DrawCentre: the Execute prompt (X6)
        ("client/NetworkView.cs", "ExtrasExecutionTestPress"),     // NetworkView.ExtrasExecutionTestPress(ref PlayerInput), in SampleInput after ExtrasInputGate: test aid --execution-bot-press taps Execute on the own Classic offer (X5)
        ("client/NetworkView.Weapons.cs", "ExtrasExecutionMeleeShown"),   // NetworkView.ExtrasExecutionMeleeShown(PlayerState, ref bool), in SyncWeapons before rig.Update: a live executor holds its melee weapon (X5)
        ("client/NetworkView.cs", "ExtrasConnectionGone"),         // NetworkView.ExtrasConnectionGone(), once when a connection that was up is gone: execution cues stop every run's sounds (Fable review 6, 2026-11-27)
        ("client/NetworkView.Weapons.cs", "ExtrasExecutionPistolStowed"),   // NetworkView.ExtrasExecutionPistolStowed(PlayerState, ref bool), in SyncWeapons after HammerHoldsBothHands: a live executor's pistol is holstered (X4b review)
        ("src/SmSim/Teams.cs", "ExtrasStepMatch"),                 // World.ExtrasStepMatch(ref bool handled), top of StepMatch; the core skips its flow when handled (Musou: one side)
        ("src/SmSim/Teams.cs", "ExtrasRoundStarting"),             // World.ExtrasRoundStarting(), before carrying lives forward or respawning them (added equipment)
        ("src/SmSim/Teams.cs", "ExtrasJoinSide"),                  // World.ExtrasJoinSide(ref Team, ref bool forced), in AssignClass / AssignSide (Musou: Space Marines only, no balance)
        ("src/SmServer/GameServer.cs", "ExtrasCreated"),           // GameServer.ExtrasCreated(), end of the constructor when Extras is not None (Musou: the nav graph, World.StartMusou)
        // Musou Mode (TF0): each returns at once unless World.Tfw is set (World.StartTfw, only on the map tfw_war under ContentExtras.Musou), or for another map.
        ("src/SmSim/Simulation.cs", "ExtrasSampled"),              // World.ExtrasSampled(int, in PlayerInput), after the input is sanitized (Musou: the Librarian reads its keys)
        ("src/SmSim/Simulation.cs", "ExtrasInputFilter"),          // World.ExtrasInputFilter(int, ref PlayerInput), after the input is sanitized: added content takes buttons off it (Musou: the Dreadnought's sprint limit)
        ("src/SmSim/Simulation.cs", "ExtrasInputLocked"),          // World.ExtrasInputLocked(int, ref bool), before the input is sanitized: added content locks a player's stick and buttons as the countdown does (Musou: the Dreadnought's 4.833 s entrance)
        ("src/SmSim/Simulation.cs", "ExtrasPlayerInput"),          // World.ExtrasPlayerInput(int, ref PlayerInput, ref bool handled), before Step asks for a player's input (the AI Marines have no client)
        ("src/SmServer/GameServer.cs", "ExtrasGeneratedMap"),      // static GameServer.ExtrasGeneratedMap(ContentExtras, string, ref string?, ref GameMap?, ref string?), in GeneratedMap, which Program.cs calls (tfw_war, composed from the install)
        ("src/SmServer/GameServer.cs", "ExtrasPlayerName"),        // GameServer.ExtrasPlayerName(int, ref string), in ScoreboardOf (the AI Marines' names)
        ("src/SmServer/GameServer.Bars.cs", "ExtrasEnemyBarHidden"),   // AddedEquipment/Stealth: the bars channel uses the snapshot visibility rule
        ("src/SmServer/GameServer.cs", "ExtrasSnapshotRecords"),   // GameServer.ExtrasSnapshotRecords(int, Vector3, ref PlayerState[], ref int), in SendSnapshotTo (protocol 94): Warfront orders a crowded snapshot and sends its AI Marines lean
        ("src/SmServer/GameServer.cs", "ExtrasScoreRank"),         // GameServer.ExtrasScoreRank(int, ref int), in ScoreboardOf (protocol 94): Warfront's drop pod Marines' rows last
        ("src/SmServer/GameServer.cs", "ExtrasCustomMap"),         // static GameServer.ExtrasCustomMap(string, ref string?, ref GameMap?, ref string?), a Mapmaker .smmap loaded for --custom-map or a cm_ map name (SmMapmaker, Extras only)
        ("src/SmServer/GameServer.Envelope.cs", "ExtrasCommand"),  // GameServer.ExtrasCommand(int, byte, byte[]), a client's command (message kind 17), only under ContentExtras.CommandUsers
        ("client/NetworkView.cs", "ExtrasMapFile"),                // NetworkView.ExtrasMapFile(ref string), the install's map behind a map name (tfw_war_m09: Manufactorum; tfw_war: none), in LoadMap and for the map's effects and sounds
        ("src/SmServer/GameServer.Appearance.cs", "ExtrasPuppetAppearance"),   // GameServer.ExtrasPuppetAppearance(int, ref (ushort, Race, AppearanceCode)?), in PeerlessLook (scoreboard version, appearance query): Musou Mode's retainers wear their owner's look
        ("client/NetworkView.MeleeFx.cs", "ExtrasSwordOverlay"),    // NetworkView.ExtrasSwordOverlay(PlayerState, WeaponModel, ref ShaderMaterial?), the power sword glow (Musou: the Librarian force sword)
        ("client/NetworkView.MeleeHitSound.cs", "ExtrasMeleeTarget"),   // NetworkView.ExtrasMeleeTarget(PlayerState, MeleeStep, ref Vector3?), the own strike's hit sound: Musou's enemies in reach
        ("client/NetworkView.MeleeHitSound.cs", "ExtrasOwnStrikeContact"),   // NetworkView.ExtrasOwnStrikeContact(PlayerState, MeleeStep), called from MeleeFxFor at the own strike's hit: Musou's predicted contact (combat feel 2026-11-09)
        ("client/NetworkView.Bullets.cs", "ExtrasDrawnAimTargets"),   // barrel-shots-1213 (review B1): NetworkView.ExtrasDrawnAimTargets(Vector3, Vector3, float, ref float?), in DrawnAimTargets: the drawn Orks stop the own aim ray as the server's do (NetworkView.MusouContact.cs)
        ("client/NetworkView.Fx.cs", "ExtrasOwnShotEnd"),   // NetworkView.ExtrasOwnShotEnd(WeaponSpec, Vector3, Vector3, ref float, ref bool), in TraceOwn: Musou's Orks stop the drawn own shot
        ("client/NetworkView.Fx.cs", "ExtrasOwnShotContact"),   // NetworkView.ExtrasOwnShotContact(PlayerState, WeaponSpec, Vector3, Vector3, Vector3), in FxPlayOwnShot: the predicted shot's impact and hit sound on an Ork
        ("client/NetworkView.Fx.cs", "ExtrasImpactDustShare"),   // NetworkView.ExtrasImpactDustShare(string, ref float), in FxImpact: Musou's autocannon hits draw half their dust and debris (musou/autocannon-dust)
        ("client/NetworkView.Fx.cs", "ExtrasTerrainBlast"),   // NetworkView.ExtrasTerrainBlast(string, Vector3, Vector3), in FxImpact: a Musou autocannon round that struck the level with no enemy plays its blast flash there (musou/autocannon-flash)
        ("client/NetworkView.BoltSmokeScene.cs", "ExtrasBoltSmokeScene"),   // NetworkView.ExtrasBoltSmokeScene(in BoltScene, string, ref bool), in MusouScene: the test aid --bolt-smoke-scene plays Musou's Ork hits, kills and bolt blast (fx/bolt-smoke proof)
        ("client/NetworkView.BoltSmokeScene.cs", "ExtrasBoltSceneReady"),   // NetworkView.ExtrasBoltSceneReady(ref bool), in BoltSmokeSceneRun: waits for the Ork blood data to load (fx/bolt-smoke proof)
        ("client/NetworkView.Fx.cs", "ExtrasShakeScale"),   // NetworkView.ExtrasShakeScale(ref float), in FxApplyShake: Musou's Dreadnought player's camera shake x0.2 (owner 2026-11-18)
        ("client/NetworkView.Fx.cs", "ExtrasFireEffect"),   // NetworkView.ExtrasFireEffect(string, string, ref string, ref float, ref Color?), in FxShot: the loyalist bolt weapons' yellow flash in Extended and Warfront (b4-bolter-flash, owner 2026-12-05)
        ("client/NetworkView.Fx.cs", "ExtrasShotTorrent"),   // NetworkView.ExtrasShotTorrent(int, string, Vector3, Vector3, bool), in FxShot: Musou's Dreadnought cannon draws a torrent of visual-only tracers (owner 2026-11-18)
        ("client/NetworkView.Bullets.cs", "ExtrasStreaksLive"),   // NetworkView.ExtrasStreaksLive(ref bool), UpdateBulletLines: the torrent's streaks keep the bullet mesh drawn
        ("client/NetworkView.Bullets.cs", "ExtrasDrawStreaks"),   // NetworkView.ExtrasDrawStreaks(Vector3), UpdateBulletLines: draws the torrent's streaks
        ("client/NetworkView.Fx.cs", "ExtrasFxPlace"),  // NetworkView.ExtrasFxPlace(int, string, ref (Vector3, Basis)?), in FxPlace: Musou's Dreadnought has no weapon model, so its cannon's and melta's effect markers are the barrel on his body (the 2026-11-15 buff)
        ("client/NetworkView.Fx.cs", "ExtrasEffectWargear"),   // NetworkView.ExtrasEffectWargear(List<string>, List<string>), in SetUpFx: install wargear no class carries (the Dreadnought's cannon, melta, reaper cannon) and effect names Musou's Dreadnought plays by name, read into the effect load (the 2026-11-15 DA pass)
        ("client/NetworkView.Fx.cs", "ExtrasShakeTotal"),   // NetworkView.ExtrasShakeTotal(float, float, ref float), in FxShake: Musou's shakes do not stack
        ("src/SmSim/WorldBodies.cs", "ExtrasRecordBodies"),   // World.ExtrasRecordBodies(), each tick: added content's solid bodies (Musou's big Orks, musou/boss-collision)
        ("src/SmSim/WorldBodies.cs", "ExtrasBodies"),   // World.ExtrasBodies(uint, ref BodyView?): those bodies in a player's movement collision
        ("src/SmSim/WorldBodies.cs", "ExtrasLockView"),   // World.ExtrasLockView(uint, in PlayerState, ref IReadOnlyDictionary<int, PlayerState>): the melee lock's extra targets (the big Orks)
        ("client/NetworkView.Appearance.cs", "ExtrasLook"),        // NetworkView.ExtrasLook(int, ref Func<ResolvedAppearance, ResolvedAppearance>?), in LookFor before the resolver: an added class's pieces over the look (Musou: the Librarian's armour)
        ("client/NetworkView.Loadout.cs", "ExtrasMatchMenu"),      // NetworkView.ExtrasMatchMenu(MatchMenu), when the Esc menu is built: an added mode's own rows (Musou Mode: the host's BACK TO STORMBIRD during a battle)
        ("client/NetworkView.Sound.cs", "ExtrasTrackEmitter"),   // NetworkView.ExtrasTrackEmitter(SoundEmitter, bool), in Track: Musou protects the own character's voice lines (musou/audio-pass)
        ("client/NetworkView.Sound.cs", "ExtrasFireLayers"),   // NetworkView.ExtrasFireLayers(WeaponSpec, SoundEmitter, bool), in PostFire: Musou's bolter rifles fire deeper (musou/audio-pass)
        ("client/CharacterViewer.cs", "ExtrasBlendSeconds"),       // CharacterViewer.ExtrasBlendSeconds(ref float, bool), in SelectLayer: Musou's stance cross-fade floor (nothing unless the viewer carries it)
        ("client/NetworkView.HitFeedback.cs", "ExtrasDamageFlashOff"),   // NetworkView.ExtrasDamageFlashOff(PlayerState, ref bool), in UpdateDamageFlash: added content turns the own damage flash and the HUD vignette off (Musou: the Dreadnought, owner 2026-11-15)
        ("client/NetworkView.cs", "ExtrasAttackTime"),             // NetworkView.ExtrasAttackTime(PlayerState, bool, ref float), the attack pose's drawn clip time: Musou's weight pass retimes the strike (hit and end kept) and holds the own pose, then Musou's power spear shows its strike's clip at that time (W3b)
        ("client/NetworkView.Fx.cs", "ExtrasBlastFeel"),            // NetworkView.ExtrasBlastFeel(ProjectileView?, float, ref bool), in FxDetonation: Musou's weight pass keeps the jolts of blasts within 12 m (the strongest a 0.25 s window) and of the own grenades
        ("client/NetworkView.Fx.cs", "ExtrasCameraOffset"),         // NetworkView.ExtrasCameraOffset(double, ref Vector3), in FxApplyShake: Musou's camera push along the own heavy swing (camera space, times the Camera shake option)
        ("client/NetworkView.Fx.cs", "ExtrasCameraShake"),          // NetworkView.ExtrasCameraShake(double, ref Vector3, ref Vector3), in FxApplyShake: the Musou Dreadnought's camera effects (offset metres, angles degrees; times the Camera shake option)
        ("client/NetworkView.Sound.cs", "ExtrasFootfall"),         // NetworkView.ExtrasFootfall(string, PlayerState, bool, string?), in TagSound after a tag is admitted: Musou's weight pass reads the foot tags (ground contacts)
        ("client/NetworkView.Sound.cs", "ExtrasShotMaterial"),     // NetworkView.ExtrasShotMaterial(ShotView, int, ref bool?), in SoundShot: the material of another player's ranged hit (Musou: armoured Orks armour and flesh)
        ("client/NetworkView.Sound.cs", "ExtrasShotHeard"),        // audio-1220 W1: NetworkView.ExtrasShotHeard(ShotView, int, bool), in SoundShot: Classic Extended's bolt fly-by and armour crack (Extras/ShotAudio)
        // musou/gpu-particles: the effect player's GPU spray path (client/Extras/Musou/FxPlayer.MusouGpu.cs); each returns at once unless MusouGpuEnable ran (Musou Mode, or the --fx-gpu test aid).
        ("client/FxPlayer.cs", "ExtrasFxCap"),                     // FxPlayer.ExtrasFxCap(ref int), in Play: the live-effect cap with the GPU path
        ("client/FxPlayer.cs", "ExtrasFxBegin"),                   // FxPlayer.ExtrasFxBegin(double), in Update after the batch's Begin: the GPU clock
        ("client/FxPlayer.cs", "ExtrasFxEnd"),                     // FxPlayer.ExtrasFxEnd(), in Update after the batch's End: hide undrawn sprays, upload
        ("client/FxPlayer.cs", "ExtrasFxRelease"),                 // FxPlayer.ExtrasFxRelease(FxEffect), in Release: free the effect's records
        ("client/FxPlayer.cs", "ExtrasSpray"),                     // FxPlayer.ExtrasSpray(FxEffect, CSpray, in Ctx, double, int, uint, ref int), in DrawSpray: the GPU draws the ring particles
        ("client/FxPlayer.cs", "ExtrasFxStats"),                   // FxPlayer.ExtrasFxStats(ref string), in ExtraStats: the GPU path's counts for the effects log line
        ("client/FxTest.cs", "ExtrasTestEffect"),                  // FxTestView.ExtrasTestEffect(FxEffect), each effect the --fx test view starts (test aid: Musou's blood settings for the CPU / GPU stills)
        ("client/NetworkView.cs", "ExtrasMapCollision"),           // NetworkView.ExtrasMapCollision(string, ref CollisionWorld, ref ulong), in LoadMap after the level's collision (tfw_war: the Stormbird and the composed hash)
        ("client/NetworkView.cs", "ExtrasMapContent"),             // NetworkView.ExtrasMapContent(string, ref MapContent?), in LoadMap before any file read (tfw_war: Ashfall Citadel, generated)
        ("client/NetworkView.cs", "ExtrasMapVisuals"),             // NetworkView.ExtrasMapVisuals(string, MapContent, ref bool), in LoadMap for a generated map (tfw_war: the graybox view)
        ("client/NetworkView.MapLoad.cs", "ExtrasMapLook"),        // Mapmaker look in play (slice S4): NetworkView.ExtrasMapLook(string), on the map load's worker for a generated map: reads the Classic map scene a custom map is drawn with (client/Extras/Mapmaker)
        ("client/NetworkView.cs", "ExtrasMapCollisionVisuals"),   // polish pass P2: NetworkView.ExtrasMapCollisionVisuals(), in the map load's main-thread stage (NetworkView.MapLoad.cs Stage2Visuals): the nodes of what ExtrasMapCollision composed on the worker (tfw_war: the Stormbird and the Firing Range)
        // Musou Mode co-op (2026-11-06): up to 4 players.
        ("src/SmServer/GameServer.Envelope.cs", "ExtrasRestartDue"),   // GameServer.RestartDue(out int), once a loop turn in Program.cs: Warfront's stage change (exit code for the supervisor)
        ("src/SmServer/GameServer.cs", "ExtrasPlayerCap"),         // GameServer.ExtrasPlayerCap(ref int), in PlayerCap when Extras is not None (Musou: at most 4 players)
        ("client/NetworkView.cs", "ExtrasBotInput"),               // NetworkView.ExtrasBotInput(PlayerState, uint, ref PlayerInput?), called in NetworkView.BotBrain.cs BotHooks.AddedContentInput, which the brain (src/SmBots ClassicBotBrain.BotInput) asks after the countdown (Musou Mode: the co-op bot fights the Orks)
        ("client/NetworkView.Death.cs", "ExtrasCorpseHold"),      // NetworkView.ExtrasCorpseHold(Ragdoll, Vector3?, ref bool), before a Marine ragdoll is dropped (Musou Mode: the corpse floor holds it 10 s)
        ("client/NetworkView.Death.cs", "ExtrasDeathCause"),      // NetworkView.ExtrasDeathCause(KillView), in NoteDeathCause: melee-1221 M2 notes the killer's strike (heavy, stomp, charge) for the death fling
        ("client/NetworkView.Death.cs", "ExtrasDeathFling"),      // NetworkView.ExtrasDeathFling(PlayerState, KillView?, ref Vector3, ref string, ref bool), in ProcessDeaths after DeathKick: melee-1221 M2's throw replaces the push (client/Extras/MeleeOverhaul)
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostMap"),         // HostPanel.ExtrasHostMap(ref string?), before HostOptions (Musou Mode: --ashfall-layout field picks draft 11, tfw_war_field)
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostRowShown"),    // HostPanel.ExtrasHostRowShown(Control, ref bool), in Refresh: Warfront hides the Classic mode, map and bot rows
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostNote"),        // HostPanel.ExtrasHostNote(ref string), in RefreshNote: Warfront's own explainer
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostWeatherRow"),   // HostPanel.ExtrasHostWeatherRow(ref Control?), in the constructor beside the MAP row: the Classic weather selector (weather W3; client/Extras/Weather/HostPanel.Weather.cs)
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostFactionRow"),   // HostPanel.ExtrasHostFactionRow(ref Control?), in the constructor after the weather row: Warfront's faction row (Chaos Warfront C0 seam; dispatched to WarfrontHostFactionRow in client/Extras/HostPanel.Extras.cs)
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostWeather"),      // HostPanel.ExtrasHostWeather(ref string?), before HostOptions: the selector's choice becomes HostOptions.Weather and the server's --weather (weather W3)
        ("client/FrontEnd/HostPanel.cs", "ExtrasHostFaction"),      // HostPanel.ExtrasHostFaction(ref string?), before HostOptions: the row's forced army becomes HostOptions.WarfrontFaction and the server's --warfront-faction (Chaos Warfront C1)
        ("client/NetworkView.Scoreboard.cs", "ExtrasScoreboardNote"),   // NetworkView.ExtrasScoreboardNote(ref string), in BuildScoreboardFrame: the one line over the score plates (Classic weather, W3: the active preset and its phase)
        ("client/NetworkView.Scoreboard.cs", "ExtrasScoreboardTitle"),   // classic-ui-1210 M3: NetworkView.ExtrasScoreboardTitle(ref string), in BuildScoreboardFrame: the window's title (Warfront: WARFRONT; client/Extras/Warfront/Progression/NetworkView.WarfrontScoreboard.cs)
        ("client/NetworkView.Scoreboard.cs", "ExtrasScoreboardNamesLeft"),   // classic-ui-1210 M3 (owner 2026-12-11): NetworkView.ExtrasScoreboardNamesLeft(ref bool), in BuildScoreboardFrame: Warfront's names at the left by their icons (same file)
        ("client/NetworkView.Scoreboard.cs", "ExtrasScoreboardSection"),   // classic-ui-1210 M3: NetworkView.ExtrasScoreboardSection(ref float, ref Action?), in BuildScoreboardFrame: Warfront's PROGRESSION inside the window (same file)
        ("client/CharacterViewer.cs", "ExtrasPoseOverlay"),        // CharacterViewer.ExtrasPoseOverlay(), after the pose layers in ApplyStances and ApplyPose (Musou: the Librarian's procedural cast pose; nothing unless the viewer carries one)
        // Move fire (player feel item 1b M5, 2026-12-03; docs/added-content.md section 14): each implemented once in client/Extras/FirstShot/, a no-op unless SimConfig.MoveFire (Extended and Warfront).
        ("client/CharacterViewer.cs", "ExtrasMoveFireOverlay"),     // CharacterViewer.ExtrasMoveFireOverlay(), after ExtrasPoseOverlay in ApplyStances and ApplyPose: the firing arm turned at the shoulder onto the aim (only in the frame the view asked and the next, on the same pose)
        ("client/CharacterViewer.cs", "ExtrasPieceInstance"),      // melee overhaul M3: CharacterViewer.ExtrasPieceInstance(MeshInstance3D, AssetPiece), in AddPieces after each piece's instance: the cloth whip (Extras/MeleeOverhaul/Cloth)
        ("client/PieceCache.cs", "ExtrasPieceRead"),               // melee overhaul M3: PieceCache.ExtrasPieceRead(string, CharacterPiece, List<string>), on the read's worker: the cloth decode
        ("client/PieceCache.cs", "ExtrasPieceSurface"),            // melee overhaul M3: PieceCache.ExtrasPieceSurface(...), each model-space rigid (cloth) surface as built
        ("client/PieceCache.cs", "ExtrasPieceBuilt"),              // melee overhaul M3: PieceCache.ExtrasPieceBuilt(CharacterPiece, PieceAsset?), after the asset: the cloth whip's own mesh and skins
        ("client/NetworkView.cs", "ExtrasMoveFireLayers"),          // NetworkView.ExtrasMoveFireLayers(CharacterViewer, PlayerState, bool own, bool rush), after the rush, evade and flight poses: a firing pistol's aim pose, recoil and shoulder turn, any weapon's in the rush; the take-off's recoil
        ("client/NetworkView.cs", "ExtrasMoveFireRaise"),           // NetworkView.ExtrasMoveFireRaise(CharacterViewer, PlayerState, HipTrack, bool entering, bool fromAim, bool placed, ulong frame, ref bool snap, ref bool reapply), in HipStancePlace after placing: the snap, the stance-tolerance correction after a move, the reapply at the end of Place
        ("client/NetworkView.cs", "ExtrasMoveFireBodyFollow"),      // NetworkView.ExtrasMoveFireBodyFollow(PlayerState, bool inAction, bool planted, float dt, ref float followRate), in BodyYawCore before the body is stepped: batch 4, the first shot after a move turns a body that is not planted onto the aim
        ("client/NetworkView.cs", "ExtrasMoveFireHold"),            // NetworkView.ExtrasMoveFireHold(CharacterViewer, PlayerState, bool own), in Place after the movement's late layers: batch pistol-hop-arm-1206, the pistol arm held on the aim up to 2 s after a shot in the jump-pack hop
        ("client/NetworkView.Weapons.cs", "ExtrasMoveFireHoldPistol"),   // NetworkView.ExtrasMoveFireHoldPistol(PlayerState, ref bool), in SyncWeapons after HammerHoldsBothHands and before ExtrasExecutionPistolStowed: repair round 1 B2, a hammer carrier's pistol stays in the raised hand while the hop hold is live
        // Musou Mode's customizer (owner 2026-11-10; client/Extras/Musou/Customizer/): the top level Standard Marines / Librarian / Heretic in place of the factions, Musou only.
        ("client/Customizer/CreatorView.cs", "ExtrasTopLevel"),     // CreatorView.ExtrasTopLevel(ref bool), in BuildSideToggle: the Musou entries instead of the faction buttons
        ("client/Customizer/CreatorView.cs", "ExtrasRefresh"),      // CreatorView.ExtrasRefresh(bool, ref bool), at the start of Refresh: the Librarian's and the Heretic's pages
        ("client/Customizer/CreatorView.cs", "ExtrasRoleLabel"),    // CreatorView.ExtrasRoleLabel(string, ref string), the class tabs and rows: the Space Marine name alone
        ("client/Customizer/CreatorView.cs", "ExtrasOwnPage"),      // CreatorView.ExtrasOwnPage(ref bool), AddedPage: the Librarian's / Heretic's page hides the slot (no rename, copy, reset, clear; step keys work)
        ("client/NetworkView.Pickups.cs", "ExtrasPickupWalkOver"),
        ("client/NetworkView.DeathScreen.cs", "ExtrasDeathScreen"),   // death screen redesign (2026-12-01): a mode with its own death presentation (Musou Mode, Warfront) keeps the Classic death screen and its fade out   // the box prompt: added content that collects boxes by walking over them shows none (Warfront walk-over pickups, owner 2026-11-25)
        ("client/NetworkView.Loadout.cs", "ExtrasPickerBusy"),       // PickerBusy ors in an added content's own panel that takes the game's input (Warfront W5c: the card picker, the squad panel)
        ("client/NetworkView.cs", "ExtrasExit"),                    // NetworkView.ExtrasExit(), first in _ExitTree: weather clears its static link (WeatherClientLink) so no later view keeps the grade or the F6 section
        ("client/LightingGradeView.cs", "ExtrasGrade"),             // LightingGradeView.ExtrasGrade(ref LightingGrade), once a frame before the identity check: added content's weather look is multiplied into the player's lighting preset (weather W1)
        // visuals-overhaul-1213 A1 (docs/added-content.md section 20): the enhanced look, each implemented once in client/Extras/Visuals.
        ("client/VisualOverhaul.cs", "ExtrasOverhaulPart"),        // VisualOverhaul.ExtrasOverhaulPart(Part, ref bool), in PartOn: the enhanced look turns on the V1-V9 parts whose toggles are on
        ("client/MapLightingView.cs", "ExtrasLookOverrides"),      // MapLightingView.ExtrasLookOverrides(Dictionary), in MergeOverrides: the enhanced look's constants over V1-V9, under --look-set
        ("client/NetworkView.MapLoad.cs", "ExtrasMapLooking"),     // NetworkView.ExtrasMapLooking(string), in Stage2Visuals before the map is drawn and lit: the style resolved for this match
        ("client/NetworkView.MapLoad.cs", "ExtrasMapLooked"),      // NetworkView.ExtrasMapLooked(string, MapContent, CollisionWorld, MapScene?), after V1-V9: the far haze, grain and vignette
        ("client/PerfProbe.cs", "ExtrasPerfAb"),                   // PerfProbe.ExtrasPerfAb(string, bool, ref bool), in AbSet: --perf-ab visuals and haze (test aid)
        // lowpoly-mode-1213 B1 (docs/added-content.md section 21): the low-poly look's effect rules, each implemented once in client/Extras/LowPoly/FxPlayer.LowPoly.cs.
        ("client/FxPlayer.cs", "ExtrasEffectAllowed"),             // FxPlayer.ExtrasEffectAllowed(string, bool, ref bool), in Play after --fx-skip: the allow-list (decorative and ambient effects off)
        ("client/FxPlayer.cs", "ExtrasDecalAllowed"),              // FxPlayer.ExtrasDecalAllowed(bool, ref bool), called in FxPlayer.Decals.cs DrawDecal: no bullet holes or scorches (glow decals stay)
        ("client/FxPlayer.cs", "ExtrasFxLights"),                  // FxPlayer.ExtrasFxLights(ref int), in ApplyLights: the effects' pooled lights off
        ("client/MapView.cs", "ExtrasConfigureMapMesh"),      // Before attaching a batch: use the authored source archive, name and block to keep the thin TallRail corner intact in low-poly mode.
        ("client/NetworkView.Loading.cs", "ExtrasLoadingHold"),    // NetworkView.ExtrasLoadingHold(ref bool, ref string?), in UpdateLoadingScreen once connected: the loading screen held while the first low-poly models are built, with its stage line (client/Extras/LowPoly/NetworkView.LowPoly.cs)
        ("client/FrontEnd/OptionsView.cs", "ExtrasGraphicsRows"),   // OptionsView.ExtrasGraphicsRows(), after the Lighting preset row: added content's own graphics rows (weather W2: the storm lightning choice, REDUCED or FULL; client only)
        ("client/FrontEnd/OptionsView.cs", "ExtrasCaptureGraphicsOptions"),   // the visual choices at open or a successful Apply
        ("client/FrontEnd/OptionsView.cs", "ExtrasSaveGraphicsOptions"),      // the visual settings write on Apply and Revert
        ("client/FrontEnd/OptionsView.cs", "ExtrasInterfaceRows"),   // OptionsView.ExtrasInterfaceRows(), after the INTERFACE rows: added content's own interface rows (Warfront: RESET PROGRESSION, owner 2026-11-25; client only)
        ("client/DevToolsPanel.cs", "ExtrasPanelBuild"),            // DevToolsPanel.ExtrasPanelBuild(VBoxContainer), after the TIME section: added content's own section in the F6 panel (weather W1: the Weather buttons)
        ("client/DevToolsPanel.cs", "ExtrasPanelPress"),            // DevToolsPanel.ExtrasPanelPress(string, string, ref bool), the script words the panel does not know (weather:rain, weather:none, weather:follow)
        ("client/DevToolsPanel.cs", "ExtrasPanelSync"),             // DevToolsPanel.ExtrasPanelSync(), once per Sync: added content's section follows the server
        // devtools-god-custommap (protocol 95, 2026-11-28): the F6 panel's CUSTOM MAP row (the Mapmaker's saved map files) and the pick's server side; the dispatcher is client/Extras/DevToolsPanel.Extras.cs.
        ("client/DevToolsPanel.cs", "ExtrasPanelMapRows"),          // DevToolsPanel.ExtrasPanelMapRows(VBoxContainer), under the left column's MAP row: the Mapmaker's CUSTOM MAP row
        ("client/DevToolsPanel.cs", "ExtrasPanelOpened"),           // DevToolsPanel.ExtrasPanelOpened(), when the panel opens: the CUSTOM MAP row lists the maps folder again
        ("client/NetworkView.DevTools.cs", "ExtrasDevNextMap"),     // NetworkView.ExtrasDevNextMap(string), when DevState.NextMapFile changes: the rejoin loads exactly the picked file (client/Extras/Mapmaker)
        ("src/SmServer/GameServer.DevTools.cs", "ExtrasDevPickFile"),      // GameServer.ExtrasDevPickFile(int, byte, int, ref bool), DevCommandKind.PickMapFile: the Mapmaker's map-file pick (unhandled: refused)
        ("src/SmServer/GameServer.DevTools.cs", "ExtrasDevPoll"),          // GameServer.ExtrasDevPoll(), every Update with the tools on: the pick's file check, run off the tick, is finished here
        ("src/SmServer/GameServer.DevTools.cs", "ExtrasDevCanPickFiles"),  // GameServer.ExtrasDevCanPickFiles(ref bool), in DevStateNow: DevState.CanPickFiles (the panel shows the CUSTOM MAP row)
        ("src/SmServer/GameServer.DevTools.cs", "ExtrasCurrentMapFileFor"),   // GameServer.ExtrasCurrentMapFileFor(GameMode, ref string?, ref string?, ref bool), in CurrentMapFor (host rules M2): the Mapmaker map file being played and whether it offers the mode (GameServer.MapmakerDevPick.cs)
        ("client/NetworkView.Seize.cs", "ExtrasSpectateView"),      // SpectateCamera asks added content for its own spectator view first (Warfront W5c: a fallen player, a held joiner)
        ("client/Customizer/CreatorView.cs", "ExtrasStepCount"),    // CreatorView.ExtrasStepCount(ref int), the Librarian's five steps
        ("client/Customizer/CreatorView.cs", "ExtrasOpenStep"),     // CreatorView.ExtrasOpenStep(string, ref bool), OpenStep (the --step aid): an added page's own step names (Warfront: retainers)
        ("client/Customizer/CreatorView.cs", "ExtrasStepShown"),    // CreatorView.ExtrasStepShown(int, ref bool), StepShown: the marines' page adds SUPPORT after PERKS (Musou Mode)
        ("client/Customizer/CreatorView.cs", "ExtrasSupportRows"),  // CreatorView.ExtrasSupportRows(...), the SUPPORT step's rows (Musou Mode)
        ("client/Customizer/CreatorView.cs", "ExtrasOpenAppearance"),   // CreatorView.ExtrasOpenAppearance(ref bool), APPEARANCE...: the look the Librarian wears
        ("client/Customizer/CreatorView.cs", "ExtrasDeploy"),       // CreatorView.ExtrasDeploy(ref bool), DEPLOY: PLAY AS LIBRARIAN on his page
        ("client/Customizer/CreatorView.Armoury.cs", "ExtrasArmouryClasses"),   // the Armoury's class list: the Librarian's row first
        ("client/Customizer/CreatorView.Armoury.cs", "ExtrasArmouryDetail"),    // the Armoury's weapon row, tiles and slot cards on the Librarian's page
        ("client/Customizer/CreatorView.Armoury.cs", "ExtrasArmouryBadge"),     // the mode badge: MUSOU
        ("client/Customizer/CustomizerServices.cs", "ExtrasFactions"),   // CustomizerServices.ExtrasFactions(ref List<(string, string)>), the factions offered: the Space Marines alone in Musou
        ("client/Customizer/CustomizerServices.cs", "ExtrasProfileView"),   // CustomizerServices.ExtrasProfileView(ref IProfileView?), the profile view: Musou's own loadout slots (musou/loadout-slots)
        ("client/Customizer/CustomizerServices.cs", "ExtrasLoaded"),   // CustomizerServices.ExtrasLoaded(), the end of the services' load: Musou's own configuration is read before LoadTask completes (W1)
        ("client/Customizer/CustomizerServices.cs", "ExtrasConfig"),   // CustomizerServices.ExtrasConfig(ref SimConfig?), the configuration a Join is planned with: Musou's own, which lists its arsenal (W1, the autocannon)
        ("client/Customizer/PreviewStage.cs", "ExtrasDress"),       // PreviewStage.ExtrasDress(ref Func<ResolvedAppearance, ResolvedAppearance>?, ref string), in CreateModel: the Librarian's armour
        ("client/Customizer/PreviewStage.cs", "ExtrasWeapons"),     // PreviewStage.ExtrasWeapons(ref string?, ref string?, ref string?, ref bool), in ConfigureWeapons: his force sword in hand, no gun
        ("client/Customizer/PreviewStage.cs", "ExtrasReadyPose"),   // PreviewStage.ExtrasReadyPose(string?, string?, ref bool), in ConfigureWeapons: an added weapon (claw, spear, autocannon) shows in the ready stance, drawn
        ("client/FrontEnd/FrontEndView.cs", "ExtrasPreviewScript"),   // FrontEndView.ExtrasPreviewScript(), per frame after the scripted views: the weapon cycle test aid (--preview-weapon-cycle: chooses the added weapons in turn and checks the preview draws each; client/Extras/Musou/Customizer/FrontEndView.WeaponCycle.cs)
        ("client/FrontEnd/FrontEndView.cs", "ExtrasMenuScreen"),   // FrontEndView.ShowMenuPage: --menu-screen tfw-... screenshot aids for the Musou menu pages (ui/overhaul)
        ("client/FrontEnd/FrontEndView.cs", "ExtrasScreenshotHold"),  // FrontEndView.ExtrasScreenshotHold(ref bool), in ReadyForScreenshot: the shot waits for that cycle
        ("client/FrontEnd/FrontEndView.cs", "ExtrasShowEntry"),       // FrontEndView.ExtrasShowEntry(), the WARFRONT row's press and --menu-screen warfront (client/Extras/FrontEndView.Extras.cs)
        ("client/FrontEnd/FrontEndView.cs", "ExtrasMenuRows"),        // FrontEndView.ExtrasMenuRows(UiKit.MenuPage), in BuildPages for added content: Warfront's WARFRONT row, first (Musou Mode's old place) (W16; client/Extras/FrontEndView.Extras.cs)
        // W0, Musou's arsenal (docs/new-weapons-design.md section 8: the autocannon, lightning claw, power spear and Remote Detonators, Musou only); each does nothing without Musou's content
        // (the Remote Detonators' sm_mp_eq_demolition_charge is an install name, so the name alone never decides).
        ("src/SmContent/MpClasses.cs", "ExtrasMeleeMap"),           // static MpClasses.ExtrasMeleeMap(string, ref WeaponMap?), in MeleeMapFor when no data map matches: an added melee weapon on a data weapon's map
        ("src/SmSim/Loadout.cs", "ExtrasWieldsHammer"),             // static Loadouts.ExtrasWieldsHammer(SimConfig, string, ref bool), in WieldsHammer when no data hammer matches: the spear takes the hammer's rules
        ("src/SmSim/BotLoadouts.cs", "ExtrasPresets"),              // static BotLoadouts.ExtrasPresets(SimConfig, List<BotPreset>), in ClassicAll: the autocannon's Outrider bot preset (Extended only)
        ("src/SmSim/Tuning/TuneCatalog.cs", "ExtrasTuneRows"),       // tuning-panel M1-T1: static TuneCatalog.ExtrasTuneRows(List<TuneRow>), in Default: added content's tuning rows (src/SmSim/Extras/Tuning/TuneCatalog.Extras.cs; none in M1)
        ("src/SmContent/PerkCatalog.cs", "ExtrasItems"),            // PerkCatalog.ExtrasItems(ContentExtras, ref PerkCatalog), in For: the customizer rows of a content profile (Musou only)
        ("client/WeaponRig.cs", "ExtrasWeaponModel"),               // WeaponRig.ExtrasWeaponModel(HandRole, string, WeaponAssets, ref attachment, ref asset, ref bool), in AddItem when the catalogue has no held model
        ("client/NetworkView.Grenades.cs", "ExtrasThrownVisual"),   // NetworkView.ExtrasThrownVisual(ThrownSpec, ref ProjectileVisual?), in GrenadeModel: a thrown item drawn with another package's model
        ("client/NetworkView.Grenades.cs", "ExtrasThrownDetonated"),   // NetworkView.ExtrasThrownDetonated(ProjectileView), called in NetworkView.cs for every thrown detonation: W4 starts the Remote Detonators' ring (Musou only)
        ("client/NetworkView.GrenadeFx.cs", "ExtrasSmokeDemoHold"),   // GrenadeDemoInput: opt-in input hold for the Classic Extended smoke fixture.
        // stims-1213 T3 (Classic Extended's smoke grenade; implemented once in client/Extras/AddedEquipment/NetworkView.AddedEquipment.cs, returning at once outside Classic Extended):
        ("client/NetworkView.Grenades.cs", "ExtrasDetonationFx"),   // NetworkView.ExtrasDetonationFx(ProjectileView, ref bool), in NetworkView.cs before a detonation's sound and effects: the smoke grenade's pop, hiss and no frag blast
        ("client/NetworkView.cs", "ExtrasFoeHidden"),               // NetworkView.ExtrasFoeHidden(PlayerState, ref bool), at the crosshair ray: an enemy behind or in smoke gets no red crosshair, name or bar
        ("client/NetworkView.BotBrain.cs", "ExtrasSightBlocked"),   // NetworkView.ExtrasSightBlocked(Vector3, Vector3, ref bool), the bot adapter's IBotWorldView.SightBlocked: smoke blocks a bot's sight
        ("client/NetworkView.cs", "ExtrasKeepAbsent"),              // stims-1213 T4: NetworkView.ExtrasKeepAbsent(int, ref bool), where missing remotes are freed: an enemy hidden by his stealth field is hidden, not freed
        ("client/Customizer/CreatorView.Armoury.cs", "ExtrasItemPicture"),   // stims-1213 T6: CreatorView.ExtrasItemPicture(string, ref Texture2D?), in ArmIcon: the added items' own pictures
        ("client/Hud/Hud.Fidelity.cs", "ExtrasEquipmentState"),      // stims-1213 T6: Hud.ExtrasEquipmentState(ref Texture2D?, ref int, ref string?, ref float, ref float), the equipment column's picture, count and timer (movie box and the M44 box)
        ("src/SmContent/AnimationAlias.cs", "ExtrasAnimationAlias"),   // static AnimationAlias.ExtrasAnimationAlias(ref string), in Of: the data weapon an added one borrows its animations from
        ("src/SmContent/Customization/AppearanceResolver.cs", "ExtrasWornAs"),   // static AppearanceResolver.ExtrasWornAs(ref string), in WornAs: the autocannon wears the heavy bolter's class overrides (its backpack; owner 2026-11-11)
        ("src/SmContent/Customization/ProfileView.cs", "ExtrasSetCatalog"),   // static ProfileViews.ExtrasSetCatalog(string, ref CustomizationCatalog), in SetCatalog: Musou's set is read with Musou's catalogue
        ("client/NetworkView.MeleeLock.cs", "ExtrasMeleeClip"),   // NetworkView.ExtrasMeleeClip(string, bool, int, ref string?, ref float), in OwnStrikeClip: the animation seam, a strike's custom clip (the claw's and the spear's, once approved)
        // W0b (lead 2026-11-10): presentation by source and the pack moves' clip speed; each asks the match's content (Musou) as well as the name.
        ("client/NetworkView.Presentation.cs", "ExtrasPresentationSources"),   // NetworkView.ExtrasPresentationSources(string, ref IReadOnlyList<string>?), in PresentationSources: the install files an added weapon shows (catalogues and name rules)
        ("client/NetworkView.Presentation.cs", "ExtrasSoundSources"),   // NetworkView.ExtrasSoundSources(string, ref IReadOnlyList<string>?), in SoundSources: the install files an added weapon SOUNDS as when they are not its effects' files (the autocannon: the Stalker Bolter, owner 2026-11-10)
        ("client/NetworkView.Presentation.cs", "ExtrasEffectNames"),   // NetworkView.ExtrasEffectNames(string, ref IReadOnlyDictionary<string, string>?), in EffectNames: other effects in place of an added weapon's source's (the autocannon's loyalist flash and tracer, owner 2026-11-10)
        ("client/NetworkView.Presentation.cs", "ExtrasMoveClipSpeed"),   // NetworkView.ExtrasMoveClipSpeed(string, ref float), in MoveClipSpeed: the charge's and the pack's moves at the claw's / spear's clip speed
        ("client/NetworkView.Presentation.cs", "ExtrasShooterEffects"),   // NetworkView.ExtrasShooterEffects(int, string, ref string), in EffectsWargear (shots, launches, stop smoke): the Havoc's autocannon plays its Chaos twin's effects (owner 2026-11-11)
        ("client/NetworkView.HipFire.cs", "ExtrasHipRecoil"),   // NetworkView.ExtrasHipRecoil(CharacterViewer, PlayerState, HipTrack, ref bool), at the start of HipRecoil: the autocannon's kick in place of the heavy bolter's clip (owner 2026-11-11)
        ("client/Hud/Hud.Movie.cs", "ExtrasReticle"),               // Hud.ExtrasReticle(string, ref ReticleSpec?), in DrawMovieReticle: the autocannon's own movie reticle (Hud.Content = Musou)
        ("client/Hud/Hud.Fidelity.cs", "ExtrasWeaponBox"),          // Hud.ExtrasWeaponBox(string, bool, ref WeaponBoxSpec?), in DrawMovieWeaponBox: the autocannon's ammunition display (Hud.Content = Musou)
    ];

    /// <summary>
    /// W0, Musou's arsenal (docs/new-weapons-design.md section 8): the call sites W1 to W4 rely on, pinned so a change that drops one fails here (file, text of a non-comment line). The Musou ones
    /// call the no-op partial methods of <c>src/SmSim/Extras/Musou/Arsenal/World.Arsenal.cs</c>; the core ones read the clip-speed factor, the animation alias and the content's catalogue.
    /// </summary>
    static readonly (string File, string Call)[] ArsenalCallSites =
    [
        ("src/SmContent/Extras/GameplayTuning.Extras.cs", "Arsenal.Append("),
        ("src/SmSim/Extras/Musou/World.MusouCombat.cs", "ArsenalCleave("),
        ("src/SmSim/Extras/Musou/World.MusouCombat.cs", "ArsenalProjectileMeets("),
        ("src/SmSim/Extras/Musou/Campaign/World.TfwMeks.cs", "ArsenalProjectileMeets("),
        ("src/SmSim/Extras/Musou/Campaign/World.TfwMelee.cs", "ArsenalShotBlast("),
        ("src/SmSim/Extras/Musou/World.Musou.cs", "ArsenalJump("),
        ("src/SmSim/Extras/Musou/World.Musou.cs", "ArsenalStep("),
        ("src/SmSim/Extras/Musou/Campaign/World.TfwSupply.cs", "ArsenalRefillSeconds("),
        ("src/SmContent/MeleeTuning.cs", "speed *= weapon.ClipSpeed"),
        ("client/NetworkView.MeleeLock.cs", "time * MeleeClipSpeed(s)"),
        ("client/NetworkView.MeleeLock.cs", "OwnStrikeClip(s, time)"),
        ("client/NetworkView.cs", "AnimationAlias.Of(combo.Wargear)"),
        ("client/NetworkView.Reactions.cs", "AnimationAlias.Of(combo.Wargear)"),
        ("src/SmContent/HipFireAnimations.cs", "AnimationAlias.Of("),
        ("src/SmContent/LocomotionAnimations.cs", "AnimationAlias.Of("),
        ("src/SmContent/ReloadAnimations.cs", "AnimationAlias.Of("),
        ("src/SmContent/UpperBodyAnimations.cs", "AnimationAlias.Of("),
        ("client/NetworkView.MeleeFlow.cs", "AnimationAlias.Of("),
        ("client/Customizer/CustomizerServices.cs", "data.For(content)"),
        ("client/NetworkView.Sound.cs", "SoundSourceMap()"),        // W1b: the sound triggers loaded with an added weapon's sound source (the autocannon as the Stalker Bolter)
        ("client/NetworkView.Sound.cs", "SoundNameOf(wargear)"),    // W1b: the hit confirm by the sound source's name
        ("client/NetworkView.Fx.cs", "EffectNameMap()"),            // W1c: the effect catalogue loaded with an added weapon's effect renames (the loyalist flash, tracer and impact)
        // The autocannon pass 2 (owner 2026-11-11): the shooter's race picks the autocannon's effects (the Havoc's Chaos twin) for the own and the others' shots, the launch and the stop smoke.
        ("client/NetworkView.Fx.cs", "FxWeapon(EffectsWargear(_client!.PlayerId, weapon.Name))"),
        ("client/NetworkView.Fx.cs", "FxWeapon(EffectsWargear(shot.Shooter, spec.Name))"),
        ("client/NetworkView.Fx.cs", "_catalogue.Weapon(EffectsWargear(id, _config.Weapons[weapon].Name))"),
        ("client/NetworkView.Barrel.cs", "FxWeapon(EffectsWargear(shooter.PlayerId, spec.Name))"),
        ("src/SmSim/Combat.cs", "if (!freeAmmo && !c.EndlessClip(w)) clip -="),   // the autocannon pass 2: Musou's autocannon spends no round (ExtrasEndlessClip)
        // W0b: the catalogues read with the sources, the name rules by the source's name, the hammer's air slash, charge and grip by the alias, the pack moves' clip speed.
        ("client/NetworkView.Fx.cs", ".WithSources(sources)"),
        ("client/NetworkView.Fx.cs", ".WithEffectNames(effectNames)"),   // W1c: the effect catalogue with the added weapons' renamed effects
        ("client/NetworkView.Sound.cs", ".WithSources(sources)"),
        ("client/NetworkView.MeleeFx.cs", "PresentedAs(MeleeWargear(s))"),
        ("client/NetworkView.Sound.Melee.cs", "PresentedAs(wargear)"),
        ("client/NetworkView.MeleeHitSound.cs", "PresentedAs(MeleeWargear(attacker))"),
        ("client/NetworkView.HammerSwing.cs", "HammerSlashPose.IsHammer(AnimationAlias.Of(w))"),   // HammerSlash: the spear's air slash is the hammer's own clip
        ("client/NetworkView.HammerSwing.cs", "string named = AnimationAlias.Of(wargear);"),   // HammerStrideScale (--old-strike-legs): the spear strides as the hammer
        ("client/NetworkView.MeleeFlow.cs", "!AnimationAlias.Of(w).Contains(\"_2hand_\", StringComparison.OrdinalIgnoreCase) || !clip.StartsWith(\"SM_BUL_Hit_M_\""),   // HammerRush: the spear's charge is the hammer's sprint attack
        ("client/NetworkView.MeleeFlow.cs", "!AnimationAlias.Of(w).Contains(\"_2hand_\", StringComparison.OrdinalIgnoreCase)) return false;"),   // HammerHoldsBothHands: the spear holsters the pistol (W3)
        ("client/NetworkView.cs", "AnimationAlias.Of(twoHand).Contains(\"_2hand_\""),   // the transition probe's two-handed flag
        ("client/NetworkView.cs", "MoveClipSpeed(state)"),
        ("client/NetworkView.Jump.cs", "MoveClipSpeed(s)"),
        ("client/NetworkView.Feel.cs", "MoveClipSpeed(s)"),
        ("client/NetworkView.cs", "_hudView.Content = "),
    ];

    /// <summary>
    /// Hooks that are delegate properties rather than partial methods (added content sets them; null, the default, changes nothing): (file, text of the declaration or the marked call). A pinned one
    /// that is gone fails here; a call must carry the <c>// EXTRAS-HOOK</c> marker.
    /// </summary>
    static readonly (string File, string Text, bool Call)[] PropertyHooks =
    [
        ("src/SmNet/GameClient.Bodies.cs", "public Func<PlayerState, uint, PlayerState>? ExtrasCarry { get; set; }", false),   // the Musou powerups (2026-11-10): Rapid Fire's PlayerState.FireBoostLeft at a reconcile
        ("src/SmNet/GameClient.cs", "if (ExtrasCarry is { } carry) mine = carry(mine, s.ServerTick);", true),                   // in the reconcile, after Stims.Carry, before the replay
        // Executions X1 (2026-11-25): the own prediction's locked input and alignment pin, in the first prediction and in every replay (X3/X6 set them; null without the executions flag).
        ("src/SmNet/GameClient.Bodies.cs", "public Func<PlayerInput, uint, PlayerInput>? ExtrasPredictInput { get; set; }", false),
        ("src/SmNet/GameClient.Bodies.cs", "public Func<PlayerState, uint, PlayerState>? ExtrasPin { get; set; }", false),
        ("src/SmNet/GameClient.cs", "if (ExtrasPredictInput is { } executionInput) predictedInput = executionInput(predictedInput, Tick);", true),
        ("src/SmNet/GameClient.cs", "if (ExtrasPin is { } executionPin) Predicted = executionPin(Predicted, Tick);", true),
        ("src/SmNet/GameClient.cs", "if (ExtrasPredictInput is { } replayExecutionInput) replayInput = replayExecutionInput(replayInput, tick);", true),
        ("src/SmNet/GameClient.cs", "if (ExtrasPin is { } replayPin) state = replayPin(state, tick);", true),
        ("src/SmNet/GameClient.Responsive.cs", "if (ExtrasPredictInput is { } aheadExecutionInput) aheadInput = aheadExecutionInput(aheadInput, Tick + 1);", true),   // executions X3 (X1 review): the speculative tick locks as the prediction
        ("src/SmNet/GameClient.Responsive.cs", "if (ExtrasPin is { } aheadPin) next = aheadPin(next, Tick + 1);", true),
        ("client/NetworkView.Seize.cs", "bool ExtrasSpectateWanted(PlayerState me) {", true),   // Warfront W5c: asks the spectator-view hook whether it set a view (null without added content)
        ("client/NetworkView.Spectate.cs", "if (ExtrasSpectateWanted(me) && SpectateFollow(", true),   // FollowCamera: the added content's spectator view before the death camera (a no-op without added content)
        // Executions X6 (2026-11-25): each piece mesh surface named after its install material, so the overshield shell (client/Extras/Executions/OvershieldShell.cs, OvershieldCoverage) can leave cloth out.
        ("client/PieceCache.cs", "mesh.SurfaceSetName(index, surface.Material?.Name ?? \"\");", true),
        // Executions re-review (2026-11-25): the worn wargear's attachment nodes carry WeaponRig.WornPackMeta, so the overshield shell covers the jump pack whole (owner: the jump pack is covered).
        ("client/WeaponRig.cs", "if (pack) node.SetMeta(WornPackMeta, true);", true),
    ];

    /// <summary>
    /// Files that may test <c>SM_EXTRAS</c> in a preprocessor condition: the switch itself, and the composition roots should they ever need it
    /// (none does yet; everything else asks <c>ContentExtras.Compiled</c>).
    /// </summary>
    static readonly HashSet<string> SymbolFiles =
    [
        "src/SmSim/ContentExtras.cs",
        "src/SmServer/Program.cs",
        "src/SmTool/Program.cs",
    ];

    /// <summary>The project namespaces whose <c>.Extras</c> sub-namespaces hold added content.</summary>
    static readonly Regex ExtrasNamespace = new(@"\b(SmSim|SmContent|SmNet|SmServer|SmTool|SmFormats|SmClient)\s*\.\s*Extras\b", RegexOptions.Compiled);
    /// <summary>A bare <c>Extras.Feature.X</c> (not after a dot or a word: so not <c>Config.Extras.HasFlag</c>), or <c>using</c> / <c>namespace</c> of <c>Extras.Feature</c>.</summary>
    static readonly Regex BareExtrasNamespace = new(@"(?<![\w.])Extras\s*\.\s*[A-Z]\w*\s*\.\s*[A-Za-z_]|^\s*(global\s+)?using\s+(static\s+)?(\w+\s*=\s*)?Extras\s*\.|^\s*namespace\s+Extras\b", RegexOptions.Compiled);
    static readonly Regex HookDeclaration = new(@"\bpartial\s+[\w<>\[\]?.,]+\s+(Extras\w*)\s*\(", RegexOptions.Compiled);
    /// <summary>A call of an <c>Extras*</c> method; not a type's construction or declaration (<c>new ExtrasUpdate(</c>, <c>record ExtrasUpdate(</c>: E3's envelope types).</summary>
    static readonly Regex HookCall = new(@"(?<![\w])(?<!\b(new|record|class|struct|interface)\s+)Extras[A-Z]\w*\s*\(", RegexOptions.Compiled);
    static readonly Regex SymbolCondition = new(@"^\s*#\s*(if|elif)\b.*\bSM_EXTRAS\b", RegexOptions.Compiled);

    static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "SmReimpl.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new DirectoryNotFoundException("SmReimpl.slnx not found above the test assembly");
    }

    /// <summary>Every source file (relative path with forward slashes, lines), build output and Godot's cache left out.</summary>
    static List<(string Path, string[] Lines)> Sources()
    {
        string root = RepoRoot();
        var files = new List<(string, string[])>();
        foreach (string top in new[] { "src", "client", "tests" })
        {
            string dir = Path.Combine(root, top);
            if (!Directory.Exists(dir)) continue;
            foreach (string file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Split('/').Any(part => part is "bin" or "obj" or ".godot")) continue;
                if (rel == "tests/SmNet.Tests/ExtrasBoundaryTests.cs") continue;   // this file names the patterns
                files.Add((rel, File.ReadAllLines(file)));
            }
        }
        return files;
    }

    static bool InExtras(string rel) => rel.Split('/').Contains("Extras");
    static bool IsComment(string line) => line.TrimStart().StartsWith("//", StringComparison.Ordinal);

    [Fact]
    public void The_scan_sees_the_source_and_the_known_hooks()
    {
        var sources = Sources();
        Assert.True(sources.Count > 300, $"only {sources.Count} files scanned");
        var declared = sources.SelectMany(s => s.Lines.Select(l => (s.Path, Match: HookDeclaration.Match(l))).Where(x => x.Match.Success))
            .Select(x => (x.Path, x.Match.Groups[1].Value)).ToHashSet();
        foreach (var hook in Hooks) Assert.Contains(hook, declared);   // a pinned hook that is gone (renamed or moved) fails here: update Hooks
        Assert.Contains(sources, s => s.Path == "src/SmSim/ContentExtras.cs" && s.Lines.Any(l => SymbolCondition.IsMatch(l)));
    }

    [Theory]
    [InlineData("using SmSim.Extras.Gore;", true)]
    [InlineData("var g = SmContent.Extras.Gore.GoreTuning.Load(dir);", true)]
    [InlineData("using Extras.Gore;", true)]
    [InlineData("using G = Extras.Gore.GoreSpec;", true)]
    [InlineData("namespace Extras.Gore;", true)]
    [InlineData("var spec = Extras.Gore.GoreSpec.Default;", true)]
    [InlineData("if (Config.Extras.HasFlag(ContentExtras.Gore)) return;", false)]
    [InlineData("if (Extras.HasFlag(ContentExtras.Orks)) return;", false)]
    [InlineData("w.Write((uint)Extras); w.Write(ContentExtras.WireVersion);", false)]
    [InlineData("var e = tuning.Config.Extras;", false)]
    public void The_namespace_patterns_tell_namespaces_from_member_access(string line, bool flagged) =>
        Assert.Equal(flagged, ExtrasNamespace.IsMatch(line) || BareExtrasNamespace.IsMatch(line));

    [Theory]
    [InlineData("ExtrasSend();", true)]
    [InlineData("        ExtrasHash(w);", true)]
    [InlineData("this.ExtrasFrame(delta);", true)]
    [InlineData("var u = new ExtrasUpdate(5, [(1, [])]);", false)]
    [InlineData("public sealed record ExtrasUpdate(uint ServerTick, (byte Tag, byte[] Payload)[] Sections) : Message", false)]
    [InlineData("public readonly record struct ExtrasSection(uint ServerTick, byte Tag, byte[] Payload);", false)]
    [InlineData("var q = client.TakeExtras();", false)]
    [InlineData("server.SendExtras(update);", false)]
    public void The_hook_call_pattern_tells_hook_calls_from_the_envelope_types(string line, bool flagged) =>
        Assert.Equal(flagged, HookCall.IsMatch(line));

    [Fact]
    public void No_core_file_names_an_extras_namespace()
    {
        var offenders = Sources().Where(s => !InExtras(s.Path))
            .SelectMany(s => s.Lines.Select((l, i) => (s.Path, Line: i + 1, Text: l))
                .Where(x => !IsComment(x.Text) && (ExtrasNamespace.IsMatch(x.Text) || BareExtrasNamespace.IsMatch(x.Text))))
            .Select(x => $"{x.Path}({x.Line}): {x.Text.Trim()}").ToList();
        Assert.True(offenders.Count == 0, "added-content namespaces named outside an Extras/ folder:\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void Hooks_are_declared_only_as_pinned_and_called_with_the_marker()
    {
        var sources = Sources().Where(s => !InExtras(s.Path)).ToList();
        var declared = sources
            .SelectMany(s => s.Lines.Select((l, i) => (s.Path, Line: i + 1, Text: l, Match: HookDeclaration.Match(l))).Where(x => !IsComment(x.Text) && x.Match.Success))
            .Where(x => !Hooks.Contains((x.Path, x.Match.Groups[1].Value)))
            .Select(x => $"{x.Path}({x.Line}): {x.Text.Trim()}").ToList();
        Assert.True(declared.Count == 0, "Extras* hooks declared in core code that are not pinned (add (file, hook) to Hooks with a note):\n" + string.Join("\n", declared));
        var unmarked = sources
            .SelectMany(s => s.Lines.Select((l, i) => (s.Path, Line: i + 1, Text: l)))
            .Where(x => !IsComment(x.Text) && !HookDeclaration.IsMatch(x.Text) && HookCall.IsMatch(x.Text) && !x.Text.Contains("// EXTRAS-HOOK", StringComparison.Ordinal))
            .Select(x => $"{x.Path}({x.Line}): {x.Text.Trim()}").ToList();
        Assert.True(unmarked.Count == 0, "Extras* hook calls without the // EXTRAS-HOOK marker:\n" + string.Join("\n", unmarked));
    }

    /// <summary>
    /// Move fire batch 4 (review): the body-turn hook's call in <c>BodyYawCore</c> and the step that reads its rate, pinned (file, text of a non-comment line), so a change that drops the call
    /// or steps the body with the constant again fails here (the hook is a partial method: dropping its call still compiles).
    /// </summary>
    static readonly (string File, string Call)[] MoveFireCallSites =
    [
        ("client/NetworkView.TurnInPlace.cs", "ExtrasMoveFireBodyFollow(s, TurnInAction(s, throwTime), canTwist, dt, ref followRate)"),
        ("client/NetworkView.TurnInPlace.cs", "BodyMaxTwist, followRate,"),
        ("client/NetworkView.HipFire.cs", "ExtrasMoveFireRaise(character, s, t, entering, fromAim, placed, frame, ref snap, ref reapply)"),
        // Review S1: the raise snap and the body turn read a real shot (MoveFireAim.ShotFrame), not ShotAt, which a held charge renews every frame.
        ("client/Extras/FirstShot/NetworkView.MoveFire.cs", "bool firedThisFrame = MoveFireAim.ShotFrame(OldPostMoveYawArg, t.ShotAt, t.RecoilAt, _connectedFor);"),
        ("client/Extras/FirstShot/NetworkView.MoveFire.cs", "MoveFireAim.RaiseSnap(raise, OldFirstShotBlendArg, fromAim, entering, t.HipFrame, frame, firedThisFrame, afterMove)"),
        ("client/Extras/FirstShot/NetworkView.MoveFire.cs", "MoveFireAim.BodyFollowRate(OldPostMoveYawArg, MoveFireAim.ShotFrame(OldPostMoveYawArg, t.ShotAt, t.RecoilAt, _connectedFor), afterMove, inAction, planted, dt, followRate)"),
        // Review S2: the stance correction's weight carries the window's fade.
        ("client/Extras/FirstShot/NetworkView.MoveFire.cs", "MoveFireWeight(s) * MoveFireAim.AfterMoveRamp(sinceMove, OldPostMoveYawArg)"),
        // Batch pistol-hop-arm-1206: the hop hold is laid over the movement after the late layers and before the end-of-placement reapply that reads its first frame.
        ("client/NetworkView.cs", "ExtrasMoveFireHold(character, state, own);"),
        // Repair round 1 (B2): the hold keeps a hammer carrier's pistol in hand, after the hammer's stow and before the executions' own stow, which wins.
        ("client/NetworkView.Weapons.cs", "ExtrasMoveFireHoldPistol(state, ref stowPistol);"),
    ];

    [Fact]
    public void The_move_fire_call_sites_are_in_place()
    {
        var sources = Sources().ToDictionary(s => s.Path, s => s.Lines);
        var missing = MoveFireCallSites.Where(c => !sources.TryGetValue(c.File, out var lines) || !lines.Any(l => !IsComment(l) && l.Contains(c.Call, StringComparison.Ordinal)))
            .Select(c => $"{c.File}: {c.Call}").ToList();
        Assert.True(missing.Count == 0, "move fire's call sites are gone (batch 4: the body turn after a move relies on them): " + string.Join("; ", missing));
    }

    [Fact]
    public void The_arsenals_call_sites_are_in_place()
    {
        var sources = Sources().ToDictionary(s => s.Path, s => s.Lines);
        var missing = ArsenalCallSites.Where(c => !sources.TryGetValue(c.File, out var lines) || !lines.Any(l => !IsComment(l) && l.Contains(c.Call, StringComparison.Ordinal)))
            .Select(c => $"{c.File}: {c.Call}").ToList();
        Assert.True(missing.Count == 0, "the arsenal's call sites are gone (W1 to W4 rely on them; update ArsenalCallSites only with the design):\n" + string.Join("\n", missing));
        // Every no-op partial of World.Arsenal.cs is called from one of the pinned sites.
        var declared = sources["src/SmSim/Extras/Musou/Arsenal/World.Arsenal.cs"].Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^\s*partial\s+void\s+(Arsenal\w+)\s*\("))
            .Where(m => m.Success).Select(m => m.Groups[1].Value + "(").ToList();
        Assert.Equal(6, declared.Count);
        foreach (var call in declared) Assert.Contains(ArsenalCallSites, c => c.Call == call);
    }

    [Fact]
    public void The_property_hooks_are_in_place_and_their_calls_marked()
    {
        var sources = Sources().ToDictionary(s => s.Path, s => s.Lines);
        foreach (var (file, text, call) in PropertyHooks)
        {
            Assert.True(sources.TryGetValue(file, out var lines), $"{file} is gone");
            var found = lines!.Where(l => !IsComment(l) && l.Contains(text, StringComparison.Ordinal)).ToList();
            Assert.True(found.Count == 1, $"{file}: {text} found {found.Count} times (update PropertyHooks only with the hook)");
            if (call) Assert.Contains("// EXTRAS-HOOK", found[0], StringComparison.Ordinal);
        }
        // ExtrasCarry is read nowhere else in core code, and set only by added content.
        var others = Sources().Where(s => !InExtras(s.Path) && !s.Path.StartsWith("tests/", StringComparison.Ordinal))
            .SelectMany(s => s.Lines.Select((l, i) => (s.Path, Line: i + 1, Text: l)))
            .Where(x => !IsComment(x.Text) && x.Text.Contains("ExtrasCarry", StringComparison.Ordinal) && !PropertyHooks.Any(h => h.File == x.Path && x.Text.Contains(h.Text, StringComparison.Ordinal)))
            .Select(x => $"{x.Path}({x.Line}): {x.Text.Trim()}").ToList();
        Assert.True(others.Count == 0, "ExtrasCarry used in core code outside its pinned lines:\n" + string.Join("\n", others));
    }

    [Fact]
    public void The_build_symbol_is_tested_only_in_the_switch_and_the_composition_roots()
    {
        var offenders = Sources()
            .SelectMany(s => s.Lines.Select((l, i) => (s.Path, Line: i + 1, Text: l)).Where(x => SymbolCondition.IsMatch(x.Text)))
            .Where(x => !SymbolFiles.Contains(x.Path))
            .Select(x => $"{x.Path}({x.Line}): {x.Text.Trim()}").ToList();
        Assert.True(offenders.Count == 0, "SM_EXTRAS tested outside ContentExtras.cs and the composition roots (use ContentExtras.Compiled):\n" + string.Join("\n", offenders));
    }

    [Fact]
    public void The_melee_overhauls_contract_section_names_its_hooks_core_changes_and_switches()
    {
        // melee-1221 repair g2 (review-1 R5): docs/added-content.md section 26 records M1, M2 and M3, so the added content can be split off from its contract alone.
        string doc = File.ReadAllText(Path.Combine(RepoRoot(), "docs", "added-content.md"));
        int start = doc.IndexOf("\n## 26. ", StringComparison.Ordinal);
        Assert.True(start >= 0, "no section 26");
        int end = doc.IndexOf("\n## ", start + 5, StringComparison.Ordinal);
        string section = end < 0 ? doc[start..] : doc[start..end];
        string[] melee = ["ExtrasMeleeClockScale", "ExtrasMeleePush", "ExtrasDeathCause", "ExtrasDeathFling", "ExtrasPieceInstance", "ExtrasPieceRead", "ExtrasPieceSurface", "ExtrasPieceBuilt"];
        foreach (string hook in melee)
        {
            Assert.Contains(Hooks, h => h.Hook == hook);   // pinned
            Assert.True(section.Contains(hook, StringComparison.Ordinal), $"section 26 does not name {hook}");
        }
        foreach (string piece in new[] { "--old-melee", "--no-death-fling", "--no-cloth-whip", "Ragdoll.Start", "PieceCache", "DcmCloth", "cloth-dump", "LightPush", "Warfront" })
            Assert.True(section.Contains(piece, StringComparison.Ordinal), $"section 26 does not name {piece}");
    }
}
