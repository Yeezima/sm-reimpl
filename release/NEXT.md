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
- The ammo and grenade icons over dropped boxes in Annihilation and Seize Ground are now 15% smaller and float centred just above the box, instead of hanging off to its right.
- Mapmaker: you can now make any solid object shoot-through without placing orange boxes. Select one or more objects (or a group) and press Shift+C over the 3D view, or use the new Shoot-through button on the Object tab. Lascannon, stalker bolter and Kraken bolt shots then pass that object as they pass the green crates (one crate's worth of penetration for the whole object, and a player hiding in a gap of the object, such as the corner of an L-shaped wall, is hit by the blast too), while players and other shots still meet its real shape. Marked objects get a thin orange outline in the editor only. Press Shift+C again to take the mark off, or Ctrl+Z. Maps that use it need this build on the server and every player; other maps are unchanged. The orange Cover (shoot-through) box is still in the Build tab.
