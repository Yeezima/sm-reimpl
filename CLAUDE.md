# CLAUDE.md — sm-reimpl

## Goal
Public positioning: SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC. It requires the original Steam installation. Use this framing in player-facing materials; technical descriptions may explain the custom client and server without presenting the mod as a separate game.

Reimplement the **multiplayer** of *Warhammer 40,000: Space Marine* (2011, PC, Steam app 55150) as faithfully as the
evidence allows. The engine reads content from each player's own install. The intentional change is server-authoritative
networking with dedicated servers. Everything else defaults to the original behavior: no redesign, rebalancing, or new
features without a reason tied to that goal. Do not confuse this game with Space Marine 2 (2024), or with the 2025 Master
Crafted Edition (app 3169520).

**Faithful first.** Classic multiplayer follows the original wherever evidence permits. The October 28 Ork-only addition was a dated scope decision. Use the current owner-approved brief for extended content.
Tag estimates, guesses, interpretations and "ours" values with spec `kind` and `confidence`. Keep the refine register (`docs/refine-register.md`, `smtool refine-register`) as the human playtest checklist.

**Added content stays separable (owner, 2026-10-28):** "i want to retain the ability to separate the 'added content' work from the rest of the
project at any time." Future features must keep SM1-only play selectable through an existing profile or feature switch, or one small configuration change.
On the usual build, `--content faithful` selects `ContentExtras.None`. Choose it on both the server and the networked client. `ContentProfiles.DefaultName` supplies the fallback when no profile is otherwise selected.
Keep optional feature code in `Extras/<Feature>/` behind `Extras*` hooks as described in [the added-content contract](docs/added-content.md).
`faithful-build.cmd` separately requests an extras-disabled build and tests with `-p:SmExtras=false`. Faithful Build work and checks stay deferred. Claim an end-to-end runtime or build pass only with evidence for that candidate.

## Scope (decided by the user, 2026-10-26)
- **In:** PvP (Annihilation, Seize Ground; Space Marines vs Chaos, up to 8v8) and **Exterminatus** (online co-op waves,
  which needs Ork/Chaos AI enemies). Plus whatever these need: MP maps, MP/co-op blueprint sets, player classes, wargear,
  weapons, armour customization and paint, progression and unlocks, front-end flow to get into a match.
- **Out:** the singleplayer campaign (chapters, cinematics, story sequences, campaign-only characters and AI). Touch
  singleplayer content only when multiplayer depends on it, and note the dependency.
  Noted dependencies: Musou Mode's Warboss draws the campaign's `warboss_regular` body and `cinematic_warboss` head
  (`ebp_sets__sequence2_core_units`; docs/discovery.md "Warboss model"); Musou's Stormboy uses the campaign's `boy_stormboy` +
  `havok_stormboy` from `ebp_sets__s002-001` (docs/discovery.md "Exterminatus Ork roster").
  Musou's Ashfall wind bed plays `play_wind_open` from the campaign region bank `rgn_onthetrail_r100_player_01` (no wind in the MP banks; musou/soundscape 2026-11-12).
  The customizer's bare heads (armour Series B, 2026-11-27) use the campaign's `ingame_titus`, `ingame_leandros`, `ingame_sidonus` head packages (docs/discovery.md "Bare campaign heads").
- Content map (Verified-local by archive names): PvP = `data/chunks/mp_*`, `ebp_sets__mp_versus_set`,
  `wargear__mp_sm`/`wargear__mp_csm`, `data/packages/*_mp_*`; Exterminatus = `data/chunks/cp_maps__*`/`cp_map_*`,
  `ebp_sets__mp_coop_*`, `ork_core_units`/`chaos_core_units`; shared = `player_set`, packages `sm_*`/`csm_*`,
  camera/aim tuning packages. Singleplayer = `part_0*`, `ebp_sets__s0*`/`seq*`/`campaign_*`, `cinematic*`, `entourage_*`.

## Settled decisions (do not reopen without a concrete blocker)
- Independent engine reimplementation that loads the user's installed content at runtime.
- Original files and anything extracted or converted from them never enter the repo or builds.
- License: GPL-3.0 (decided 2026-10-26). Code derived from GPL-3.0 tools is allowed with its source named; code from
  tools without a usable license still is not.
- Stack: .NET 10 LTS for readers, simulation, networking, and dedicated server; Godot 4.7.2-stable .NET for the client.
  Reasons are in `docs/architecture.md`.
- The user wants minimal personal effort: automate the work. Before building anything that is not a simple, unambiguous change, ask
  clarifying questions whenever the request has more than one reasonable reading, with a recommended answer for each (the owner's
  global rule of 2026-11-19 applies here too).
- Agent team: in this repository these rules override the global swarm workflow in the user's own instructions. There is no cap on the number
  of agents (owner, 2026-11-24); only Godot is capped (hard rules). Roles, models and efforts follow the coordination lead protocol sections
  8 and 9: Opus Medium implements game and test code, a Sonnet tester verifies and edits neither code nor tests, Fable High reviews
  independently. Work that may outlive the lead runs as its own session, started by the lead with that model and effort; in-process agents
  are for short jobs and use the definitions in `.claude/agents/`, which also load for a session started as that agent
  (`claude --agent swarm-developer`). A plain session gets no agent guard.

## Hard rules
- Test runs (agents, bots, playtest scripts) start servers with `--bind 127.0.0.1`: a server listening on every
  interface makes Windows Firewall ask the owner about each new SmServer copy.
- Nothing in tests, tools or test runs binds 0.0.0.0 / every interface (owner, 2026-10-28: Windows Firewall prompts for testhost, Godot
  and SmServer): sockets bind 127.0.0.1, servers `--bind 127.0.0.1`, the Host panel and `Host.cmd` are tested in "This PC only" mode.
- Test runs never disturb the owner's desktop (owner, 2026-10-28 and 2026-10-31: no window may flash or take focus): start Godot only through
  `godot.cmd` (headless by default, no console window); a windowed client (only when a screenshot or recording needs rendering)
  uses `godot.cmd --windowed`, which runs it on a private hidden desktop. Never run Godot or its console exe directly.
- Godot cap (owner, 2026-11-25: "Limit godot agents to not max out memory. Nothing else should be limited in terms of parallel actions."):
  at most 10 Godot instances on the PC and at most 1 windowed client. `godot.cmd`, `bots.cmd` and the release scripts enforce both and
  refuse a start past either limit: wait and retry, never start Godot another way. Only an owner-approved ship may go up to 18 instances
  (owner, 2026-12-11). Agents, builds, servers and tests are not capped. Heavy runs go through the PC line (agent-coordination
  `operations/pc-line/`).
- The game install is **read-only**. Open with `FileAccess.Read`. Never write, rename, or patch inside it,
  including saves, config, Steam files, and online services.
- Private cache: `%LOCALAPPDATA%\sm-reimpl\cache` (outside the repo). Never commit or package it.
- No original bytes in tests. Generate synthetic fixtures (`SyntheticObpkWriter`).
- No absolute local paths or account IDs in committed files. The machine path goes in `config/local.json` (git-ignored).
  That covers docs, comments, spec rows and release notes too (owner, 2026-11-10: "Scrub local pc folder paths ands any other sensitive or identifying information from public view"): write `<media folder>\...`, `%LOCALAPPDATA%\sm-reimpl\...` or "the owner's media folder", never an expanded local path (`PublicTextGuardTests` enforces it).
- Never open, read, print, grep, copy or name `config/local.json` in a command or tool call: it holds live secrets. This applies to every role,
  read-only ones included. For the game path, use the discovery code or run the tools. One exception: the lease holder may hard-link the file
  into its own fresh clone for a ship, without reading it, and removes the link afterwards.
- Out of scope: executable decompilation, binary patching, DRM circumvention, replacing online services.
  Do not reuse code from tools without a usable license (e.g. smbod, which is decompiled).
- Use the approved brief and the coordination lead protocol for branch pushes; workers push only their own scoped branch and never merge.
  Merge authority (owner, 2026-12-11): every merge into main needs the owner's yes on a card in the lead chat, except during a window or for
  a task for which the owner has paused that approval in his own words (for example "overnight" or "this batch"); only the lease holder
  merges, and a green check, a review verdict or the general work approval is not that yes. Tester publication or deployment requires
  separate owner ship approval for the exact candidate, and an approved ship includes the matching VM server update (details in the
  coordination handoff). Spending requires separate owner authorization.
- Label results accurately: *original asset loaded* / *placeholder demonstration* / *supported by evidence* /
  *provisional approximation* / *implemented but untested*.
- Record every gameplay parameter in `spec/behavior.md` with value, units, timing basis, source, confidence, and kind.
  Keep original units when their meaning is unknown.

## Everyday commands
```bat
dotnet build SmReimpl.slnx && dotnet build client/SmClient.csproj   :: both builds
dotnet test                                                         :: all tests (fails when the refine register is stale)
:: CI (.github/workflows/guards.yml) runs the public-text guard, the refine-register check and the agent guard's self-test on every PR and push to main
smtool.cmd refine-register [--check]  :: regenerate docs/refine-register.md after any spec/behavior.md or changes-from-original.md edit
faithful-build.cmd                    :: extras-disabled solution/client builds and tests (-p:SmExtras=false), work and checks deferred
client.cmd                            :: the front end (opens a game window on the desktop: owner use)
client.cmd --connect 127.0.0.1:<port> --bot [--class c] [--side s]   :: a headless bot client; without --bot it opens a visible window
server.cmd --bind 127.0.0.1 --port <p> [--mode annihilation|seize] [--honor-side-requests] [--bot-damage-scale f]
bots.cmd --connect 127.0.0.1:<port> --marines N --chaos M   ::  bots.cmd --stop [--run <id>]  (this checkout's runs, or one run)
release.cmd -Smoke                    :: build and smoke-test the tester zip locally (PowerShell)
ship.cmd -Approval <decision file> [-DryRun] [-Playtest]   :: owner's one-command playtest release (docs/releasing.md)
```
The full reference of every command, flag and test aid is in `docs/commands.md`.

For lookups, use source search. For shared simulation or network impact, consult the [coordination tool-choice rule](https://github.com/Yeezima/agent-coordination/blob/main/operations/lead-protocol.md#11-source-search-and-graphify). `Extras*` partial-method hooks are a known graph blind spot. Commands, stale-index handling and the lead's post-fast-forward index maintenance are in [the command guide](docs/commands.md#graphify-code-graph).

## Historical Classic alpha scope
The October 27–28, 2026 alpha targeted Annihilation and Seize Ground on Manufactorum. Exterminatus was deferred. That alpha included the ten-slot custom-class and armour customizer, and all equipment was unlocked. Use the current approved brief for active work.

## Current work and published builds
Read the [coordination lead protocol](https://github.com/Yeezima/agent-coordination/blob/main/operations/lead-protocol.md) for roles, gates and verification. Read the [lease and latest handoff](https://github.com/Yeezima/agent-coordination/blob/main/state/lead.md) and [active batches](https://github.com/Yeezima/agent-coordination/blob/main/state/active-batches.md) at the coordination commit named in the assignment. The owner-approved brief defines current scope.
Identify the last shipment from [published tester releases](https://github.com/Yeezima/sm-reimpl-releases/releases). Record the candidate separately by full game SHA and build ID. Warfront design and evidence are in `docs/warfront.md` and `docs/warfront-test-report.md`.
The [October next-action list](https://github.com/Yeezima/sm-reimpl/blob/84132607baca47456c09e0fcc728c096881eb1cb/CLAUDE.md#L98-L108) preserves the old tuning questions. Consult the refine register and later owner decisions before treating an item as open.
The history of every milestone and fix (formats, systems, decisions, test aids, the switches that restore old behaviour) is in
`docs/milestones.md`; search it for a system's name before changing that system. Add a short paragraph there after each milestone.
This repository was published fresh on 2026-10-29 (one root commit); never merge a branch from the older private history.

## Where things are
- Milestone history: `docs/milestones.md`. Command reference: `docs/commands.md`. Releases: `docs/releasing.md`.
- Formats and sources: `docs/discovery.md`. Design: `docs/architecture.md`. Plan: `docs/roadmap.md`. Behavior: `spec/behavior.md`.
- Differences from the original (deliberate changes, our choices, missing features): `docs/changes-from-original.md`. Add a row there with every deliberate change or "ours" rule.
- Custom classes, customizer and perks (class rules, 48 perks with effects as data, armour sets, paint, unlocks, front-end text): `docs/customizer-and-perks-data.md` (`smtool baf-dump`, `smtool locale`).
- After meaningful progress, update the applicable technical docs and `docs/milestones.md`. The lease holder records live queue, evidence and handoff state in the coordination repository.
- Discord, promo and feed tooling (bot posts, the live tracker, changelog posting, ops notes) live outside this repository.
