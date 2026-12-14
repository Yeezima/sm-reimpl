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
