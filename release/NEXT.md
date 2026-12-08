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
- New network version: this build does not play with earlier ones, so everyone must update together.
### Seize Ground
- Capture points now show in the world: CAPTURE or DEFEND above the point's banner and a capture bar, lighter and smaller when far away. Points off the screen sit as pins at its edge, and the corner row shows every point. Options > Interface > Point icons switches between the new banners and the original triangles.
- The original's capture music stingers play when a point becomes yours or the enemy's.
### Annihilation and Seize Ground
- New reward lines: capturing a point (+200), neutralising one (+50), Savior (killing someone who was hurting a teammate), Reinforcement (a teammate spawned at your homer), Death From Above (a jump-pack landing kill) and Long Shot (a kill from 75 m or more).
- Assists now show as reward lines, and the winning side gets a Round Win line at the end of a match. The end-of-match count-up counts up your score, and the battle record fills in your team assists.
- Dropped ammo and grenades show the original's pickup icons above them.
- Fairer hit registration: a player can no longer stretch how far back their shots are checked by holding back their connection's replies, and broken network messages can no longer crash the server.
### Also new
- The loading screen shows the original's tips, with your own keys in them, and the main menu plays the original's menu music.
- Online play takes less work for the server and the game: snapshots, inputs and network traffic are handled faster, so a busy match should stay smoother.
- Mapmaker: the play test uses much less memory. It starts with one bot a side (was three), the editor's views pause while the game has the focus, and a warning appears before a play test when the PC is low on memory.
- Dev tools (F6, on a server started with dev tools): kicking or removing several bots at once no longer freezes the match for a few seconds.
- The DEV TOOLS OFF message fades out after a few seconds.
