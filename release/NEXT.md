<!--
What's new in the NEXT playtest build. ship.cmd puts everything below this comment at the top of the release description, then moves it to
release/history/<version>.md and leaves only this comment here.

Rules (the text is public; ship.cmd refuses lines that break them):
- One "- " bullet per change a tester can notice, in plain words: what to press, what looks or sounds different, what to try.
- Content only: no PR or issue numbers, file or folder names of the repository, branch names, commit hashes or developer jargon.
- Say when a build does not play with earlier ones (a new network version): testers must all update.
- Leave out changes a tester cannot notice (tooling, docs, refactors). Optional "### " headings group long lists.
- Add your bullets in the same pull request as the change, when it merges.
-->

- This build has a new network version: everyone must update, and it does not play with earlier builds.
- Set a nickname: the first time you start, a NICKNAME box asks for the name other players see in Warfront and Classic PvP (up to 24 letters, numbers and symbols). SKIP keeps your player number. Change it any time in Options, Interface.
- Starting and stopping now use the original game's leg fade: your marine's feet glide into the standing pose as in the original game instead of taking small settling steps.
- Tactical Marines and Chaos Space Marines now hold their combat knife in a reverse grip in the right hand whenever the bolt pistol is out (also in the Armoury), and the Serrated Combat Blade's green glow shows on it there.
- The Space Marine plasma cannon's gas after each shot now stays on the gun's vents as you move, instead of hanging in the air behind you.
- The Space Marine heavy weapons no longer show a stiff cable or ammo belt hanging from the gun: the plasma cannon and lascannon cables and the heavy bolter belt are removed.
- The Chaos plasma cannon now lets out purple venting gas after each shot too, matching the rest of the Chaos plasma (it showed none before), and the gas stays on the gun's vents as you move.
- Classic bots never stand still: with nothing to do they strafe from side to side facing where enemies are likely to come from, capture-point holders strafe inside the point, cover stops are short side-steps instead of standing, idle patrols roam the whole map, and a strafing bot keeps facing one enemy instead of spinning between two. A braced heavy bolter now stays braced at least 5 seconds. In gunfights bots now come in at an angle instead of walking straight at you and try to fight from their weapon's best range; while strafing in a fight they keep facing you instead of turning their whole body back and forth. When you are busy fighting one of their teammates, bots now try to work round to your side. When a bot first spots you, it swings its aim over to you in a fraction of a second instead of snapping onto you, and holds its fire until its aim is on you.
- The ammo and grenade icons over dropped boxes in Annihilation and Seize Ground are now 15% smaller and float centred just above the box, instead of hanging off to its right.
- Mapmaker: you can now make any solid object shoot-through without placing orange boxes. Select one or more objects (or a group) and press Shift+C over the 3D view, or use the new Shoot-through button on the Object tab. Lascannon, stalker bolter and Kraken bolt shots then pass that object as they pass the green crates (one crate's worth of penetration for the whole object, and a player hiding in a gap of the object, such as the corner of an L-shaped wall, is hit by the blast too), while players and other shots still meet its real shape. Marked objects get a thin orange outline in the editor only. Press Shift+C again to take the mark off, or Ctrl+Z. Maps that use it need this build on the server and every player; other maps are unchanged. The orange Cover (shoot-through) box is still in the Build tab.
- Every menu now uses one consistent lettering: page titles and section headers in tall gold or steel capitals, and everything you read or pick (rows, tabs, buttons, values, hints) in one clearer mixed-case font, with the text centred evenly on its buttons and plates. The in-game HUD (Classic and Warfront), the death screen and the main menu's painted buttons are unchanged, and player and loadout names show exactly as typed.
- Hosting a match: Host Lobby has a new Game Settings screen. Set the game type, map, respawn time, time limit, score limit, armour, armour regeneration, friendly fire, perks and player name tags, then press Accept to keep them for the match you host (Cancel or Esc throws the changes away).
- More Match Rules (on Game Settings) shows every host rule: save, load and delete your own presets (Original is always there), copy a share code for your friends or paste theirs (it carries the rules only, not the map or mode), reset one rule or all of them, and set the Seize Ground capture times. Each mode keeps its own score limit.
