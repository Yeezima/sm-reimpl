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
- Online play takes less work for the server and the game: snapshots, inputs and network traffic are handled faster, so a busy match should stay smoother. Same network version as the last build: it plays with it.
- Mapmaker: the play test uses much less memory. It starts with one bot a side (was three), the editor's views pause while the game has the focus, and a warning appears before a play test when the PC is low on memory.
- Dev tools (F6, on a server started with dev tools): kicking or removing several bots at once no longer freezes the match for a few seconds.
