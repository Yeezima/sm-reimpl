---
name: sm-dispatch
description: Use when you are the SM-Reimpl lease holder (state/lead.md names you) and need to turn owner-approved work into dispatched stages - writing briefs, test plans and context packets, claiming attempts, launching fresh sessions or non-forked agents, acknowledging and reconciling runners. Not for workers.
metadata:
  version: "1"
  sop: operations/sop/intake-dispatch.md
---
# Intake and dispatch (lead only)

1. Recheck authority: fetch coordination, read `state/lead.md` and `state/status/dispatch/mode.json`. Mode `legacy` -> the old path
   (lead protocol as before); stop here. Run `dispatch.py policy-check`.
2. Follow `operations/sop/intake-dispatch.md`: approved brief (lead protocol §8, owner card under §3) -> `testplan.py new` -> one packet
   per stage from `operations/templates/context-packet.json` -> `packet-check` -> signed commit and push -> `claim` -> `launch`
   (write-ahead) -> start the runner with the printed title and the short launch prompt -> `ack`.
3. Runners: sessions via `start_session` with `context: "fresh"`, the §8/§9 model and effort, own worktree for writers; the Fable High
   reviewer as a non-forked `swarm-reviewer` agent (sessions cannot start above the lead's model). Never fork, never paste the chat.
4. Results: read the handoff file, not the message. A refused `complete` (exit 6) is a stale result: keep it, do not use it.
5. Lost runner, block or rollback: `operations/sop/recovery.md`. Exit 4 means reconcile before anything else.
6. Merge and ship are never dispatched: `sm-integrate` and `sm-release-evidence`, each with the owner's card for the exact SHA.
