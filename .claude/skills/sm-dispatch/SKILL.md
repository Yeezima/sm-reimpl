---
name: sm-dispatch
description: Use when you are the SM-Reimpl lease holder (state/lead.md names you) and need to turn owner-approved work into dispatched stages - writing briefs, test plans and context packets, claiming attempts, launching fresh sessions or non-forked agents, acknowledging and reconciling runners. Not for workers.
metadata:
  version: "2"
  sop: operations/sop/intake-dispatch.md
---
# Intake and dispatch (lead only)

1. Recheck authority: fetch coordination, read `state/lead.md` and `state/status/dispatch/mode.json`. Mode `legacy` -> the old path
   (lead protocol as before); stop here. Run `dispatch.py policy-check`.
2. Follow `operations/sop/intake-dispatch.md`: approved brief (lead protocol §8, owner card under §3) -> `testplan.py new` -> one
   command per stage: `dispatch.py go --spec <task-spec.json> --by X [--runner-kind session|agent] [--dry-run]`. From a small task spec
   it writes the packet (the rest from `operations/templates/context-packet.json` and the previous packet of the same task and stage),
   runs packet-check, commits (signed) and pushes, claims and writes the launch ahead, and prints one line
   `<attempt> <launch key> <title> on <candidate, 12 hex> <packet>@<rev>`; the launch prompt is in `state/status/dispatch/prompts/<attempt>.txt`. Start the
   runner with that title and prompt file, then `ack`. A failing step prints one line naming the step and its exit code: fix that
   step and rerun `go`, do not finish it by hand. Where your coordination checkout has no `go` yet, take the steps one by one: packet
   from the template -> `packet-check` -> signed commit and push -> `claim` -> `launch` -> runner -> `ack`.
   What to start next: `dispatch.py next [--batch B]` prints one line per ready stage (an implement stage done `pass` with no mcl-qa
   or review attempt on its candidate, `ready full` for a candidate whose latest full-suite result in its test plan is not a pass,
   `running full` while its suite is queued or running, a review or QA attempt past its packet's limit). Start QA and review as soon as an implement stage passes, and each candidate's full suite with
   `ft_candidate.py --batch B --plan P --sha S` as one background task; do not wait to batch them.
3. Runners: sessions via `start_session` with `context: "fresh"`, the §8/§9 model and effort, own worktree for writers; the Fable High
   reviewer as a non-forked `swarm-reviewer` agent (sessions cannot start above the lead's model). Never fork, never paste the chat.
4. Results: workers hand back at most 5 lines (outcome, candidate SHA, handoff path, decisions needed, blocking); the reviewer
   replies verdict, SHA, review path and blocker count. Read the handoff file, not the message. A refused `complete` (exit 6) is a stale result: keep it, do not use it.
5. Lost runner, block or rollback: `operations/sop/recovery.md`. Exit 4 means reconcile before anything else.
6. Records: give status files, the UPDATE lines you dictate for `state/lead.md` and decision drafts under `state/drafts/` to a
   `swarm-clerk` agent (role: `operations/clerk.md`). The clerk writes data files only and has no shell: you run
   `python -I operations/state_trim.py table` yourself, review its files and commit them (signed); the clerk never signs, merges,
   ships, approves or starts agents, and its drafts are not decisions until you sign them.
7. Merge and ship are never dispatched: `sm-integrate` and `sm-release-evidence`, each with the owner's card for the exact SHA.
