# Playtest pack: movement

SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC, and it needs the original Steam installation. This pack compares how a marine moves in the original and in SM-Reimpl: ground speeds, the sprint and its stop, the Tactical roll, the heavy hop, the view limits and falling. Results go in [movement-results.csv](movement-results.csv). The [README](README.md) explains the sheet and what happens to it.

## How to run this pack

1. **Ours.** Start the playtest folder's host script with Faithful content and the developer tools: `"3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` in a Command Prompt opened in that folder, or in PowerShell `& ".\3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` (the quotes keep the name with its spaces together). Then join with `2 - Play.cmd`: SERVER `127.0.0.1:27015`, CONTENT Faithful. The owner can run it from the repository instead: `.\server.cmd --bind 127.0.0.1 --port 27015 --content faithful --dev-tools`, then `.\client.cmd --connect 127.0.0.1:27015`.
2. **F6** opens the developer tools. Use them to add bots, freeze them (a still target), make yourself invincible, give infinite ammunition and jump-pack power, teleport, and change the time scale. Measure at time scale 1; the slower scales are only for looking. Turn the help off for rows about damage, heat, ammunition or power.
3. **The original.** Start a private multiplayer match on Manufactorum with the same class and loadout. A row that needs a second player in the original stays `not-tested` until you have one.
4. **Same spot.** Both games load the same Manufactorum. Pick start and end marks you can find again (a pillar, a floor seam, a crate corner) and use them in both games.
5. **Record** both games at 60 fps. Windows Game Bar (Win+Alt+R) works once its capture setting is 60 fps. Count frames in a player that steps frame by frame: frames / 60 = seconds. Repeat each timing 3 to 5 times and write the median.
6. **Ours as the ruler.** Time the same leg between two landmarks in both games. For a speed, the original's value = ours × (time in ours / time in the original). For a distance, note where the move ends against the landmarks in both games.
7. **Fill in** the sheet, one row per ID. `not-tested` is a fine answer.

Who: **owner** rows need memory of how the original felt; **tester** rows need only a clip, a stopwatch or a count.

| # | ID | Parameter | Ours now | Units | Who | Method |
|---|---|---|---|---|---|---|
| MV-01 | `R-7EB5D315` | Slower movement: ground speeds | run 5.85, strafe 5.4, back 4.05, sprint 9, walk 3.24 | m/s | tester | ratio to ours over one leg |
| MV-02 | `R-2D3077DF` | Slower movement: factor | × 0.9 on the data's speeds | factor | tester | from MV-01's ratios |
| MV-03 | `R-93ECE75B` | Aiming speeds | run / strafe / back 2.7 / 2.7 / 1.8 (data 3 / 3 / 2) | m/s | tester | ratio to ours over one leg |
| MV-04 | `R-90435565` | Walk speed | 3.24 (data 3.6) | m/s | tester | ratio, pad stick half pushed |
| MV-05 | `R-A2C76571` | Movement model: starts, stops, diagonals | full speed in about 0.2 s; forward-diagonal sprint about 8.2 m/s | s, m/s | owner | feel, frame count |
| MV-06 | `R-8A01DA8A` | Sprint stop: how far the slide goes | constant braking from sprint speed | m, s | owner | feel, landmarks |
| MV-07 | `R-4B21E0A4` | Sprint stop: what cuts it short | any key, Jump, Fire or Aim ends it at once | - | owner | feel |
| MV-08 | `R-EE1A1386` | No firing while sprinting | the trigger does nothing while sprinting | - | tester | yes / no, clip |
| MV-09 | `R-059392B8` | Roll distance | forward 8.9, back 9.2, left 9.2, right 9.6; hop about 6 | m | tester | landmarks, ruler |
| MV-10 | `R-1E23A763` | Roll: when control returns | the stick moves you 0.467 s in; next roll 0.817 s | s | tester | frame count |
| MV-11 | `R-61E52CBD` | Heavy hop: when control returns | 0.317 s; next hop 0.474 (forward) / 0.677 s | s | tester | frame count |
| MV-12 | `R-0D62E699` | Evade spacing | 0.8 s from one press to the next | s | tester | frame count, mashing |
| MV-13 | `R-FBF8403C` | Rolls in a row when mashing | one roll every 0.8 s with the stick held | rolls per 10 s | tester | count |
| MV-14 | `R-FE9539C0` | Diagonal rolls | 8 directions (two keys roll diagonally) | - | tester | yes / no, clip |
| MV-15 | `R-58C14CAA` | Roll facing | the body keeps the view's heading; a stick roll turns to the stick first | - | tester | clip, watch the body |
| MV-16 | `R-42EF212B` | No firing during the roll | the trigger does nothing for the whole roll | - | tester | yes / no, clip |
| MV-17 | `R-D3B64075` | Roll hyper armour | no stun in the roll's first 0.695 s (hop 0.322 s); damage still applies | s | owner | feel, needs a second player |
| MV-18 | `R-812498C0` | Heavy hop height | both feet leave the ground, up to about 0.3 m; the body barely rises | m | tester | clip, side view |
| MV-19 | `R-AA15CCFB` | Action lock scale | every "free to move again" time × 0.7 | factor | owner | feel |
| MV-20 | `R-B0CBD643` | Input buffer | a press up to 0.3 s early still acts | s | owner | feel |
| MV-21 | `R-BBDB84A1` | Upper view limit | 89.9° (straight up) | degrees | tester | screenshot |
| MV-22 | `R-F34F931D` | Lower view limit | −70° moving, −85° rifle aim, −60° heavy | degrees | tester | screenshot |
| MV-23 | `R-B8C4C46A` | Gravity | 20 | m/s² | tester | fall time from one ledge, ratio |
| MV-24 | `R-36B2C115` | Hard landing while moving | you run on at once; the crouch shows only near standstill | - | owner | feel, clip |

## Rows

### MV-01 `R-7EB5D315` Slower movement: ground speeds (tester)
Ours: run 5.85, strafe 5.4, backpedal 4.05, sprint 9, walk 3.24 m/s. These are the data's speeds × 0.9, the owner's "small degree" slower.
- **Do:** Tactical with a bolter, not aiming. Cover the same long straight leg between two landmarks in each gait: run, sprint, strafe, backpedal. Do it in both games.
- **Same when:** each gait's time is within 5 % of ours.
- **Capture:** one clip per game, 3 runs per gait, the median time of each. Write the original's speeds (ours × t_ours / t_SM1) as `run / strafe / back / sprint`.

### MV-02 `R-2D3077DF` Slower movement: factor (tester)
Ours: one factor, × 0.9, on every ground and jump-pack speed.
- **Do:** nothing new. Use MV-01's times.
- **Same when:** the original's speeds match ours (t_ours / t_SM1 about 1.0 for every gait): write `same`. If they are ours ÷ 0.9 (about 11 % faster), the factor is wrong and the data's speeds were right: write `differs` with `1.0`.
- **Capture:** the ratio t_ours / t_SM1 per gait from MV-01.

### MV-03 `R-93ECE75B` Aiming speeds (tester)
Ours: while aiming, run / strafe / back 2.7 / 2.7 / 1.8 m/s (the data's 3 / 3 / 2 × 0.9). A sprint ends the aim.
- **Do:** hold Aim and walk the MV-01 leg forward, sideways and backwards.
- **Same when:** times within 5 %.
- **Capture:** medians per direction; the original's speeds as `run / strafe / back`.

### MV-04 `R-90435565` Walk speed (tester)
Ours: 3.24 m/s (the data's 3.6 × 0.9), reached with a pad's stick pushed part way. The keyboard has no walk.
- **Do:** with a pad, push the stick about halfway and cover the MV-01 leg. Skip this row if you have no pad: `not-tested`.
- **Same when:** the slowest steady pace the stick gives is within 5 %. Also note whether the original has a walk at all, or only runs.
- **Capture:** medians; a note on how the speed follows the stick.

### MV-05 `R-A2C76571` Movement model: starts, stops, diagonals (owner)
Ours: full speed in about 0.2 s from standing and a stop in the same time. A forward-diagonal sprint (W+D with Sprint) is about 8.2 m/s, slower than straight ahead.
- **Do:** start, stop and reverse on the spot in both games; sprint diagonally along a wall.
- **Same when:** starting and stopping feel equally heavy, and the diagonal sprint is as fast compared with straight ahead.
- **Capture:** a clip of 5 starts and stops per game, counted in frames from the key to full speed and to standstill.

### MV-06 `R-8A01DA8A` Sprint stop: how far the slide goes (owner)
Ours: let go of everything mid-sprint and the marine brakes evenly from sprint speed to a stop, sliding a short way.
- **Do:** sprint past a landmark and let go of every key as you pass it, 5 times in each game.
- **Same when:** the slide ends at the same spot against the landmarks and feels the same.
- **Capture:** clip; the median slide length in landmark terms and its time in frames.

### MV-07 `R-4B21E0A4` Sprint stop: what cuts it short (owner)
Ours: during the slide any movement key, Jump (a roll or take-off), Fire or Aim ends it at once. W runs on; Fire or Aim brakes in about 0.2 s.
- **Do:** sprint, let go, then press each of these during the slide: W, A, Space, Fire, Aim.
- **Same when:** each press does the same thing at the same moment.
- **Capture:** a clip per input; a note per input in `observed`.

### MV-08 `R-EE1A1386` No firing while sprinting (tester)
Ours: while you sprint (Sprint held, moving forward, on the ground), Fire does nothing with any weapon, and nothing is queued.
- **Do:** sprint and hold Fire with the bolter, the bolt pistol and the heavy bolter (Devastator).
- **Same when:** no shot leaves while sprinting, and the first shot after you let go of Sprint comes as late in both games.
- **Capture:** clip; `yes` or `no` per weapon, and the frames from releasing Sprint to the first shot.

### MV-09 `R-059392B8` Roll distance (tester)
Ours: roll forward 8.9, back 9.2, left 9.2, right 9.6 m (the clips' motion); the Devastator's hop about 6 m in every direction.
- **Do:** from a start mark, roll once in each of the four directions. As a Devastator, hop once in each.
- **Same when:** the end point is the same against the landmarks (within half a metre).
- **Capture:** screenshots of the start and of each end point in both games; distances via the ruler (MV-01's run speed × time over the same stretch).

### MV-10 `R-1E23A763` Roll: when control returns (tester)
Ours: 0.467 s into a roll the stick moves you again (the data's 0.667 s × 0.7); the next roll is possible at 0.817 s; the whole roll lasts 1.167 s.
- **Do:** roll forward, then push sideways at once and keep it pushed. Then roll and press Space again at once.
- **Same when:** the frames from the roll's start to the sideways move, and to the second roll, are within 2 frames (at 60 fps).
- **Capture:** frame counts, 5 tries per game, medians.

### MV-11 `R-61E52CBD` Heavy hop: when control returns (tester)
Ours: a Devastator or Havoc can steer 0.317 s into a hop; the next hop comes at 0.474 s (forward) or 0.677 s (back, sides).
- **Do:** as MV-10, with the heavy hop.
- **Same when:** within 2 frames.
- **Capture:** frame counts, medians.

### MV-12 `R-0D62E699` Evade spacing (tester)
Ours: 0.8 s at least from one evade press to the next.
- **Do:** hold W and press Space as fast as you can for 10 s, Tactical and then Devastator.
- **Same when:** the shortest gap between two evade starts is within 2 frames of 48 (0.8 s).
- **Capture:** the clip from MV-13. Write the shortest start-to-start gap.

### MV-13 `R-FBF8403C` Rolls in a row when mashing (tester)
Ours: mashing Space with the stick held gives a roll or hop every 0.8 s, about 12 in 10 s.
- **Do:** the same mashing as MV-12, counted.
- **Same when:** the count over 10 s is within one.
- **Capture:** the count per class; the same clip as MV-12.

### MV-14 `R-FE9539C0` Diagonal rolls (tester)
Ours: the roll takes 8 directions. Two movement keys (W+D, S+A, ...) roll diagonally; the heavy hop does the same.
- **Do:** roll with W+D, S+D, S+A, W+A in both games.
- **Same when:** the original also rolls diagonally, and not along the nearest axis.
- **Capture:** clip; `8` or `4` directions per class.

### MV-15 `R-58C14CAA` Roll facing (tester)
Ours: the body keeps the view's heading through a roll; a forward roll with the stick pushed turns the body to the stick's direction first.
- **Do:** with the camera fixed, roll sideways, then roll forward with W+D held.
- **Same when:** the body faces the same way during each roll and at its end.
- **Capture:** clip seen from the side (a frozen bot or a second player can film it); a short description in `observed`.

### MV-16 `R-42EF212B` No firing during the roll (tester)
Ours: nothing fires during the whole Tactical roll, and the trigger is not buffered.
- **Do:** roll while holding Fire, and roll while tapping it.
- **Same when:** no shot leaves during the roll, and the first shot after it comes at the same frame.
- **Capture:** clip; frames from the roll's start to the first shot.

### MV-17 `R-D3B64075` Roll hyper armour (owner)
Ours: in the first 0.695 s of a roll (0.322 s of a heavy hop) a stun does not take; damage still lands.
- **Do:** have a second player charge you or hit you with a heavy (stun) attack as you start a roll. Do it in both games.
- **Same when:** the stun is ignored over the same part of the roll, and the damage still shows.
- **Capture:** clip from both games; the latest frame into the roll at which the stun still takes.

### MV-18 `R-812498C0` Heavy hop height (tester)
Ours: in the heavy hop both feet leave the ground (up to about 0.3 m forward); the body itself barely rises.
- **Do:** film a Devastator hop from the side, next to a crate edge you can compare against.
- **Same when:** the clearance and the shape of the hop look the same.
- **Capture:** side-view clip; the frame at the highest foot.

### MV-19 `R-AA15CCFB` Action lock scale (owner)
Ours: every time that frees a marine to move, jump or evade out of an action (melee swings, rolls, hops, the charge, throws) is × 0.7, so recoveries are 30 % shorter than the data's.
- **Do:** chain actions as you would in a fight: swing then roll, roll then run, throw then roll.
- **Same when:** the gaps feel equally long. If the original feels slower, say by how much.
- **Capture:** clip of the same chains in both games; frame counts for two chains you choose.

### MV-20 `R-B0CBD643` Input buffer (owner)
Ours: a press of Jump, Melee, Fire, Grenade, Reload and similar keys, made up to 0.3 s before the marine is free, acts on the first free tick. Earlier presses are lost.
- **Do:** press roll or melee a little early at the end of swings and rolls.
- **Same when:** early presses work just as often, and very early ones are dropped the same way.
- **Capture:** feel notes; a clip if a difference shows.

### MV-21 `R-BBDB84A1` Upper view limit (tester)
Ours: you can look up to 89.9°, in hip fire, aim mode and scopes alike.
- **Do:** look straight up while standing, while aiming and with a scoped weapon.
- **Same when:** you can look equally far up (a screenshot of the ceiling or the sky, matched against the same spot).
- **Capture:** screenshots per stance from the same spot.

### MV-22 `R-F34F931D` Lower view limit (tester)
Ours: you can look down to −70° when not aiming, −85° when aiming a rifle, −60° with a heavy weapon.
- **Do:** look straight down in each stance from the same spot.
- **Same when:** the same amount of floor shows.
- **Capture:** screenshots per stance.

### MV-23 `R-B8C4C46A` Gravity (tester)
Ours: 20 m/s² for walking off a ledge.
- **Do:** walk (do not roll) off the same high ledge on Manufactorum, 5 times in each game.
- **Same when:** the fall time from leaving the edge to touching down is within 2 frames.
- **Capture:** frame counts; the original's gravity = 20 × (t_ours / t_SM1)².

### MV-24 `R-36B2C115` Hard landing while moving (owner)
Ours: after a long fall you can run on at once. The landing crouch shows only when you land at or near standstill (below 1 m/s) and is gone from 3 m/s.
- **Do:** run off a high ledge, then drop off it standing still.
- **Same when:** the landing holds you, or does not hold you, the same way, and looks the same.
- **Capture:** clip of both landings in both games.
