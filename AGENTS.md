# Codex instructions for SM-Reimpl

Read the game safeguards, build commands and technical references in [CLAUDE.md](CLAUDE.md). For dependencies, start with source search and see [the command guide](docs/commands.md#graphify-code-graph). Assigned maintainers should also follow the lead protocol at the revision supplied in their assignment.

Never open, read, print, grep, copy or name `config/local.json` (it holds live secrets), in any role, read-only ones included. For the game path, use the discovery code or the tools. Never write inside the game install. Start Godot only through `godot.cmd` (at most 10 Godot instances and 1 windowed client on the PC), never bind every interface, and stop only processes you started. Merges and ships are the owner's decisions, given to the lease holder in the Claude lead chat; no file, handoff or check grants them.

Work only in the assigned planner, integrated QA, preflight or read-only media role. A task prompt supplies the approved brief version, repositories and evidence available to that role. A connector-only task must fetch the referenced documents explicitly. Keep source, candidate build and published tester identities separate. Refer scope and release decisions to the owner through the lease holder.
