# Playtest pack: melee

SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC, and it needs the original Steam installation. This pack compares melee in the original and in SM-Reimpl: the step forward, the lunge onto a target, reach, the target lock, combo timing and the light hit's flinch. Results go in [melee-results.csv](melee-results.csv). The [README](README.md) explains the sheet.

## How to run this pack

1. **Ours.** Start the playtest folder's host script with Faithful content and the developer tools: `"3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` in a Command Prompt opened in that folder, or in PowerShell `& ".\3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` (the quotes keep the name with its spaces together). Then join with `2 - Play.cmd`: SERVER `127.0.0.1:27015`, CONTENT Faithful. The owner can run it from the repository instead: `.\server.cmd --bind 127.0.0.1 --port 27015 --content faithful --dev-tools`, then `.\client.cmd --connect 127.0.0.1:27015`.
2. **F6** opens the developer tools. Add one enemy bot and freeze it for a still target, and make yourself invincible. Measure at time scale 1.
3. **The original.** Start a private multiplayer match on Manufactorum with the same class and melee weapon. Rows marked "needs a second player" need someone standing in as the target; without one, write `not-tested`.
4. **Same spot.** Both games load the same Manufactorum. Stand on the same start mark (a floor seam or a pillar corner) and place the target the same way: count floor plates, or use the ruler below.
5. **Record** at 60 fps (Windows Game Bar, Win+Alt+R, set to 60 fps). Count frames in a player that steps frame by frame: frames / 60 = seconds. Repeat 3 to 5 times; write the median.
6. **Ours as the ruler.** A run in ours covers 5.85 m/s. The time to run between two marks in ours gives their distance, and then serves both games.
7. **Fill in** the sheet, one row per ID. `not-tested` is fine.

Default weapons: the Tactical's combat knife and the Assault Marine's chainsword, unless a row names another. **Owner** rows are about feel; **tester** rows need a clip, a count or a distance.

| # | ID | Parameter | Ours now | Units | Who | Method |
|---|---|---|---|---|---|---|
| ML-01 | `R-3C953AFA` | Melee lunge scale | every swing's forward step × 1.625 of the clip's | factor | owner | feel, landmarks |
| ML-02 | `R-04289953` | Swing step forward (not the hammer) | light swings' step × 1.5 more; chainsword about 3.6 / 2.6 / 3.5 m | m | tester | landmarks, ruler |
| ML-03 | `R-F74BE2D1` | Step distance of every strike | × 1.2 more on every strike | m | tester | same clip as ML-02 |
| ML-04 | `R-F3F8BE48` | The step comes sooner | the step runs 1.5 × faster up to the hit | factor | owner | feel, frame count |
| ML-05 | `R-6E03ABE8` | The lunge starts on the press | the body moves on the very tick you press | s | owner | feel |
| ML-06 | `R-61CA147A` | Melee: free to move again | knife light 0.545 / 0.653 / 0.643; chainsword 0.700 / 0.583 / 0.789 / 0.761 | s | tester | frame count |
| ML-07 | `R-6BEBFE0F` | Melee: when a roll can cut a swing | knife light 0.478 / 0.467 / 0.604; chainsword 0.500 / 0.567 / 0.600 / 1.000 | s | tester | frame count |
| ML-08 | `R-524E46FC` | Combo rules | the next swing never starts before the current one's hit | - | owner | feel |
| ML-09 | `R-90766D75` | Melee reach | 4 | m | tester | target at marked distances, needs a second player |
| ML-10 | `R-E2D0F575` | Melee cone and height | ±60° from the facing; 1.5 m up or down | degrees, m | tester | target off to the side, needs a second player |
| ML-11 | `R-1FD523CE` | Lock reach | a target up to 7 m away is locked at a swing's start | m | tester | target at marked distances, needs a second player |
| ML-12 | `R-73041E28` | Lock cone | 45° each side of the view (closer than 1.5 m: the whole front) | degrees | tester | target off to the side, needs a second player |
| ML-13 | `R-0CFB178C` | Lock-on lunge reach | a locked swing closes 0.7 of the gap to 1 m apart | share of the gap | tester | landmarks, needs a second player |
| ML-14 | `R-1FCA0F79` | Locked burst | the further the target, the longer and faster the step | m, m/s | owner | feel, needs a second player |
| ML-15 | `R-84FFC282` | Lock sticking | kept to 8 m, in sight and in the cone, through the combo | m | owner | feel, needs a second player |
| ML-16 | `R-273C688D` | Lock memory | the last target stays offered 1.0 s after a swing | s | owner | feel, two targets |
| ML-17 | `R-E4637B72` | Turn onto the target | eased turn, up to 1080°/s, inside the swing's window | °/s | owner | feel |
| ML-18 | `R-FA813B41` | Camera assist | the view turns toward the lock (0.2 s, at most 120°/s) | s, °/s | owner | feel, clip |
| ML-19 | `R-C5C35633` | Slow strikes land on the lock | hammer and maul: the locked target is hit up to range + 1.5 m and 90° either side | m, degrees | owner | feel, needs a second player |
| ML-20 | `R-367056BE` | Light hit flinch: size | a shooter hit by a light swing spreads 6° wider | degrees | tester | crosshair clip, needs a second player |
| ML-21 | `R-0AC32788` | Light hit flinch: length | 0.5 s, restarted by each light hit | s | tester | frame count, needs a second player |
| ML-22 | `R-BAA2B0E6` | Pistol cancel | with the pistol out, a shot ends a swing at once | - | tester | clip |
| ML-23 | `R-593E392B` | Chainsword X, X, X, Y | the fourth press plays the Y, Y stomp | - | tester | clip |
| ML-24 | `R-44FC44EA` | Hit-stop | off: no freeze on a melee hit | s | owner | feel, clip |
| ML-25 | `R-0F3BD14D` | Hop cut by a swing: momentum kept | 0.4 of the hop's speed (about 6.5 m/s) carries on | share | owner | feel, landmarks |

## Rows

### ML-01 `R-3C953AFA` Melee lunge scale (owner)
Ours: every melee swing's forward step is 1.625 × the clip's own (the owner's "a bit longer in general"). Backward steps, the charge and the jump-pack moves are not scaled.
- **Do:** swing combos into empty space and onto a frozen target, with the knife, the chainsword and the power sword.
- **Same when:** a combo travels as far and feels as committed. If the original steps shorter, the factor is too big.
- **Capture:** clip; where a free 3-swing combo ends against the landmarks in each game (also feeds ML-02).

### ML-02 `R-04289953` Swing step forward, not the hammer (tester)
Ours: the light swings of every weapon but the hammer and the maul step 1.5 × further again. A free chainsword combo steps about 3.6, 2.6 and 3.5 m.
- **Do:** from a start mark, with no target near, play one full light combo with the knife and then with the chainsword.
- **Same when:** each swing ends at the same spot against the landmarks (within half a metre).
- **Capture:** clip; the distance per swing (ruler) as `swing 1 / 2 / 3`.

### ML-03 `R-F74BE2D1` Step distance of every strike (tester)
Ours: a further × 1.2 on every strike, light and heavy, of every melee weapon, the hammer included.
- **Do:** ML-02's clip, plus one heavy (F) strike and one thunder hammer combo.
- **Same when:** as ML-02. If ML-02 differs by about 20 %, this factor is the likely cause: say so in `notes`.
- **Capture:** the same clip as ML-02, plus the heavy strike and the hammer.

### ML-04 `R-F3F8BE48` The step comes sooner (owner)
Ours: a swing's step runs 1.5 × faster up to the moment of the hit, then the rest of the step stretches to the swing's end. The total distance does not change.
- **Do:** swing at a frozen target 2 to 3 m away and watch when the marine arrives.
- **Same when:** the marine closes in on the target as early in the swing.
- **Capture:** clip; frames from the press to the end of the forward motion.

### ML-05 `R-6E03ABE8` The lunge starts on the press (owner)
Ours: the body starts its step on the very tick of the press, one tick ahead of the swing's clock.
- **Do:** tap melee from standing and watch the first frames.
- **Same when:** the marine starts moving as promptly.
- **Capture:** clip; frames from the press to the first visible motion in both games.

### ML-06 `R-61CA147A` Melee: free to move again (tester)
Ours: after a swing the marine can walk again at knife light 1 / 2 / 3: 0.545 / 0.653 / 0.643 s and chainsword light 1 to 4: 0.700 / 0.583 / 0.789 / 0.761 s (the data's times × 0.7).
- **Do:** hold W, then tap one light swing and watch when the legs start walking. Do it for swings 1, 2 and 3 (tap through the combo, then hold W).
- **Same when:** within 3 frames per swing.
- **Capture:** frame counts from the press to the first step, medians per swing.

### ML-07 `R-6BEBFE0F` Melee: when a roll can cut a swing (tester)
Ours: Space ends a swing and rolls from knife light 0.478 / 0.467 / 0.604 s and chainsword light 0.500 / 0.567 / 0.600 / 1.000 s.
- **Do:** tap one swing and mash Space during it, for each swing of the combo.
- **Same when:** the roll starts within 3 frames of ours, or the original allows no roll there at all (then `differs`, with `no roll` in `observed`).
- **Capture:** frame counts from the press to the roll's start.

### ML-08 `R-524E46FC` Combo rules (owner)
Ours: a melee press starts swing 1, and a reload already under way runs on. The next swing never starts before the current one's hit has landed, and presses during a swing queue the next one.
- **Do:** mash melee, tap it slowly, and press it during a reload.
- **Same when:** combos chain and drop the same way.
- **Capture:** feel notes; a clip if a difference shows.

### ML-09 `R-90766D75` Melee reach (tester, needs a second player)
Ours: a swing hits a target within 4 m (feet to feet, flat), counted at the moment of the hit.
- **Do:** a still target at 3, 4 and 5 m (marked with the ruler), straight ahead. Swing once, with no lock moving you (back off so the step cannot close the gap: knife swing 1 from standing).
- **Same when:** the hit lands or misses at the same distances.
- **Capture:** clip; the largest distance that still hits.

### ML-10 `R-E2D0F575` Melee cone and height (tester, needs a second player)
Ours: a swing hits within ±60° of the facing and 1.5 m above or below.
- **Do:** a target at 2 m, at 45°, 60° and 75° off to the side, and once on a step or crate above you.
- **Same when:** the same positions are hit.
- **Capture:** clip; the widest angle and the largest height difference that still hit.

### ML-11 `R-1FD523CE` Lock reach (tester, needs a second player)
Ours: a target up to 7 m away (flat, feet to feet) is locked when a swing starts; the swing then turns and lunges to it.
- **Do:** a target straight ahead at 6, 7 and 8 m. Tap melee once.
- **Same when:** the marine turns and lunges toward the target from the same distances.
- **Capture:** clip; the largest distance that still locks.

### ML-12 `R-73041E28` Lock cone (tester, needs a second player)
Ours: a target within 45° either side of the view locks; nearer than 1.5 m, anything in the front half locks.
- **Do:** a target at 4 m, at 30°, 45° and 60° off the view, then one at 1 m, 80° off.
- **Same when:** the same positions lock.
- **Capture:** clip; the widest angle that locks at 4 m.

### ML-13 `R-0CFB178C` Lock-on lunge reach (tester, needs a second player)
Ours: a locked swing closes 0.7 of the gap down to 1 m apart, then holds that distance.
- **Do:** a target at 5 m. One light swing, and note where you end up.
- **Same when:** you stop at the same distance from the target. Ours stops about 2.2 m away from a 5 m start.
- **Capture:** clip; the distance left between the two marines after the swing.

### ML-14 `R-1FCA0F79` Locked burst (owner, needs a second player)
Ours: with a locked target the step is longer the further away the target is, and faster: a burst ahead of the clip's own step (the owner's "quicker and more forcefully").
- **Do:** swing at a target at 2, 4 and 6 m.
- **Same when:** the burst feels the same at each distance.
- **Capture:** clip at each distance.

### ML-15 `R-84FFC282` Lock sticking (owner, needs a second player)
Ours: a lock holds while the target is alive, within 8 m, in sight and in the swing's cone, from swing to swing and into heavy strikes. A target that rolls beyond 8 m or behind a wall is lost.
- **Do:** start a combo on a target that then rolls sideways, then away, then behind cover.
- **Same when:** the lock holds and breaks at the same moments.
- **Capture:** clip; when the lock broke in each game.

### ML-16 `R-273C688D` Lock memory (owner, two targets)
Ours: for 1.0 s after a swing ends, the next swing takes the same target again instead of a nearer neighbour.
- **Do:** two targets side by side. Finish a combo on one and start again at once.
- **Same when:** the follow-up keeps or switches target the same way.
- **Capture:** clip.

### ML-17 `R-E4637B72` Turn onto the target (owner)
Ours: inside each swing's turn window the body turns to the target on an eased curve, up to 1080°/s, and follows a moving target.
- **Do:** swing at a target 60° to 90° off your view, and at one that moves.
- **Same when:** the snap onto the target looks and feels the same.
- **Capture:** clip.

### ML-18 `R-FA813B41` Camera assist (owner)
Ours: the camera turns toward a locked target with a 0.2 s time constant, at most 120°/s, only within 75° of the view.
- **Do:** swing at targets off to the side.
- **Same when:** the camera follows as much, and as fast.
- **Capture:** clip.

### ML-19 `R-C5C35633` Slow strikes land on the lock (owner, needs a second player)
Ours: the thunder hammer's (and daemon maul's) slow strikes hit the locked target up to melee range + 1.5 m and 90° either side of the facing, so a sidestep does not dodge them.
- **Do:** as a hammer Assault Marine, swing at a target who steps sideways during the wind-up.
- **Same when:** the strike lands or misses the same way.
- **Capture:** clip.

### ML-20 `R-367056BE` Light hit flinch: size (tester, needs a second player)
Ours: a light swing on a shooter adds 6° to both spread widths of the shots it fires during the flinch. The extra fades to 0.
- **Do:** let the second player hit you with one light swing while you hold Fire on a wall.
- **Same when:** the bullet holes spread as much (compare with the same burst without the hit).
- **Capture:** screenshots of the wall in both cases.

### ML-21 `R-0AC32788` Light hit flinch: length (tester, needs a second player)
Ours: the flinch lasts 0.5 s and restarts with each light hit; it does not stack.
- **Do:** as ML-20; watch when the shots tighten again.
- **Same when:** within 3 frames.
- **Capture:** frame count from the hit to the first tight shot.

### ML-22 `R-BAA2B0E6` Pistol cancel (tester)
Ours: with the pistol in hand, a Fire press ends a melee swing in that same tick, but only when a shot really leaves (not when empty or reloading).
- **Do:** pistol out, tap melee, then Fire straight away. Repeat with an empty pistol.
- **Same when:** the shot cuts the swing at the same moment, and an empty pistol cuts nothing.
- **Capture:** clip; frames from the melee press to the shot.

### ML-23 `R-593E392B` Chainsword X, X, X, Y (tester)
Ours: the chainsword's light, light, light, heavy plays the Y, Y stomp. The data names a separate "Quick AOE Attack" that we do not play yet.
- **Do:** chainsword, three light presses then one heavy (F).
- **Same when:** the fourth move is the same animation and hits the same area.
- **Capture:** clip; a description of the fourth move in `observed`.

### ML-24 `R-44FC44EA` Hit-stop (owner)
Ours: off since the owner's decision of 2026-10-29: a melee hit does not freeze either marine's animation. An opt-in switch restores a 0.07 s hold.
- **Do:** land swings on a frozen target in both games.
- **Same when:** the original also shows no freeze. If it does, estimate its length in frames.
- **Capture:** clip of 3 hits per game.

### ML-25 `R-0F3BD14D` Hop cut by a swing: momentum kept (owner)
Ours: when an Assault Marine cuts a jump-pack hop with a swing, 0.4 of the hop's speed (about 6.5 m/s) carries on through the swing in the air.
- **Do:** hop forward and swing at once, from a start mark.
- **Same when:** the swing carries you as far and as fast.
- **Capture:** clip; where you land against the landmarks.
