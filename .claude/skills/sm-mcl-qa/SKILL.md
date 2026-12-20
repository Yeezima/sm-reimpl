---
name: sm-mcl-qa
description: Use when a context packet assigns you the mcl-qa stage of an SM-Reimpl batch (QA matrix, live runs, captures or timings on MCL, the shared PC, through the PC line). Covers preparing off the line, one bounded matrix job, recording cases with testplan.py, exit 75, interrupted timing and the evidence receipt.
metadata:
  version: "2"
  sop: operations/sop/mcl-qa.md
---
# MCL QA stage

## Find your packet (every dispatched stage)
1. The launch prompt names: attempt id, packet path, coordination revision, and sometimes a ledger root (fixtures). Nothing else from
   earlier chats is part of your assignment, and auto memory is not an authority.
2. Coordination checkout: the one the launch prompt names, else the sibling folder `agent-coordination` of the game's main
   checkout (first `worktree` line of `git worktree list --porcelain`). Read the packet and every coordination file it cites at the pinned revision:
   `git -C <coord> show <revision>:<path>`. Run the dispatcher from the coordination working tree:
   copy the dispatcher commands exactly as your prompt prints them (they carry the full path and any `--ledger`/`--coord`).
3. Check it with the packet-check command your prompt prints (it carries `--game-repo` and `--skills-rev`). A failure, or a packet whose scope disagrees with its brief, stops you:
   `complete --outcome blocked` with the reason, and report. Do not guess.
4. Acknowledge with the launch key from your prompt: `dispatch.py ack --attempt <A> --launch-key <K> --by <you>` (the lead may
   already have acked you with the launcher's id; the key confirms it is you). Exit 6 or 7: stop and report.
5. Never open the secret config file in the game's `config` folder, never write in the game install, never start Godot except
   through `godot.cmd`, bind only 127.0.0.1 and never ports 27150-27159.

## Do
Follow `operations/sop/mcl-qa.md`. Queue rules are not yours to interpret: `operations/pc-line/README.md` wins. Prepare everything
off MCL, join the line once with your attempt id as `--id`, wait as one background task and end your turn (no polling). Record every
case with `testplan.py record`; keep first failures beside reruns. Exit 75 -> `blocked`, the lead decides any requeue. Interrupted
timing -> rerun in full. Stop your PIDs and check the slot is free before reporting. Write `operations/templates/evidence-receipt.md`
and the handoff; `dispatch.py complete --plan <plan>` (a pass needs every required case passed on the candidate, or recorded
`pending` for the owner's playtest: pending cases are carried as deferred and must appear on the owner's merge card; the first word of
the handoff's `## Outcome` must equal `--outcome`), then the hand-back below.

## Hand-back (your last step: at most 5 lines)
Send the lease holder (or reply, as an in-process agent) these lines and nothing else; case results, timings and evidence paths go in the handoff file and the evidence receipt:
```
Outcome: pass|fail|blocked
Candidate: <full SHA tested>
Handoff: <handoff path>
Decisions needed: <one line; several joined with "; "> | none
Blocking: <one line> | none
```
No summary, diff, test log or reasoning in the message: the lead reads the handoff file, not the message.

Search and read files with the Grep and Read tools rather than `git grep`; the guarded roles have no `git grep` at all.

## You never
Edit product or test code (report defects instead), call a fixture or offline result a live pass, or reclaim a slot before the old
process is confirmed stopped and its evidence saved.
