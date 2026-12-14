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
- Your saved sound mix (the F7 sound panel) has been reset to the defaults once; a backup of your old settings is kept beside it, so set your levels again if you had changed them.
- Sounds are easier to place: you now hear from your character instead of from the camera behind it, sounds behind you are duller and a little quieter, sounds behind walls are muffled, and a hit on you is heard from the side your attacker is on. Melee hits, stomps and nearby gunshot hits are no longer cut off by sounds far away.
- In Classic matches every sound now plays: no hit, shot or footstep is skipped any more because too many copies of it were already playing; in a big fight the game can hold far more sounds at once.
