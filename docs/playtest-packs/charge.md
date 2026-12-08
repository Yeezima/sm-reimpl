# Playtest pack: charge

SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC, and it needs the original Steam installation. This pack compares the charge (the bull rush) in the original and SM-Reimpl. It covers how to start it, how far and how long it runs, the contact and the lock with the victim, cancels, and the charge off a ledge. Results go in [charge-results.csv](charge-results.csv). The [README](README.md) explains the sheet.

## How to run this pack

1. **Ours.** Start the playtest folder's host script with Faithful content and the developer tools: `"3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` in a Command Prompt opened in that folder, or in PowerShell `& ".\3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` (the quotes keep the name with its spaces together). Then join with `2 - Play.cmd`: SERVER `127.0.0.1:27015`, CONTENT Faithful. The owner can run it from the repository instead: `.\server.cmd --bind 127.0.0.1 --port 27015 --content faithful --dev-tools`, then `.\client.cmd --connect 127.0.0.1:27015`.
2. **F6** opens the developer tools. Add one enemy bot and freeze it for a still target, and make yourself invincible. Measure at time scale 1; use the slow scales to see a contact.
3. **The original.** Start a private multiplayer match on Manufactorum as a Tactical Marine, or an Assault Marine where a row says so. Rows marked "needs a second player" need someone to charge into; without one, write `not-tested`.
4. **Same spot.** Both games load the same Manufactorum. Start every charge from the same mark, facing the same landmark.
5. **Record** at 60 fps (Windows Game Bar, Win+Alt+R, set to 60 fps). Count frames in a player that steps frame by frame: frames / 60 = seconds. Repeat 3 to 5 times; write the median.
6. **Ours as the ruler.** A run in ours covers 5.85 m/s. The time to run between two marks in ours gives their distance, and then serves both games.
7. **Fill in** the sheet, one row per ID. `not-tested` is fine.

Keys in ours: Sprint (Shift) + W + heavy melee (F) charges; the light melee press (right mouse) with Sprint + W also charges. **Owner** rows are about feel; **tester** rows need a clip, a count or a distance.

| # | ID | Parameter | Ours now | Units | Who | Method |
|---|---|---|---|---|---|---|
| CH-01 | `R-51E8194A` | How a charge starts | F with Sprint and W held | - | tester | clip |
| CH-02 | `R-95637A58` | Light press while sprinting | right mouse with Sprint and W is the charge too | - | owner | feel |
| CH-03 | `R-77279B89` | Jump-pack classes | Assault and Raptor charge on the ground only | - | tester | clip |
| CH-04 | `R-A7D09F49` | Charge distance | 5 m by 0.167 s, 11.9 m by 0.667 s, 14.3 m by the end | m | tester | landmarks, ruler |
| CH-05 | `R-E44ADA47` | Charge length | 1.19 s; the stick or Fire can end it from 0.667 s | s | tester | frame count |
| CH-06 | `R-E564D350` | W held does not end it | the charge runs on with W held | - | owner | feel |
| CH-07 | `R-65E068A4` | S cancels at once | S ends the charge from the next tick | - | owner | feel, frame count |
| CH-08 | `R-8B273F0A` | No fire, no aim while charging | no weapon fires until the charge clip has ended | - | tester | clip |
| CH-09 | `R-4C76BA3F` | Charge spacing | 1 s between charges; a refused press does nothing | s | tester | frame count |
| CH-10 | `R-7038C9DD` | Contact window | a hit counts only in the charge's first 0.667 s | s | tester | needs a second player |
| CH-11 | `R-255D55A9` | Charging into a wall | from 0.333 s, a wall within 25° of head-on stops it | s, degrees | tester | clip |
| CH-12 | `R-A44379D6` | Stop after a contact | 1.067 s; melee from 0.267 s, roll from 0.667 s | s | tester | frame count |
| CH-13 | `R-23BBFED5` | Charger's hyper armour | no stun in the charge's first 0.333 s | s | owner | needs a second player |
| CH-14 | `R-0C977175` | The clash | charger and victim are locked through the shove | - | owner | needs a second player |
| CH-15 | `R-098943FD` | Lock distance | 0.9 m feet to feet through the shove | m | tester | screenshot, needs a second player |
| CH-16 | `R-B9954141` | Stop at the contact | the charger stops where it met the victim | m | owner | needs a second player |
| CH-17 | `R-956FF538` | Homing | a locked charge turns toward its target at up to 180°/s | °/s | owner | needs a second player |
| CH-18 | `R-8166967F` | Charge hit-stop | both clips hold 0.1 s on a connect | s | owner | clip, needs a second player |
| CH-19 | `R-E74CD8C9` | Charge camera kick | the charger's view dips 2.2°, the victim's jumps 3.5° | degrees | owner | clip, needs a second player |
| CH-20 | `R-48B1297C` | Charge after a swing | once the swing's hit lands, a charge press starts the charge at once | - | owner | feel |
| CH-21 | `R-4AA4EA47` | Melee cancels the charge | a melee press ends the charge and swings at any time | - | owner | feel |
| CH-22 | `R-3024F53E` | Space ends the charge (jump pack) | Assault: Space ends it; a tap hops, a hold jumps | - | tester | clip |
| CH-23 | `R-916822A1` | Charge off a ledge: fall | falls at 2 × gravity | factor | tester | frame count |
| CH-24 | `R-1FA3E127` | Charge off a ledge: landing | a drop of 0.5 m or more ends the charge; less resumes it | m | tester | clip |
| CH-25 | `R-8BE384E8` | Charge off a ledge: speed kept | lands with up to the sprint speed, 9 m/s | m/s | owner | feel |

## Rows

### CH-01 `R-51E8194A` How a charge starts (tester)
Ours: heavy melee (F) with Sprint held and W held starts the charge. F without Sprint is the stun strike, aimed by the stick. On a pad, Y with the sprint held and the stick forward.
- **Do:** press F while sprinting forward; press F while running (no Sprint); press F standing.
- **Same when:** the same move comes out each time.
- **Capture:** clip; what each input gives, in `observed` if different.

### CH-02 `R-95637A58` Light press while sprinting (owner)
Ours: a light melee press (right mouse) with Sprint and W held is the charge too, the same charge as Sprint + W + F. With Sprint let go, the same press is the light swing. This comes from the owner's memory.
- **Do:** sprint and tap light melee; run without Sprint and tap it.
- **Same when:** the same results.
- **Capture:** clip.

### CH-03 `R-77279B89` Jump-pack classes (tester)
Ours: the Assault Marine and the Raptor can charge, but only on the ground. During any jump-pack phase, or while airborne after walking off a ledge, the charge is refused.
- **Do:** as an Assault Marine, charge on the ground; then try the charge input in the air.
- **Same when:** the same.
- **Capture:** clip.

### CH-04 `R-A7D09F49` Charge distance (tester)
Ours: the charge runs about 5 m by 0.167 s, 11.9 m by 0.667 s and 14.3 m by its end at 1.19 s. This is the 5 m variant's motion, our choice among the clips.
- **Do:** from a start mark, a charge into open space with no input after the start.
- **Same when:** it ends at the same spot against the landmarks (within 1 m).
- **Capture:** clip; the distance (ruler).

### CH-05 `R-E44ADA47` Charge length (tester)
Ours: an uninterrupted charge lasts 1.19 s. From 0.667 s the stick, Fire or Aim can end it.
- **Do:** charge into open space and do nothing; then charge and push sideways at once.
- **Same when:** within 3 frames for the full length and for the earliest sideways exit.
- **Capture:** frame counts.

### CH-06 `R-E564D350` W held does not end it (owner)
Ours: holding W (which you hold to start it) does not end the charge; a sideways push does, from its window.
- **Do:** charge and keep W held to the end.
- **Same when:** the charge runs its full length in both games.
- **Capture:** feel notes; clip.

### CH-07 `R-65E068A4` S cancels at once (owner)
Ours: S (backwards) ends the charge from the tick after its start, with no wait.
- **Do:** charge, then press S as early as you can, then a little later.
- **Same when:** the charge stops as early.
- **Capture:** clip; frames from the start to the stop.

### CH-08 `R-8B273F0A` No fire, no aim while charging (tester)
Ours: no class and no weapon fires from the charge's start until its clip has fully ended. Fire and Aim during it are dropped.
- **Do:** charge while holding Fire, and while holding Aim. Bolter, then heavy bolter.
- **Same when:** no shot leaves during the charge, and the first shot after it comes at the same time.
- **Capture:** clip; frames from the charge's end to the first shot.

### CH-09 `R-4C76BA3F` Charge spacing (tester)
Ours: a charge cannot start within 1 s of the last one's start. A refused press waits 0.3 s in the input buffer: it charges if allowed in time, and swings if Sprint is let go.
- **Do:** charge, cancel it at once (S), and press the charge again as fast as you can.
- **Same when:** the second charge starts at the same time (within 3 frames).
- **Capture:** frame count between the two starts.

### CH-10 `R-7038C9DD` Contact window (tester, needs a second player)
Ours: the charge stuns someone only while it has run less than 0.667 s. A body met later just blocks it.
- **Do:** charge a still target at 5 m, then at 13 m (met near the end of the run).
- **Same when:** the stun happens at the same distances.
- **Capture:** clip; the longest distance that still stuns.

### CH-11 `R-255D55A9` Charging into a wall (tester)
Ours: from 0.333 s into the charge, a wall within 25° of head-on stops it with the collision stop. Walls met earlier, or at a glancing angle, make it slide.
- **Do:** charge straight into a wall 6 m away, then at a 45° angle, then a wall 1 m away.
- **Same when:** the same stop or slide each time.
- **Capture:** clip.

### CH-12 `R-A44379D6` Stop after a contact (tester)
Ours: the collision stop (after hitting someone or a wall) lasts 1.067 s. A swing can start from 0.267 s, a roll from 0.667 s.
- **Do:** charge into a wall; mash melee. Then charge into the wall and mash Space.
- **Same when:** within 3 frames for each.
- **Capture:** frame counts from the impact.

### CH-13 `R-23BBFED5` Charger's hyper armour (owner, needs a second player)
Ours: for the charge's first 0.333 s nothing stuns or staggers the charger; damage still applies.
- **Do:** charge each other head-on, and charge into a stun strike.
- **Same when:** the same marine wins the same way.
- **Capture:** clip.

### CH-14 `R-0C977175` The clash (owner, needs a second player)
Ours: a charge that stuns its victim locks the two together for the shove. The charger pushes through, and the victim stays pinned in front.
- **Do:** charge a target and watch the shove.
- **Same when:** it looks and feels the same.
- **Capture:** clip from both games, ideally from the side.

### CH-15 `R-098943FD` Lock distance (tester, needs a second player)
Ours: through the shove the two stand 0.9 m apart, feet to feet: the charger's shoulder at the victim's chest.
- **Do:** pause or screenshot mid-shove, side view.
- **Same when:** the gap looks the same.
- **Capture:** side-view screenshots from both games.

### CH-16 `R-B9954141` Stop at the contact (owner, needs a second player)
Ours: the charger stops where it met the victim, not a step beyond (up to 1.17 m at the charge's fastest), and the victim is pulled to 0.9 m.
- **Do:** charge targets at several distances.
- **Same when:** there is the same stop and pull, and no overlap.
- **Capture:** clip.

### CH-17 `R-956FF538` Homing (owner, needs a second player)
Ours: a charge locked on a target steers toward it at up to 180° a second, inside the charge's cone.
- **Do:** charge a target who steps aside.
- **Same when:** the charge curves after them as much.
- **Capture:** clip.

### CH-18 `R-8166967F` Charge hit-stop (owner, needs a second player)
Ours: on a connect, both the charger's and the victim's animations hold for 0.1 s and catch up over 0.15 s. Swings have no hit-stop (melee pack ML-24).
- **Do:** charge a target; watch the impact.
- **Same when:** the same freeze, or none.
- **Capture:** clip; frames of the hold.

### CH-19 `R-E74CD8C9` Charge camera kick (owner, needs a second player)
Ours: on a connect the charger's camera dips 2.2°, and the victim's is thrown up 3.5° with a small shake. Someone close by feels a slight shake.
- **Do:** charge and be charged; record both views.
- **Same when:** the camera moves the same way.
- **Capture:** clip from both views.

### CH-20 `R-48B1297C` Charge after a swing (owner)
Ours: once a swing's hit has landed (about 0.2 to 0.4 s in), a charge press ends the swing and starts the charge on that tick.
- **Do:** swing, then charge as early as you can.
- **Same when:** the charge comes as early.
- **Capture:** clip; frames from the swing to the charge.

### CH-21 `R-4AA4EA47` Melee cancels the charge (owner)
Ours: a melee press during a charge ends it and swings at once, at any time.
- **Do:** charge and swing early, then late in the charge.
- **Same when:** the swing cuts in at the same moments.
- **Capture:** clip.

### CH-22 `R-3024F53E` Space ends the charge, jump pack (tester)
Ours: as an Assault Marine or Raptor, a Space press during the charge ends it at once. A tap gives the hop, a hold the jump. The Tactical classes are unchanged.
- **Do:** Assault Marine; charge, then tap Space; charge, then hold Space.
- **Same when:** the same results.
- **Capture:** clip.

### CH-23 `R-916822A1` Charge off a ledge: fall (tester)
Ours: a charge that runs off a ledge falls under twice the normal gravity (Classic PvP).
- **Do:** charge off the same ledge 5 times; count frames from the edge to touchdown. Also walk off it (MV-23 in the movement pack).
- **Same when:** within 2 frames. The ratio of walk-off time to charge-off time is about 1.41 in ours.
- **Capture:** frame counts for both.

### CH-24 `R-1FA3E127` Charge off a ledge: landing (tester)
Ours: a charge that lands after a drop of 0.5 m or more ends on landing; over a smaller step it carries on.
- **Do:** charge off a curb, then off a high ledge.
- **Same when:** the charge ends or carries on the same way.
- **Capture:** clip.

### CH-25 `R-8BE384E8` Charge off a ledge: speed kept (owner)
Ours: a charge that lands from a ledge keeps its horizontal speed, at most the sprint's 9 m/s.
- **Do:** charge off a ledge and keep W held.
- **Same when:** the landing carries you on as fast.
- **Capture:** clip.
