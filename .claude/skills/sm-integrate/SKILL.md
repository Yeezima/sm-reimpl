---
name: sm-integrate
description: Use when you are the SM-Reimpl lease holder integrating finished stages into one pinned candidate - preflight, the batch's one full suite, closing review and QA on the same SHA, branch sweep, the merge card and the dispatch gate. Not for workers.
metadata:
  version: "1"
  sop: operations/sop/integration.md
---
# Integration (lead only)

Follow `operations/sop/integration.md`. Pin one candidate (full SHA and build id); if it differs from what review or QA saw, run
`dispatch.py supersede` first. Preflight before review; one full suite per merge batch through the PC line; repairs get a focused
re-review; two failed fixes of one blocker go to the owner (lead protocol §9.6). Branch sweep with `--target <candidate>`. Merge only
after the owner's card for that exact SHA, recorded in `decisions/`, and `dispatch.py gate --action merge` exit 0. A merge is not a ship.
