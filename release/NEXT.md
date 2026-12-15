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

- On the scoreboard, a bot's skill dots no longer touch the letters of its name: the name and its dots now sit together in the middle of the row.
- Bots in Annihilation and Seize Ground no longer run straight at an enemy they know about: they swing wide to a side angle or come round corners in an arc, while bots taking a point in Seize Ground still head for it.
- Grenades are easier to follow: every grenade's own looping sound now plays for its whole flight, every grenade glows in its side's colour (red for Space Marines, purple for Chaos, green for Ork stikkbombs), and you see and hear a grenade's explosion even when it killed you or you died just before. On a bad connection the explosions arrive reliably once the server runs this build too.
- The old orange ring marker for your own grenade is gone. Instead a smaller orange grenade icon shows for any grenade close enough to hurt you (any side) that you cannot see: at the screen edge in its direction when it is off screen or behind you, or where it lies when it is behind cover. A grenade you can see shows only its glow.
- When you shoot or melee another player, the blue bubble that flashed where the hit landed is gone. Instead his armour glows on the shoulders and back, and the glow turns red once his armour is broken; the yellow and red sparks are unchanged.
- Your saved sound mix (the F7 sound panel) has been reset to the defaults once; a backup of your old settings is kept beside it, so set your levels again if you had changed them.
- Sounds are easier to place: you now hear from your character instead of from the camera behind it, sounds behind you are duller and a little quieter, sounds behind walls are muffled, and a hit on you is heard from the side your attacker is on. Melee hits, stomps and nearby gunshot hits are no longer cut off by sounds far away.
- In Classic matches every sound now plays: no hit, shot or footstep is skipped any more because too many copies of it were already playing; in a big fight the game can hold far more sounds at once.
- Options > Graphics has a new FOV CAMERA SHIFT slider (how far the camera sits to the side at wide fields of view), and a new key flips the camera to your other shoulder (C or D-pad left by default; toggle or hold, set on the keybind screens).
- Shots now leave from your gun's barrel: the crosshair still decides who you hit, but a wall or ledge right in front of your barrel stops the shot; bots hold their fire when their barrel is blocked.
- Rain, fog, ash and embers now lie on the real ground instead of floating, rain outside a roof can be seen while you stand under cover, and thunderstorms have rolling thunder that differs each time.
- Sprinting now keeps building up: hold sprint and keep running forward for about two seconds to reach one and a half times the old top speed. Letting go of sprint, aiming, firing, melee, a grenade, a dodge, slowing down or a sharp turn drops you back to the normal sprint speed at once.
- On your own test server with the developer tools (F6), you can now open the panel while spectating: bots, match controls, map and mode and the other tools that do not need a character all work, while god mode, kill me and teleport stay for players.
- In Classic Extended and Warfront, the lascannon projects a thin green beam from the barrel and a bright dot where your shot would land. Walls hide the sight. In Classic Extended, enemies lose sight of your laser while your stealth field is active. You, your allies and spectators can still see it.
- In Classic Extended, combat stimulants now last 10 seconds, or 12 seconds with Master-Crafted Wargear. You can also equip smoke grenades, a stealth field or a one-use overshield in the Armoury. The equipment timer shows how much time you have left. Smoke spreads nine metres across and rolls through the light in Forward+.
- In Classic matches on Forward+, VISUAL STYLE defaults to ENHANCED, with atmospheric lighting and haze over distant scenery. In Options > Graphics, choose CLASSIC LOOK or turn individual effects off. Compatibility, safe mode and your own Faithful profile use CLASSIC LOOK. Changes apply at the next map load.
- LOW POLY is off by default and works on both renderers. Turn it on in Options > Graphics for simpler models, flat colours and fewer effects at the next map load. Switch it off to bring back your saved VISUAL STYLE.
- This build does not play with earlier ones: update before joining a server.
