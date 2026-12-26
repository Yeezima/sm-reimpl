# Releasing a playtest build

One command ships the next playtest build to https://github.com/Yeezima/sm-reimpl-releases (owner only). From PowerShell, in the **main checkout**:

```powershell
git switch main; git pull
.\ship.cmd -DryRun -Approval decisions/<file>.md   # the checks and every command it would run; builds and publishes nothing
.\ship.cmd -Approval decisions/<file>.md           # ship it
```

`-Approval` (audit-scripts-1211) names the owner's ship approval as the lease holder recorded it in coordination's `decisions\`. The ship refuses
without it; see "The owner gates" below.

`ship.cmd` is `tools\release\release.ps1 -Ship`. Every run ends with a table of each step's seconds and the total (also when a step fails), so a slow
step shows itself. Measured on the owner's PC (2026-10-29, warm build caches): `release.cmd -Smoke` about 3.5 minutes, of which the smoke test is
about 2 minutes (its bots and the front end run for fixed times) and the Godot export under half a minute; the ship's `dotnet test` and
`refine-register --check` about 1 minute more.

To ship a hotfix quickly, run the tests first while you write the What's new, then ship the same commit:

```powershell
.\test-and-mark.cmd     # dotnet test (main run, then the Timing tests alone) + refine-register --check; green on a clean tree = recorded for this commit
.\ship.cmd -Approval decisions/<file>.md   # skips the tests it finds recorded for this exact commit within 24 hours (and says so)
```

## Before shipping: release\NEXT.md

`release\NEXT.md` holds the **What's new** of the next build: one `- ` bullet per change a tester can notice, in plain words. Add the bullet in the same
pull request as the change. The text is public, so it is content only: no PR or issue numbers, repository paths or source file names, commit hashes or git talk
(ship refuses such lines; `smtool whats-new release\NEXT.md` shows the text or the problems). Indented continuation lines and `###` headings are fine. Ship puts the bullets at the top of the release description, then moves them to `release\history\<version>.md` and
empties `NEXT.md` in a commit that it pushes to `origin/main`.

The rest of the description (install steps, the file list, the controls table, known issues, the download's SHA-256) comes from one template,
`tools\release\package\RELEASE-NOTES.md`, so every release has it. Change the controls there and in `tools\release\package\README-FIRST.client.txt`
(the zip's `1 - READ ME FIRST.txt`) when a key changes.

## What it does, step by step

| Step | Checks | Stops when |
|---|---|---|
| 1. Preflight | on `main`; clean tree; `HEAD` = `origin/main` (after a fetch); `gh` installed and signed in; the version's tag (`tester-<date>-<short hash>`) not in the releases repo yet; `NEXT.md` has tester-facing bullets; the owner gates (below: the approval of exactly this commit, `-SkipTests` approved, the branch sweep); `dotnet test` (after taking `full-test.lock`, waiting at most 60 minutes for the PC line); `smtool refine-register --check` (both skipped when they passed on exactly this commit within 24 hours: see "Skipping a duplicate test run"). Prints the version, protocol and commit. | any check fails |
| 2. Build | the playtest folder (`0 - SM Reimpl Launcher.exe`, numbered launchers, `game\`, `server\`, `source\`, `notes\`) as the zip `SM-Reimpl-Playtest-<date>-<version>-Windows.zip` and as parts (`parts\sm-reimpl-part-<part>-<fingerprint>.zip` and the manifest `SM-Reimpl-Playtest-<date>-<version>-Windows.parts.json`, see "Parts"), the win64 server zip and the source zip, from a clean `git archive` of `HEAD`; the linux-x64 server package only with `-Linux` (or `-ServerAssets`) | a build or export error |
| 3. Content guard | `smtool scan-package` over every package, every part zip and the manifest (the source zip inside the playtest zip and the source part too; the client part must hold the verified Godot pack): no game files, private files, user paths, secrets, personal e-mail addresses or unexpected file types. The install's and the private cache's file fingerprints are kept between runs in `%LOCALAPPDATA%\sm-reimpl\cache\guard\` (below) | any finding: every package is deleted |
| 4. Smoke test | unpacks the launcher part alone (as a new tester gets it) and lets it install the build from the parts (`--install-parts`: a local folder instead of GitHub, every check of a real update), then, in the version folder it assembled, `0 - SM Reimpl Launcher.exe --selftest` verifies it, `"3 - Host a match on this PC.cmd"` starts `server\` on 127.0.0.1 (ports 27141-27199), a headless bot from `game\` joins it, `2 - Play.cmd`'s HOST A MATCH finds `server\` | the server does not start, the bot does not join, a load error |
| 5. Publish | compares the parts with the `parts` release (`smtool release-parts plan`), re-scans everything that goes up and the description, creates the `parts` release the first time, `gh release upload parts` with only the part zips it lacks, then `gh release create` with the manifest (the full zip only on the bridge release or with `-FullZip`; the Linux server tar only with `-Linux`) | the guard refuses, the tag appeared meanwhile, `gh` fails |
| 5b. Hide earlier builds | after publishing (not with `-Draft`, not with `-KeepPrevious`): every other published release becomes a draft again, so testers only see this build; never the `parts` release, and never the newest release with a full zip while the new one has none (the bridge, see "Parts"); nothing is deleted | never stops the ship: a failed hide is a warning |
| 6. Archive | only if the checkout is still `main` at the shipped commit, clean, with `NEXT.md` unchanged since step 1: `NEXT.md` to `release\history\<version>.md` in one commit on top of the shipped commit, pushed as exactly that commit (`git push origin <archive>:main`) only while `origin/main` is still the shipped commit | anything unexpected skips the commit or the push with the steps to finish by hand (the release is out either way) |

## Options

| Option | Effect |
|---|---|
| `-DryRun` | Preflight checks only report ("WOULD REFUSE"), nothing is built, published, committed or stopped; prints the description preview path and every `gh`/`git` command. Exits 1 when a check would refuse. |
| `-Draft` | Creates a draft: check it on GitHub, then press Publish there. `NEXT.md` is kept and no other release is edited; after publishing, run `.\ship.cmd -ArchiveOnly` (add `-Supersede` if wanted) on the same commit. |
| `-ArchiveOnly` | No build: for this version's release, once published, archive `NEXT.md` (and with `-Supersede` point the previous release at it), and hide the earlier builds unless `-KeepPrevious` (decided from GitHub's published releases only; when that list can't be read or lacks this version, nothing is hidden and it warns). |
| (default) | Once the new build is published, every other published release is turned back into a draft, so testers only see the current build. Nothing is deleted: publish an old one again on GitHub if needed. `-KeepPrevious` leaves them visible. |
| `-Supersede` | Only useful with `-KeepPrevious` (otherwise the previous release is hidden right after). Puts "A newer playtest build is out" with the new link at the top of the previous published release's description. Older releases are never deleted. |
| `-NotPrerelease` | Publishes a normal release marked **Latest**. GitHub's `releases/latest` link only ever points at a published release that is *not* a pre-release, so without this switch that link does not move (the default stays a pre-release, the owner's earlier decision). |
| `-Approval <file>` | Required with `ship.cmd` (audit-scripts-1211): the owner's ship approval, a decision file of coordination (`decisions/<file>.md`, or its name). See "The owner gates". |
| `-SkipTests` | Skips `dotnet test` and `refine-register --check` (the guard and the smoke test still run). A ship bypass: the `-Approval` decision must say `-SkipTests`, else the ship refuses. Without it they are skipped anyway when a green run of both on exactly this commit is recorded from the last 24 hours (below). |
| `-Linux` | Also builds the linux-x64 server package (`sm-reimpl-server-linux-x64-<version>.tar.gz`); with `ship.cmd` it is attached to the release too. Off by default, a ship included (owner, 2026-11-08: the VM builds the server from the shipped commit, see "Updating the Vultr server"). `-ServerAssets` (with `-Publish`) turns it on by itself. |
| `-FullZip` / `-NoFullZip` | With `ship.cmd`: upload the full playtest zip as well, or never. Without either the ship decides: the zip goes up only while no published release has a parts manifest (the bridge release, see "Parts"). |
| `-LinuxBots` | Also builds `sm-reimpl-bots-linux-x64-<version>.tar.gz`: the Godot client exported for headless bots on a Linux server (preset "Linux/X11" in `client/export_presets.cfg`; a build of an older commit without it gets the preset added to the clean copy) and the `smbots` script (docs/dedicated-server.md, "Bots on a Linux server"). The first use downloads the Linux export templates too. Private: not in `-Publish`, `-ServerAssets` or `-Ship`, and checked by the same content guard (the `.x86_64` client and its embedded pack included). The bots must be of the server's own commit: `release.cmd -Commit <sha> -Linux -LinuxBots -SkipClient`. |
| `-MapsDir <folder>` | Bundles Mapmaker maps: every `*.smmap` in the folder (not its subfolders) goes into the playtest build as `game\maps\<file>` and `server\maps\<file>`, the `maps` folder beside each program. A client looks a custom map up by its name in `game\maps\` (the folder beside its executable, and its working folder, which every launcher sets to `game\`), so a client that joins a server playing the map finds it without copying anything. The server does not look a map up by name: it is given the file, so the bundled copy is played only by starting `SmServer.exe --custom-map maps\<file>` from `server\` by hand. The Host scripts and HOST A MATCH do not offer a custom map yet (`Host.cmd` always passes `--map`, which `--custom-map` replaces). The files are copied byte for byte and are never committed (the owner's maps stay out of the public repository); the parts carry their bytes once (in the `client` part, as for every file with identical bytes) and the manifest lists both paths, so the launcher installs and checks both copies like every other file. Refused before anything is built (`tools/release/bundled-maps.ps1`): a folder without `.smmap` files, an empty file or one over 8 MB (the game would not load it), a file name with `..` (the guard would refuse it after the build), a file that is not one JSON object with `"format": "smmap"` and a `name` field near its start, two files whose maps share a wire name (`cm_...`: a client could pick the other copy), `-SkipClient`, `-SkipBuild` (nothing would be bundled). The content guard allows the `.smmap` type only in `game/maps/` and `server/maps/` (anywhere else it is still an unexpected type) and applies every content rule to them (user paths, secrets, game-data magic, install identity); the smoke test checks both copies after the parts install. **Map pictures** (stormbreak-1221, review-1 S2): the pictures each map lists in its `images` (its materials' pictures and its sky picture) are bundled too, from the `images` folder beside the map, as `game\maps\images\<sha256>.<png|jpg>` and `server\maps\images\<...>` (the client reads a map's pictures from the `images` folder beside the map; without them it draws the plain daylight look and the default surfaces). Only the listed pictures, each once however many maps list it. Refused before the build (`Get-BundledMapImages`): a listed sky picture (`sky.image`) missing beside its map, a listed picture that is empty, over 32 MB, not a PNG or JPEG as its entry says, or whose SHA-256 is not its name, and an entry that is not an image id. A listed **material** picture missing beside its map is only a warning (owner, stormbreak-1221 ship; review-2 F1): the pre-check and the ship print `WARNING -MapsDir:` with the map and the picture id, that picture is not bundled, and in game that surface uses the default look. The ship dry run counts the pictures it would bundle. The content guard allows `.png` and `.jpg` there only in `game/maps/images/` and `server/maps/images/` and applies every content rule; the smoke test checks both copies by SHA-256. Works with `release.cmd` and `ship.cmd` alike (`.\ship.cmd -MapsDir <folder>`); without it nothing is bundled. |
| `-CloudBuild` | `release.cmd` only, for a machine without the game install (a GitHub-hosted runner): see "Building in the cloud". Refuses `-Publish`, `-Ship`, `-ServerAssets`, `-Playtest` and `-GameDir`. |
| `-NoPush` | Commits the archived `NEXT.md` but does not push. |
| `-AllowEmptyNotes` | Ships with no What's new section. |
| `-Playtest` | The preflight first checks that UDP 27025 is free or held by the earlier playtest server. After publishing, restarts the local playtest server on the shipped build: the zip's `server\` copied to `%LOCALAPPDATA%\sm-reimpl\tmp-build\playtest-srv-<version>`, `--bind 127.0.0.1 --port 27025 --honor-side-requests --bot-damage-scale 0.34`, and 7 headless bots from this checkout's client (`--headless --bot --no-sound`; marines tactical, devastator, assault; Chaos tactical, havoc, raptor, tactical). Their PIDs go to `tmp-build\playtest-27025-bots\pids.txt` (the server's to `server.txt`). It stops only the bots recorded there (a Godot `--bot` process joining 127.0.0.1:27025, started at the recorded time) and SmServer copies from `tmp-build\playtest-srv-*` on port 27025; if anything else holds 27025 it refuses. The new server must print its ready line and its 127.0.0.1-only line, else it is stopped and the run fails. Also works without shipping: `release.cmd -SkipBuild -Playtest` on a built version. |

**Updating the Vultr server:** the VM builds the server itself from the shipped commit (owner, 2026-11-08: no server upload from the owner's PC; the PC-to-VM route fell to about 13 KB/s on 2026-11-02 while the VM reads GitHub at about 109 MB/s). Once on the VM: git and the .NET 10 SDK (`curl -fsSLO https://dot.net/v1/dotnet-install.sh && bash dotnet-install.sh --channel 10.0 --install-dir /usr/share/dotnet && ln -sf /usr/share/dotnet/dotnet /usr/local/bin/dotnet`) and the build script (`curl -fsSLo /root/vm-build-server.sh https://raw.githubusercontent.com/Yeezima/sm-reimpl/main/tools/release/vm-build-server.sh`). Per release, as root, while no one is playing:

```sh
sh /root/vm-build-server.sh <tag>      # e.g. tester-2026-11-08-cd13588: clones or fetches Yeezima/sm-reimpl and builds that commit
bash /root/setup-smserver.sh /root/sm-reimpl-server-linux-x64-<version>.tar.gz annihilation
```

The Warfront service `sm-warfront` (UDP 27016, `tools/release/setup-warfront-service.sh`, docs/dedicated-server.md "The Warfront server") is pinned to one versioned server folder, so the Classic update above does not move it. After the Classic update, and only while nobody is in the campaign: `sh /root/setup-warfront-service.sh /opt/smserver/sm-reimpl-server-linux-x64-<version>` (no argument: the folder `current` now points to). It rewrites the unit and restarts the service; the run survives in `/var/lib/sm-warfront` and continues from its last save (SIGTERM saves). A protocol change needs the clients on the same build as for Classic. Check `journalctl -u sm-warfront -n 50`. Rollback: `sh /root/setup-warfront-service.sh --rollback` (back to the old `sm-musou`).

`tools/release/vm-build-server.sh` builds from a clean `git archive` of the commit (the tag's last part) with the release's publish settings and packs the layout `release.cmd -Linux` builds (`server.sh`, `SmServer` and the runtime, `LICENSE`, `THIRD_PARTY_NOTICES.md`, `VERSION.txt`, the 0755 modes), so `setup-smserver.sh` takes it unchanged; the source clone stays in `/root/sm-reimpl-src` (`SM_SRC`). The commit must be on GitHub (a ship checks that `HEAD` is `origin/main`). The bots on the VM (`smbots`) still need a bots package of the same commit (`release.cmd -Commit <sha> -Linux -LinuxBots -SkipClient`, docs/dedicated-server.md). A ship with `-Linux` still attaches the tar, and the older route (curl the tar from the release, then `setup-smserver.sh`) works for such a release.

Lower-level commands stay available: `release.cmd` (build only), `release.cmd -Smoke`, `release.cmd -Linux`, `release.cmd -SkipBuild -Publish [-NoDraft] [-ServerAssets]`
(`-ServerAssets` needs a build made with `-Linux` or `-ServerAssets`), `release.cmd -Commit <rev>` (re-package an older build). README, "Building a tester release".

## Parts (what a ship uploads)

Owner, 2026-11-08: upload as little as possible per release. A ship used to upload about 255 MB (the 218 MB playtest zip and the 37 MB Linux server
tar). Now the build is also cut into parts, each a zip named by a fingerprint of its content, and a part goes up only when the releases repository
does not have it yet.

- **The parts** (`PartRules` in `src/SmLauncher.Core/Parts.cs`, by path): `engine` (`game\sm-reimpl.exe`, the console wrapper, `GodotSharp.dll`),
  `dotnet` (the .NET runtime files of `game\data_*\` and `server\`, which hold the same bytes: carried once), `client` (the game's own assemblies,
  `SmClient.deps.json`, `game\sm-reimpl.pck`), `media` (`game\assets\`), `ashfall` (`game\ashfall-kit\`), `mapmaker` (`mapmaker\`, see "The Mapmaker" below), `server` (SmServer and the libraries it
  shares with the client), `launcher` (`0 - SM Reimpl Launcher.exe`), `source` (the source offer) and `meta` (the numbered scripts, the read-me,
  `game\Launcher.ps1`, `notes\`). Files with the same bytes are carried once, by the part of the first of them in path order.
- **Fingerprints:** a part's content id is the SHA-256 of its `<sha256> <path>` lines (sorted); its zip is `sm-reimpl-part-<part>-<first 16 hex digits>.zip`
  with fixed entry times, so the same files give the same name (and, with the same .NET, the same bytes) in every build.
- **The manifest** `SM-Reimpl-Playtest-<date>-<version>-Windows.parts.json` (format `sm-reimpl-parts/1`, about 110 KB): the tag, version, commit, the parts
  release's tag (`parts`), every part (name, zip name, content id, the zip's SHA-256 and size, entries, unpacked bytes) and every file (path, SHA-256,
  size, part). `smtool release-parts build` writes it and the zips; the launcher reads it with the same code.
- **Where they live:** the release `parts` of the releases repository holds every part zip ever uploaded. It is published (a draft's assets need a token)
  and a pre-release, titled "Download parts (used by the launcher)"; the launcher never offers it (it has no zip and no manifest); a ship creates it the
  first time, never hides it and never deletes or overwrites an asset in it (older manifests name the zips by their SHA-256). Each build's own release
  carries only its manifest.
- **The plan:** `smtool release-parts plan <manifest> --remote <the parts release's JSON> --write <copy>` prints `UPLOAD` / `REUSE` lines; a reused part
  takes the SHA-256 and size of the zip on GitHub (the asset's digest; an asset without one is downloaded and hashed first) in the copy of the manifest
  that goes up (`<version>\_publish\`). `ship.cmd -DryRun` prints the plan and the upload total when this version's parts were built before
  (`release.cmd`); without a build it says so.
- **Kept stable on purpose:** the Windows export keeps its pack beside the exe (`binary_format/embed_pck=false` in `client/export_presets.cfg`; the pack is
  under 1 MB), so the 110 MB engine stays the same file until Godot changes. The guard accepts that exe only as a well-formed PE with no GDPC trailer and
  no section named like a pack, and checks `sm-reimpl.pck` as a pack, as before (`.pck` is allowed in binary packages; any other `.pck` is still a
  forbidden game extension). The launcher's file version and informational version come from the last commit that changed `src/SmLauncher`,
  `src/SmLauncher.Core`, the build props, `global.json` or the icon, and its publish is reproducible (two publishes from different folders gave the same
  bytes), so an unchanged launcher is not uploaded again.
- **The bridge release:** launchers from before this change take only a full playtest zip. While no published release has a parts manifest the ship
  uploads the full zip as well (once), and later ships never hide the newest release with a full zip, so an old launcher still finds it, installs it
  and with it offers the new launcher (the self-update). `-FullZip` forces the zip, `-NoFullZip` leaves it out.
  With `-ArchiveOnly` (a release published by hand from a `-Draft`) the decision uses only the real assets of the published releases on GitHub, never local
  files, so the bridge stays public on any PC; when GitHub cannot be read or the tag is not published, nothing is hidden and a warning says what to check.
- **New testers** download the launcher part (linked from the release description), unpack it and run `0 - SM Reimpl Launcher.exe`, which installs the
  build. The release page has no full zip any more (except on the bridge release or with `-FullZip`); `release.cmd` still builds it locally.
- **Sizes** (MiB, measured on two local builds of 2026-11-08, 0fdd9371 and 2586f6d2, whose launcher, engine, runtime, media and kit did not
  change: those five zips came out byte-identical): meta 0.6, launcher 42.1, engine 39.3, dotnet 34.6, client 4.9, media 2.1, ashfall 54.3,
  server 2.0, source 7.2; 187 together (the zip: 218, as it carries the runtime twice); the manifest 0.1. A **code-only build** changes meta, client,
  server and source: **about 15 MiB to upload** (14.7). One that also changes the launcher: about 57. The **worst case** (a new .NET SDK, Godot,
  launcher and Ashfall kit at once) is every part, **187**; the bridge release (once) adds the full zip, 218. Before: 255 per ship (the zip and the
  Linux server tar).
- **When an upload fails half-way:** the build is not released; parts that went up are reused by the next `ship.cmd`. A part GitHub kept half-uploaded
  blocks its name: delete it with `gh release delete-asset parts <zip> --repo Yeezima/sm-reimpl-releases` and ship again.

## The Mapmaker (owner, 2026-11-17: every ship carries the newest Mapmaker)

The playtest build holds the Mapmaker (docs/mapmaker.md) and the launcher has a **MAPMAKER** button next to PLAY that opens it in a Godot editor window.

- **What ships:** the folder `mapmaker\` (its own part, `mapmaker`, about 5 MB zipped, rebuilt from the commit by `release.ps1` so it changes with every ship that
  touches the plugin or the core it uses): `project.godot`, `Mapmaker.csproj`, `Maps\Empty.tscn`, `addons\sm_mapmaker\` (the plugin's sources, `.uid` and `plugin.cfg`)
  and `bin\` (the compiled `Mapmaker.dll` with `SmMapmaker`, `SmContent`, `SmFormats`, `SmSim` and their `.deps.json`/`.runtimeconfig.json`; built with
  `dotnet build mapmaker -c Debug` in the clean copy because the editor loads the project's Debug assembly and a tester has no .NET SDK). No game data and nothing
  converted from it: the plugin streams SM1 content from the player's own install in memory, found as the game finds it (Steam, the saved settings), and the scene
  holds ids and transforms only. The guard's binary profile allows the project's text types (`.cs .uid .tscn .cfg .godot .csproj`) for this folder.
- **The Godot editor is not in the build: the launcher downloads it on first use (option B), and why.** Parts upload once and are reused, so bundling the
  117 MB editor as a part would also cost nothing per later ship; but every tester would carry about 257 MB unpacked per kept version (two are kept) whether or
  not they ever press MAPMAKER, `Check files` would hash it each time, and the first ship would upload 111 MB for a feature most testers may not use. A download
  on first use costs only the testers who press the button, is kept once in `<install folder>\tools\godot-4.7.2\` for every later build, and needs no
  upload. The launcher pins the official zip (`MapmakerTools` in `src/SmLauncher.Core/Mapmaker.cs`: the godotengine/godot release URL for 4.7.2-stable, exact size
  116,582,061 bytes, SHA-512) and also fetches the release's `SHA512-SUMS.txt` first: the two must agree or nothing is downloaded; the file is hashed after the
  download and deleted if it differs. Resumable and retried like a build download (`Downloader`), unpacked with the same safe zip code (`SafeZip`) into a `.staging`
  folder that is renamed only when the expected files are there. Hosts allowed: github.com (and its asset hosts) and `builds.dotnet.microsoft.com`
  (`NetPolicy.Tools`; the update check keeps the GitHub-only policy). The editor is **not** redistributed by us: Godot is MIT, named in `THIRD_PARTY_NOTICES.md`
  (the licence text and its third-party list are already in `notes\licenses\godot\`).
- **.NET:** the Godot .NET editor needs a .NET 10 runtime. If `DOTNET_ROOT` or Program Files has one (`shared\Microsoft.NETCore.App\10.*`) it is used; otherwise the
  launcher also downloads Microsoft's runtime zip (`dotnet-runtime-10.0.15-win-x64.zip`, about 35 MB, SHA-512 pinned from Microsoft's `releases.json`) into
  `tools\dotnet-10.0.15\` and starts the editor with `DOTNET_ROOT` pointing at it (Godot honours it first; checked with an empty and with a private runtime).
- **The button** (`MainForm.OpenMapmakerAsync`): asks first when a download is needed (size, hosts, checked), then shows the usual progress bar with Cancel;
  copies the build's project into `<install folder>\mapmaker-project\` (`MapmakerSetup.SyncProject`: only changed files, the assemblies into
  `.godot\mono\temp\bin\Debug`, old addon files removed, the editor's import cache kept; the build's own folder is never written), does the **first-time import
  with no window** (`--headless --editor --quit-after 600`, the console build; a progress note "first start, about a minute, once", so the window never looks frozen),
  then opens the editor **in a visible window** (`--editor --path <project>`; with Old GPU / safe mode ticked also the Compatibility renderer) and says "The Mapmaker is open.";
  an editor that dies within 20 s with an error code says so and points at safe mode. The SM1 install is found by the plugin itself (`GameInstall`: the same order as
  the game: `SM_GAME_DIR`, saved settings, Steam), so there is no extra setting.
- **Sync failure modes and Check files (pass 3, 2026-11-19; a tester's update stuck with no log).** What could hang or loop, and what happens now: (1) a project file held by a running editor (`Mapmaker.dll` while the Godot window is open) made `File.Copy` throw halfway, leaving a half-updated project and the old `.sm-build`, so every press failed the same way with only a generic message: files are now copied through `<name>.sm-new` and moved, retried four times, every locked file is logged (`mapmaker: could not update ...`), the marker is written last through a temporary file and never after a failure, and the message says to close the Mapmaker window (`MapmakerSyncException`); (2) the first-time import that exits non-zero or runs the full 3 minutes was retried, with the wait, on every press: it is tried twice per build (`.sm-import-attempts`), the reason is logged, then the editor imports the rest itself; (3) the SHA512-SUMS request had no timeout (the client's is infinite), showing "Checking the published checksum" for ever: 60 s, then a plain error; (4) a tool folder in use made the unpack's delete/move throw a bare IOException: it now says the Mapmaker window must be closed and logs the path. Every press logs its plan (`mapmaker: button pressed ... need sync/import/editor`). **Check files** (link, `--verify`) also verifies the Mapmaker when it has been used on this PC (`MapmakerSetup.Verify`): the project copy and the editor assemblies against the shipped `versions\<tag>\mapmaker` (size, SHA-256), `.sm-build`, the Godot and runtime folders under `tools\` (marker, required files, leftover `.staging`); the repair (`MapmakerSetup.Repair`, plus `EnsureToolsAsync` for tools) copies and downloads again and never touches the tester's own files; the shipped `mapmaker\` of the build itself is already part of the manifest check. The link label is unchanged.
- **Never downloaded twice (owner, 2026-11-17):** a downloaded folder carries `.sm-verified` holding the pinned SHA-512 and is written only after the hash check and the unpack
  succeeded; `MapmakerSetup.Installed` needs the files and a marker equal to the pin, so a second press makes no request. Only a release that ships a new pin (another
  folder name or hash in `MapmakerTools`) downloads again. The project copy follows the build through the release parts only. `.sm-build` lists the files a sync copied: only
  those are deleted by a later sync or by removal, so a tester's own saved scenes in `mapmaker-project\Maps\` are never lost. The first-time import is the one-shot
  `--headless --import --path` with a 3-minute limit; `.sm-imported` is written only after exit code 0 (and cleared when a sync changed files), so an early quit is retried.
  **Uninstall:** the launcher has no uninstall yet; `--root <dir> --remove-mapmaker` (`MapmakerSetup.Remove`) deletes `tools\` and the launcher-made files of
  `mapmaker-project\` (tester files stay; maps in the library folder are outside the install), ready for the uninstall to call.
- **Play test in the install** (owner, 2026-11-18: "ensure the latest mapmaker playtest button works"): `mapmaker\playtest.ps1` ships with the project (the launcher copies it to
  `mapmaker-project\`; `MapmakerSetup.Needed` lists it) and the editor starts with `SM_MAPMAKER_VERSION_DIR` = the active build's folder (`EditorCommand(versionDir:)`; the script
  falls back to `current.json` beside `mapmaker-project\`). The plugin (`MapmakerPlugin.Flow.cs`) uses the checkout's `tools/mapmaker-playtest.ps1` when there is one, else this
  script in a hidden PowerShell: it starts `server\SmServer.exe --bind 127.0.0.1 --custom-map <file> --dev-tools`, the bots (`game\sm-reimpl.console.exe --headless ... --bot`) and the
  game window (`game\sm-reimpl.exe --connect 127.0.0.1:<port>`), and stops them by recorded pid and start time (`-Stop`, or when the game closes). `--mapmaker-check` checks the
  script, the server and the game are all there; the release smoke (step 1d) runs the script with `-Headless` (the player's client a hidden bot) on a starter map and needs the server log
  to show the custom map. Tests: `tests/SmLauncher.Tests/MapmakerPlaytestTests.cs` (`-Locate`).
- **PLAY TEST MAP: play test without the Mapmaker open** (owner, 2026-11-28: the editor open beside the game, its server and its bots ran PCs out of memory; a
  launcher button, this PC only). The launcher's third button (`MainForm.PlayTestMap`, `SmLauncher.Core.MapPlaytest`, `PlaytestDialog`) sits beside MAPMAKER, on under the
  same conditions and only when the active build has `mapmaker\playtest.ps1`, `server\SmServer.exe`, `game\sm-reimpl.exe` and `game\sm-reimpl.console.exe` (the tooltip
  says why it is off). It asks for a saved `.smmap` (Browse... opens `<data>\mapmaker\maps`), the mode, bots per side (0 to 6, default 1 since 2026-12-08: each bot is a background copy of the game, docs/mapmaker.md "Play test memory") and the side, remembers them
  in `launcher-settings.json`, and runs **the build's own copy** of the script hidden: `powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File
  <version>\mapmaker\playtest.ps1 -Map <file> -Mode <m> -Bots <n> -Side <s> -VersionDir <version> [-SafeMode] -RunTag <tag>` (an argument list, so an install folder
  with spaces is passed whole). **Safe mode:** with "Old GPU / safe mode" ticked, `-SafeMode` gives the game window PLAY's options (`SafeModePolicy`: the Compatibility
  renderer before `--`, `--safe-mode` after it; the bots stay headless), and a game that closes with an error within 8 s (`EarlyExitWindow`) ends the play test with the
  safe-mode hint. The status line shows the script's `status.txt` only when it changes (`MapPlaytestWatch`, so other launcher messages stay) and ends on the failure
  reason, "Play test over" or "Play test stopped". A play test still running (this launcher's, or any process in `run.json` alive with its recorded start time, which
  covers the Mapmaker's own button too) is never doubled: the button offers **Stop**: the script's `-Stop` (awaited) leaves `stop.flag`, which a run still starting
  checks between its steps (it ends as "stopped", not "the server did not start"), and ends the recorded processes; this launcher's own PowerShell still running
  10 s later is ended by its handle with what it started. The script stops only its own processes on its way out (not whatever `run.json` names by then), and its
  `-RunTag` in `run.json` lets the launcher `-Stop -RunTag` leftovers of its own run after a PowerShell that died early (the script skips a run recorded under another
  tag; a plain `-Stop` stops whatever is recorded), keeping the run's outcome line with "(leftover server and bots were stopped)" appended. A run that another play
  test replaced (`run.json` gone or naming another run) ends at its next step check, or as soon as its game wait notices, as "replaced" (exit code 3; the launcher
  says so), never writes `run.json` or `status.txt` again and never shows the safe-mode hint for its killed game. Added content like the rest of the Mapmaker: a build
  without `mapmaker\` has the button off. **The Mapmaker's own Play test** runs the same script without `-SafeMode` or `-RunTag`, so it gets the same script changes:
  its Stop (`-Stop`) also leaves `stop.flag` (a run still starting ends as "stopped", and the plugin shows "Play test stopped"), its game window that closes with an
  error within 8 s ends the play test with the safe-mode hint, and starting it still replaces a running play test.
- **Guard scope:** the project's text types (`.cs .uid .tscn .cfg .godot .csproj`) are allowed only for entries under `mapmaker/` (`PackageScanner.ScopedExtensions`), not globally.
- **Pins cross-checked (2026-11-17):** the .NET 10.0.15 runtime SHA-512 equals the `dotnet-runtime-win-x64.zip` entry of Microsoft's `https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json`, and the zip's Content-Length is 36,980,907.
- **Smoke test** (release.ps1 step 1d, never a visible window and never a download): `0 - SM Reimpl Launcher.exe --root <install> --mapmaker-check` must print
  `mapmaker check: ok` (the shipped project is complete; the editor, first-import and safe-mode command lines are well formed and the editor lives under the install
  folder), then the shipped `mapmaker\` is laid out as the button lays it out and the repo's cached Godot opens it with `--headless --editor` on the hidden
  rules (Start-QuietProcess): the plugin's log line `Mapmaker: plugin entering the tree` must appear (the assembly and its dependencies loaded). The launcher's rule
  check also covers the tools policy and the pins. Tests: `tests/SmLauncher.Tests/MapmakerTests.cs` (command lines, sync, plan, the pinned download against a fake
  host: wrong hash, mismatching published checksum, missing files, unsafe zip paths).

## Building in the cloud

`.github/workflows/windows-playtest.yml` builds the Windows playtest on a GitHub-hosted Windows runner, for when no PC with the game install is at hand. It runs
`release.cmd -CloudBuild -Smoke -SkipServer -MapsDir <folder>` and keeps the playtest zip as a workflow artifact for three days. It **publishes nothing**: it has no
secrets, read-only permissions, and `release.ps1` refuses to publish a `-CloudBuild`.

- **Start it:** Actions > "Windows playtest build" > Run workflow, on any branch (GitHub shows the button once the file is on `main`). A pull request that changes the
  workflow, `tools/release/` or `release.cmd` runs it by itself; other pull requests do not.
- **Get the build:** open the finished run, download `playtest-<commit>-not-a-release`, unpack it, then unpack the playtest zip inside. Anyone signed in to GitHub can
  download an artifact of a public repository.
- **The owner's extras** (the Ashfall kit, the bundled Mapmaker maps) are not in the repository. `tools/release/fetch-shipped-extras.ps1` takes them from the newest
  published build's parts, every file checked against its manifest. A new kit file or map that no published build has yet is therefore not available in the cloud:
  a missing kit file stops the build, a new map is simply not in it.

| Check | On a PC (`release.cmd -Smoke`, `ship.cmd`) | In the cloud (`-CloudBuild`) |
|---|---|---|
| Content guard: file types, game-file signatures, user paths, tokens, e-mail addresses, the Godot pack | yes | yes |
| Content guard: compared with the install's files and the local secrets | yes, or it refuses | **no** |
| Smoke: the launcher installs the build from its parts, checks it, draws its window; the Mapmaker project imports and loads | yes | yes |
| Smoke: server start, bot join, HOST A MATCH, Warfront, the Mapmaker play test | yes | **no** (the server loads its maps from the install) |

The test suite has its own workflow, `.github/workflows/full-tests.yml`: every test project on a Windows runner, without the tests that need the install (they skip themselves)
and the wall-clock speed tests. It writes no test marker, so a ship still runs its own tests.

`notes\VERSION.txt` of such a build says `checks: cloud build, not a release`. Its first real match is the person who plays it.

## Step timings

Every `release.cmd` and `ship.cmd` run ends with "Timings (done), seconds:", one line per step that ran and the total: preflight, tests, clean copy
(smtool and the `git archive` copy), server builds, launcher publish, client export (the game's build, Godot import and export), zips (the source zip,
assembling and zipping the playtest folder), content guard (with the sums and the description), smoke test, publish (the re-scan, `gh`, hiding the
earlier builds), archive, playtest. A failed run prints "Timings (failed)" with the steps so far before the error. The guard also prints its own seconds
and how many of the install's and the cache's files it had to hash.

## The owner gates (audit-scripts-1211)

A ship publishes only what the owner approved, in code rather than only in the lead protocol (`tools\release\ship-gates.ps1`, tested by
`SmLauncher.Tests` `ShipGatesTests`). In the preflight, before the tests:

- **Approval.** `-Approval decisions/<file>.md` names a decision file of the coordination checkout `%USERPROFILE%\Documents\GitHub\coordination`
  (the one verify_approval.py reads). A real ship refuses while `SM_COORD_REPO`, `SM_VERIFY_APPROVAL` or `SM_COORD_REPO_TEST` is set; only `-DryRun`
  honours the first two (and `coordination` beside the main checkout). The ship log prints the paths it checked. Its committed text must name the shipped commit: 8 or more hex
  characters of it, or of a commit with exactly its tree (a candidate merged into main unchanged, for example by a merge commit). Then the lead's
  `verify_approval.py` (`%LOCALAPPDATA%\sm-reimpl\lead\verify_approval.py`) must pass it: committed, signed by the lead
  key. An approval is the owner's typed words or his card answer in the lead chat, recorded in that signed `decisions/` file, which verify_approval.py
  checks against the lead session's log (owner decision 2026-12-11, internal project review).
- **-SkipTests** is a bypass of the tests: the same decision must say `-SkipTests`.
- **Branch sweep.** The ship runs from a single-branch clone, which holds main only, so the gate first fetches every branch of origin
  (`git fetch --prune origin +refs/heads/*:refs/remotes/origin/*`, exit code checked) and refuses when `refs/remotes/origin` then differs from
  `git ls-remote --heads origin` (a missing, extra or moved branch). Then `python -I <coordination>\operations\branch_sweep.py --repo <this checkout>
  --days 14 --json` must exit 0 with readable rows, and every branch it lists (work not in main) must be named in the decision, as the lead protocol
  asks of the ship question ("named in the ship question"). A remote branch `origin/x` counts as named by `x`. A sweep without `--json` (the
  local-branches-only one) is refused, and so is output that is not its JSON: an unreadable sweep never reads as "no branches". Branches that were
  never pushed are invisible to a clone; the lead's own sweep from the main checkout (protocol section 7.2) still runs. The fetch and `ls-remote` have
  time limits (600 s, 300 s) and the sweep 900 s; the log prints the swept `origin` and the sweep's seconds. `ship.cmd -DryRun` runs this fetch too
  (it updates `refs/remotes/origin` of the checkout it runs from; nothing else is written).
- **Publish -NoDraft.** `release.cmd -Publish -NoDraft` makes a release public at once, so it needs `-Approval` too and runs the approval and sweep
  gates before the build (a refusal stops it; `-DryRun` reports). A draft (`-Publish` without `-NoDraft`) is not gated.

`-DryRun` reports each gate as `ok` or `WOULD REFUSE`. The scripts are only called here; their owners are the lead (verify_approval.py) and
coordination (branch_sweep.py).

## The shared PC (audit-scripts-1211)

- **Tests.** `Invoke-ReleaseTests` (the ship and `test-and-mark.cmd`) is a full test: it takes `%LOCALAPPDATA%\sm-reimpl\full-test.lock` and waits while the
  PC line (coordination `operations\pc-line`) runs a full test, a timing run or two jobs, or the quiet window is on; at most 60 minutes
  (`SM_RELEASE_TEST_WAIT_MIN`, `test-and-mark.cmd -MaxWaitMinutes`). Then nothing runs: the ship refuses ("the PC had room for the tests") and
  test-and-mark exits 75. Started inside a pc_line job (`pc_line.py run --kind fulltest -- test-and-mark.cmd`) it does not wait for the line. The lock is
  removed when the run ends.
- **One run per version.** `release.cmd` and `ship.cmd` take `%LOCALAPPDATA%\sm-reimpl\release\<version>.run.lock`: a second run of the same version
  (the same `_stage`, `_smoke` and packages) refuses while the first runs. A lock whose process has exited is replaced; a ship's `-DryRun` takes none.
- **Godot.** Every Godot the build, the smoke test and `-Playtest` start counts against the cap of 10 Godot instances on the PC (`tools\run-guards.ps1`).
  A ship is the owner's own flow: it sets `SM_GODOT_OWNER_FLOW=1` (restored when the script ends), so its smoke test and `-Playtest` bots pass the cap
  with a warning up to 18 Godot instances in all, then are refused like any other start (owner decision 2026-12-11); the windowed limit is unchanged.
  The preflight prints how many Godot instances run. `release.cmd -Smoke` without `-Ship` (agents' runs) is still refused at the cap. Each Godot import or export has a 30-minute limit, after which
  the Godot it started is stopped by its PID and the step fails.

## Skipping a duplicate test run

`test-and-mark.cmd` (`tools\release\test-and-mark.ps1`) runs exactly the ship's checks: `dotnet test --filter "Category!=Timing"` (the main suite), then
`dotnet test --no-build --filter "Category=Timing"` alone, then `smtool refine-register --check`; each step runs only after the one before passed. The
Timing category (flaky-tests-1208) holds the wall-clock speed tests (`TfwGrenadeBurstTests`, `WarfrontCleaveTests`' server-step-stays-cheap swing,
`[Trait("Category", "Timing")]`, budgets unchanged): they failed now and then under the load of the parallel main run, so they run with nothing else beside
them. Since flaky-tests-1212 (owner option B, "Skip in normal runs") each was split: the correctness half (all 200 Orks struck; the packed crowd killed)
is an ordinary test of the main suite, and the speed half carries `[TimingFact]`/`[TimingTheory]` as well (`tests/SmNet.Tests/TimingFactAttribute.cs`),
which skips it with a stated reason unless `SM_TIMING_ALONE=1`. Only the Timing step sets that variable (`Invoke-ReleaseTests` in
`tools\release\tested-marker.ps1`, restored after the step), so a plain `dotnet test` shows the speed halves as skipped instead of timing them under load;
to run one by hand, set `SM_TIMING_ALONE=1` and nothing else on the PC. Every step is judged by its exit code only, its stderr shown as plain text: under Windows PowerShell 5.1 a caller's `2>&1` once turned a failing
test's first stderr line into a terminating error that stopped the ship script. `ship.cmd -DryRun` lists the three steps when it would run them. When all
pass and the tree was clean and at the same `HEAD` commit both before and after the run (no changes, no untracked files; the check lives in
`tools\release\tested-marker.ps1`, `Invoke-ReleaseTests` and `Write-TestedMarkerIfStable`, shared with the ship), it writes
`%LOCALAPPDATA%\sm-reimpl\tmp-build\tested\<full commit sha>` (a small text file: the commit, the UTC time, both checks passed). A ship of that commit within
24 hours prints `skip   dotnet test and refine-register --check: both passed on <sha> at <time> UTC (...)` and goes on. A marker is ignored (the tests run
as before) when it is unreadable, names another commit, lacks a check, is older than 24 hours, or is dated more than 5 minutes in the future (5 minutes of
clock slack are allowed). A ship that runs the tests itself writes the marker after a green run too, under the same rule: when the tree changed or `HEAD`
moved during the run it writes nothing and warns. `test-and-mark.cmd -Check` only reports whether `HEAD` has a valid marker. With uncommitted changes the
checks still run, but nothing is recorded. Delete the folder to force the tests.

## The guard's fingerprint cache

`smtool scan-package --index-cache <dir>` (release.ps1 passes `%LOCALAPPDATA%\sm-reimpl\cache\guard`) keeps, per comparison tree (the game install, the
private cache), each file's relative path, size, last-write time and, once the guard needed it, its SHA-256, in `install-<id>.json` / `private-<id>.json`.
The guard compares a package file with the tree's files of the same size only, so it hashes few of them (36 on the 2026-10-29 build); a stored hash is
reused only when the path, the size and the write time (and for the install the Steam build id from `appmanifest_55150.acf`) are unchanged and the hash
was taken less than 7 days ago (reusing a hash does not renew its date); a changed, new or older file is hashed again, a deleted one is dropped, and a
missing, corrupt, older-format or foreign index file is ignored and rebuilt, so the answer is identical with and without it (tests: `GuardIndexTests`).
The last scans before an upload (`-Publish`, and the ship's re-scan) pass `--rehash`: no stored hash is used there, every needed file is hashed again, and
the index is still saved. An `--index-cache` folder inside the install or inside a comparison tree (other than the private cache's own `guard` folder;
links and junctions resolved to their final path first) is ignored: the guard runs without stored hashes and writes nothing there. A failure to save the
index (a full disk, a file name JSON cannot hold) costs time on the next run, never the guard's answer. Deleting the folder is always safe.

## The launcher (what testers run)

Every playtest zip starts with `0 - SM Reimpl Launcher.exe`: a launcher and updater that installs the build into its own folder, keeps it up to date
from this repository's releases and starts Play, Host and Join. The zip's numbered scripts keep working without it.

- **Built by `release.ps1`** from `src/SmLauncher` (the Windows Forms window) and `src/SmLauncher.Core` (all the logic, engine-free, tested in
  `tests/SmLauncher.Tests` against an in-process fake GitHub and a 127.0.0.1 socket server, never the real API): `dotnet publish -r win-x64`,
  self-contained, single file, compressed, not trimmed (Windows Forms does not support trimming; about 49 MB, the zip grows by about 45 MB). Its file
  version is the build commit's time in UTC, `<year>.<month*100+day>.<minute of the day>`; a local build is 1.0.0. Its runtime licences are in
  `notes\licenses\dotnet\` and `notes\licenses\dotnet-windowsdesktop\`. Not code-signed: SmartScreen warns once ("More info" > "Run anyway").
- **Finding a build:** `GET https://api.github.com/repos/Yeezima/sm-reimpl-releases/releases` without a token (not `/releases/latest`, which skips
  pre-releases): the newest published (non-draft) release by `published_at` with exactly one `SM-Reimpl-Playtest-<date>-<version>-Windows.zip`, exactly
  one parts manifest (`...-Windows.parts.json`, at most 4 MB), or one of each; other assets are ignored; a newer release it cannot offer (two playtest zips, a tag that is no safe folder name: no trailing dot or space, no device name)
  is logged and named in the window. Hiding a build (turning it into a draft) removes it from that list; testers who installed it keep it. When the
  newest published build is older than the installed one, the window says "The current playtest build is ..." and offers to switch to it.
- **Installing from parts** (`SmLauncher.Core/UpdaterParts.cs`, a release with a manifest): the manifest must be vouched for exactly like a zip (GitHub's
  digest and/or the description's "SHA-256 of `<manifest>`:" line, equal when both exist), then it is parsed and checked (format, tags, every path
  safe and unique, every hash and size, the game and its file list present). Only the parts carrying a file whose SHA-256 the active or the previous
  version's `notes\CONTENTS-SHA256.txt` does not name are downloaded, from `.../releases/download/parts/<zip>` into `downloads\parts\` (resumable, the
  same retries), and each is hashed against the manifest before it is opened. The version is assembled in `versions\<tag>.staging\`: a part's entries
  must be paths the manifest gives to that part, with the stated size, each hashed while it is written; every other file is copied from the installed
  version with the same bytes and hashed while it is copied (a damaged installed file makes its part download after all, once); then the folder must
  match the build's own file list, and the switch is the zip install's. The window says "only the changed parts are downloaded"; the log names the
  parts downloaded and reused. A failed parts update falls back to the release's full zip when it has one. `update.json` records it (source `parts`),
  so a restart resumes with the parts already checked. `--install-parts <manifest>` (with `--root`) installs from a local folder: the smoke test.
- **Checking it:** before a byte is downloaded the release must state the zip's SHA-256 (GitHub's asset `digest`, the description's "Download check", or
  both, and then both equal: keep that section in `tools/release/package/RELEASE-NOTES.md`); after the download the file must match. A mismatch
  deletes the file and offers a retry. The zip is then unpacked into `versions\<tag>.staging\` (zip-slip safe: an entry that would land outside it, a
  drive, a colon, a device name or a duplicate refuses the whole zip before anything is written), every file is checked against the zip's own
  `notes\CONTENTS-SHA256.txt` (and a program file, `.exe .dll .cmd .bat .ps1 ...`, that the list does not name fails the check), and only then the
  folder is renamed to `versions\<tag>\` and `current.json` replaced (written to a temp file, flushed, renamed over it). Nothing from a zip runs before
  its hash is checked. Free space is checked before the download (the zip's size) and before the unpack (the zip's declared total); a full disk stops
  the update at once with "not enough disk space" (no retries), keeping the previous version and the verified download.
- **The What's new** shown in the window is the top of the description up to the `<!-- whats-new-end -->` comment `release.ps1` writes after it,
  as plain text (older descriptions are cut at their first paragraph).
- **Download:** resumable (`downloads\<zip>.part`, HTTP Range), retried with backoff (2, 4, 8, 16 s; it gives up after 5 failures in a row without a byte
  gained, keeping the part; no answer within 60 s or no data for 30 s counts as a failure), percent, MB, speed, time left and Cancel. Only api.github.com, github.com and *.githubusercontent.com over HTTPS, every
  redirect checked; no token, no telemetry, no port bound, no administrator rights.
- **Dark look** (`SmLauncher/Theme.cs`): warm charcoal #302D2C background with a faint weave drawn as a tile with GDI+ at start-up (no image embedded), light text, flat buttons, amber links and focus, owner-drawn check box, radio button, progress bar and message box (`DarkBox`), and the dark title bar through DWMWA_USE_IMMERSIVE_DARK_MODE. Window screenshots: `--screenshot` with a temp `--root`.
- **Layout** (`SmLauncher/Theme.cs`, `LayoutCheck.cs`, `RowCheck.cs`): no transparent controls: every label, link, check box and panel paints its own background (the tile or the header's solid colour) and repaints the area it leaves when its text or size changes, so a changing status line cannot leave old glyphs behind. The window is DPI-aware (PerMonitorV2, `AutoScaleMode.Dpi` at 96): it is built with its layout suspended and scaled once by Windows Forms, so on a 125 % display the window, buttons and paddings are 125 % too (before launcher/row-fix only the fonts grew). Labels and check boxes wrap natively in their table cell (`Wrap`: AutoSize, anchored left and right; a check box wraps by its own measure, `DarkGlyph.Preferred`), the install-folder line ends in "..." instead of growing, and the scroll height of the main and set-up panels follows what their rows need (`KeepRowsApart`), so a small window scrolls instead of laying rows over each other. The window is clamped to the screen's work area (above the taskbar) after DPI scaling and centred there, and clamped again after a move to a display with another scale or to another monitor. `"SM Reimpl Launcher.exe" --layout-check <folder>` draws the window off-screen in its states (idle, checking, offered, downloading, error, setup, and `owner`: the owner's screenshot of 2026-10-31 in a 735 px window) at 100, 125, 150, 175 and 200 %, the error and set-up states in the smallest window, and work areas of 1366x768 at 100 and 125 %, 1920x1080 at 150 and 175 %, 2560x1440 at 200 % (75 states), saves the PNGs and fails when two visible controls overlap, one sticks out of its container, a text does not fit its control or the PLAY button's height does not follow the scale; plus the tab order (PLAY first); no install folder, no network. It waits for each window to settle (the same layout three passes in a row, at most 10 s; on a busy PC a layout burst took up to 2 s) and fails, naming what kept changing, if it does not. The check windows (and `--screenshot`, and SmLauncher.UiTests) run on the private desktop `WinSta0\sm-reimpl-test` (`PrivateDesktop`, the one tools/quiet-launch.ps1 uses): never on the owner's screen, never the foreground; if it cannot be created they fall back to off-screen windows on the current desktop. `--ui-scale <f>` is the display scale to show, absolute (1 = 100 %) whatever the PC's own: the difference is simulated through the same scaling Windows Forms does on such a display (fonts larger, `AutoScaleDimensions` 96 / f). `--ui-state <s> --ui-scale <f> [--ui-workarea WxH] --ui-check --screenshot <png>` does one state. `--row-check <folder> [--ui-scale f] [--ui-width px]` (also run by `--layout-check` at 100, 150 and 200 %, and at 100 % with `--ui-width 735`) is the repaint test: one live window through 22 state changes (25 with `--ui-width`, which starts in the owner's state with the mouse over PLAY), each frame compared with a full fresh repaint (PrintWindow against DrawToBitmap), failing on any stale or missing pixels (cells with fewer than 4 differing pixels are anti-aliasing noise); the safe-mode box's row is saved cropped. The same checks run in `dotnet test` (`tests/SmLauncher.UiTests`, Windows only, trait `Category=Window`; a quick loop leaves them out with `--filter "Category!=Window"`).
- **Old GPU / safe mode** (hotfix/old-gpu; checkbox under the buttons, saved as `safeMode` in `launcher-settings.json`; rules in `SmLauncher.Core/SafeModePolicy.cs`):
  Godot has no DirectX 9, so an old card (a GTX 960M laptop) runs Godot's Compatibility renderer (OpenGL 3.3). Ticked, PLAY and Join start the game with
  `--rendering-method gl_compatibility --rendering-driver opengl3` before `--` (PLAY passes it through `SM_ENGINE_ARGS`, which `2 - Play.cmd` already reads)
  and `--safe-mode` after it: lighting low, no anti-aliasing, no volumetric fog, SSR, SSIL, SSAO or SDFGI. Automatically: when PLAY's game exits with a
  failure within 8 s the launcher ticks the box itself, says so in plain words and starts the game once more (never a second time); the launcher then
  sets `SM_NO_WATCH=1` so `2 - Play.cmd` skips its own "the game closed" helper. Even without the box the client falls back to the Compatibility renderer
  when Vulkan cannot start (`client/project.godot`), and then switches itself to safe mode. The game's log has one line, `renderer: <method> (<driver>); ...`.
- **Install folder** (default `%LOCALAPPDATA%\SM Reimpl`, the tester may choose another; a non-default one is remembered under
  `HKCU\Software\SM Reimpl Launcher`): `SM Reimpl Launcher.exe`, `current.json` (the active and the previous version), `update.json` (only while an
  update runs: its phase), `versions\<tag>\` (the last two), `downloads\`, `logs\launcher.log` (it holds local paths: testers are told to look it over
  before attaching it). A folder counts as an install only with one of the launcher's own files (`current.json`, `update.json`, `launcher.lock`), and
  the cleanup deletes only the launcher's own names (`<tag>.staging`, `<tag>.replaced`, `<tag>.trash-*`, `<playtest zip>.part`). The first run offers
  to copy in the unpacked zip it was started from (only the files its own list names, then checked; no download) or to download the newest build,
  and creates desktop and Start menu shortcuts.
- **Interrupted updates:** `update.json` records downloading, verifying, extracting or switching. On the next start a partial download resumes, a
  complete one is checked again, a half-unpacked staging folder is deleted and unpacked again, and a switch is finished only after the files are
  hashed again. `current.json` changes only after a full check, so a crash or a power cut leaves the previous version playable; a `current.json`
  that points at a missing or broken version falls back to the previous one.
- **Player data** stays where the game keeps it (`%APPDATA%\sm-reimpl`, caches in `%LOCALAPPDATA%\sm-reimpl`) and is never touched; "Repair: clear
  caches" deletes `<data root>\cache` only (the data root found as the game finds it: `SM_DATA_DIR` when not blank, trimmed, else
  `%LOCALAPPDATA%\sm-reimpl`; refused for a drive root or the user folder, and a `cache` that is a link is not followed), after asking, with the game closed. Files a tester added inside the old version folder come
  along: `game\override.cfg` and small `.cfg`, `.ini` or `.json` files the old build's file list does not name (the new build's own files win). The
  launcher never reads or writes the Space Marine install.
- **Hand-over to the newest launcher** (`SmLauncher.Core/LauncherHandoff.cs`, `Program.TryHandOff`, `MainForm.RelaunchInstalledIfNewer`): a launcher that is not the install folder's `SM Reimpl Launcher.exe` (an old unpacked zip's `0 - SM Reimpl Launcher.exe`) compares its file version with the installed launcher (and the active build's verified one); when one is newer it starts that with the same arguments plus `--handed-off` (the loop guard) and exits. Never with `--selftest`, `--layout-check`, `--root`, `--screenshot`, `--ui-*`, `--offline`, `--auto-update*`, helper flags or `--handed-off` (so the zip's smoke test never hands over). Also after an update installed a newer launcher while this process is an older outside copy: it relaunches the installed one instead of carrying on (before, only the install folder's own launcher restarted; an outside copy kept its old window). Launchers from before this change cannot do it: run any new launcher once.
- **Self-update:** when an installed build carries a launcher that matches the build's file list and is newer (higher file version) than the one in
  the install folder, the window offers to replace it; it never replaces a launcher with an older or equal one (also on the first run). The running
  launcher is never renamed (a single-file program still loads parts of itself from its file: renaming it broke the old one): it starts the verified
  new launcher from the build's folder as a helper (`--install-self <target> --root <root> --wait-pid <pid> --wait-start <start time> --window`) and
  exits (code: `SmLauncher.Core.SelfUpdateHelper`, tested with a fake process host). The helper refuses unless the target is the install folder's
  launcher and it is itself `<root>\versions\<tag>\0 - SM Reimpl Launcher.exe` matching that build's file list; one helper at a time (a named mutex),
  and it holds the install folder's lock for the swap. It waits for the old process (a reused process id, by start time, counts as gone), swaps itself
  in with File.Replace (the old one kept as `.old`; a failed swap is rolled back), runs the new launcher's light `--selftest --rules`, then starts its
  window with `--self-updated <backup>`; that window writes `<exe>.ok` once its first update check is done and removes the backup (only a
  `<exe name>*.old` beside it). A window closed normally (exit 0) before the sign is kept; a crash (non-zero exit, or `<exe>.crashed` from the unhandled
  exception handler) or a failed self-test or swap puts the old launcher back and starts it with a notice. With the window, every way out starts a
  launcher, except when the old process is still running (nothing changed), another helper is at work, or another launcher holds the install folder.
  Checked on a test root both ways; the failure path with the test aid `SM_LAUNCHER_TEST_FAIL_AFTER_UPDATE=1` (the new window exits 3).
- **Buttons and links:** Update / Resume update, PLAY (`2 - Play.cmd`; hosting and joining are in the game's own menu, not in the launcher since 2026-11-01), MAPMAKER (next to PLAY, same size and type; opens the Godot editor on the build's Mapmaker, see "The Mapmaker"), Check files (hash every file; offers to download a damaged
  build again), Roll back to the previous version (and back again with Update, no download), Open the release page, Report an issue (the Issues tab),
  Open the install folder, Repair: clear caches.
- **Smoke test:** `release.cmd -Smoke` runs `0 - SM Reimpl Launcher.exe --selftest` in the unpacked zip: it must print `launcher selftest: ok` (its rules
  on fixed inputs, then every file of the folder against `notes\CONTENTS-SHA256.txt`; no network, nothing written), then starts the window with
  `--offline --no-shortcuts --screenshot` (install folder and picture in the smoke folder): Windows Forms must start and draw the first-run panel.
- **Support and test commands** (headless, output on the console): `--root <dir>` with `--status`, `--check` (the newest release, its hashes and What's
  new), `--install-latest`, `--resume`, `--verify`, `--rollback`, `--adopt <unpacked folder>`, `--update-launcher` (the active build's launcher into
  the install folder when it is newer; through the helper, with its self-test, when the running launcher is that one). Window test aids: `--screenshot <png>
  [--screenshot-after <s>]` (drawn off-screen, then it closes), `--auto-update`, `--no-shortcuts`, `--offline` (no update check), `--auto-update-launcher` (takes a newer bundled launcher at once; with
  `--screenshot x.png` the new window draws `x.after-update.png`). Use a test root under
  `%LOCALAPPDATA%\sm-reimpl\tmp-build\`, never `%LOCALAPPDATA%\SM Reimpl`.

## When something fails

- **Preflight refuses:** read the line; it says what to do (`git pull`, commit, add bullets, fix a test). Nothing was built.
- **The content guard refuses:** the packages are deleted and nothing was uploaded. The finding names the file and the rule (for example
  `copy-of-private-file`, `absolute-user-path`, `personal-email`). Fix the source of it in the repository (never weaken the guard), merge, ship again.
- **The smoke test fails:** nothing was uploaded. Its logs stay in `%LOCALAPPDATA%\sm-reimpl\release\<version>\_smoke\` (`host.out.txt`,
  `client.out.txt`, `frontend.log`). A port clash is retried on the next free port; a server that does not start usually means the game install
  was not found (set `SM_GAME_DIR`).
- **`gh release create` fails half-way:** look at the releases page; delete a half-made release (below) and run `ship.cmd` again.
- **The push fails** (for example a protected branch): the release is out. Push the archive commit with a pull request instead.

## Rolling back

A hidden earlier build comes back with Publish on its draft on GitHub (or `gh release edit <tag> --repo Yeezima/sm-reimpl-releases --draft=false`).

```powershell
# Hide a release again (back to a draft; the tag and files stay):
gh release edit <tag> --repo Yeezima/sm-reimpl-releases --draft
# Delete it and its tag for good:
gh release delete <tag> --repo Yeezima/sm-reimpl-releases --cleanup-tag --yes
# Remove a "newer build" line that -Supersede added: edit the previous release on GitHub, or
gh release edit <previous tag> --repo Yeezima/sm-reimpl-releases --notes-file <file without the first lines>
```

To put the What's new back for a re-ship: `git revert` the archive commit (it restores `release\NEXT.md` and removes the history file).
