# Playtest packs: side-by-side checks against Space Marine (2011)

SM-Reimpl is an unofficial multiplayer mod for *Warhammer 40,000: Space Marine* (2011) on PC. It needs the original game from your own Steam installation (app 55150). These packs are for players who own the original. You play one situation in the original and in SM-Reimpl, then write down what differs.

Every row comes from the [refine register](../refine-register.md). The register lists each gameplay value we estimated, guessed, interpreted or chose ourselves. Its source is `spec/behavior.md`. A row is keyed by its register ID (`R-xxxxxxxx`). The ID stays the same until someone renames that spec row, so a result can go back to the spec without retyping.

## The packs

Each pack starts with its own short how-to, so you can work from a single pack. They are ordered by player impact.

| Pack | Rows | Owner rows | Tester rows | Results sheet |
|---|---:|---:|---:|---|
| [Movement](movement.md) | 24 | 7 | 17 | [movement-results.csv](movement-results.csv) |
| [Melee](melee.md) | 25 | 12 | 13 | [melee-results.csv](melee-results.csv) |
| [Weapons](weapons.md) | 28 | 1 | 27 | [weapons-results.csv](weapons-results.csv) |
| [Jump pack](jump-pack.md) | 28 | 11 | 17 | [jump-pack-results.csv](jump-pack-results.csv) |
| [Charge](charge.md) | 25 | 12 | 13 | [charge-results.csv](charge-results.csv) |

**Who plays which rows (owner, 2026-12-08):** both the owner and the testers play the original side. The owner takes the **owner** rows: movement, melee, jump pack and charge *feel*, where you have to know how the original felt. Testers take the **tester** rows: counts, timings and distances that a clip or a stopwatch can settle. Anyone may add a second opinion on any row; give your name in the sheet.

## Results sheet

One CSV per pack, with the IDs already filled in. Open it in any spreadsheet program, fill in the blanks and save it as CSV. Keep every row, including the ones you did not test. A Markdown table with the same columns works too.

| Column | What to write |
|---|---|
| `id` | Filled in. Do not change it. |
| `parameter`, `who` | Filled in, for reference. |
| `verdict` | `same`, `close` (keep ours), `differs` (the original's value goes in `observed`), `unclear` (needs another look) or `not-tested`. Leave it blank if you did not get to the row. |
| `observed` | What the original does, as a number if you have one (`0.8`, `14`, `about 6`), or in words (`one roll, then a pause`). Required for `differs`. |
| `units` | The units of `observed` (`s`, `m`, `m/s`, `shots`, `degrees`). Use the pack's units where you can. If you only have landmarks or frames, say so (`frames at 60 fps`, `floor plates`). |
| `method` | How you got it: `stopwatch x5, median`, `frame count at 60 fps`, `ratio to ours over the same leg`, `feel, side by side`. |
| `clip` | Your file name and the time in it (`mv09-sm1.mp4 0:42`). Keep the clip; you may be asked for it. |
| `tester`, `build`, `notes` | Your name or handle; the SM-Reimpl version (from `notes\VERSION.txt` in your playtest folder); anything else. |

Send the filled sheet and your clips as a report on the tester issues page (see the playtest kit's README).

## From a sheet to the spec (the lead)

```powershell
.\smtool.cmd playtest-results docs\playtest-packs\movement-results.csv      # dry run: what the sheet would change, by spec line
.\smtool.cmd playtest-results --check-packs                                   # every pack ID still names a register row
.\smtool.cmd playtest-results --template docs\playtest-packs\movement.md --out docs\playtest-packs\movement-results.csv   # rebuild a blank sheet
```

The dry run writes nothing. For each row it names the spec line and the current value, then says what an edit would do:

- **differs**: update the value, with source "observed in SM1", confidence high and kind observed.
- **same** or **close**: confirm the value. The row then leaves the register.
- **change decision**: the row is a Part C deliberate change, so the owner decides whether to keep or revert it.
- **error**: a sheet mistake, such as an unknown ID, a `differs` with no value or two results that disagree.

The lead makes the spec edits by hand after review, then runs `smtool refine-register`. The changed code follows in the same branch. Rows in a pack disappear from the register as they are refined. Run `--check-packs` after a refine pass, and drop or replace the rows it reports.
