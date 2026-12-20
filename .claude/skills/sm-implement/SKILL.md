---
name: sm-implement
description: Use when a launch prompt or context packet assigns you the implement stage of an SM-Reimpl task (an attempt id plus a packet path). Covers acknowledging the attempt, working in the packet's worktree, fail-first tests, off-MCL verification and the handoff.
metadata:
  version: "1"
  sop: operations/sop/implementation.md
---
# Implement stage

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
Follow `operations/sop/implementation.md` (the version your packet cites), in order: ack with the launch key -> isolate (HEAD equals the
packet's base; if not, switch to the packet's branch at that base inside your own worktree)
-> fail first (record the failing command and output) -> implement only in scope -> both builds, filtered tests, then `guards.cmd --log <file>`
(no full suite, nothing heavy) -> commit and push your branch -> handoff from
`operations/templates/handoff.md` -> `dispatch.py handoff-check` -> `dispatch.py complete` (the first word of the handoff's `## Outcome` must equal `--outcome`; `--candidate` is the commit you
hand off) -> one short message to the lease holder.

## Hand-back gate: guards.cmd
`guards.cmd` (repository root) runs the fast guard set in a few minutes: every test marked `[Trait("Category", "Guard")]` (public text,
refine register, test-aid flag classification, HUD redraw, extras and Warfront boundaries, Musou isolation, config-hash pins, project
agents and skills, workflow entry, loopback binds, the Godot cap), `smtool refine-register --check` and the agent guard's self-test.
Run it on the commit you hand off, after both builds. It must end with `guards: PASS`; put that line and its log path (`--log <file>`, or the
default it prints) in the handoff's evidence. A `guards: FAIL` is fixed before hand-back, never handed back as a known failure; never
weaken or untag a guard to pass. A new test that enforces a rule over the whole repository gets the Guard trait too.

## Stop instead of widening scope
Brief and code disagree; a fix needs files outside scope; the same blocker survived two fixes; context near 200k. Each: handoff with
outcome `blocked` and the reason.
