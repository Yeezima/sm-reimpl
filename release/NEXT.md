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
- This build does not play with earlier builds or servers (its network and game settings version changed), so every tester and every server must update before joining a match.

### Death screen (Classic PvP)
- The Classic death screen now looks like the original's: the spawn list on the left, the killer card on the right, and the title reads "SLAIN". Text no longer overlaps at any window size, and the loadout "accepted" line is gone.
- The spawn list and the killer card line up at the top and are centred on the screen. Both follow the HUD scale option and disappear with Hide HUD.
- Pick a spawn by hovering a row and left-clicking it, or with E, Next weapon or the D-pad. Press Space to switch the mouse cursor on or off.
- Each death starts with Default Spawn picked and the respawn comes by itself when the timer ends. A control point's timer runs 5 seconds longer than the spawn room's. The picture turns grey while you are dead and fades to black just before you respawn.
- The spawn list shows only allies who carry Teleport Homer, and the Tactical class's default Teleport Homer counts. The killer card shows who killed you, their level and armour, and the weapon that did it.
- Warfront has its own FALLEN screen, showing the revive window or the wait to return.

### Cancelling actions and shooting (Classic PvP)
- Firing, aiming, switching weapons and stabbing now cut a melee strike, a charge or a tackle once 0.3 seconds have passed. You can end a charge by firing from 0.3 seconds on. Light melee combos still chain as before.
- In Extended you cannot shoot during the roll, the heavy hop or the Ork side hop. If you were holding the trigger, release it and press again afterwards. You cannot shoot during a ledge charge either.
- The Assault jump-pack hop keeps pistol fire, and firing no longer ends it.
- In Extended and Warfront the view now keeps up with your aim after a roll, so the first shots land where you point, and a held plasma charge no longer snaps your arm when the roll ends.

### Shooting on the move (Extended and Warfront)
- The first press of the trigger fires at once, without waiting for the weapon to be raised. This also works out of a sprint and right after a pistol swing.
- In Warfront, pistols fire during the Tactical roll, hops, the jump-pack dash and its landing, as when standing, with your arms drawn aiming, and every weapon can fire during the bull rush. In Extended only the Assault jump-pack hop keeps pistol fire (see Cancelling actions and shooting).

### Bolters (Extended and Warfront)
- The loyalist bolter, bolt pistol, Stalker Bolter and heavy bolter have a yellow muzzle flash and a yellow light, replacing the blue Stalker light. The size follows the weapon: the bolt pistol is smaller, the Stalker and heavy bolter larger.
- In Extended the standard bolter has the effects of Bolter Targeter and Kraken Bolts built in: tighter sustained fire, shots that pierce through targets, and better damage against armour. The True Grit bolters do not get this. Equipping either perk strengthens the effect further.
- The Stalker Bolter and Daemon Eye Bolter have a second, closer zoom step.

### Weapons and hit feedback
- The Lascannon's two zoom levels can now be cycled while aiming, with the new "Zoom cycle" key, middle mouse by default (R3 on the pad).
- Hit sounds now follow what was struck. A hit on health no longer plays an armour clang, and the hit that breaks the armour plays both.
- In Classic Extended, armour hits make a crunch instead of a clang, and your own hits show a brief flash at the point of contact and a small tick when armour breaks.
- The Stalker Bolter's impact flash is much smaller, about one and a half times the bolter's.

### Warfront
- Ork hit reactions follow the original's animations: they flinch away from the side you hit, heavy hits stagger them, and the Nob has its own flinches.
- Blood effects were reworked so your own hits are no longer crowded out by your allies' blood. Your hits always get their share and the Ork nearest you is shown first.

### Camera and movement
- The camera and your marine now move smoothly in jump-pack flight and at high speed, without stalling or leaping. The camera pulls in more gently near walls.
- Stopping settles your feet into the idle pose more cleanly. They are not pinned while you still hold the stick, and quick direction changes no longer flicker.

### Options and HUD
- Options has two new tabs, HUD and CROSSHAIR, joining GRAPHICS, SOUND, CONTROLS and INTERFACE.
- CROSSHAIR: a live preview and your choice of style (Original, Dot, Cross, T-style, Red dot) with colour, opacity, size, thickness, gap and rotation, outline, centre dot, enemy tint and hit marker. Settings can be set per weapon type, copied and pasted as a share code.
- HUD: HUD scale and opacity, a Hide HUD key, a layout editor, damage vignette strength, kill feed length, team colours, saved profiles, and a switch and size for each HUD element.
- Hide HUD now hides every 2D overlay, including the flash, blur, blind and scope overlays. Blindness and the scope still work.
- In Seize Ground the capture point icons in the world are gone. Only the edge-pinned A to E markers remain, with the letter emblem and capture bar, centred above the score line.

### Bots
- Classic bots now use varied loadouts (19 in total), with Chaos names and several skill levels. Each bot also starts with a random first perk.
- In Annihilation, bots work in pairs: one covers from a spot while the other advances, and they fight on the move.

### Performance
- Smoother frame rates in busy fights: the HUD redraws only what changed, and effects and sound use less processing.
