# Fidelity gaps: what the original MP had that we don't yet (audit 2026-10-28, rewritten 2026-12-08)

The first audit (2026-10-28) compared the original's data (`global` multiplayer_settings, ebps/wargear, the UI's GFX strings, locale, Wwise lists, `util.oppc`
constant pools by name only) with the alpha. The re-audit of 2026-12-08 (on main 2b032d296, lead 50; install thresholds not re-read) and the close-out's client part
(branch `claude/fidelity-closeout-1208`) bring it to today. Scope: Classic PvP (Annihilation and Seize Ground on every competitive map). Out by the owner: Exterminatus,
Musou Mode, Warfront. S < 1 day, M a few days, L a week or more.

## The twelve original rows

| # | Gap | Status today | What is left |
|---|---|---|---|
| 1 | Ammo and grenade drops | **closed** (protocol 26; spec "Ammunition and grenade drops"); the world icons since the close-out (`Decorator.gfx` `AmmoPickup` / `GrenadePickup`, 75 m) | the pick-up clip (not in the MP rig) |
| 2 | Medals and XP popups | **partly**: reward lines for kill, headshot, double to mega kill, killstreaks, revenge, avenger, grudge, victory in death (protocol 64, `RewardRules.cs`); round win (+250) and assist (+13, ours) since the close-out | capture, uncapture, savior, variety, long shot, death from above / below, reinforcement (A1: server reward events, later protocol part); XP totals and levels (A6) |
| 3 | Death screen and spawn choice | **partly**: killer card (KillInfo, protocol 96), spawn list with points and Homer carriers (protocol 58), the Classic layout (death screen M3b) | COPY LOAD OUT (A5, owner: out), killer level (A6) |
| 4 | Match flow | **partly**: countdown, splash, count-up (team score, then the viewer's score), battle record with TEAM ASSISTS, scoreboard with NEXT MAP; score and assists from the scoreboard since the close-out | level, captures / uncaptures / defends by player (A2), XP and medals (A6), the next-map vote (A4, owner: in, later protocol part) |
| 5 | Combat Stimulants | **closed** (protocol 40) | — |
| 6 | Scoreboard columns | **partly**: kills, deaths, ratio, assists, score, ping | level (A6), captures, uncaptures, defends (A2) |
| 7 | Devastator brace and plasma vent | **closed** (protocol 29) | — |
| 8 | Players body-blocking each other | **closed** (protocols 43 and 57; spec "Player collision", "Solid bodies") | — |
| 9 | Missing sounds | **partly**: capture tick, objective noise, score tick, menu sounds | menu music and stingers (work-order item 5) |
| 10 | HUD indicators | **closed**: feed icons, player decorators, capture bars and flashes | over-player health bars (A8: the owner keeps the wire closed) |
| 11 | Host options | **partly**: host rules M1/M2 (`RuleCatalog`, `--rules SMR1-`); no Host panel UI (a MATCH RULES page was built in the close-out and is held by the owner, 2026-12-08, waiting for references: branch `claude/host-rules-page-held-1208`) | the Host panel UI, the variant rules (M4/M5) and the rules the server still refuses (A10) |
| 12 | Front end | **partly**: direct join, Host panel, in-match class picker | lobby, ready, team select ("SWAP RACE"); the map restarts after a match; matchmaking is out of scope |

Also closed since October: the other thirteen competitive maps (classic-maps-all; the `mp_dlc3_*` entries are stubs with no data), the five perks that had no data consumer
(protocol 44), the melta bomb row (the install hides it from the multiplayer picks).

Confirmed absent from versus (no gap): revive (`can_be_revived` False), fall damage, weapon pickups (campaign and co-op only), chat and voice (out of scope). Classic
executions and Fury exist in the original but are paused by the owner (2026-12-06; A12).

## Gaps added by the re-audit

| # | Gap | Size | Needs | Status |
|---|---|---|---|---|
| A1 | Reward lines beyond the kill's (assist tiers, capture, uncapture, savior, variety, long shot, death from above / below, reinforcement, round win) | M | protocol (except round win and assist) | round win and assist done (client); the rest with the server reward events (later batch) |
| A2 | Per-player captures, uncaptures, defends | M | protocol | later batch ("defend" has no data definition: an estimate tagged "ours") |
| A3 | TEAM ASSISTS and per-player score in the summary | S | client | **done** (close-out) |
| A4 | Next-map vote | M | protocol; no evidence of the original's rules | owner 2026-12-08: in, later batch |
| A5 | COPY LOAD OUT | M | protocol | owner: out |
| A6 | XP, levels, unlocks | L | owner decision | out |
| A7 | Pickup world icons | S | client | **done** (close-out) |
| A8 | Over-player health bars | M | wire | owner keeps it closed |
| A9 | Capture the Flag, Capture and Control, Dreadnought Assault, DLC3 maps | L | — | out (Dreadnought Assault cut 2026-12-08) |
| A10 | Host panel UI and the refused rules | M | client (UI), sim (rules) | no Host panel UI (the close-out's page is held by the owner, 2026-12-08); variants M4/M5 |
| A11 | Aim assist and Signum Link | M | weak evidence | open |
| A12 | Classic executions and Fury | — | — | paused by the owner (2026-12-06) |
| A13 | Melee and animation leftovers | S-M each | — | separate batch |

Not checked by the re-audit: the install's reward thresholds (e.g. the long shot's distance), a side change mid-match, the crouch state, the full list of refused host rules.
