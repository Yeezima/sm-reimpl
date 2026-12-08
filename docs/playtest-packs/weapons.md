# Playtest pack: weapons

SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC, and it needs the original Steam installation. This pack compares the firearms and grenades of the original and SM-Reimpl. It covers switching and the first shot, heat and venting, charged shots, the heavy bolter's brace, grenades and the melta. Most rows are counts and timings any tester can measure. Results go in [weapons-results.csv](weapons-results.csv). The [README](README.md) explains the sheet.

## How to run this pack

1. **Ours.** Start the playtest folder's host script with Faithful content and the developer tools: `"3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` in a Command Prompt opened in that folder, or in PowerShell `& ".\3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` (the quotes keep the name with its spaces together). Then join with `2 - Play.cmd`: SERVER `127.0.0.1:27015`, CONTENT Faithful. The owner can run it from the repository instead: `.\server.cmd --bind 127.0.0.1 --port 27015 --content faithful --dev-tools`, then `.\client.cmd --connect 127.0.0.1:27015`. Content matters here, because the Extended profile changes the first shot and venting.
2. **F6** opens the developer tools: bots, freezing them, invincibility, infinite ammunition and the time scale. **Infinite ammunition also stops heat**, so keep it off for every heat, vent, clip and grenade-count row. Measure at time scale 1.
3. **The original.** Start a private multiplayer match on Manufactorum with the same class and loadout. Rows marked "needs a second player" need someone as a target or a witness; without one, write `not-tested`.
4. **Same spot.** Both games load the same Manufactorum. Use the same wall to shoot at and the same marks to stand on.
5. **Record** at 60 fps (Windows Game Bar, Win+Alt+R, set to 60 fps). Count frames in a player that steps frame by frame: frames / 60 = seconds. Repeat 3 to 5 times; write the median.
6. **Count** shots by the HUD's ammunition counter or the sound. Watch heat on the weapon's heat bar.
7. **Fill in** the sheet, one row per ID. `not-tested` is fine.

| # | ID | Parameter | Ours now | Units | Who | Method |
|---|---|---|---|---|---|---|
| WP-01 | `R-86E5B901` | Weapon switch to first shot | 0.1 | s | tester | frame count |
| WP-02 | `R-8813BF01` | Weapon switch time | 0.1 (the quickdraw) | s | tester | frame count, same clip as WP-01 |
| WP-03 | `R-79B9D06B` | Raise before the first shot | rifle 0.2, pistol 0.167 when the weapon is down | s | tester | frame count |
| WP-04 | `R-C64B6FB4` | Weapon stays up after a shot | 10 | s | tester | stopwatch |
| WP-05 | `R-C5150290` | Always-ready weapons | heavy bolter, launcher, melta, lascannon, plasma cannon never wait | - | tester | frame count |
| WP-06 | `R-043FAEF5` | Trigger rules | presses in the cooldown are lost; an empty clip with Fire held reloads | - | tester | clip |
| WP-07 | `R-B2E10096` | Reloads go on while holstered | a switch keeps each weapon's reload clock | - | tester | clip |
| WP-08 | `R-BE6E6375` | Plasma gun heat | 6.5 a shot (16 shots to overheat); cools 4/s after 0.35 s | shots, s | tester | count, stopwatch |
| WP-09 | `R-C0955EA4` | Heavy bolter heat | 3 a shot (34 shots); cools 25/s after 0.3 s | shots, s | tester | count, stopwatch |
| WP-10 | `R-99C06BDF` | Vent duration | full plasma gun about 2.1 s (the owner remembers about 6 s) | s | tester | stopwatch |
| WP-11 | `R-2D7CEC29` | Venting on top of cooling | venting adds to the passive cooling | - | tester | stopwatch |
| WP-12 | `R-36139544` | Plasma gun charged shot | ready after 1.1 s; 15 ammunition; +40 heat | s | tester | frame count |
| WP-13 | `R-64BF6BF0` | Tap or hold | a tap fires the normal shot; a hold the charged one | - | tester | clip |
| WP-14 | `R-E0C3B936` | Lascannon fires on the press | one normal shot at once; holding does nothing more | - | tester | clip |
| WP-15 | `R-00F7A778` | Charge limits | no hold limit; Reload cancels a charge (not the lascannon) | s | tester | stopwatch |
| WP-16 | `R-739A9223` | Plasma cannon fires by itself | the held charge fires at 3 s | s | tester | frame count |
| WP-17 | `R-D392026D` | Moving while charging | plasma cannon × 0.5 speed | factor | tester | ratio over one leg |
| WP-18 | `R-A53D0265` | Heavy bolter brace: exit | 1.3 | s | tester | frame count |
| WP-19 | `R-3D36656E` | Brace entry cannot be cancelled | no move, roll, swing or switch until braced | - | owner | feel |
| WP-20 | `R-B62C67C0` | While braced | no walking, turning on the spot only; Reload starts the exit | - | tester | clip |
| WP-21 | `R-4716B742` | Grenade throw release | 0.1 after the press | s | tester | frame count |
| WP-22 | `R-51217E2B` | Frag grenades carried | 2 carried, start with 1 | grenades | tester | count |
| WP-23 | `R-D6A7520B` | Grenade fuse on the ground | 1 s after the first ground contact | s | tester | frame count |
| WP-24 | `R-B1D145CD` | Blind grenade: how long | 3.5 s within 8 m, 2 s out to 30 m | s | tester | stopwatch, needs a second player |
| WP-25 | `R-E29F70EF` | Blind grenade: facing | blinds only when the blast is within 60° of the view | degrees | tester | needs a second player |
| WP-26 | `R-D0913938` | Melta recharge | one round each 2.5 s | s | tester | stopwatch |
| WP-27 | `R-EF22A94C` | Melta cone length | 20 (damage falls off past 6.5) | m | tester | target at marked distances, needs a second player |
| WP-28 | `R-6D4EADD5` | Projectile drop | gravity 20 on the launcher's grenades and plasma balls | m/s² | tester | landing point, ratio |

## Rows

### WP-01 `R-86E5B901` Weapon switch to first shot (tester)
Ours: 0.1 s from the switch press to the new weapon's first possible shot, for every weapon. It was 0.65 s before the owner's quickdraw pass.
- **Do:** bolter out, hold Fire, press the pistol key, keep Fire held (pistol: tap Fire right after the switch).
- **Same when:** the first shot of the new weapon comes within 3 frames of ours.
- **Capture:** frame count from the switch press to the first muzzle flash, 5 tries each way (rifle to pistol, pistol to rifle).

### WP-02 `R-8813BF01` Weapon switch time (tester)
Ours: the switch itself takes 0.1 s, and no raise follows it (the quickdraw). The data's own switch time is unknown; 0.6 s was our placeholder.
- **Do:** WP-01's clip.
- **Same when:** as WP-01. If the original's first shot comes much later, write the time from the press to the new weapon in hand.
- **Capture:** the same clip as WP-01.

### WP-03 `R-79B9D06B` Raise before the first shot (tester)
Ours: when the weapon is down (after running relaxed, or long after the last shot), a Fire press first raises the weapon: rifle 0.2 s, pistol 0.167 s.
- **Do:** run for a few seconds without firing, stop, press Fire once. Bolter and bolt pistol.
- **Same when:** within 2 frames from the press to the shot.
- **Capture:** frame counts.

### WP-04 `R-C64B6FB4` Weapon stays up after a shot (tester)
Ours: after a shot the weapon stays up (ready, so the next shot has no raise) for 10 s. That is the owner's rough estimate.
- **Do:** fire one shot, then walk around without firing. Watch the arms, and note when the weapon drops to the relaxed carry.
- **Same when:** within 1 s.
- **Capture:** stopwatch from the shot to the drop, 3 times.

### WP-05 `R-C5150290` Always-ready weapons (tester)
Ours: the heavy bolter, grenade launcher, melta, lascannon and plasma cannon never wait for a raise; the first shot leaves on the press.
- **Do:** run with each weapon, stop, press Fire.
- **Same when:** the same weapons fire at once, and the same ones wait.
- **Capture:** clip; the frames from the press to the shot per weapon.

### WP-06 `R-043FAEF5` Trigger rules (tester)
Ours: full auto fires while Fire is held; semi auto fires once per press, and a press during the cooldown or a reload is lost. Holding Fire on an empty clip starts a reload.
- **Do:** mash the bolt pistol's trigger very fast; empty a bolter's clip with Fire held down.
- **Same when:** fast presses drop the same way (count shots against presses), and the empty clip reloads by itself the same way.
- **Capture:** clip; shots against presses in 3 s of mashing.

### WP-07 `R-B2E10096` Reloads go on while holstered (tester)
Ours: switching away no longer cancels a reload. Each weapon keeps its own remaining reload time and finishes it while holstered.
- **Do:** start a bolter reload, switch to the pistol at once, wait 3 s, switch back.
- **Same when:** the bolter comes back reloaded (or not) the same way.
- **Capture:** clip; the bolter's ammunition count after switching back.

### WP-08 `R-BE6E6375` Plasma gun heat (tester)
Ours: 6.5 heat a shot, overheat at 100 (16 shots in a row), warning from 80. Cooling: 4/s from 0.35 s after the last shot (1 s after an overheat). After an overheat it stays locked until the heat is gone.
- **Do:** fire the plasma gun's normal shot until it overheats; count the shots. Then fire 8 shots, stop, and time how long until the heat bar is empty.
- **Same when:** the same shot count (±1) and cooling time (±10 %).
- **Capture:** count; stopwatch; clip of the heat bar.

### WP-09 `R-C0955EA4` Heavy bolter heat (tester)
Ours: 3 heat a shot, overheat at 100 (34 shots), warning from 75. Cooling: 25/s from 0.3 s after the last shot. After an overheat it is locked until the heat falls to 20.
- **Do:** fire the heavy bolter until it overheats; count. Time from the overheat to the first shot possible again.
- **Same when:** shots ±1, times ±10 %.
- **Capture:** count; frame count; clip.

### WP-10 `R-99C06BDF` Vent duration (tester)
Ours: venting a full plasma gun (Reload at high heat) takes about 2.1 s at the data's 45 heat/s. The owner remembers about 6 s. The plasma pistol takes about 2.1 s, the plasma cannon about 3.4 s.
- **Do:** fire the plasma gun to just under overheat, press Reload to vent, and time from the press to an empty heat bar.
- **Same when:** within 10 %. This row settles the gap between the data and the owner's memory.
- **Capture:** stopwatch 3 times per weapon; clip.

### WP-11 `R-2D7CEC29` Venting on top of cooling (tester)
Ours: a vent adds to the passive cooling, which keeps its own delay since the last heat gain.
- **Do:** compare a vent started right after the last shot with one started 2 s later.
- **Same when:** the time difference matches.
- **Capture:** stopwatch of both.

### WP-12 `R-36139544` Plasma gun charged shot (tester)
Ours: hold Fire and the charged shot is ready at 1.1 s. It uses 15 ammunition and adds 40 heat when fired, plus 28 heat a second while held at full charge.
- **Do:** hold Fire and release at once when the charge shows full; also hold for 3 s and watch the heat.
- **Same when:** ready time within 3 frames; ammunition and heat the same.
- **Capture:** frame count from the press to "ready"; ammunition before and after.

### WP-13 `R-64BF6BF0` Tap or hold (tester)
Ours: on every charge weapon, a tap (released before the charged stage) fires the normal shot, and a hold fires the charged shot.
- **Do:** tap and hold the plasma gun and the plasma pistol.
- **Same when:** a tap gives the normal shot in both games.
- **Capture:** clip.

### WP-14 `R-E0C3B936` Lascannon fires on the press (tester)
Ours: the lascannon fires its normal shot on the press. Holding does nothing more, so its charged shot in the data cannot be reached with Fire.
- **Do:** tap the lascannon; hold it for 3 s.
- **Same when:** the original also fires on the press, and a hold does not charge.
- **Capture:** clip.

### WP-15 `R-00F7A778` Charge limits (tester)
Ours: a held charge never times out (the data's 1.5 s limit for the lascannon is read, not applied). Reload cancels a charge, except on the lascannon.
- **Do:** hold the plasma gun's charge for 10 s; press Reload during a charge.
- **Same when:** the charge is held, or released by itself, the same way, and Reload cancels it the same way.
- **Capture:** clip.

### WP-16 `R-739A9223` Plasma cannon fires by itself (tester)
Ours: the plasma cannon's held charge fires by itself when it reaches full charge at 3 s, whether Fire is still held or not.
- **Do:** Devastator with the plasma cannon; hold Fire and keep holding.
- **Same when:** it fires at the same moment (within 3 frames), or waits for the release in the original (then `differs`).
- **Capture:** frame count from the press to the shot.

### WP-17 `R-D392026D` Moving while charging (tester)
Ours: while charging, the weapon slows the marine: the plasma cannon to × 0.5.
- **Do:** walk the same leg charging and not charging.
- **Same when:** the slowdown ratio is within 10 %.
- **Capture:** times over the leg.

### WP-18 `R-A53D0265` Heavy bolter brace: exit (tester)
Ours: leaving the brace takes 1.3 s (0.65 s with Heavy Bolter Expertise).
- **Do:** braced, press the brace key again (or Reload), then try to walk at once.
- **Same when:** within 3 frames from the press to walking.
- **Capture:** frame counts.

### WP-19 `R-3D36656E` Brace entry cannot be cancelled (owner)
Ours: once a brace starts it cannot be cancelled until fully braced. No walking, sprint, roll, melee, throw, switch, fire or aim in between (the owner, 2026-10-28).
- **Do:** start the brace and try every input during the entry.
- **Same when:** nothing interrupts the entry in either game.
- **Capture:** feel notes; clip.

### WP-20 `R-B62C67C0` While braced (tester)
Ours: braced, you cannot walk, only turn on the spot. No sprint, roll, melee or switch; fire, aim and grenades work, and Reload starts the exit.
- **Do:** braced, try each input.
- **Same when:** the same inputs work.
- **Capture:** clip; list what works in `observed` if it differs.

### WP-21 `R-4716B742` Grenade throw release (tester)
Ours: the grenade leaves the hand 0.1 s after the press (the data's 0.2 s × 0.5).
- **Do:** throw a frag from standing.
- **Same when:** within 2 frames from the press to the grenade leaving the hand.
- **Capture:** frame counts.

### WP-22 `R-51217E2B` Frag grenades carried (tester)
Ours: 2 carried, 1 at spawn; one throw per 1 s at most.
- **Do:** after spawning, throw until none are left; pick up a grenade drop and count again.
- **Same when:** the same counts.
- **Capture:** the HUD count at spawn and after a pickup.

### WP-23 `R-D6A7520B` Grenade fuse on the ground (tester)
Ours: a frag goes off 1 s after its first ground contact, or after it stops bouncing off a wall.
- **Do:** throw a frag at the floor 5 m ahead.
- **Same when:** within 3 frames from the first touch to the blast.
- **Capture:** frame counts.

### WP-24 `R-B1D145CD` Blind grenade: how long (tester, needs a second player)
Ours: within 8 m the blinding lasts 3.5 s; from 8 to 30 m it lasts 2 s.
- **Do:** the second player throws the blind grenade in front of you at about 5 m, then at about 15 m.
- **Same when:** within 0.3 s at each range.
- **Capture:** stopwatch from the blast to clear vision.

### WP-25 `R-E29F70EF` Blind grenade: facing (tester, needs a second player)
Ours: you are blinded only when the blast is within 60° of where you look. This is the owner's change from the original (2026-10-28).
- **Do:** the blast in front, at 90° to the side, and behind you.
- **Same when:** blindness happens at the same angles. The original most likely blinds you facing any way; that is still worth recording, because it decides whether the change stays.
- **Capture:** clip per angle.

### WP-26 `R-D0913938` Melta recharge (tester)
Ours: the melta holds one round and recharges one round every 2.5 s after a shot. There is no reload.
- **Do:** fire, then press Fire repeatedly until the next shot leaves.
- **Same when:** within 3 frames of 150 frames (2.5 s).
- **Capture:** frame count between shots.

### WP-27 `R-EF22A94C` Melta cone length (tester, needs a second player)
Ours: the cone reaches 20 m and is 10° wide; damage falls off from 6.5 m.
- **Do:** shoot a target at 5, 10, 15, 20 and 25 m (the ruler); note the damage marker or the target's report.
- **Same when:** the same distances hit, and damage falls off the same way.
- **Capture:** clip; the longest distance that still hits.

### WP-28 `R-6D4EADD5` Projectile drop (tester)
Ours: the grenade launcher's grenades and the plasma cannon's balls fall under gravity 20 (our placeholder), times each projectile's own gravity factor.
- **Do:** from a fixed mark, fire the grenade launcher level at a far wall; note where it lands.
- **Same when:** the impact point is at the same height on the same wall.
- **Capture:** screenshots of the impact in both games.
