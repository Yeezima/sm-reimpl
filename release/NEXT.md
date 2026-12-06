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
- Extended and Warfront game settings changed, so for those modes every player and the server need this build. Faithful Classic play is unchanged.

### Plasma venting (Extended and Warfront)
- You can vent a plasma weapon anywhere now: in the air, during a roll or hop, a jump-pack flight, a charge or a ledge charge. Moving no longer stops the vent.
- Switching weapons, throwing a grenade, any melee attack (including the ground pound, the jump-pack slash and the aerial tackle) and being hit still stop it.
- Venting no longer plays its own pose: your character keeps aiming or moving while the gun vents.
- Press vent while still holding the trigger and the vent starts as soon as you let go.
- Faithful Classic keeps the original rules.

### Classic bots
- The fireteam tactics from the last builds are gone: bots no longer pair up or bound from cover. They fight the way they did before, and strafe left and right while they shoot.
- Bots no longer get a random extra perk; they use only their class loadouts.
- Bot melee combos finish again instead of breaking off halfway.
- Each bot type has its own style: how far it likes to fight and when it charges. Heavy bolters brace and fire long bursts, but brace only when they have a target, and hammer bots hop into their swing. On maps with flank routes and in Seize Ground, some bots flank and heavies follow the attackers up. A bot that is outnumbered or shot from two sides falls back.
- In Seize Ground at most two of a team are on a point at once (your own presence counts), and the rest cover them or push ahead. They take different routes to a point instead of one line.
- With nobody to fight, bots keep moving: they patrol, hunt for the enemy and go to help teammates who are fighting. Near the middle of the map they stop behind cover for a few seconds and peek out, and they no longer stand still out in the open. In Seize Ground the bots holding a point may still stand on it.
- Bots low on ammo or out of grenades pick up dropped ammo and grenades when they are not fighting.
- At close range bots turn their aim more like a person: lower skill levels turn slower, and an Assault jumping over a bot makes it pause for a moment before it finds its target again.
- Known: in Seize Ground bots still snag on the map more often than before; tell us where you see it.

### Classic hits, blood and executions (Annihilation and Seize Ground)
- In Extended, your own hits look as they did before the recent hit-effect change: no flash at the point of contact and no tick when armour breaks. Armour hits still crunch instead of clang. Faithful hits also go back to their earlier look.
- Executions are off for now in Annihilation and Seize Ground: tapping Q after a melee kill does nothing there. Warfront keeps them.
- The blood streak on hits is off for now in Annihilation and Seize Ground; hits on a character with no armour show the original red blood spray instead. Warfront keeps the streak.

### Jump-pack pistol and strafing legs
- Extended and Warfront: fire the bolt pistol during a jump-pack hop and the pistol arm now stays raised on target for 2 seconds; each shot restarts the 2 seconds. Thunder hammer and daemon maul carriers keep the pistol in hand during that time.
- Legs no longer cross or bend the wrong way when you start or stop a strafe. This applies in every mode.
