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
- Classic bots never stand still: with nothing to do they strafe from side to side facing where enemies are likely to come from, capture-point holders strafe inside the point, cover stops are short side-steps instead of standing, idle patrols roam the whole map, and a strafing bot keeps facing one enemy instead of spinning between two. A braced heavy bolter now stays braced at least 5 seconds. In gunfights bots now move to a better firing spot at their weapon's best range, coming in at an angle instead of walking straight at you, and spread out instead of bunching up; while strafing in a fight they keep facing you instead of turning their whole body back and forth.
