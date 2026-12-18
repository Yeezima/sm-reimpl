---
name: sm-release-evidence
description: Use when you are the SM-Reimpl lease holder preparing an owner-ready ship question or verifying a delivery - exact-candidate QA summary with gaps, release preflight, ship card, ship gate, and separate verification of the published build, launcher feed, servers and bots. Not for workers.
metadata:
  version: "1"
  sop: operations/sop/release-evidence.md
---
# Release evidence (lead only)

Follow `operations/sop/release-evidence.md` and lead protocol §10. Keep the approvals apart: brief, QA, review, merge, ship, verified
delivery. Build the summary from `testplan.py summary` with passed, failed (with reruns), blocked, not run and owner-deferred kept apart and
directly viewable evidence; never promote a deferred or fixture-only case. Ship only on the owner's card for the exact SHA, after
`verify_approval.py` and, when any shipped work went through dispatch, `dispatch.py gate --action ship` (none did: lead protocol §10
and `ship.cmd`'s gates alone). Claim "shipped" only after checking the release asset, the launcher feed's
offered version, Classic and Warfront protocol and config, and bots from the same commit.
