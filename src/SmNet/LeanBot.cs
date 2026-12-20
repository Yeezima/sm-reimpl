namespace SmNet;

/// <summary>
/// perf/lean-bots (ours; spec "Test bots"): when the networked client loads only what a test bot's simulation, prediction, navigation and aiming
/// read. A headless bot is seen and heard by nobody, yet it used to load the whole presentation (map meshes and textures, lighting, effects, looks,
/// weapon models, ragdolls, decals: 600 to 700 MB working set each), and the menu's hosting can start up to 15 of them on the player's own PC.
/// Engine-free so it can be tested; the Godot client calls it with its display server's name and its user arguments. The simulation and the
/// protocol never use it.
/// </summary>
public static class LeanBot
{
    /// <summary>The opt-out flag (<c>--bot-full-load</c>): a bot that loads everything (tests that need its visuals).</summary>
    public const string FullLoadFlag = "bot-full-load";

    /// <summary>bots/a1-perf (2026-11-23): <c>--bot-frame-profile</c>, the <c>--frame-profile</c> phase table for a lean bot (lean-safe: it only reads clocks, so the bot stays lean and measures itself).</summary>
    public const string FrameProfileFlag = "bot-frame-profile";

    /// <summary>bot-slim-1210 (2026-12-10, for one release): <c>--old-bot-map-load</c>, a lean bot's collision world with a copy of the level's triangles per mesh, as before (the shared world's switch back).</summary>
    public const string OldMapLoadFlag = "old-bot-map-load";

    /// <summary>Godot's name for the display server of a <c>--headless</c> run.</summary>
    public const string HeadlessDisplayServer = "headless";

    /// <summary>
    /// perf/pass-1 (merged into this lean mode): a lean bot's frame cap, the server's 30 Hz tick (a bot samples one input a tick); before, a headless bot ran
    /// uncapped at about 134 frames a second. <c>--bot-fps n</c> overrides it (0 = no cap); Godot's own <c>--max-fps</c> before <c>--</c> wins. Ours.
    /// </summary>
    public const int FrameCap = 30;

    /// <summary>perf/pass-1: a lean bot's engine physics steps a second (Godot's default 60; a lean bot has no ragdolls or physics props, ours).</summary>
    public const int PhysicsTicks = 30;

    /// <summary>The frame-cap override flag (<c>--bot-fps n</c>, 0 = no cap).</summary>
    public const string FpsFlag = "bot-fps";

    /// <summary>bots/a1-perf (2026-11-24): <c>--bot-jump-threads n</c>, the threads a bot client's jump-link build may use (n at least 1; test aid and tuning switch).</summary>
    public const string JumpThreadsFlag = "bot-jump-threads";

    /// <summary>bots/a1-perf: a machine with at most this many logical cores is small: a lean bot's jump-link build there uses one thread (ours).</summary>
    public const int SmallMachineCores = 8;

    /// <summary>
    /// bots/a1-perf (2026-11-24, ours): the threads of a bot client's jump-link build. <paramref name="overrideText"/> (<c>--bot-jump-threads</c>'s value) when it is a whole number 1 or
    /// above; else a lean bot on a small machine (<see cref="SmallMachineCores"/> or fewer) uses one; else a third of the cores, at least 1 and one core always free (bots/new-maps, as before).
    /// The thread count changes how long the build takes, never the links (the set is byte for byte the same) or the cache key.
    /// </summary>
    public static int JumpBuildThreadsFor(string? overrideText, int processorCount, bool lean)
    {
        if (overrideText is not null && int.TryParse(overrideText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) && n >= 1) return n;
        if (lean && processorCount <= SmallMachineCores) return 1;
        return System.Math.Max(1, System.Math.Min(processorCount / 3, processorCount - 1));
    }

    /// <summary>The frame cap of a lean bot: <paramref name="overrideText"/> (<c>--bot-fps</c>'s value) when it is a whole number 0 or above, else <see cref="FrameCap"/>.</summary>
    public static int FrameCapFor(string? overrideText) =>
        overrideText is not null && int.TryParse(overrideText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int fps) && fps >= 0 ? fps : FrameCap;

    /// <summary>
    /// Test aids that measure or capture the presentation (animation, camera, looks, sound, frame-time probes, screenshots, demos): a bot started
    /// with any of them loads everything, as before, so headless probe runs keep measuring what they measured (each implies <c>--bot-full-load</c>).
    /// </summary>
    public static readonly IReadOnlySet<string> PresentationAids = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase)
    {
        "warfront-hooks-test", "weather-shelter-test", "hit-dir-demo", "log-hit-dir", "old-classic-hit-dir", "log-hit-dir-paths", "capture-fill", "observe-stage-front", "stab-recovery-test", "warfront-results-demo", "warfront-selftest", "warfront-station-test", "warfront-ui-demo", "anim-probe", "log-fov", "fov-demo", "old-melee-fov", "tracer-probe", "fire-test", "log-power-glow", "old-kraken-tracer", "tfw-bay-capture", "log-melta-follow", "hip-probe", "yaw-probe", "pan-rate", "transition-probe", "transition-sweep", "camera-probe", "camera-selftest", "camera-back", "motion-probe",
        "log-loading-tips", "frame-profile", "frame-stats", "perf-tour", "look-churn", "look-log", "look-closeup", "picker-demo", "picker-on-death", "picker-deploy", "bot-change-loadout",
        "hud-capture-demo", "log-capture-bar",   // capture-feedback-1220: the capture bar's screenshot aid and its log are written by the HUD's draw, so they need the HUD
        "no-extra-transitions", "brace-turn-test", "no-brace-turn", "brace-turn-cam", "no-sprint-stop", "no-sprint-start", "no-turns", "log-sprint-edges", "feel-shots-dense",   // install transitions: the restore switches change what is drawn, so a lean bot would not show them
        "bot-gait", "gait-sweep", "action-sweep", "bot-turn-sweep", "turn-sweep-fire", "latency-probe", "bullet-probe", "show-shot-rays", "camera-hide-log",
        "connect-input-test",   // classic-ui-m4: a mouse motion and a click after a join from the online menu, logging the capture decision (presentation only)
        "knife-grip-capture", "log-knife-grip",   // knife-grip-1210: the grip capture views and the grip log (presentation only)
        "input-script", "grab-frames",   // the QA input script and its own-view frame grab (InputScriptPlan; a capture of the presentation)
        "slash-trace", "claw-crackle-demo", "claw-glow-test", "run-start-log", "log-sound", "sound-mix-roll-hop-proof", "log-footsteps", "reload-capture", "reload-probe", "ork-capture", "screenshot", "screenshot-every", "text-audit",
        "record-demo", "spectate", "ragdoll-debug", "death-orbit-test", "death-cursor-test", "no-shader-sweep", "old-ragdoll-world", "hit-reaction-test", "damage-demo", "aim-test", "hud-demo", "hud-rewards-demo", "hud-headshot-demo", "hud-score-demo", "hud-vitals-demo", "hud-clip-demo", "hud-plasma-demo", "hud-switch-demo", "death-screen-demo", "death-screen-shots", "armory-press-test", "armory-press-esc", "death-screen-as-human", "spawn-pick-test", "hud-launcher-demo", "scope-spread-demo", "pound-marker-demo",
        "crosshair-demo", "hud-edit-demo", "hud-layout-demo",   // crosshair-hud-1201: the crosshair and HUD layout demos only change drawing
        "power-flash-demo", "log-power-flash", "power-flash-at",   // fx/power-flash: the hit flash demo and its log
        "pvp-hit-fx-demo", "pvp-hit-fx-every", "log-hit-fx",   // pvp-hit-fx: the shot-look demo on the nearest other player and its log
        "log-vent-move",   // vent-anywhere-1206: the drawn vent clip per move (Extended, Warfront)
        "sound-hit-audit", "old-hit-steal", "bot-predicted-hits",   // sound-reliability-1209: the on-hit sound audit, the old steal and a bot's predicted hit confirms (sound: a bot with them loads everything)
        "log-hit-signature",   // hit-signatures (2026-11-30): the HITSIG line per hit sound, contact effect, flash and break (sound and effects: a bot with it loads everything)
        "player-hit-fx", "no-player-hit-fx", "player-hit-burst", "no-damage-glow", "old-classic-hit-fx", "melta-burn-on-hit", "old-pack-death-flash", "old-pack-death-thrust", "jump-test-die", "log-pack-death",   // classic-no-player-hit-fx (owner 2026-11-11): Classic PvP's on-hit effects on players back (the before look)
        "old-armour-hit-fx",   // hit-glows-1213 (owner 2026-12-13): the armour-hit bubble back and the marker glows not found (the before look)
        "musou-hud-demo",   // added content Musou (MU3): the Musou HUD and telegraphs with made-up values
        "musou-gore-demo",   // added content Musou (pass 2 M10): the scripted feed of the gore
        "musou-death-spike-test",   // added content Musou (night batch 2026-11-06): the whole scripted crowd dies at once, the frame times measured
        "log-ork-blood",   // added content Musou (gore-original): the original blood's per-kill log
        "feel-probe", "log-musou-contact",   // added content Musou (combat feel 2026-11-09): the contact timing and the predicted contacts, read where the crowd is drawn
        "spear-probe", "demo-melee", "demo-primary", "preview-weapon-cycle", "preview-weapon-rounds", "preview-yaw", "preview-zoom",   // added content Musou (arsenal W3, 2026-11-10): the spear's carry-grip measurement (--viewer) and the demo profile's melee weapon (--customizer)
        "demo-versatility",   // classic-ui-m2: the demo profile's slot 1 carries Weapon Versatility (--customizer / --menu-screen screenshots, like demo-melee)
        "musou-old-autocannon-fx",   // added content Musou (musou/autocannon-dust 2026-11-12): the autocannon's full dust and no chunks, the before look
        "tfw-autocannon-capture", "tfw-autocannon-impact-capture",   // added content Musou (arsenal W1, W1c, 2026-11-10): the autocannon's screenshot gate, a scripted fight; its impacts on a wall and the ground
        "tfw-zoom-capture",   // added content Musou (2026-11-12): the Librarian's zoom stills next to a Tactical's
        "dn-buff-probe", "dn-da-clean", "dn-da-close", "dn-da-death", "dn-da-film", "dn-da-overcharge", "dn-da-wreck", "dn-feel-log", "dn-muzzle-log", "no-damage-vignette", "no-damage-flash", "dn-light-log", "dn-orks", "dn-da-melta", "dn-film", "dn-fire-film", "dn-melee-film", "dn-pick", "dn-raw-strike", "old-dn-torrent", "old-dn-shake", "dn-torrent-count", "dn-torrent-radius", "dn-torrent-cone", "dn-torrent-jitter", "dn-torrent-spin", "dn-torrent-log", "dn-survive", "chaos-dreadnought",   // Musou Dreadnought film and capture aids (2026-11-15): a lean bot given one loads what it needs
        "tfw-dreadnought-capture",   // added content Musou (Dreadnought D2+, 2026-11-15): the Dreadnought's scripted stills and film
        "menu-stop-row-demo", "show-setup", "panel-debug", "options-short", "dump-rows", "options-toast",   // ui/overhaul menu screenshot aids (the front end is never a bot)
        "log-fx-plays",   // effects (2026-11-15): logs every effect play for the bolt-smoke and autocannon-dust checks
        "log-execution-cues", "no-execution-cues", "no-execution-gore",   // added content Executions (cues, 2026-11-27): the finisher sounds and blood are presentation; a lean bot loads no audio
        "execution-demo-enemy", "execution-demo-remote-victim",   // added content Executions (head cut, 2026-11-27): demo victims taken from the drawn crowd or a remote player's look
        "tfw-pod-test",   // added content Musou (2026-11-12): the drop pod assault's scripted check (record, landing, marines, retreat) and its captures
        "tfw-feel-capture",   // added content Musou (combat feel): a short scripted fight for the before / after captures
        "tfw-weight-capture", "tfw-weight-pack", "tfw-weight-log", "log-musou-weight",   // added content Musou (weight pass 2026-11-10): the scripted baseline moves and their frame log
        "tfw-fight-capture", "tfw-sound-capture", "tfw-sound-fire-seconds", "musou-own-layer-db", "musou-own-layers", "tfw-sound-capture-long", "log-musou-flinch",   // added content Musou (capture banners, sound A/B 2026-11-10): the banner flip and the mix captures
        "tfw-arc-capture", "log-musou-arcs", "old-musou-arc", "tfw-arc-delay", "tfw-arc-scene",   // added content Musou (swing arc 2026-11-10; old-musou-arc 2026-11-15 restores the unlimited, unoccluded arc): the arc stills' scripted swings and the arc log
        "tfw-spear-capture", "claw-spear-test", "tfw-claw-capture", "old-claw-model", "no-claw-arcs", "tfw-spear-carry-film", "tfw-spear-film", "tfw-spear-spot", "tfw-spear-hide-others", "tfw-spear-film-kind",   // added content Musou (arsenal W3b, 2026-11-10; the films and their open spot, spear pass 4): the spear's in-match stills and films and the claw / spear preview stage
        "shimmer-probe", "shimmer-trace",   // added content Musou (ashfall/no-flicker): the kit gallery's shimmer measure
        "guard-demo", "guard-demo-at", "guard-no-vat", "tfw-deploy", "tfw-test", "tfw-test-downs", "tfw-test-win", "tfw-test-fight", "tfw-fight-seconds", "tfw-test-capture", "tfw-capture-seconds", "tfw-capture-weak", "tfw-fire-test", "tfw-fire-at", "tfw-fire-cam", "tfw-fire-cam-run", "tfw-reduce-motion", "tfw-orbital-test", "tfw-librarian", "librarian-demo",   // added content Musou (TF7a; the Librarian pass 2: the Stormbird pick, the capture script): the scripted Guardsmen, the skinned crowd only, a scripted Deploy
        // review round (L2): the remaining probes, logs, captures and sweeps of the client
        "pose-pop-probe", "turn-probe", "turn-probe-events", "turn-probe-trace", "transition-probe-csv", "transition-probe-trace", "anim-probe-csv", "motion-probe-worst",
        "gait-sweep-fire", "ui-sound-probe", "log-fall", "log-falls", "log-upper", "log-sprint-edges", "log-death-fx", "bot-ledge", "ledge-charge", "ledge-jump", "ledge-trace", "hop-rules-test", "hop-rules-cycle", "hop-rules-at",
        "ragdoll", "ragdoll-rest", "ragdoll-delay", "screenshot-at", "screenshot-on-effect", "demo-look", "demo-profile", "demo-no-quit", "play-demo",
        "jump-test", "slash-test", "dash-wall-test", "pound-test", "stomp-test", "stomp-move-test", "swing-test", "swing-trace", "log-lunge", "carry-test", "camera-test", "log-melee-fx", "log-plasma-fx", "laser-test", "shot-test", "barrel-test", "barrel-probe", "old-barrel", "reload-test", "ork-test", "guard-test", "warboss-test", "musou-crowd-test", "emblem-test", "appearance-test", "ui-selftest", "lock-demo",
        // the screenshot waits
        "wait-players", "wait-melee", "wait-blast", "wait-jump", "wait-match-end", "wait-death", "wait-fall", "wait-fall-land", "wait-flinch", "wait-frames", "wait-switch",
        // gamepad: the synthetic controller script (a human client; a bot takes no pad)
        "pad-test",
        // anim/melee-flow: the probe's clip labels, the foot lock's trace, the stun-strike shake's log
        "transition-probe-clips", "clip-lock-trace", "log-stun-shake",
        // night batch 2026-11-06 anim/sword-legs: the leg probe and its trace, the old legs and the stride cap sweep
        "leg-probe", "leg-trace", "old-sword-legs", "stride-cap",
        // anim/strafe-blend: the direction-change bot script and the probe's per-event lines
        "direction-sweep", "transition-probe-directions",
        // fix/stow-right: the switch test view and its probe, the capture window, the bot that switches for the capture
        "switch-test", "switch-probe", "wait-switch-window", "bot-switch-every",
        // fx/character-visuals: the armour flash demo
        "armour-flash-demo", "slash-cone-demo", "stim-glow-demo", "old-bolt-tracer", "old-bolt-fx", "bolt-fx-demo", "bolt-smoke-scene", "bolt-smoke-classic", "bolt-smoke-dir", "fx-skip", "fx-tree", "centred-score-box", "old-score-font", "log-musou-react", "react-probe", "tfw-plasma-capture", "hud-points-demo", "hud-score-burst", "hud-pickup-demo", "old-pistol-tracer",
        // anim/melee-interaction: the charge impact's log and the capture of its frames
        "log-charge-impact", "charge-shots",
        // feel/weight-impact: the weight pass before / after, whole and by part, and its log
        "old-feel", "old-camera-impulse", "old-landing-settle", "old-recoil-weight", "old-flinch-weight", "old-strike-entry", "old-heavy-footfall", "log-weight-feel", "feel-shots", "jump-test-pound", "old-pack-idle", "old-air-legs", "log-air-legs", "jump-test-air-melee",
        // jump-pack death (2026-11-11): the mid-air death's before (the ragdoll at once)
        "no-jump-death",
        // series-37 integration (2026-11-25): aids of branches made before T1's flag scan: the hammer dash clips' capture and log (transitions batch 2), the drawn Dir 180 strike log (sim/hammer-180), the melee camera's mode log and demos (camera/melee-orbit)
        "dash-dirs-test", "log-dash", "log-hammer-180", "log-melee-mode", "melee-orbit-demo", "melee-orbit-demo-point",
        "execution-demo", "execution-selftest", "execution-test", "executions-x6-demo", "executions-x6-test",   // executions X5/X6: the paired clips' viewer, the presenter's self-test and demo rows, the marker and overshield demos
        "capture-1080", "capture-backdrop", "gore-streak-capture", "gore-streak-probe", "hit-dir-demo-power",   // gore streak and the gore-visibility line: the streak's capture stage and probe, the power flash in the hit-dir demo
        "gore-streak-capture-repeat", "gore-streak-capture-key",   // gore streak per-hit variation (2026-11-28): the capture stage's repeated hit and its key time
        "log-hop-hold",   // pistol hop hold (batch pistol-hop-arm-1206, classified at merge batch 5): logs the drawn arm hold of own and seen players
        "crowd-pose-verify", "crowd-frame-verify", "crowd-far-verify", "crowd-sort-verify",   // Warfront crowd perf C1-C5 (revival 2026-12-08): the identical-output proofs compare the drawn crowd, so a bot that runs one loads everything
        "muzzle-probe", "muzzle-probe-every", "muzzle-probe-sweep", "muzzle-probe-pitch-min", "muzzle-probe-pitch-max", "muzzle-probe-out",   // barrel-shots-1213 T0: the drawn muzzle samples need the weapon models
        "laser-probe",   // the lascannon probe measures the drawn laser from the weapon model's muzzle marker
        "wf-breach-demo", "wf-breach-demo-daemons", "wf-breach-demo-frames", "wf-breach-demo-lift", "wf-breach-demo-range", "wf-duel-demo", "wf-duel-demo-shots",   // Chaos Warfront C4c/C5c: the breach look's and the duel HUD's synthetic stills
    };

    /// <summary>
    /// Flags that look like test aids (by <see cref="LooksLikeAid"/>) but only steer or log the bot's simulation-facing behaviour, so a lean bot keeps them
    /// (<c>--bot-trace</c>: one CSV line per input tick).
    /// </summary>
    /// <remarks>perf/pass-1's <c>--perf-probe</c> only reads the engine's and runtime's counters (frame times, renderer, memory, GC), so a lean bot keeps it: it
    /// measures the lean bot itself.</remarks>
    public static readonly IReadOnlySet<string> LeanSafeAids = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase) { "tfw-no-capture-hud", "musou-old-capture-ui", "tfw-bot", "bot-trace", "test-window", "perf-probe", FrameProfileFlag,
        "no-capture-stingers",   // survey extras: only silences the Seize Ground capture stingers (a lean bot plays no sound)
        "no-capture-tick", "no-capture-bar",   // capture-feedback-1220 rollback switches: only silence the capture tick or remove the HUD's capture bar (a lean bot plays no sound and draws no HUD)
        "old-bot-throws",   // bot-grenade-safety (owner 2026-11-11): the Classic PvP bots' old throws and no holds (it steers the bot, it draws nothing)
        // player feel item 2 test aids (2026-11-30): the trace (also of a remote marine) and the sweep only steer or log, so on their own they keep a bot lean. Every item 2 gate run also gave
        // --bot-gait, a presentation aid, so those runs loaded everything (review I3, 2026-12-01: an earlier note here called them lean bots).
        "feel-trace", "feel-trace-remote", "strafe-stop-sweep",
        "bot-grenade-demo", "bot-grenade-hold-ticks", "bot-grenade-hold-continuous",   // grenade capture input only
        "smoke-clear-probe" };   // observes an existing rendered view; a lean bot still skips presentation

    /// <summary>A flag name that reads like a test aid (a probe, log, trace, capture, sweep, test, screenshot, wait or demo): each must be classified (tested).</summary>
    public static bool LooksLikeAid(string name) =>
        name.Contains("probe", System.StringComparison.Ordinal) || name.StartsWith("log-", System.StringComparison.Ordinal) || name.Contains("trace", System.StringComparison.Ordinal)
        || name.Contains("capture", System.StringComparison.Ordinal) || name.Contains("sweep", System.StringComparison.Ordinal) || name.EndsWith("-test", System.StringComparison.Ordinal)
        || name.Contains("selftest", System.StringComparison.Ordinal) || name.StartsWith("screenshot", System.StringComparison.Ordinal) || name.StartsWith("wait-", System.StringComparison.Ordinal)
        || name.Contains("demo", System.StringComparison.Ordinal);

    /// <summary>
    /// True when the presentation-only loads are skipped: the client runs as a test bot (<c>--bot</c>), under the headless display server (nothing is
    /// drawn), and neither <c>--bot-full-load</c> nor a <see cref="PresentationAids">presentation test aid</see> was given. A human client, a windowed
    /// bot (screenshots, recordings) and a demo replay always load everything.
    /// </summary>
    /// <param name="bot">The client runs as a test bot (<c>--bot</c>).</param>
    /// <param name="displayServer">Godot's <c>DisplayServer.GetName()</c>.</param>
    /// <param name="userArgs">The client's user arguments (after Godot's <c>--</c>), flags spelled <c>--name</c>.</param>
    public static bool Decide(bool bot, string? displayServer, IEnumerable<string> userArgs)
    {
        if (!bot || !string.Equals(displayServer, HeadlessDisplayServer, System.StringComparison.OrdinalIgnoreCase)) return false;
        foreach (var arg in userArgs)
        {
            if (!arg.StartsWith("--", System.StringComparison.Ordinal)) continue;
            string name = arg[2..];
            int eq = name.IndexOf('=');
            if (eq >= 0) name = name[..eq];
            if (string.Equals(name, FullLoadFlag, System.StringComparison.OrdinalIgnoreCase) || PresentationAids.Contains(name)) return false;
        }
        return true;
    }
}
