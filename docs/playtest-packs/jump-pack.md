# Playtest pack: jump pack

SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC, and it needs the original Steam installation. This pack compares the Assault Marine's and Raptor's jump pack in the original and SM-Reimpl: jump height and power, air control, the short hop (the dash), the ground pound, and cancelling with melee. Results go in [jump-pack-results.csv](jump-pack-results.csv). The [README](README.md) explains the sheet.

## How to run this pack

1. **Ours.** Start the playtest folder's host script with Faithful content and the developer tools: `"3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` in a Command Prompt opened in that folder, or in PowerShell `& ".\3 - Host a match on this PC.cmd" --content faithful --dev-tools --dev-bot-exe ..\game\sm-reimpl.console.exe` (the quotes keep the name with its spaces together). Then join with `2 - Play.cmd`: SERVER `127.0.0.1:27015`, CONTENT Faithful, class Assault Marine. The owner can run it from the repository instead: `.\server.cmd --bind 127.0.0.1 --port 27015 --content faithful --dev-tools`, then `.\client.cmd --connect 127.0.0.1:27015 --class assault`.
2. **F6** opens the developer tools: bots, freezing them, invincibility, infinite jump-pack power and the time scale. **Keep infinite power off** for the power rows. Measure at time scale 1.
3. **The original.** Start a private multiplayer match on Manufactorum as an Assault Marine. Rows marked "needs a second player" need a target; without one, write `not-tested`.
4. **Same spot.** Both games load the same Manufactorum. Jump next to the same tall wall or pillar, so the height shows against its features (seams, pipes, windows).
5. **Record** at 60 fps (Windows Game Bar, Win+Alt+R, set to 60 fps). Count frames in a player that steps frame by frame: frames / 60 = seconds. Repeat 3 to 5 times; write the median.
6. **Ours as the ruler.** Times compare directly. For a height or a length, note where the marine is against the wall's features in both games. The airtime ratio also gives the height ratio, because height grows with the square of the time to the apex.
7. **Fill in** the sheet, one row per ID. `not-tested` is fine.

Keys: Space jumps (a tap is the short hop, a hold is the jump), melee in the air dives (the ground pound) or swings. **Owner** rows are about feel; **tester** rows need a clip, a count or a time.

| # | ID | Parameter | Ours now | Units | Who | Method |
|---|---|---|---|---|---|---|
| JP-01 | `R-6A8897B5` | Height by hold | 4 m at 0.1 s held, 13 m at 0.25 s, 18 m at 0.4 s | s, m | tester | wall features, airtime |
| JP-02 | `R-C2CA12B9` | Lift-off speed | up √(2 × 20 × height); forward 14.4 with the stick | m/s | tester | frame count to the apex |
| JP-03 | `R-DA5CC76F` | Gravity by phase | rise 20, a 0.5 s hang at 12, fall 30, the dive 75 | m/s² | tester | frame count of the phases |
| JP-04 | `R-07E9DDEB` | Power | 300 (the owner's choice); recharge 10 a second | power | tester | count jumps |
| JP-05 | `R-35F32AD2` | Power cost | a tap of the jump 35, a full jump 55 | power | tester | count jumps from full |
| JP-06 | `R-584B9600` | Forward speed of a jump | 14.4 with the stick (data 16) | m/s | tester | landmarks, ratio |
| JP-07 | `R-E506D915` | Air control | steering toward the stick, gently | - | owner | feel |
| JP-08 | `R-F97E1693` | Air control strength | top speed 14.4 m/s, 27 m/s² (doubled, then × 0.9) | m/s | owner | feel |
| JP-09 | `R-C7AE2BEE` | Jump again in the air | no: a jump starts only from the ground | - | tester | clip |
| JP-10 | `R-61D70BF7` | Space in the air | a hold no longer lifts the pack; a tap is the hop | - | tester | clip |
| JP-11 | `R-7195B688` | Letting go cuts the rise | releasing Space during the rise stops it climbing | - | owner | feel |
| JP-12 | `R-0573C2FE` | How soon the rise stops | 0.1 s after the release, then it eases out | s | owner | feel, frame count |
| JP-13 | `R-54D9C6CF` | Tap or hold | released before 0.167 s: the hop; held: the jump | s | owner | feel |
| JP-14 | `R-FFACE999` | The short hop is the dash | the tap is a low forward dash, not a small jump | - | owner | feel |
| JP-15 | `R-505831F2` | Dash spacing and cost | 0.8 s apart; costs no power | s | tester | frame count, power bar |
| JP-16 | `R-B47ECD5F` | Dash off a ledge | flies 1.3 s at most, then falls | s | tester | clip |
| JP-17 | `R-1E18E1E4` | Inputs during the dash | none end it; presses are lost | - | tester | clip |
| JP-18 | `R-285A24A4` | Dash hyper armour | no stun during the flight; the landing can be stunned | - | owner | needs a second player |
| JP-19 | `R-6A5E0D45` | Hop while falling | a tap while falling is the dash | - | owner | feel |
| JP-20 | `R-311459CF` | Jump from a fall | Space held while falling lifts the pack | - | owner | feel |
| JP-21 | `R-E7B9EBEC` | Pound below 8 m | melee in the air always pounds, at any height | m | tester | clip |
| JP-22 | `R-CF6470B5` | Dive | 50 m/s along the aim, at most 50° from straight down | m/s, degrees | tester | clip |
| JP-23 | `R-7F3A0CDF` | Pound radius | 7 m; full effect to 4.5 m | m | tester | needs a second player |
| JP-24 | `R-D89D71ED` | Pound stun | stuns in the whole radius; no knockback | - | tester | needs a second player |
| JP-25 | `R-27F1C543` | Pound recovery | 0.356 s, stuck on the spot | s | tester | frame count |
| JP-26 | `R-71FF1CE8` | Fall damage | none | - | tester | health after a long drop |
| JP-27 | `R-54AEA1B4` | Melee cuts the hop | a swing ends the dash at any time | - | owner | feel |
| JP-28 | `R-029EA931` | The hop cuts the melee wait | halves the wait left, not below 0.25 s | s | owner | feel |

## Rows

### JP-01 `R-6A8897B5` Height by hold (tester)
Ours: the longer Space is held, the higher the jump: 4 m at 0.1 s, 13 m at 0.25 s, 18 m at 0.4 s or longer. A release before 0.167 s gives the dash instead (JP-13).
- **Do:** standing by a tall wall, do a full hold jump straight up (no stick). Then make the shortest jump that still lifts off.
- **Same when:** the apex reaches the same wall feature, and the airtime to the apex is within 3 frames.
- **Capture:** clip with the wall in view; frames from the lift-off to the apex.

### JP-02 `R-C2CA12B9` Lift-off speed (tester)
Ours: the pack lifts off upward at √(2 × 20 × height) m/s, 19 m/s for a full jump, and forward at 14.4 m/s with the stick pushed. Sprint adds nothing.
- **Do:** JP-01's clip; then a full jump with W held, and one with Sprint and W held.
- **Same when:** time to the apex within 3 frames; Sprint adds nothing in both games.
- **Capture:** frame counts.

### JP-03 `R-DA5CC76F` Gravity by phase (tester)
Ours: the rise slows under 20 m/s². At the top the marine hangs for 0.5 s under 12 m/s², then falls under 30 m/s². The ground pound dives under 75 m/s².
- **Do:** a full jump straight up; count frames for the rise, the hang (barely moving at the top) and the fall.
- **Same when:** each phase is within 3 frames.
- **Capture:** frame counts of the three phases.

### JP-04 `R-07E9DDEB` Power (tester)
Ours: 300 power (the owner's choice; the data gives 100), recharging 10 a second. A full jump costs 55, so a full pack holds 5 full jumps.
- **Do:** with a full pack, chain full jumps (land, jump at once) until the pack refuses. Then time how long an empty pack takes to refill.
- **Same when:** the same jump count, and refill time within 10 %.
- **Capture:** count; stopwatch; the power bar.

### JP-05 `R-35F32AD2` Power cost (tester)
Ours: any jump costs 35 at the press, and holding grows it up to 55 for a full jump. A short jump and a full jump cost nearly the same.
- **Do:** chain the shortest jumps until refused; compare with JP-04's count.
- **Same when:** the counts match ours (8 short jumps against 5 full from 300).
- **Capture:** counts.

### JP-06 `R-584B9600` Forward speed of a jump (tester)
Ours: a jump with the stick pushed flies forward at 14.4 m/s (the data's 16 × 0.9).
- **Do:** from a start mark, a full jump with W held. Note where you land.
- **Same when:** the landing point matches against the landmarks within 1 m.
- **Capture:** clip; the landing point in landmark terms.

### JP-07 `R-E506D915` Air control (owner)
Ours: in the air the marine slowly turns his drift toward the stick's direction (stronger with the stick pushed, weaker when released).
- **Do:** steer during jumps: reverse, curve around a pillar, let go.
- **Same when:** steering feels equally responsive.
- **Capture:** feel notes; a clip of the same curve in both games.

### JP-08 `R-F97E1693` Air control strength (owner)
Ours: air control was doubled after a playtest (top 16 → 14.4 m/s with the slower movement, about 0.5 s to reach it).
- **Do:** as JP-07; especially, how much a jump can change direction after take-off.
- **Same when:** a reversed jump comes back as far.
- **Capture:** clip.

### JP-09 `R-C7AE2BEE` Jump again in the air (tester)
Ours: no second jump in the air; a jump starts only from the ground.
- **Do:** jump, let go of Space, hold it again in the air.
- **Same when:** no second lift in either game.
- **Capture:** clip.

### JP-10 `R-61D70BF7` Space in the air (tester)
Ours (Classic PvP): in the air, holding Space does not lift the pack again; a tap is the short hop (the air dash) in the stick's direction.
- **Do:** walk off a ledge and hold Space; walk off again and tap Space with W held.
- **Same when:** the same results.
- **Capture:** clip.

### JP-11 `R-7195B688` Letting go cuts the rise (owner)
Ours: releasing Space during the rise stops the climb: a middle-height jump between the tap and the full jump. This comes from the owner's memory of the original.
- **Do:** full-hold take-off, release halfway up.
- **Same when:** the release cuts the jump the same way.
- **Capture:** clip; the apex against the wall for a release at the same moment.

### JP-12 `R-0573C2FE` How soon the rise stops (owner)
Ours: after the release the rise goes on for 0.1 s, then eases out quickly. That shape is ours.
- **Do:** as JP-11, watching the top of the arc.
- **Same when:** the top looks equally sharp or soft.
- **Capture:** clip; frames from the release to the apex.

### JP-13 `R-54D9C6CF` Tap or hold (owner)
Ours: Space released within 0.167 s is the short hop (the dash); held past it, the take-off becomes a jump.
- **Do:** tap and hold at different lengths.
- **Same when:** the split between hop and jump comes at the same press length.
- **Capture:** feel notes.

### JP-14 `R-FFACE999` The short hop is the dash (owner)
Ours: the tap is the jump pack's evade, a low forward dash (the data's "Jumppack Evade"), not a small vertical jump.
- **Do:** tap Space with and without the stick.
- **Same when:** the same move comes out.
- **Capture:** clip.

### JP-15 `R-505831F2` Dash spacing and cost (tester)
Ours: one dash at least 0.8 s after the last one's start; dashes cost no power.
- **Do:** mash taps with W held for 10 s; watch the power bar.
- **Same when:** the same dash count (±1) and no power used in both games.
- **Capture:** clip; count; the power bar.

### JP-16 `R-B47ECD5F` Dash off a ledge (tester)
Ours: a dash that has not landed after 1.3 s (off a ledge deeper than about 4.6 m) ends, and a normal fall takes over. A wall straight ahead also ends it.
- **Do:** dash off a high ledge; dash into a wall.
- **Same when:** the same end and fall.
- **Capture:** clip.

### JP-17 `R-1E18E1E4` Inputs during the dash (tester)
Ours: nothing ends a dash. Fire, melee, switch, grenade and jump presses during it are lost.
- **Do:** dash and press each input during it.
- **Same when:** the same inputs do nothing (compare JP-27 for melee).
- **Capture:** clip.

### JP-18 `R-285A24A4` Dash hyper armour (owner, needs a second player)
Ours: a stun cannot take during the dash's flight; during its landing it can.
- **Do:** the second player charges you as you dash.
- **Same when:** the stun is ignored over the same part.
- **Capture:** clip.

### JP-19 `R-6A5E0D45` Hop while falling (owner)
Ours: a Space tap while falling (after walking or dashing off a ledge, or from a jump's top or its fall) is the dash.
- **Do:** walk off a ledge and tap Space.
- **Same when:** the same move.
- **Capture:** clip.

### JP-20 `R-311459CF` Jump from a fall (owner)
Ours: Space held while falling lifts the pack at once in the air, as a small jump that grows while held.
- **Do:** walk off a ledge and hold Space.
- **Same when:** the same. Compare JP-10: in Classic PvP this lift is gone, so one of the two rows is wrong for the original.
- **Capture:** clip.

### JP-21 `R-E7B9EBEC` Pound below 8 m (tester)
Ours: a melee press in flight always pounds. The data sends a press below 8 m to the dash attack instead and pounds only from 8 m up.
- **Do:** a low jump (about 4 m) and melee near its top; then a full jump and melee.
- **Same when:** the same move comes out at each height.
- **Capture:** clip.

### JP-22 `R-CF6470B5` Dive (tester)
Ours: the pound dives at 50 m/s along the aim, leaning at most 50° from straight down, with no steering.
- **Do:** pound from the apex aiming level, then aiming down.
- **Same when:** the landing point moves the same way with the aim.
- **Capture:** clip; landing points against landmarks.

### JP-23 `R-7F3A0CDF` Pound radius (tester, needs a second player)
Ours: the blast reaches 7 m: full damage out to 4.5 m, almost none at 7 m (25 damage + 50 to shields at full).
- **Do:** pound next to a target at 3, 5 and 7 m.
- **Same when:** the same distances take damage, and about as much.
- **Capture:** clip; the target's report.

### JP-24 `R-D89D71ED` Pound stun (tester, needs a second player)
Ours: the stun reaches the whole radius (the owner's request); nothing is knocked back.
- **Do:** as JP-23.
- **Same when:** the target is stunned at the same distances and not pushed.
- **Capture:** clip.

### JP-25 `R-27F1C543` Pound recovery (tester)
Ours: after the impact the marine stands for 0.356 s, unable to move, shoot or jump, only turn.
- **Do:** pound, then hold W and mash Space.
- **Same when:** within 3 frames from the impact to the first movement.
- **Capture:** frame counts.

### JP-26 `R-71FF1CE8` Fall damage (tester)
Ours: none, from any height.
- **Do:** with full health, walk off the highest ledge you can find (no jump pack).
- **Same when:** no damage in either game.
- **Capture:** the health bar before and after.

### JP-27 `R-54AEA1B4` Melee cuts the hop (owner)
Ours: a melee press during the dash, in its flight or its landing, ends it at once and swings.
- **Do:** dash and swing at once, then late in the dash.
- **Same when:** the swing cuts in at the same moments.
- **Capture:** clip.

### JP-28 `R-029EA931` The hop cuts the melee wait (owner)
Ours: starting a hop halves what is left of a melee wait (the time before the next swing can start), but not below 0.25 s.
- **Do:** swing, hop at once, swing again.
- **Same when:** the second swing comes as soon.
- **Capture:** clip; frames from the first swing to the second.
