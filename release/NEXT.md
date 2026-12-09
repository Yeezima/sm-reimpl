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
- Same network version as the last build: it plays on the current servers.
### New map
- Prison Yard: a new Classic Annihilation map, made with the Mapmaker. It comes with the build, and the public Classic server plays it for now.
### Smoother and quicker
- Options > Graphics has a new VSYNC MODE: LOW LATENCY (the default) cuts the delay vsync adds; STANDARD is the old vsync.
- Your own movement shows on screen a little sooner when you start to move.
- With LOW LATENCY, the menus stop at your monitor's refresh rate; matches keep your FPS cap.
- Warfront: the big enemy crowds and the battle HUD take less work and memory each frame.
### Capture points and pickups
- Capture point icons stay fully visible at any distance, through walls and cover; they no longer fade when far away.
- A point being taken or fought over pulses instead of showing a frame, with both icon styles, and its word no longer blinks.
- Ammo and equipment pickup icons are a third of their old size and show only within about 20 m.
- HUD editor: "Blink colour" is gone and "Blink speed" is now "Pulse speed". Your held colours now also tint the original-style point triangles and the corner row, and shared HUD codes carry the point icon settings.
### Menus
- The main menu's frame and title lettering are cleaned up and drawn sharp at every window size.
- The Armoury, Options and pause menu are redesigned: engraved icons on empty slots, one tidy column per Options tab with a gold focus ring, and four even rows in the pause menu.
- Controller: LOADOUT and the death screen open the Armoury on your slots with the active class picked; X sets the active class, Start deploys, and a strip shows the buttons.
- The fade to black after death no longer covers the class picker, the scoreboard or any menu.
### Also new
- Hit sounds in melee and shooting play far more reliably in busy fights.
- The Long Shot reward measures the distance from where you fired.
- The launcher's PLAY TEST MAP warns before it starts when the PC is low on memory, as the Mapmaker does.
