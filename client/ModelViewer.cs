using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmContent;
using SmClient.Customizer;
using SmClient.FrontEnd;
using Num = System.Numerics;

namespace SmClient;

/// <summary>
/// M2 viewer: shows one original static model from the user's install with its original diffuse textures.
/// User arguments (after "--"): --game-dir &lt;dir&gt;, --archive &lt;path under the game folder&gt;, --mesh &lt;name&gt;,
/// With neither --archive nor --mesh, shows the animated multiplayer Space Marine (see CharacterViewer: --anim, --time).
/// --stance &lt;low|mid|high|t&gt; (test aid) shows a blended stance of the character viewer (CharacterViewer.Stance).
/// --paint &lt;scheme&gt; (test aid) paints the armour with another scheme of the install (e.g. sm_blood_angels, csm_alpha_legion) instead of the side default.
/// --focus &lt;material&gt; (frame only the triangles using that material, seen from their front),
/// --screenshot &lt;file.png&gt; (relative names go to %LOCALAPPDATA%\sm-reimpl\screenshots), --quit (exit after the screenshot).
/// --connect &lt;host[:port]&gt; joins a dedicated server instead (see NetworkView; --bot for scripted input,
/// --wait-players &lt;n&gt; delays the screenshot until n players are visible; default 2 with --bot, else 1;
/// --show-collision also draws the map's character collision in grey; --wait-melee also delays the screenshot until a
/// melee attack is shown past its hit time; --bot-melee makes the bot run at its target instead of firing;
/// --class &lt;name&gt; asks for a multiplayer class: its key ("sm - tactical"), its short name or role ("tactical",
/// "assault", "heavy" or "devastator"), or with a race word for Chaos ("chaos tactical", "havoc", "raptor"); without it,
/// or for an unknown name (noted in the console), the server's default class).
/// --primary &lt;name&gt;, --pistol &lt;name&gt;, --melee &lt;name&gt; ask for a weapon from the class's choice lists, by its
/// wargear name without race and category prefix, case, spaces, '_' and '-' alike ("plasma_gun" or "plasma gun",
/// "storm bolter", "las cannon" or "lascannon", "chainsword gold" or "gold chainsword"), optionally with the slot word
/// ("bolter pistol" is the pistol slot's "bolter"), an alias ("sniper" or "stalker" for the sniper rifle), a unique part
/// of a name, or the list index;
/// without them, or for a name the class does not offer (noted in the console with the valid names), the class default.
/// Without --class they are matched against class 0, which is then requested.
/// --equipment &lt;name&gt; asks for a thrown item from the class's equipment list the same way ("frag", "blind" (the files' "krak" also matches),
/// "frag grenade" or the list index; protocol 8); without it, or for a name the class does not offer, the class default.
/// --bot-loadout random picks a random valid choice for every slot not named (test aid).
/// --bot-fire makes the bot keep firing while no target is visible too (test aid for heat and charged fire).
/// --show-info shows the info overlay (F1 toggles it; hidden by default); --hud-demo cycles the HUD's aimed-enemy, hit-marker,
/// kill-feed and weapon-switch popup states (showcase aid); --aim-test (test aid) gives the bot the human follow camera and has it hold
/// aim mode every other 5 s.
/// --bot-throw-max &lt;metres&gt;: the bot throws grenades at targets 6 m to this far away (default 20; test aid for big maps).
/// Networked controls: WASD move, Shift sprint, mouse aim, Left/Right arrows turn, E pick up, left mouse Fire (on a charge weapon, M31: tap for the normal
/// shot, hold to charge and release for the charged shot; the first shot from a lowered weapon waits for its raise); right mouse or V
/// melee, F the stun strike (heavy melee; with W held: the charge); hold Left Ctrl for aim mode;
/// R reload, or with grenade-launcher grenades out, detonate them; G throws the equipment item (frag or blind grenade);
/// X or the mouse wheel switches weapons; Space uses the jump pack (Assault Marine and Raptor; held: the hold length sets
/// the height), and melee in the air starts the ground pound; Esc frees the mouse. Buttons are sent as held every tick; the simulation finds the press edges. These bindings are a client
/// preference, not the original ones (not decoded).
/// M25b: --placeholder-fx keeps the old placeholder projectile/blast spheres instead of the original effects, --no-fx draws no effects, --fx-slow <n> runs effects n times slower than the game (showcase aid), --spectate shot frames the last shot's tracer; --fx <name,...> (no server) plays original effects in a plain room (FxTestView).
/// M24: --no-weapons (test aid) draws no weapon models; the character viewer takes --weapons, --hand, --worn, --view (see below).
/// M23 test aids: --ragdoll-rest <s> sets how long a ragdoll must be still before it is baked; --bot-idle makes the bot stand still without firing (so an opponent kills it: death screen checks).
/// --screenshot-at &lt;seconds&gt; (networked view) takes the screenshot no earlier than that long after connecting;
/// --wait-blast also waits until a blast and a projectile are drawn together (8 s later a blast alone, 15 s later any projectile).
/// --wait-jump also waits until the own marine is drawn in the air from a jump, 3 m or more above its lift-off (15 s after
/// --screenshot-at any jump in the air).
/// --bot-jump-free (test aid): a bot with a jump pack also jumps toward its target every 5 s when the target is not
/// 8-30 m away in the open (on a map: over whatever is in the way), to exercise flight and landings on level geometry.
/// M44a bot aids (NetworkView.BotAim.cs, BotSpawn.cs): --bot-accuracy &lt;0..1&gt; (fraction of shots meant to hit at medium range; default 0.03 plus a trigger discipline, 1 = perfect aim), --bot-range &lt;m&gt;
/// (farthest distance a bot opens fire on a visible enemy; default its weapon's range), --bot-no-spawn-wait (the old chase of an enemy in its spawn room), --bot-trace &lt;file&gt;
/// (CSV of every input tick); tools/bots.ps1 / bots.cmd starts up to 6 bots per side.
/// --side marines|chaos (protocol 10) asks for a side; the server may balance the player onto the other side with that
/// side's equivalent class (printed once known). --show-scoreboard (test aid) always shows the scoreboard (else Tab, or
/// automatically while a match has ended); --wait-match-end delays the screenshot until a match has ended (up to 600 s).
/// M16 showcase aids: --spectate [overview|action|point:&lt;letter&gt;] replaces the follow camera (an orbit over the
/// Seize Ground points, a side view of the own player and its nearest enemy, or an orbit around one point); --no-hud hides
/// every 2D element, --no-overlay only the debug text, --no-markers (M34) also the test rings, name tags and placeholder blasts (and the zone indicators, which are hidden anyway since M36); --spectate inspect orbits the own weapon (record at a chosen size with movie.cmd); --screenshot-every &lt;seconds&gt; turns --screenshot into a
/// numbered series (name_001.png, ...) from the first ready frame until --quit-after; with --screenshot-on-effect a series
/// shot also waits for a blast, a melta cone or the own marine high in a jump in view (NetworkView.EffectInView).
/// --quit-after &lt;seconds&gt; exits after that long (after the screenshot, if one is requested); for automated runs.
/// M36: --show-markers shows the zone indicators hidden since M36 (Seize Ground point columns, ground-pound and landing rings, spawn-room shield planes);
/// --no-locomotion keeps the old single run clip (no sprint or backpedal clips); --bot-gait (with --bot) walks every gait in turn;
/// --pan-rate &lt;deg/s&gt; turns the view of a human client, --yaw-probe logs the own model and camera steps per frame and --no-view-smoothing draws the old tick position (NetworkView.Turning.cs).
/// Rendering is deliberately simple: diffuse map only, opaque, standard lighting. The original shaders
/// (vertex blending, normal and specular maps) are not reproduced yet.
/// </summary>
public partial class ModelViewer : Node3D
{
    // A statue from a multiplayer map (mp_dlc2_map4): compact, recognizable, and upright only if the axes are right.
    const string DefaultArchive = "data/chunks/mp_dlc2_map4__wrld.oppc";
    const string DefaultMesh = "Geo_Statue_LODH";

    string? _screenshot;
    readonly List<string> _forbiddenScreenshotDirs = new();
    bool _quit;
    int _frames;
    NetworkView? _network;
    double? _quitAfter;
    double? _screenshotEvery;
    double _nextSeriesShot;
    bool _onEffect;
    int _seriesIndex;
    double _elapsed;

    /// <summary>The image <c>--emblem-file</c> names: the emblem importer reads it instead of opening a file dialog (test aid).</summary>
    public static string? EmblemFile { get; private set; }

    FrontEndView? _frontEnd;
    bool _fromFrontEnd;          // the networked view was started by the front end's Join: a failed join can go back to it
    bool _musouRetried;          // this join was already retried once after stopping the own Musou server (MusouJoinRetry)
    CanvasLayer? _backLayer;
    Label? _backHint;
    ScreenBlink? _blink;          // the blink between screens (ScreenBlink.cs); null for bots and with --no-screen-blink
    bool _blinkChangePending;     // a screen change waits for the blink's black: a second one (a double Join, a repeated Esc) is dropped
    string _gameDir = "";
    Dictionary<string, string?> _launchArgs = new();

    /// <summary>The window is a test window (<c>--test-window</c>): no focus, no mouse capture.</summary>
    public static bool TestWindow { get; private set; }

    public override void _Ready()
    {
        var args = ParseArgs(OS.GetCmdlineUserArgs());
        ExtrasStart(args);   // EXTRAS-HOOK added content's process-wide restore switches, read before any config or catalogue is built (Musou's arsenal: --old-arsenal-spear-claw)
        // --test-window (automated tests on the owner's desktop): the window never takes keyboard focus and the game never
        // captures the mouse (NetworkView.NoCapture), so test runs cannot lock the owner's cursor; pair with Godot's own
        // `--position -4000,-4000` before `--` to keep it off-screen. Bots never capture the mouse either.
        // tools/no-focus-steal (measured 2026-10-31): Godot clamps --position into a screen, so the window was created at the primary
        // screen's top-left and took the foreground before this runs. The canonical start is godot.cmd --windowed (a private desktop:
        // never on the owner's screen, no focus); a test window started any other way at least leaves the screen here (no clamp now).
        if (args.ContainsKey("test-window"))
        {
            TestWindow = true;
            GetWindow().SetFlag(Window.Flags.NoFocus, true);
            GetWindow().SetFlag(Window.Flags.AlwaysOnTop, false);
            if (DisplayServer.GetName() != "headless")
            {
                DisplayServer.WindowSetPosition(new Vector2I(-10000, -10000));
                GD.Print($"test window: at {DisplayServer.WindowGetPosition()} (off-screen; start test windows with godot.cmd --windowed so they never appear)");
            }
        }
        GD.Print(SafeMode.Describe());   // hotfix/old-gpu: the renderer and whether safe mode is on (one line)
        SmClient.FrontEnd.OptionsHost.Start();   // perf-batch1-1209: --vsync-fifo and the "frame pacing:" line for every run, bots and a --connect without a profile included
        GD.Print(RenderQuality.Apply(GetViewport()));   // M40-T7 / M42: anti-aliasing (--aa) for every view, not only the networked one
        if (VisualOverhaul.ApplyViewport(GetViewport()) is { } overhaulNote) GD.Print(overhaulNote);   // visual-overhaul proposal (--visual-overhaul on; default off)
        MarineAssets.PaintOverride = args.GetValueOrDefault("paint");
        // armour-pieces-1125 repair (finding 3): built paint masks are kept in the private cache between runs (never the repository or the install);
        // --no-built-mask-cache builds them every start, as before.
        if (!args.ContainsKey("no-built-mask-cache"))
            SmContent.Customization.BakedArmourPaint.CacheDirectory = System.IO.Path.Combine(GameInstall.DataRoot, "cache", "built-masks");
        EmblemFile = args.GetValueOrDefault("emblem-file");
        _screenshot = args.GetValueOrDefault("screenshot");
        if (args.ContainsKey("ui-compare-panel")) { var ao = (args.GetValueOrDefault("alpha-origin") ?? "44,20").Split(","); GetTree().Quit(SmClient.Customizer.UiComparePanel.Run(args["ui-compare-panel"], args.GetValueOrDefault("ours"), args.GetValueOrDefault("screen") ?? "options", args.GetValueOrDefault("alpha"), args.GetValueOrDefault("out"), args.GetValueOrDefault("tag"), new Godot.Vector2I(int.Parse(ao[0]), int.Parse(ao[1])), int.Parse(args.GetValueOrDefault("alpha-scale") ?? "4"))); return; }   // dev tool: a redesigned screen against its concept panel (UiComparePanel)
        if (args.ContainsKey("ui-compare")) { GetTree().Quit(SmClient.Customizer.UiCompare.Run(args["ui-compare"], args.GetValueOrDefault("ours"), args.GetValueOrDefault("out"), args.GetValueOrDefault("tag"))); return; }   // dev tool: the main menu against the concept crop (UiCompare)
        if (args.ContainsKey("build-panel01")) { GetTree().Quit(SmClient.Customizer.UiTextureBuilder.BuildPanel01(args["build-panel01"], args.GetValueOrDefault("upscaled"), args.GetValueOrDefault("out"))); return; }   // dev tool: the main menu overlay and plates from the panel 01 v2 reference (phase 5)
        if (args.ContainsKey("build-ui-textures")) { GetTree().Quit(SmClient.Customizer.UiTextureBuilder.Run(args["build-ui-textures"], args.GetValueOrDefault("out"), args.GetValueOrDefault("owner-crop"), args.GetValueOrDefault("upscaled"), args.GetValueOrDefault("masonry"), args.GetValueOrDefault("concept1x"), args.GetValueOrDefault("panels"), args.GetValueOrDefault("panel04"), args.GetValueOrDefault("panel04-x4"))); return; }   // dev tool: rebuilds client/assets/ui from the concept image (UiTextureBuilder)
        _quit = args.ContainsKey("quit");
        _onEffect = args.ContainsKey("screenshot-on-effect");
        _screenshotEvery = args.GetValueOrDefault("screenshot-every") is { } se && double.TryParse(se, System.Globalization.CultureInfo.InvariantCulture, out var every) && every > 0 ? every : null;
        _quitAfter = args.GetValueOrDefault("quit-after") is { } qa && double.TryParse(qa, System.Globalization.CultureInfo.InvariantCulture, out var after) ? after : null;
        string repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(ProjectSettings.GlobalizePath("res://"), ".."));
        // The owner, 2026-11-10: menu, loading screen and match change with a blink (ScreenBlink.cs); bots draw nothing, --no-screen-blink changes at once as before.
        if (!args.ContainsKey("bot") && !args.ContainsKey(ScreenBlink.OffSwitch)) AddChild(_blink = new ScreenBlink());

        // Added content E2: an invalid --content is refused the same way on every path (front end and --connect): a message, no start.
        if (args.ContainsKey("content") && !SmSim.ContentProfiles.TryParse(args["content"], out _, out string contentError))
        {
            GD.PrintErr(contentError);
            Finish(contentError, new List<string>());
            GetTree().Quit(2);   // as the server's exit code 2 for a bad flag
            return;
        }

        var notes = new List<string>();
        string status;
        try
        {
            _forbiddenScreenshotDirs.Add(repoRoot);
            if (WantsFrontEnd(args) && !FrontEndExcluded.Any(args.ContainsKey))
            {
                // The front end looks for the install on a worker thread ("Looking for the game..."): a slow or unreachable drive must not freeze the window.
                // Found: the front end; not found: the game-folder screen (first run).
                BeginLocate(args, repoRoot);
                return;
            }
            bool testAidHandled = false;
            ExtrasTestAid(args, ref testAidHandled);   // EXTRAS-HOOK added content's own test views (Ashfall kit gallery): they need no game install
            if (testAidHandled) return;
            var found = GameInstall.TryLocate(args.GetValueOrDefault("game-dir"), repoRoot) ?? throw new System.IO.DirectoryNotFoundException(GameInstall.NotFoundMessage);
            string gameDir = found.Dir;
            _foundNote = FoundNote(found);
            _forbiddenScreenshotDirs.Add(gameDir);
            if ((args.ContainsKey("hit-reaction-test") || args.ContainsKey("reload-test")) && !SmClient.PhysicsExperiment.PhysicsSwitches.ApplyToTestView(GetTree(), args)) { GetTree().Quit(3); return; }   // perf-1221 P6: the same physics switches in the death and drop test views (side-by-side clips)
            if (args.ContainsKey("fx") || args.ContainsKey("pound-test") || args.ContainsKey("stomp-test"))
            {
                // M25b test aid: original effects in a plain room (FxTestView).
                AddChild(new FxTestView(gameDir, args) { Name = "FxTest" });
                return;
            }
            if (args.ContainsKey("reload-test")) { AddChild(new ReloadTestView(gameDir, args) { Name = "ReloadTest" }); return; }   // M35 test aid
            if (args.ContainsKey("switch-test")) { AddChild(new SwitchTestView(gameDir, args) { Name = "SwitchTest" }); return; }   // fix/stow-right test aid
            if (args.ContainsKey("hit-reaction-test")) { AddChild(new HitReactionTestView(gameDir, args) { Name = "HitReactionTest" }); return; }   // hit reactions test aid (deaths, flinches)
            if (args.ContainsKey("appearance-test")) { AddChild(new AppearanceTestView(gameDir, args) { Name = "AppearanceTest" }); return; }   // customizer T6 test aid
            if (args.ContainsKey("ork-test")) { AddChild(new OrkTestView(gameDir, args) { Name = "OrkTest" }); return; }   // Ork O3 test aid
            if (args.ContainsKey("guard-test")) { AddChild(new GuardsmanTestView(gameDir, args) { Name = "GuardsmanTest" }); return; }   // Guardsman asset check (Musou Mode dependency)
            bool executionHandled = false;
            ExtrasExecutionTest(gameDir, args, ref executionHandled);   // EXTRAS-HOOK executions X7: the raw-clip pair viewer (--execution-test; ExecutionTestView)
            if (executionHandled) return;
            if (args.ContainsKey("connect") || args.ContainsKey("play-demo"))   // M40 T0: --play-demo replays a recorded client without a server
            {
                // M44: "Leave match" in the in-match menu goes back to the front end from a plain --connect too. A copy taken before ApplyProfileLoadout adds the class and item
                // arguments of the profile's loadout to args: the Join that follows must use the player's saved choice, not these.
                _gameDir = gameDir; _launchArgs = new Dictionary<string, string?>(args, args.Comparer);
                SmClient.FrontEnd.OptionsHost.SetInMatch(true);   // perf-batch1-1209 (owner card 35): before the profile's options apply, so a match launch never takes the menu cap
                LeaveCheckSetup(args);
                ApplyProfileLoadout(args, gameDir);
                StartNetwork(args, gameDir);
                return;
            }
            // The front end (J1): no --connect and no model-viewer argument, or --menu / --customizer / --appearance.
            if (WantsFrontEnd(args))
            {
                StartFrontEnd(args, gameDir);
                return;
            }
            if (!args.ContainsKey("mesh") && !args.ContainsKey("archive"))
            {
                // Default view (M3): the animated multiplayer Space Marine.
                float? freeze = args.GetValueOrDefault("time") is { } t && float.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
                var character = new CharacterViewer(gameDir, args.GetValueOrDefault("anim"), freeze, args.ContainsKey("bones"), args.GetValueOrDefault("chaos")) { Name = "Character" };
                AddChild(character);
                // --stance low|mid|high|t (test aid): shows a blended stance (CharacterViewer.Stance), e.g. the rifle's aim triple
                // "SM_NAV_IdleLFocus_S_AimDown_01|SM_NAV_IdleLFocus_S_AimForward_01|SM_NAV_IdleLFocus_S_AimUp_01|0.5"; empty low / high leave a side out.
                if (args.GetValueOrDefault("stance") is { } stance)
                {
                    var parts = stance.Split('|');
                    float pitchT = parts.Length > 3 && float.TryParse(parts[3], System.Globalization.CultureInfo.InvariantCulture, out var pt) ? pt : 0f;
                    string? Part(int i) => i < parts.Length && parts[i].Length > 0 ? parts[i] : null;
                    if (Part(1) is not { } mid || !character.Stance("test", Part(0), mid, Part(2), pitchT)) notes.Add($"--stance '{stance}': needs low|mid|high|t with a mid clip the rig has");
                }
                // --clip-stats a,b,*text (test aid): prints the length and foot travel of the clips (*text: every clip whose name contains text).
                if (args.GetValueOrDefault("clip-stats") is { } clipStats)
                    foreach (var item in clipStats.Split(',', StringSplitOptions.RemoveEmptyEntries))
                        foreach (var clip in item.StartsWith('*') ? character.FindClips(item[1..]).ToArray() : [item])
                            GD.Print("CLIPSTATS " + (character.ClipFootTravel(clip) ?? clip + ": not in the rig"));
                // --weapons a,b,c (M24 test aid): wargear names of the primary, pistol and melee weapon (empty: none) drawn on the character,
                // --hand primary|pistol|melee: the one in hand (the others stowed), --worn <wargear,...>: worn models (jump pack), --view front|side|back|left.
                if (args.ContainsKey("weapons") || args.ContainsKey("worn"))
                {
                    var given = (args.GetValueOrDefault("weapons") ?? "").Split(',');
                    string? Given(int i) => i < given.Length && given[i].Trim().Length > 0 ? given[i].Trim() : null;
                    var worn = (args.GetValueOrDefault("worn") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                    var weaponNotes = new List<string>();
                    var all = given.Concat(worn).Where(n => n.Trim().Length > 0).Select(n => n.Trim()).Concat(args.ContainsKey("content") ? ["sm_mp_melee_2hand_thunder_hammer", "sm_mp_melee_powersword"] : []);   // --content: the thunder hammer's and the power sword's models are loaded too (Musou's power spear is drawn through them)
                    var weaponAssets = WeaponAssets.Load(gameDir, character.Assets!, all, weaponNotes);
                    var rig = new WeaponRig(character.Skeleton!, weaponAssets);
                    if (args.GetValueOrDefault("content") is { } viewerContent && SmSim.ContentProfiles.TryParse(viewerContent, out var viewerExtras, out _)) rig.Content = viewerExtras;   // --content musou: added content's own weapon models (Musou's arsenal) in this view
                    rig.Configure((0, 0, 0, "viewer", null), Given(0), Given(1), Given(2), worn, worn.Length > 0 || args.ContainsKey("always-melee"), second: Given(3));   // --always-melee: the melee weapon in hand at rest (the jump-pack classes' carry; a --hand melee strike shows it swung)   // --weapons primary,pistol,melee,second (the fourth: Weapon Versatility's second primary; with --hand melee the selected primary hangs on the left thigh)
                    string hand = args.GetValueOrDefault("hand") ?? "primary";
                    if (args.GetValueOrDefault("grip") is { } grip && float.TryParse(grip, System.Globalization.CultureInfo.InvariantCulture, out var slide)) { rig.GripSlide = slide; rig.GripSlideDriven = true; }   // --grip 0..1: Musou's power spear carried with the fist high (0) or low (1) on the shaft
                    rig.Update(hand == "pistol" ? SmSim.WeaponSlot.Pistol : SmSim.WeaponSlot.Ranged, hand == "melee", true, 0f, 0.6f);
                    character.Weapons = rig;
                    if (args.ContainsKey("spear-probe")) GetTree().CreateTimer(1.0).Timeout += () => { if (rig.MeleeAxisPoints(-1.05f, 0.29f, 1.8f) is { } p) { float low = float.MaxValue; var sk = character.Skeleton!; for (int b = 0; b < sk.GetBoneCount(); b++) low = Math.Min(low, (sk.GlobalTransform * sk.GetBoneGlobalPose(b)).Origin.Y); GD.Print($"SPEARPROBE lowest_bone_y {low:F3} root_y {character.GlobalPosition.Y:F3} butt {p[0].X:F3} {p[0].Y:F3} {p[0].Z:F3} hand {p[1].X:F3} {p[1].Y:F3} {p[1].Z:F3} tip {p[2].X:F3} {p[2].Y:F3} {p[2].Z:F3}"); } };   // test aid: the spear's butt (-1.05), high grip (0.29, PowerSpearModel.SpearGripHigh) and tip (1.8) in world space (the carry grip's measurement)
                    if (worn.Length > 0) character.SetBackpackHidden(args.GetValueOrDefault("keep-backpack") is null && rig.WornCount > 0);
                    notes.AddRange(weaponNotes);
                    GD.Print("weapons: " + string.Join(", ", rig.Description) + $"; {rig.WornCount} worn nodes; {weaponAssets.ModelsLoaded} models in {weaponAssets.LoadMilliseconds:F0} ms");
                }
                notes.AddRange(character.Notes);
                // The marine faces +Y in game space (its backpack is on the −Y side), which is −Z in Godot.
                var viewFacing = args.GetValueOrDefault("view") switch
                {
                    "side" => new Vector3(1f, 0.1f, 0f), "left" => new Vector3(-1f, 0.1f, 0f), "back" => new Vector3(0f, 0.2f, 1f), "front" => new Vector3(0f, 0.15f, -1f),
                    _ => new Vector3(0.55f, 0.2f, -1f),
                };
                AddCameraAndLights(character.Bounds, viewFacing.Normalized());
                status = character.Status;
                Finish(status, notes);
                return;
            }
            string archivePath = System.IO.Path.Combine(gameDir, args.GetValueOrDefault("archive") ?? DefaultArchive);
            var model = StaticModel.Load(archivePath, args.GetValueOrDefault("mesh") ?? DefaultMesh, notes);
            var aabb = AddModel(model, notes);
            var focus = args.GetValueOrDefault("focus") is { } material ? FocusOn(model, material, notes) : null;
            AddCameraAndLights(focus?.Bounds ?? aabb, focus?.Facing);
            int textured = model.Surfaces.Count(s => s.DiffuseDds is not null);
            status = $"{model.MeshName} from {model.Archive}: {model.Mesh.Blocks.Sum(b => b.Positions.Length)} vertices, " +
                     $"{model.Surfaces.Count} surfaces, {textured} with original diffuse texture. " +
                     (textured == model.Surfaces.Count ? "Label: original asset loaded." : "Some surfaces use a placeholder colour.");
        }
        catch (Exception ex)
        {
            status = "Could not load the model: " + ex.Message;
            AddCameraAndLights(new Aabb(new Vector3(-1, -1, -1), new Vector3(2, 2, 2)));
        }

        Finish(status, notes);
    }

    /// <summary>Added content's test views that start without the game install (implemented under Extras/, absent from a faithful build).</summary>
    partial void ExtrasTestAid(Dictionary<string, string?> args, ref bool handled);

    /// <summary>Added content's process-wide switches, at the client's start on every path (implemented under Extras/, absent from a faithful build).</summary>
    partial void ExtrasStart(Dictionary<string, string?> args);

    /// <summary>Executions X7: the test view that plays an execution's attacker and victim clips from the install (implemented under Extras/Executions/, absent from a faithful build).</summary>
    partial void ExtrasExecutionTest(string gameDir, Dictionary<string, string?> args, ref bool handled);

    string? _foundNote;
    System.Threading.Tasks.Task<GameLocation?>? _locating;
    CanvasLayer? _lookingLayer;
    Dictionary<string, string?> _lookArgs = new();
    string _lookRepoRoot = "";

    /// <summary>Test views that need the install before they start (they keep the synchronous lookup).</summary>
    static readonly string[] FrontEndExcluded = ["fx", "pound-test", "stomp-test", "reload-test", "switch-test", "hit-reaction-test", "appearance-test", "guard-test", "ashfall-kit-gallery", "warboss-test", "musou-crowd-test", "mek-gallery", "claw-spear-test", "execution-test"];

    void BeginLocate(Dictionary<string, string?> args, string repoRoot)
    {
        _lookArgs = args; _lookRepoRoot = repoRoot;
        _lookingLayer = new CanvasLayer { Name = "LookingLayer" };
        var background = new ColorRect { Color = new Color(0.04f, 0.04f, 0.05f) };
        background.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var label = new Label { Text = "Looking for the game...", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        label.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        label.AddThemeFontSizeOverride("font_size", 36);
        _lookingLayer.AddChild(background);
        _lookingLayer.AddChild(label);
        AddChild(_lookingLayer);
        string? explicitDir = args.GetValueOrDefault("game-dir");
        bool showSetup = args.ContainsKey("show-setup");   // screenshot aid (ui/overhaul): the game-folder page as if nothing were found
        _locating = System.Threading.Tasks.Task.Run(() => showSetup ? null : GameInstall.TryLocate(explicitDir, repoRoot));
    }

    /// <summary>The lookup finished: the front end when the install was found, else the game-folder screen. Any failure here is shown, never silent.</summary>
    void PollLocate()
    {
        if (_locating is not { IsCompleted: true } task) return;
        _locating = null;
        _lookingLayer?.QueueFree();
        _lookingLayer = null;
        try
        {
            var located = task.IsCompletedSuccessfully ? task.Result : null;
            if (located is null)
            {
                if (task.IsFaulted) GD.PrintErr("looking for the game failed: " + task.Exception?.GetBaseException().Message);
                ShowGameFolderSetup(_lookArgs, _lookRepoRoot);
                return;
            }
            _foundNote = FoundNote(located);
            _forbiddenScreenshotDirs.Add(located.Dir);
            StartFrontEnd(_lookArgs, located.Dir);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            GD.PrintErr("front end failed to start: " + ex);
            Finish("Could not start the front end: " + ex.Message, new List<string>());
        }
    }

    static string FoundNote(GameLocation location) => location.Source.StartsWith("Steam library", StringComparison.Ordinal) ? $"Found: {location.Source}" : $"Found: {location.Source} ({location.Dir})";

    void StartFrontEnd(Dictionary<string, string?> args, string gameDir)
    {
        _gameDir = gameDir; _launchArgs = args;
        GD.Print(_foundNote);
        PadHost.Ensure(this);   // controller: the device node (client/Gamepad)
        UiSounds.Ensure(this, gameDir, args.ContainsKey("no-sound"));   // the menus' sounds (fidelity gap 9); one node for the app, handed to the match when one starts
        _frontEnd = new FrontEndView(() => MakeServices(args, gameDir), JoinAtBlink, args.ContainsKey("appearance") ? StartScreen.Appearance : args.ContainsKey("customizer") ? StartScreen.Creator : StartScreen.Join, args) { Name = "FrontEnd", GameFoundNote = _foundNote };
        var layer = new CanvasLayer { Name = "FrontEndLayer" };
        layer.AddChild(_frontEnd);
        AddChild(layer);
        UiSounds.Current?.Attach(layer);   // the menus' sounds on every button of this screen
    }

    /// <summary>No install found at start: asks for the game folder (GameFolderSetup), then goes on as if it had been found.</summary>
    void ShowGameFolderSetup(Dictionary<string, string?> args, string repoRoot)
    {
        var layer = new CanvasLayer { Name = "SetupLayer" };
        var setup = new GameFolderSetup(location =>
        {
            _foundNote = FoundNote(location);
            _forbiddenScreenshotDirs.Add(location.Dir);
            layer.QueueFree();
            try { StartFrontEnd(args, location.Dir); }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                GD.PrintErr("front end failed to start: " + ex);
                Finish("Could not start the front end: " + ex.Message, new List<string>());
            }
        }, repoRoot, args.GetValueOrDefault("game-dir"), args.GetValueOrDefault("setup-path"));
        layer.AddChild(setup);
        AddChild(layer);
    }

    /// <summary>The window's close button (or Alt+F4): a pending settings change is written before the engine quits.</summary>
    public override void _Notification(int what)
    {
        if (what == NotificationWMCloseRequest) CustomizerServices.Latest?.FlushSave();
    }

    /// <summary>Stops the server the Host button started (never any other process).</summary>
    public override void _ExitTree() { CustomizerServices.Latest?.FlushSave(); HostedServer.Stop(); }

    /// <summary>Starts the networked view (M5) for <c>--connect</c> or for a Join from the front end; <paramref name="args"/> are the client's user arguments.</summary>
    void StartNetwork(Dictionary<string, string?> args, string gameDir, bool rejoin = false, bool keepOldForTest = false)
    {
            CustomizerServices.Latest?.FlushSave();   // a pending settings change is written before a match starts
            if (_network is not null && !keepOldForTest) DropNetwork();   // (keepOldForTest: --leave-check-double leaves the old one in the tree to prove the sweep) a view still running is never left behind a new one
            SmClient.FrontEnd.OptionsHost.SetInMatch(true);   // perf-batch1-1209 (owner card 35): the player's FPS CAP in the match, no menu cap
            _networkArgs = args;   // classic-maps-all: a rotation rejoins with the same arguments
            // M5: networked view. It draws its own overlay and decides when a screenshot is worth taking.
            bool bot = args.ContainsKey("bot");
            bool lean = SmNet.LeanBot.Decide(bot, DisplayServer.GetName(), OS.GetCmdlineUserArgs());   // perf/lean-bots + perf/pass-1: a headless bot (NetworkView.Lean.cs, BotLean)
            if (lean) BotLean.Apply(args);
            // perf/pass-1: a human's client asks the .NET GC to avoid blocking full collections while it plays (background gen2 only, unless memory runs low): a
            // blocking gen2 took an 88 ms frame in the 7-bot replay of the e792504 build. --gc-default keeps the runtime's default (before / after).
            if (!bot && !args.ContainsKey("gc-default"))
            {
                try { System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency; }
                catch (Exception e) when (e is ArgumentOutOfRangeException or NotSupportedException or InvalidOperationException) { GD.Print($"gc: latency mode not set ({e.Message}); the runtime's default stays"); }
            }
            // polish pass P1 (2026-11-10, measurement aid): --physics-ticks <n> sets the engine's physics steps a second for a human client (Godot's default 60; a lean bot's 30 is
            // BotLean's). The baseline measured a 1.65 ms physics step a frame on Manufactorum with no active body; this aid measures what a lower rate saves before any default changes.
            if (!lean && args.GetValueOrDefault("physics-ticks") is { } pt && int.TryParse(pt, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int physicsTicks) && physicsTicks is >= 10 and <= 240)
            {
                Engine.PhysicsTicksPerSecond = physicsTicks;
                GD.Print($"physics: {physicsTicks} steps a second (--physics-ticks; the default is 60)");
            }
            // perf-1221 P6 (experiment, defaults unchanged): --physics-engine jolt|godot states the engine a run needs (refused when another runs; Godot picks it from override.cfg),
            // --physics-interpolation smooths the physics bodies between steps (with --physics-ticks 30). Logs the running engine either way.
            if (!SmClient.PhysicsExperiment.PhysicsSwitches.Apply(GetTree(), args, lean)) { GetTree().Quit(3); return; }
            int wait = args.GetValueOrDefault("wait-players") is { } w && int.TryParse(w, out var n) ? n : bot ? 2 : 1;
            var side = NetworkView.ParseSide(args.GetValueOrDefault("side"));
            string target = args.GetValueOrDefault("connect") ?? "";
            _network = new NetworkView(gameDir, target, bot, wait, args.ContainsKey("show-collision"), args.ContainsKey("wait-melee"), args.ContainsKey("bot-melee"),
                                      args.GetValueOrDefault("class"),
                                      new LoadoutRequest(args.GetValueOrDefault("primary"), args.GetValueOrDefault("pistol"), args.GetValueOrDefault("melee"),
                                                         string.Equals(args.GetValueOrDefault("bot-loadout"), "random", StringComparison.OrdinalIgnoreCase),
                                                         args.GetValueOrDefault("equipment")),
                                      args.ContainsKey("bot-fire"),
                                      args.GetValueOrDefault("screenshot-at") is { } at && double.TryParse(at, System.Globalization.CultureInfo.InvariantCulture, out var atSeconds) ? atSeconds : null,
                                      args.ContainsKey("wait-blast"),
                                      args.GetValueOrDefault("bot-throw-max") is { } tm && float.TryParse(tm, System.Globalization.CultureInfo.InvariantCulture, out var throwMax) ? throwMax : 20f,
                                      args.ContainsKey("wait-jump"), args.ContainsKey("bot-jump-free"))
                                      {
                                          Name = "Network", RequestedSide = side ?? SmSim.Team.None, PatientConnect = rejoin,
                                          ProfileOverride = _followProfile is { } follow && follow.Host == target ? follow.Content : null,   // host rules M2: the server's profile this address asked for
                                          ProfileSwitchesSoFar = _profileSwitches,   // host rules M2: ProfileFollow.Decide refuses at the cap (the view shows its refusal; a bot ends)
                                          ShowScoreboard = args.ContainsKey("show-scoreboard"), WaitMatchEnd = args.ContainsKey("wait-match-end"),
                                          Spectate = args.GetValueOrDefault("spectate") ?? (args.ContainsKey("spectate") ? "action" : args.ContainsKey("observe") ? "observe" : null),
                                          Observe = args.ContainsKey("observe"), ObservePose = args.GetValueOrDefault("observe-pose"), ObserveTour = args.GetValueOrDefault("observe-tour"), ObserveFollow = args.ContainsKey("observe-follow"),   // protocol 46: a spectator (NetworkView.Observer.cs)
                                          ShowInfo = args.ContainsKey("show-info"), HudDemo = args.ContainsKey("hud-demo"), AimTest = args.ContainsKey("aim-test"), BotSlot = args.GetValueOrDefault("bot-slot"), BotStand = args.ContainsKey("bot-stand"), BotIdle = args.ContainsKey("bot-idle"), BotFireWalls = args.ContainsKey("bot-fire-walls"), RagdollDebug = args.ContainsKey("ragdoll-debug"), RagdollRest = args.GetValueOrDefault("ragdoll-rest") is { } rr && float.TryParse(rr, System.Globalization.CultureInfo.InvariantCulture, out var restSeconds) ? restSeconds : null, PlaceholderFx = args.ContainsKey("placeholder-fx"), FxSlow = args.GetValueOrDefault("fx-slow") is { } fs && float.TryParse(fs, System.Globalization.CultureInfo.InvariantCulture, out var slow) ? slow : 1f, NoFx = args.ContainsKey("no-fx") || lean, NoHud = args.ContainsKey("no-hud"), NoWeapons = args.ContainsKey("no-weapons"), NoOverlay = args.ContainsKey("no-overlay") || args.ContainsKey("no-markers"), NoMarkers = args.ContainsKey("no-markers"), ShowMarkers = args.ContainsKey("show-markers"), BotGoal = args.GetValueOrDefault("bot-goal"), BotRoute = args.GetValueOrDefault("bot-route"), FrameStatsLog = args.ContainsKey("frame-stats"), NoSound = args.ContainsKey("no-sound"), MapSounds = args.ContainsKey("map-sounds"), HitArmour = args.GetValueOrDefault("hit-armour"), DamageDemo = args.ContainsKey("damage-demo") ? args.GetValueOrDefault("damage-demo") ?? "cycle" : null, SoundGainDb = args.GetValueOrDefault("sound-gain") is { } soundGainText && float.TryParse(soundGainText, System.Globalization.CultureInfo.InvariantCulture, out var soundGain) && float.IsFinite(soundGain) ? soundGain : 0f, NoHipFire = args.ContainsKey("no-hip-fire"), NoLocomotion = args.ContainsKey("no-locomotion"), YawProbe = args.ContainsKey("yaw-probe"), NoViewSmoothing = args.ContainsKey("no-view-smoothing"), PanRate = args.GetValueOrDefault("pan-rate") is { } pr && float.TryParse(pr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var panRate) ? panRate : 0f, BotGait = args.ContainsKey("bot-gait"), HipProbe = args.ContainsKey("hip-probe"), PerWeaponSprint = args.ContainsKey("per-weapon-sprint"),
                                      };
            if (side is null) GD.PrintErr($"--side '{args.GetValueOrDefault("side")}' is not marines or chaos; the class's side is used");
            _network.LeaveToMenu = () => CallDeferred(nameof(LeaveMatch));   // M44: the Esc menu's "LEAVE MATCH"
            AddChild(_network);
    }

    /// <summary>"Leave match" in the in-match menu: back to the front end's main menu with a short note (deferred: it frees the view that asked), at the blink's black.</summary>
    void LeaveMatch()
    {
        if (_blinkChangePending && _network is not null) { _leaveQueued = true; return; }   // fix/leave-cleanup: a leave asked while another change waits for the black runs right after it, never dropped
        AtBlink(LeaveMatchNow, MenuBuilt);
    }

    bool _leaveQueued;
    int StrayDropped;   // views DropNetwork found beside the referenced one (the leave check reads it)

    void LeaveMatchNow()
    {
        if (_network is null) return;   // already leaving
        foreach (var key in LoadoutArguments.Append("loadout")) _launchArgs.Remove(key);   // a stale --class / --loadout must not override the saved choice on the next Join
        BackToFrontEnd("You left the match.");
    }

    /// <summary>
    /// fix/leave-cleanup (owner, 2026-11-15): the one teardown of the networked view, for every way out of a match (leave, back from a failed join, a retry or a rotation rejoin, a new join):
    /// the view marks itself left, closes its connection, stops its sounds and hides, then leaves the tree at once (not at the frame's end), together with any other networked view
    /// that outlived a lost reference. Only then does the front end or the next view show.
    /// </summary>
    void DropNetwork()
    {
        var views = new List<NetworkView>();
        if (_network is { } own) views.Add(own);
        foreach (var child in GetChildren()) if (child is NetworkView stray && !views.Contains(stray)) { views.Add(stray); GD.Print("leave: a networked view outlived its reference; dropped too"); StrayDropped++; }
        foreach (var view in views)
        {
            view.LeaveNow();
            if (view.GetParent() is { } parent) parent.RemoveChild(view);
            view.QueueFree();
        }
        _network = null;
        SmClient.FrontEnd.OptionsHost.SetInMatch(false);   // perf-batch1-1209 (owner card 35): out of the match, the menu cap again (a new join sets it back at once)
        _backLayer?.QueueFree();
        _backLayer = null; _backHint = null;
        DropConnectingPage();   // classic-ui-m4: the attempt's page goes with it (a retry makes a new one)
    }


    static readonly string[] ViewerArguments = ["mesh", "archive", "anim", "time", "bones", "chaos", "stance", "clip-stats", "weapons", "worn", "hand", "view", "paint", "focus", "viewer", "keep-backpack"];

    /// <summary>The front end opens when asked (<c>--menu</c>, <c>--customizer</c>, <c>--appearance</c>) or when nothing else says what to show; any model-viewer argument keeps the old viewers.</summary>
    static bool WantsFrontEnd(Dictionary<string, string?> args) =>
        !args.ContainsKey("connect") && !args.ContainsKey("play-demo")   // a networked or replayed launch is never the front end
        && (args.ContainsKey("menu") || args.ContainsKey("customizer") || args.ContainsKey("appearance") || !ViewerArguments.Any(args.ContainsKey));

    /// <summary>The content profile of the last Join (added content E2): after a match the front end keeps the player's in-session choice, not the <c>--content</c> seed.</summary>
    SmSim.ContentExtras? _lastContent;

    CustomizerServices MakeServices(Dictionary<string, string?> args, string gameDir) =>
        new(gameDir, args.GetValueOrDefault("profile"), args.ContainsKey("lock-demo"),
            _lastContent is { } last ? SmSim.ContentProfiles.Name(last) : args.GetValueOrDefault("content"));

    /// <summary>The Join button: leaves the front end and starts the networked view with the active loadout (the same arguments <c>--connect</c> takes).</summary>
    void OnJoin(JoinRequest request, bool rejoin = false)
    {
        if (!rejoin) { _followProfile = null; _profileSwitches = 0; _ownJoinRun = true; }   // host rules M2: a new join from the menu starts on the lobby's profile again (classic-ui-m4 RN1: and is the player's own join)
        var args = new Dictionary<string, string?>(_launchArgs, StringComparer.OrdinalIgnoreCase) { ["connect"] = request.Host };
        foreach (var (key, value) in request.Plan.ToArgs()) args[key] = value;
        if (request.Spectate) args["observe"] = "";   // protocol 46: the lobby menu's SPECTATE row (not remembered: the next Join is a player's again)
        FrontEndLaunch.Current = request;
        _lastContent = request.Content ?? request.Services.Content;
        _frontEnd?.Release();
        _frontEnd?.GetParent()?.QueueFree();
        _frontEnd = null;
        request.Services.Previews.Clear();   // the preview's models are not needed in the match
        _fromFrontEnd = true;
        StartNetwork(args, _gameDir, rejoin);
        // A hint that stays until the join has worked: Esc goes back to the menu (a wrong address, a rejection or a lost server must not strand the player).
        _backLayer = new CanvasLayer { Name = "BackHint", Layer = 50 };
        _backHint = new Label { Text = "Esc: back to the menu", Visible = false, Position = new Vector2(24, 0) };
        _backHint.SetAnchorsPreset(Control.LayoutPreset.BottomLeft);
        _backHint.OffsetTop = -44; _backHint.OffsetLeft = 24;
        _backHint.AddThemeFontSizeOverride("font_size", 22);
        _backHint.AddThemeColorOverride("font_color", new Color(1f, 0.8f, 0f));
        _backHint.AddThemeColorOverride("font_outline_color", Colors.Black);
        _backHint.AddThemeConstantOverride("outline_size", 4);
        _backLayer.AddChild(_backHint);
        AddChild(_backLayer);
        if (!rejoin) ShowConnectingPage(request);   // classic-ui-m4: a join from the online pages (ModelViewer.Connecting.cs)
    }

    /// <summary>
    /// The owner, 2026-11-07: a Classic PvP join refused with "Enable extended mode" while this client's own Musou server runs (the server kept the session on the Musou profile) stops that
    /// server through the front end's stop path (<see cref="FrontEndView.StopOwnMusouServer"/>: the process this client started, by its handle; never one found by name) and joins the same
    /// address again with the lobby's own profile, silently: the loading screen stays, no message. Once per join; a retry that fails shows its normal error. The rule: <see cref="SmNet.MusouJoinRetry"/>.
    /// </summary>
    bool TryMusouRetry()
    {
        if (!_fromFrontEnd || _network is not { ConnectionFailed: true } failed || FrontEndLaunch.Current is not { } request) return false;
        var services = request.Services;
        var joined = request.Content ?? services.Content;
        bool commandLineMusou = SmSim.ContentProfiles.IsMusouFamily(_launchArgs.GetValueOrDefault("content"));
        var hosted = HostedServer.Options;
        var decision = SmNet.MusouJoinRetry.Decide(failed.RejectedBecause, HostedServer.Running, hosted is { Content: var hostedContent } && SmSim.ContentProfiles.IsMusouFamily(hostedContent),
            joined.HasFlag(SmSim.ContentExtras.Musou), services.Settings.ContentExtras.HasFlag(SmSim.ContentExtras.Musou), commandLineMusou,
            hosted is { } h && SmNet.MusouJoinRetry.IsHostedTarget(request.Host, h.Port), _musouRetried);
        if (decision != SmNet.JoinRetryDecision.StopMusouAndRetry) return false;
        int? pid = HostedServer.ProcessId;
        FrontEndView.StopOwnMusouServer(services, commandLineMusou);
        var plan = services.PlanFor() ?? request.Plan;
        var retry = request with { Plan = plan, Content = services.Content };
        GD.Print($"join: {request.Host} refused the Musou profile while this client's Musou server (pid {pid}) ran; stopped it (running now: {HostedServer.Running}) and joining again with {SmSim.ContentProfiles.Name(services.Content)}");
        DropNetwork();
        OnJoin(retry);
        _musouRetried = true;   // after OnJoin: a failure of this retry shows the normal error
        return true;
    }

    Dictionary<string, string?>? _networkArgs;   // the arguments the running networked view was started with (a rotation rejoin reuses them)

    /// <summary>
    /// Host rules M2: the content profile a server asked this client to follow (its address and the profile), which every join to that address uses (<see cref="NetworkView.ProfileOverride"/>) until
    /// the player goes back to the menu or joins elsewhere. The lobby's remembered profile is never changed by it (lead decision 2026-12-01: it lasts for that server only).
    /// </summary>
    (string Host, SmSim.ContentExtras Content)? _followProfile;
    /// <summary>Host rules M2: switches in a row without a join that reached the match (<see cref="SmNet.ProfileFollow.MaxSwitches"/> stops a loop).</summary>
    int _profileSwitches;

    /// <summary>
    /// Host rules M2 (owner 2026-12-01: players swap to the joined server's active profile and follow it if it changes later): the join stopped at the Challenge because the server plays another
    /// Classic PvP profile (<see cref="NetworkView.ProfileSwitchWanted"/>). The view is replaced by one joining the same address on that profile, silently: the loading screen stays. A rotation
    /// rejoin keeps the followed profile, and its own Challenge names a profile the server changed at the match boundary, which is followed the same way. From the front end and from
    /// <c>--connect</c> (bots included). After <see cref="SmNet.ProfileFollow.MaxSwitches"/> switches in a row the refusal line shows instead.
    /// </summary>
    bool TryProfileSwitch()
    {
        if (_network is not { } view || view.ProfileSwitchWanted is not { } to || _networkArgs is not { } args || args.ContainsKey("play-demo")) return false;
        string host = args.GetValueOrDefault("connect") ?? "";
        _profileSwitches++;
        _followProfile = (host, to);
        GD.Print($"join: {host} plays the {SmSim.ContentProfiles.Name(to)} content profile; joining again on it (switch {_profileSwitches} of at most {SmNet.ProfileFollow.MaxSwitches} in a row; the lobby's own profile is unchanged)");
        DropNetwork();
        if (_fromFrontEnd && FrontEndLaunch.Current is { } request)
        {
            OnJoin(request, rejoin: true);
            if (_ownJoinRun) ShowConnectingPage(request);   // classic-ui-m4 review C1: the followed join keeps the CONNECTING page (its failure page, Retry and Back); none without Online; re-review RN1: never for a rotation rejoin's follow
        }
        else StartNetwork(args, _gameDir, rejoin: true);
        return true;
    }

    /// <summary>
    /// classic-maps-all (protocol 79): the networked view saw the end of a match on a server that rotates its maps (<see cref="NetworkView.RotateRequested"/>): it is replaced by a new one
    /// joining the same address (from the front end's Join, the same request; from <c>--connect</c>, the same arguments). The Challenge of the new join names the next map.
    /// </summary>
    bool TryRotationRejoin()
    {
        if (_network is not { } rotating || !(rotating.RotateRequested || rotating.RotationConnectionLost) || _networkArgs?.ContainsKey("play-demo") == true) return false;
        DropNetwork();
        _ownJoinRun = false;   // classic-ui-m4 re-review RN1: a rotation rejoin (and a profile follow after it) never shows CONNECTING
        if (_fromFrontEnd && FrontEndLaunch.Current is { } request)
        {
            // Codebase fix 4: the rejoin carries the active loadout now (the customizer's working copy, as a Join from the menu does: a mid-match SET ACTIVE or DEPLOY, even if saving it failed), not the first join's; host, side intent, spectate and content stay.
            var plan = SmClient.Customizer.Model.JoinPlan.ForRotation(request.Plan, request.Services.PlanFor());
            var rotated = request with { Plan = plan };
            GD.Print($"rotation rejoin: {request.Host} with the loadout saved now (class {plan.Choice.Class}, primary {plan.Choice.Primary}; first join: class {request.Plan.Choice.Class}, primary {request.Plan.Choice.Primary})");
            OnJoin(rotated, rejoin: true);
        }
        else if (_networkArgs is { } args) StartNetwork(args, _gameDir, rejoin: true);
        return true;
    }

    /// <summary>Esc while the join is going nowhere (still connecting, rejected, disconnected, load error): back to the front end with the reason on its Join screen.</summary>
    void BackToFrontEnd(string? reasonOverride = null)
    {
        string reason = reasonOverride ?? (_network?.FailureText is { Length: > 0 } text ? text : "Could not connect to the server.");
        bool toOnlinePage = SmClient.Looks.OnlineRules.ReturnsToOnlinePage(_ownJoinRun, _network is { JoinedOnce: true });   // classic-ui-m4 review C4: only a join that never reached the match returns to its online page (re-review RR2: and only the player's own, not a rotation rejoin)
        DropNetwork();
        _fromFrontEnd = false;
        _musouRetried = false;   // the next join from the menu is a new one
        _followProfile = null; _profileSwitches = 0;   // host rules M2: and starts on the lobby's own profile
        SmClient.FrontEnd.FrontEndView.ReturnTo = toOnlinePage ? FrontEndLaunch.Current?.Online?.Origin : null;   // classic-ui-m4: a cancelled or failed join back on the online page it started from (a left or lost match: the main menu, as before)
        SmClient.FrontEnd.FrontEndView.ReturnSpectate = toOnlinePage && FrontEndLaunch.Current is { Online: not null, Spectate: true };   // review C7: the spectate choice survives a cancel
        FrontEndLaunch.Current = null;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        if (_frontEnd is { } oldFront) { oldFront.Release(); oldFront.GetParent()?.QueueFree(); _frontEnd = null; }   // fix/leave-cleanup: never two front ends
        _frontEnd = new FrontEndView(() => MakeServices(_launchArgs, _gameDir), JoinAtBlink, StartScreen.Join, _launchArgs, reason) { Name = "FrontEnd", GameFoundNote = _foundNote };
        var layer = new CanvasLayer { Name = "FrontEndLayer" };
        layer.AddChild(_frontEnd);
        AddChild(layer);
        UiSounds.Current?.Attach(layer);   // the menus' sounds on every button of this screen
    }

    /// <summary>
    /// F11 switches fullscreen on and off anywhere (ours): the front end, the menus, the Options screen, a match, the customizer and the loadout picker. It runs here, on the root, after the screens' own input (Godot delivers _Input to children first), and changes the Options screen's WINDOW MODE setting (saved like it). A held key does not repeat. In a match the captured mouse is captured again afterwards.
    /// </summary>
    public override void _Input(InputEvent e)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F3 }) { GetViewport().SetInputAsHandled(); CycleReadout(); return; }
        if (e is not InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.F11 }) return;
        GetViewport().SetInputAsHandled();
        bool captured = Input.MouseMode == Input.MouseModeEnum.Captured;
        try
        {
            // The services made last hold the settings; with none yet (no profile file, the game folder screen) a set is made, the way the loadout picker makes one. Making it applies the saved
            // options, so a saved fullscreen mode is this press's result: toggling on top would go straight back to a window and save that.
            bool fresh = CustomizerServices.Latest is null;
            var services = CustomizerServices.Latest ?? new CustomizerServices(_gameDir, _launchArgs.GetValueOrDefault("profile"), lockDemo: false);
            if (!fresh || services.Settings.Options.Window == Customizer.Model.WindowChoice.Windowed) services.ToggleFullscreen();
            GD.Print($"F11: window mode {services.Settings.Options.Window}");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            GD.PrintErr("F11: could not switch the window mode: " + ex.Message);
        }
        if (captured) CallDeferred(MethodName.RecaptureMouse, true);
    }

    /// <summary>
    /// polish pass P1 (2026-11-10, ours; a tester aid, not an option row: the owner keeps the original's options): F3 cycles the match's performance readout OFF, FPS, FPS + NETWORK
    /// (<see cref="HudReadout"/>) anywhere, and remembers it in the profile's options (<c>performanceReadout</c>) when a profile is in use. <c>--readout</c> pins it for a run.
    /// </summary>
    void CycleReadout()
    {
        var next = (Customizer.Model.ReadoutChoice)(((int)HudReadout.Choice + 1) % 3);   // the saved choice cycles even while --readout pins what is shown
        HudReadout.Choice = next;
        try { CustomizerServices.Latest?.UpdateSettings(x => x with { Options = x.Options with { Readout = next } }); }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException)) { GD.PrintErr("F3: the readout choice was not saved: " + ex.Message); }
        GD.Print($"F3: performance readout {next}{(HudReadout.Override is { } pinned ? $" (pinned to {pinned} by --readout for this run)" : "")}");
    }

    /// <summary>A window mode change can drop the operating system's hold on the cursor: capture the mouse again (now, and once more when the new window has settled), unless the player has freed it since.</summary>
    void RecaptureMouse(bool again)
    {
        if (Input.MouseMode != Input.MouseModeEnum.Captured) return;
        Input.MouseMode = Input.MouseModeEnum.Visible;
        Input.MouseMode = Input.MouseModeEnum.Captured;
        if (again) GetTree().CreateTimer(0.3).Timeout += () => RecaptureMouse(false);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (_fromFrontEnd && _network is { } n && (n.ConnectionFailed || n.StillConnecting) && (e is InputEventKey { Pressed: true, Echo: false, PhysicalKeycode: Key.Escape } || e is InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B }))
        {
            GetViewport().SetInputAsHandled();
            if (!ConnectingBack()) BackAtBlink();   // classic-ui-m4: CANCEL while connecting, BACK once failed
        }
    }

    /// <summary>
    /// Runs a screen change at the blink's full black (ScreenBlink.cs), at once without the blink. While one waits for the black, another is dropped (a double Join, Esc pressed
    /// twice): the first decides.
    /// </summary>
    void AtBlink(Action change, Func<bool>? ready = null)
    {
        if (_blink is null || !_blink.IsInsideTree()) { change(); return; }
        if (_blinkChangePending) return;
        _blinkChangePending = true;
        _blink.Run(() =>
        {
            _blinkChangePending = false; change();
            if (_leaveQueued) { _leaveQueued = false; if (_network is not null) CallDeferred(nameof(LeaveMatch)); }
        }, ready);
    }

    /// <summary>The blink back to the menu opens once the menu's rows are up (the front end reads the install again first), within the blink's longest hold.</summary>
    bool MenuBuilt() => _frontEnd is not { } front || front.Built;

    /// <summary>The front end's Join: the menu blinks into the loading screen (the join itself, with its synchronous load, runs at full black).</summary>
    void JoinAtBlink(JoinRequest request) => AtBlink(() => OnJoin(request));

    /// <summary>Esc (or <c>--auto-back</c>) on a join still connecting or failed: back to the menu at the blink's black, if the join has not got through in the meantime.</summary>
    void BackAtBlink() => AtBlink(() => { if (_fromFrontEnd && _network is { } n && (n.ConnectionFailed || n.StillConnecting)) BackToFrontEnd(); }, MenuBuilt);

    static readonly string[] ScriptedArguments = ["test-window", "screenshot", "quit-after", "spectate", "observe", "hud-demo", "aim-test"];

    static readonly string[] LoadoutArguments = ["class", "primary", "pistol", "melee", "equipment", "bot-loadout"];

    /// <summary>
    /// A human <c>--connect</c> without loadout arguments plays the profile's selected loadout (docs/customizer-architecture.md section 6); <c>--loadout</c> picks another
    /// (<c>default:tactical</c> or a slot 1 to 10). With <c>--bot</c> the profile is never read unless <c>--profile</c> or <c>--loadout</c> is given. No profile file and no
    /// <c>--loadout</c>: nothing changes (today's behaviour, no wait).
    /// </summary>
    void ApplyProfileLoadout(Dictionary<string, string?> args, string gameDir)
    {
        if (LoadoutArguments.Any(args.ContainsKey) || args.ContainsKey("play-demo")) return;   // a replay keeps its recorded Hello
        bool asked = args.ContainsKey("profile") || args.ContainsKey("loadout");
        if (args.ContainsKey("bot") && !asked) return;
        // Scripted runs (test windows, screenshots, timed or spectating clients, HUD and aim demos) never pick up the owner's own profile unless they name one.
        if (!asked && ScriptedArguments.Any(args.ContainsKey)) return;
        string profileDir = args.GetValueOrDefault("profile") is { Length: > 0 } file ? file : System.IO.Path.Combine(ProjectSettings.GlobalizePath("user://"), SmContent.Customization.ProfileStore.FileName);
        if (!asked && !System.IO.File.Exists(profileDir)) return;
        try
        {
            var services = MakeServices(args, gameDir);
            services.LoadTask.Wait();
            if (!services.Ready) { GD.PrintErr("profile: " + services.Error + "; the class default is used"); return; }
            var selection = args.GetValueOrDefault("loadout") is { } text ? SmClient.Customizer.Model.LaunchOptions.ParseLoadout(text, services.Catalog!) : null;
            if (args.ContainsKey("loadout") && selection is null) GD.PrintErr($"--loadout '{args["loadout"]}' is neither default:<role> nor a slot 1 to 10; the profile's selection is used");
            var side = args.GetValueOrDefault("side") is { } sideText && sideText.StartsWith("c", StringComparison.OrdinalIgnoreCase) ? SmClient.Customizer.Model.SideChoice.Chaos
                : args.ContainsKey("side") ? SmClient.Customizer.Model.SideChoice.SpaceMarines : SmClient.Customizer.Model.SideChoice.Auto;
            var chosen = selection ?? SmClient.Customizer.Model.LoadoutEdits.Active(services.Session!.Working, services.Catalog!, out _);
            var plan = SmClient.Customizer.Model.JoinPlan.Build(services.Session!.Working, chosen, services.Config!, services.Catalog!, side, services.Content);
            foreach (var (key, value) in plan.ToArgs()) if (!args.ContainsKey(key)) args[key] = value;
            FrontEndLaunch.Current = new JoinRequest(args.GetValueOrDefault("connect") ?? "", plan, services, services.Content);
            GD.Print($"loadout from the profile: {plan.Summary}");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            GD.PrintErr("profile: " + ex.Message + "; the class default is used");
        }
    }

    void Finish(string status, List<string> notes)
    {
        GD.Print(status);
        foreach (var n in notes) GD.Print("  note: " + n);
        var overlay = new CanvasLayer();
        overlay.AddChild(new Label { Text = status + (notes.Count > 0 ? $"\n{notes.Count} notes in the console." : ""), Position = new Vector2(12, 8) });
        AddChild(overlay);
    }

    public override void _Process(double delta)
    {
        // A few frames let textures upload and the first image settle before capturing.
        _elapsed += delta;
        if (_quitAfter is { } limit && _elapsed >= limit && (_screenshot is null || _screenshotEvery is not null)) { GetTree().Quit(0); return; }
        PollLocate();
        if (_locating is not null) return;   // still looking for the game: nothing to show or capture yet
        // The networked view waits until it is connected and the players are in view.
        // The loading screen (2026-11-07: black and LOADING alone) covers a join still connecting; the hint shows once the join failed (Esc works in both).
        if (_backHint is not null) _backHint.Visible = _network is { } hinted && hinted.ConnectionFailed;
        // perf-batch1 re-review finding 2: a failed or lost join (rejected, kicked, disconnected, no answer) is out of the match: the menu cap while its message waits for Esc
        // (a retry, rotation or profile switch drops the view and joins again, which sets it back).
        if (_fromFrontEnd && _network is { ConnectionFailed: true }) SmClient.FrontEnd.OptionsHost.SetInMatch(false);
        LeaveCheckStep();   // fix/leave-cleanup test aid (ModelViewer.LeaveCheck.cs)
        if (TryMusouRetry()) return;   // a Classic PvP join refused because of the own Musou server: stopped, joined again (no message)
        if (TryProfileSwitch()) return;   // host rules M2: the server plays another Classic PvP profile: join again on it (no message)
        if (_network is { JoinedOnce: true }) _profileSwitches = 0;   // a join that reached the match ends a run of switches
        if (TryRotationRejoin()) return;   // classic-maps-all: the server moves on to its next map: join the same address again
        UpdateConnectingPage();   // classic-ui-m4 (after the silent retries: review N3)
        if (_network is { JoinedOnce: true } joinedView) InputTestAfterJoin(joinedView);   // --connect-input-test (review B1 test aid; any join, --old-online-menu too)
        // --auto-back <seconds> (test aid): the Esc of a join that goes nowhere, pressed after that long.
        if (_fromFrontEnd && _launchArgs.GetValueOrDefault("auto-back") is { } autoBack && double.TryParse(autoBack, System.Globalization.CultureInfo.InvariantCulture, out var backAfter)
            && _network is { } stuck && (stuck.ConnectionFailed || stuck.StillConnecting) && _elapsed > backAfter) BackAtBlink();
        if (_screenshot is null) return;
        if (_blink is { Busy: true }) return;   // no capture of a half-black frame
        if (_network is not null ? !NetworkShotReady(_network) : _frontEnd is not null ? !_frontEnd.ReadyForScreenshot : ++_frames != 10) return;
        // --screenshot-every (showcase aid): a numbered series from the first ready frame until --quit-after.
        if (_screenshotEvery is not null && (_elapsed < _nextSeriesShot || (_onEffect && _network is { EffectInView: false }))) return;
        string name = _screenshotEvery is null ? _screenshot
            : System.IO.Path.ChangeExtension(_screenshot, null) + $"_{++_seriesIndex:000}" + System.IO.Path.GetExtension(_screenshot);
        // Relative names go to the private data folder, never into the repo (screenshots show original assets).
        string path = System.IO.Path.GetFullPath(System.IO.Path.IsPathRooted(name)
            ? name
            : System.IO.Path.Combine(GameInstall.DataRoot, "screenshots", name));
        // Never write into the repository or the game install, whatever path was given (".." included).
        if (_forbiddenScreenshotDirs.Any(dir => SmFormats.InstallPaths.IsWithin(path, dir)))
        {
            GD.Print($"screenshot refused: {path} is inside the repository or the game folder");
            _screenshot = null;
            if (_quit && _quitAfter is null) GetTree().Quit(1);
            return;
        }
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        var err = GetViewport().GetTexture().GetImage().SavePng(path);
        GD.Print(err == Error.Ok ? $"screenshot -> {path}" : $"screenshot failed: {err}");
        if (_launchArgs.GetValueOrDefault("text-audit") is { Length: > 0 } auditFile && _frontEnd is not null)   // ui/text-scale aid: the live text of the screen with its sizes (menus only)
            System.IO.File.WriteAllText(System.IO.Path.GetFullPath(auditFile), SmClient.Customizer.UiTextAudit.Dump(_frontEnd));
        if (_screenshotEvery is { } interval) { _nextSeriesShot = _elapsed + interval; _network?.ObserveTourAdvance(); return; }
        _screenshot = null;
        if (_quit && _quitAfter is null) GetTree().Quit(err == Error.Ok ? 0 : 1);
    }

    Aabb AddModel(StaticModel model, List<string> notes)
    {
        var mesh = new ArrayMesh();
        var textures = new Dictionary<string, Texture2D?>(StringComparer.OrdinalIgnoreCase);
        Aabb? bounds = null;
        var blockArrays = new Dictionary<int, Godot.Collections.Array>();
        foreach (var surface in model.Surfaces)
        {
            var block = model.Mesh.Blocks[surface.BlockIndex];
            int n = block.Positions.Length;
            if (n == 0 || surface.Range.IndexCount < 3) { notes.Add($"surface '{surface.Range.Name}' has no triangles; skipped"); continue; }
            var indices = new int[surface.Range.IndexCount - surface.Range.IndexCount % 3];
            for (int i = 0; i < indices.Length; i++) indices[i] = block.Indices[surface.Range.StartIndex + i];
            if (!blockArrays.TryGetValue(surface.BlockIndex, out var shared))
            {
                shared = BlockArrays(block);
                blockArrays[surface.BlockIndex] = shared;
                var blockBounds = new Aabb(shared[(int)Mesh.ArrayType.Vertex].AsVector3Array()[0], Vector3.Zero);
                foreach (var p in shared[(int)Mesh.ArrayType.Vertex].AsVector3Array()) blockBounds = blockBounds.Expand(p);
                bounds = bounds is { } b0 ? b0.Merge(blockBounds) : blockBounds;
            }
            // Surfaces of one block share its vertex arrays; only the index list differs.
            var arrays = shared.Duplicate();
            arrays[(int)Mesh.ArrayType.Index] = indices;
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
            mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, MaterialFor(surface, textures, notes));
        }
        AddChild(new MeshInstance3D { Mesh = mesh, Name = model.MeshName });
        return bounds ?? new Aabb();
    }

    internal static Godot.Collections.Array BlockArrays(SmFormats.Dcm.DcmBlock block)
    {
        int n = block.Positions.Length;
        var vertices = new Vector3[n];
        var normals = new Vector3[n];
        var tangents = new float[4 * n];
        var uv = new Vector2[n];
        var uv2 = new Vector2[n];
        for (int v = 0; v < n; v++)
        {
            vertices[v] = ToGodot(block.Positions[v]);
            normals[v] = ToGodot(block.Normals[v]);
            var t = ToGodot(new Num.Vector3(block.Tangents[v].X, block.Tangents[v].Y, block.Tangents[v].Z));
            (tangents[4 * v], tangents[4 * v + 1], tangents[4 * v + 2], tangents[4 * v + 3]) = (t.X, t.Y, t.Z, block.Tangents[v].W);
            uv[v] = new Vector2(block.Uv0[v].X, block.Uv0[v].Y);
            uv2[v] = new Vector2(block.Uv1[v].X, block.Uv1[v].Y);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        arrays[(int)Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Mesh.ArrayType.TexUV2] = uv2;
        return arrays;
    }

    internal static Material MaterialFor(StaticModelSurface surface, Dictionary<string, Texture2D?> cache, List<string> notes)
    {
        var material = new StandardMaterial3D
        {
            TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
            AlbedoColor = new Color(1f, 0.2f, 0.8f),    // placeholder colour when no original texture resolves
        };
        if (surface.DiffuseName is null || surface.DiffuseDds is null) return material;
        if (!cache.TryGetValue(surface.DiffuseName, out var texture))
        {
            var image = new Image();
            var err = image.LoadDdsFromBuffer(surface.DiffuseDds);
            texture = err == Error.Ok ? ImageTexture.CreateFromImage(image) : null;
            if (texture is null) notes.Add($"texture '{surface.DiffuseName}' failed to decode: {err}");
            cache[surface.DiffuseName] = texture;
        }
        if (texture is not null) { material.AlbedoTexture = texture; material.AlbedoColor = Colors.White; }
        return material;
    }

    /// Bounds and average front direction of the triangles drawn with one material, for close inspection.
    static (Aabb Bounds, Vector3 Facing)? FocusOn(StaticModel model, string material, List<string> notes)
    {
        Aabb? bounds = null;
        var facing = Vector3.Zero;
        foreach (var s in model.Surfaces.Where(s => s.Range.Name.Equals(material, StringComparison.OrdinalIgnoreCase)))
        {
            var block = model.Mesh.Blocks[s.BlockIndex];
            for (int i = s.Range.StartIndex; i < s.Range.StartIndex + s.Range.IndexCount; i++)
            {
                var p = ToGodot(block.Positions[block.Indices[i]]);
                bounds = bounds is { } b ? b.Expand(p) : new Aabb(p, Vector3.Zero);
                facing += ToGodot(block.Normals[block.Indices[i]]);
            }
        }
        if (bounds is null) { notes.Add($"--focus: no surface uses material '{material}'"); return null; }
        return (bounds.Value, facing.LengthSquared() > 0 ? facing.Normalized() : new Vector3(1, 0.35f, 1).Normalized());
    }

    void AddCameraAndLights(Aabb bounds, Vector3? facing = null)
    {
        var center = bounds.GetCenter();
        float radius = Mathf.Max(bounds.Size.Length() * 0.5f, 0.5f);
        var camera = new Camera3D { Far = radius * 20f, Near = Mathf.Max(radius * 0.001f, 0.01f), Fov = 60f };
        AddChild(camera);
        // Distance at which a sphere of this radius fits the vertical field of view, with a margin.
        float distance = radius / Mathf.Sin(Mathf.DegToRad(camera.Fov * 0.5f)) * 1.1f;
        var direction = facing ?? new Vector3(1f, 0.35f, 1f).Normalized();
        camera.GlobalPosition = center + direction * distance;
        camera.LookAt(center, Mathf.Abs(direction.Dot(Vector3.Up)) > 0.99f ? Vector3.Forward : Vector3.Up);

        var sun = new DirectionalLight3D { ShadowEnabled = true, LightEnergy = 1.1f };
        AddChild(sun);
        sun.RotationDegrees = new Vector3(-50f, 35f, 0f);

        var environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.18f, 0.2f, 0.23f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new Color(0.55f, 0.57f, 0.6f),
            AmbientLightEnergy = 0.6f,
            TonemapMode = Godot.Environment.ToneMapper.Filmic,
        };
        AddChild(new WorldEnvironment { Environment = environment });
    }

    /// The game is Z-up (docs/discovery.md); Godot is Y-up. A rotation, so triangle winding is unchanged.
    static Vector3 ToGodot(Num.Vector3 v) => new(v.X, v.Z, -v.Y);

    static Dictionary<string, string?> ParseArgs(string[] args)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--")) continue;
            string key = args[i][2..];
            string? value = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : null;
            result[key] = value;
        }
        return result;
    }
}
