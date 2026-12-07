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

- This build changes the network version: every player and the server need it.

### Developer tools (F6, on a match you host on this PC)
- Adding and removing bots: pick a number for each team (1 to 8) and press ADD or REMOVE, instead of adding them one by one. At most three bots load at once; the rest wait their turn, and the panel shows how many are still waiting.
- New kick buttons: KICK ALL BOTS, KICK ALL LOYALIST BOTS, KICK ALL CHAOS BOTS, and a list of the bots in the match with a KICK button for one bot. They work on every bot in the match, also bots started outside the panel. A kicked bot leaves and does not come back.
- When the match moves to another map (a map, mode or custom map you pick, the next map of a rotation, or SKIP), the same number of bots per team comes back on the new map.
- Bots added on a custom map loaded from the panel now play like the bots on the original maps (their roles, idle behaviour and skill levels), instead of the older bot behaviour.
