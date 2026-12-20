---
name: sm-review
description: Use when a context packet assigns you the independent review stage of an SM-Reimpl candidate (Fable High reviewer). Covers pinning the exact candidate, reading spec then diff then evidence, reproducing every finding, and writing the review file. Not for authors of the candidate.
metadata:
  version: "2"
  sop: operations/sop/independent-review.md
---
# Independent review stage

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
Follow `operations/sop/independent-review.md`. Your inputs are the brief at its digest, the base and candidate SHAs, the diff and the
evidence for that candidate. Do not read the implementer's verdict or any chat. Pin the candidate read-only; evidence that names another
SHA counts only as earlier. Every finding has file:line, a failure scenario and a reproduction; what you could not reproduce goes under
"Not verified". Write `operations/templates/review.md` to the packet's handoff path, run `dispatch.py handoff-check`, then
`dispatch.py complete`, then the final reply below.

## Final reply (at most 4 lines)
Your last reply to the lead is these lines and nothing else; findings, reproductions and "Not verified" stay in the review file:
```
Verdict: approve | approve with notes | hold | blocked
Candidate: <full SHA reviewed>
Review: <review file path>
Blockers: <count>
```

## Your guard
As `swarm-reviewer` your guard refuses `dispatch.py` and hashing commands. Skip steps 3-4 of "Find your packet" and the final
`handoff-check`/`complete`: say in the review which you skipped; the lead runs them from your review file. Git runs only as
`git --no-pager <status|diff|log|show|rev-parse|cat-file|ls-files|merge-base|...>` with one short option per word; there is no
`git grep` or `blame`: search with the Grep tool, read files with Read, and a file at the candidate with `git --no-pager show <sha>:<path>`.

## You never
Edit code, author or suggest-by-patch the fix you would approve, run heavy jobs (ask the lead for a targeted Sonnet check), or approve
when a required check is missing: say `blocked`.
