"""PreToolUse guard for the project's agents (.claude/agents/*.md, audit item 9, 2026-12-11).

A seatbelt on top of the briefs, not a hard gate: Claude Code runs it before each tool call of an agent whose
frontmatter names it, and exit code 2 refuses the call (the reason goes back to the agent). It fails open: without
Python, without this file (the hook line checks that it exists first) or on unreadable input the call is allowed, so
the hard rules in CLAUDE.md and the worker rules still apply in full. It catches a call that spells a file's name;
globs, variables and other indirection are not caught.

Modes (first argument):
  base      every agent: no tool call may name config/local.json (it holds live secrets; CLAUDE.md hard rules). For tools
            it does not know (MCP tools such as a terminal), the command- and path-like inputs are checked too.
  tester    base, and Write/Edit never land in an sm-reimpl checkout or worktree (testers report defects; product and
            test code go back to the developer, lead protocol section 9.1). Notes, evidence and agent-coordination
            status files stay writable.
  readonly  base, and Bash runs only one read-only command at a time (no unquoted shell operators or globs): read-only
            git (listing forms of branch and tag, with an allow-list of their options; no --no-index, no grep
            --untracked, no diff of paths outside the tree; fetch of a named remote without refspec destinations;
            check-ignore; ls-remote of a named remote or a github.com repository), or the guard's own self-test from an sm-reimpl tree
            (python -I <tree>/.claude/hooks/agent_guard.py --self-test, the tree's own script under no writable root). Write/Edit never land in any git work tree or
            the user's Claude settings folder: the reviewer and the architect write only to their notes folder, which
            must lie under an allowed root (a folder with a side-session-notes segment, %LOCALAPPDATA%/sm-reimpl/tmp,
            or the temp folder); a lock file, pc-line state or a Startup folder elsewhere is refused.
  clerk     base, and the records clerk (swarm-clerk): Write/Edit only data files (.md or .json, never a path with a
            .git segment) at state/status/<name>.json, state/lead.md and state/drafts/... of a work tree that is not an
            sm-reimpl tree (the coordination repository; never the dispatch ledger under state/status/dispatch/,
            protocol, policy or decision files), or in its notes folder (the read-only roles' roots); Bash runs the
            readonly mode's git commands plus exactly python -I <coordination>/operations/state_trim.py table
            [--check|--print|--dry-run], where the script resolves to an existing operations/state_trim.py at the top of
            its work tree and lies under no writable root, so the clerk never runs a file it could have written (review-1
            F1); no other python (not even the guard's self-test), no PowerShell. The clerk never commits, signs, merges,
            ships or starts agents: the lead commits its files.
  every mode: Write/Edit never land on a path with a steamapps segment (the game install is read-only).

python -I agent_guard.py --self-test   runs the built-in cases and prints "agent_guard self-test: ok (N cases)".
"""

import json
import os
import re
import shlex
import sys

LOCAL_JSON = re.compile(r"(?<![\w.-])local\.json(?![\w.-])", re.IGNORECASE)
WRITE_TOOLS = {"Write", "Edit", "MultiEdit", "NotebookEdit"}
KNOWN_TOOLS = WRITE_TOOLS | {"Read", "Grep", "Glob", "Bash", "PowerShell", "SendMessage", "WebFetch", "WebSearch",
                             "TodoWrite", "Agent", "Task", "Skill", "ToolSearch"}
PATH_KEYS = ("file_path", "notebook_path", "path", "glob", "pattern")
# Inputs of tools the guard does not know (MCP tools): anything that looks like a command or a path.
OTHER_TOOL_KEYS = PATH_KEYS + ("command", "cmd", "script", "cwd", "args", "arguments", "file", "files", "filename",
                               "paths", "source", "target", "destination", "directory", "dir")

# Read-only git: subcommand -> extra check of its arguments (None: any arguments except the always-refused ones).
ALWAYS_REFUSED_ARGS = ("--output", "--ext-diff", "-O", "--open-files-in-pager", "--exec", "--upload-pack",
                       "--receive-pack", "--no-index")
SUB_REFUSED_ARGS = {
    "grep": ("--untracked", "--no-exclude-standard"),   # would read untracked and git-ignored files
    "blame": ("--contents",),                           # reads any file on disk
}


def _listing_ok(args, long_flags, short_letters, list_flags, value_flags, numeric_short=""):
    """Allow-list check for the listing forms of git branch / git tag.

    Every option must be on the allow-list (split on '='; short clusters like -av letter by letter); an option in
    value_flags takes the next word as its value; any other word (a name or pattern) is allowed only when a list flag
    is present, because without one git branch / git tag would create it."""
    positional, listing, i = [], False, 0
    while i < len(args):
        a = args[i]
        if a == "--":
            positional += args[i + 1:]
            break
        if a.startswith("--"):
            name = a.split("=", 1)[0]
            if name not in long_flags:
                return False
            listing = listing or name in list_flags
            if "=" not in a and name in value_flags:
                i += 1
        elif a.startswith("-") and len(a) > 1:
            body = a[1:]
            if numeric_short and re.fullmatch("[" + numeric_short + r"]\d*", body):
                listing = True
            elif not all(c in short_letters for c in body):
                return False
            elif any(c in "l" for c in body):
                listing = True
        else:
            positional.append(a)
        i += 1
    return not positional or listing


BRANCH_LONG = {"--all", "--remotes", "--verbose", "--list", "--contains", "--no-contains", "--merged", "--no-merged",
               "--points-at", "--show-current", "--format", "--sort", "--color", "--no-color", "--column",
               "--no-column", "--abbrev", "--no-abbrev", "--ignore-case", "--omit-empty"}
BRANCH_LIST = {"--list", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at"}
TAG_LONG = {"--list", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at", "--format", "--sort",
            "--color", "--no-color", "--column", "--no-column", "--ignore-case", "--omit-empty"}
TAG_LIST = {"--list", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at"}
VALUE_FLAGS = {"--format", "--sort", "--contains", "--no-contains", "--points-at"}


def _branch_ok(args):
    return _listing_ok(args, BRANCH_LONG, "arvli", BRANCH_LIST, VALUE_FLAGS)


def _tag_ok(args):
    return _listing_ok(args, TAG_LONG, "li", TAG_LIST, VALUE_FLAGS, numeric_short="n")


REMOTE_NAME = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_.-]*")
SOURCE_REF = re.compile(r"[A-Za-z0-9_][A-Za-z0-9_./*-]*")
FETCH_FLAGS = {"--all", "--prune", "-p", "--quiet", "-q", "--verbose", "-v", "--no-tags", "--tags", "-t",
               "--dry-run", "--no-write-fetch-head", "--prune-tags", "-P"}


def _fetch_ok(args):
    """git fetch [flags] [<remote> [<source ref>...]]: writes only remote-tracking refs, tags and FETCH_HEAD.
    A remote is a configured name (no URL or path); a refspec with a destination (a:b) or a forced one (+a) would
    move a local branch, so only plain source names are allowed."""
    positional = []
    for a in args:
        if a.startswith("-"):
            if a not in FETCH_FLAGS:
                return False
        else:
            positional.append(a)
    if positional and not REMOTE_NAME.fullmatch(positional[0]):
        return False
    return all(SOURCE_REF.fullmatch(r) and ".." not in r for r in positional[1:])


GITHUB_URL = re.compile(r"https://github\.com/[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+?(\.git)?/?")
LS_REMOTE_FLAGS = {"--tags", "-t", "--heads", "-h", "--branches", "-b", "--refs", "--quiet", "-q", "--exit-code",
                   "--symref", "--sort"}


def _ls_remote_ok(args):
    """git ls-remote [flags] [<remote> [<pattern>...]]: a configured remote name or a github.com repository URL,
    never another URL or a path (which could start a transport program or read another folder)."""
    positional = []
    for a in args:
        if a.startswith("-"):
            if a.split("=", 1)[0] not in LS_REMOTE_FLAGS:
                return False
        else:
            positional.append(a)
    return not positional or bool(REMOTE_NAME.fullmatch(positional[0]) or GITHUB_URL.fullmatch(positional[0]))


def _leaves_tree(arg):
    """True for a path that points outside the work tree (absolute, or with a .. segment): git diff then implies
    --no-index and reads any two files on disk."""
    if arg.startswith(("/", "\\", "~")) or re.match(r"[A-Za-z]:", arg):
        return True
    return ".." in re.split(r"[\\/]", arg)


def _diff_ok(args):
    positional = [a for a in args if not a.startswith("-")]
    return not any(_leaves_tree(a) for a in positional)


READONLY_GIT = {
    "status": None, "diff": _diff_ok, "log": None, "show": None, "rev-parse": None, "rev-list": None,
    "ls-files": None, "ls-tree": None, "grep": None, "blame": None, "merge-base": None, "cat-file": None,
    "describe": None, "shortlog": None, "name-rev": None, "range-diff": None, "show-ref": None, "for-each-ref": None,
    "diff-tree": None, "show-branch": None, "whatchanged": None, "cherry": None, "check-ignore": None,
    "ls-remote": None,   # replaced below by _ls_remote_ok
    "fetch": _fetch_ok,
    "branch": _branch_ok,
    "tag": _tag_ok,
    "worktree": lambda a: a[:1] == ["list"],
    "stash": lambda a: a[:1] in (["list"], ["show"]),
    "remote": lambda a: all(x in ("-v", "--verbose") for x in a),
}
READONLY_GIT["ls-remote"] = _ls_remote_ok


def shell_hazard(command):
    """The first shell feature outside a single-command, no-expansion form, or None.

    Operators (; & | < >) and globs (* ? [) are fine inside quotes; command substitution ($( and `) is refused unless
    single-quoted (bash expands it inside double quotes); a line break is refused anywhere."""
    quote, i = None, 0
    while i < len(command):
        c = command[i]
        if c in "\r\n":
            return "a line break"
        if quote == "'":
            if c == "'":
                quote = None
        elif c == "\\":
            i += 1   # the next character is literal (outside single quotes)
        elif c == "`" or command.startswith("$(", i):
            return "command substitution ($( or `)"
        elif quote == '"':
            if c == '"':
                quote = None
        elif c in "'\"":
            quote = c
        elif c in ";&|<>":
            return "the shell operator " + c + " (quote it inside a pattern)"
        elif c in "*?[":
            return "the unquoted glob " + c + " (quote the pattern, for example '*.cs')"
        i += 1
    return None


def _is_guard_self_test(words, cwd, write_roots=None):
    """python -I <sm-reimpl tree>/.claude/hooks/agent_guard.py --self-test, exactly. The script's real path must be
    <work tree root>/.claude/hooks/agent_guard.py of an sm-reimpl tree and lie under no root the role may write
    (notes, side-session-notes, %LOCALAPPDATA%/sm-reimpl/tmp, temp), so a fake tree planted there is never run
    (review-1, same class as F1)."""
    if len(words) != 4 or words[1] != "-I" or words[3] != "--self-test":
        return False
    path = os.path.realpath(words[2] if os.path.isabs(words[2]) else os.path.join(cwd or os.getcwd(), words[2]))
    root = work_tree_root(path)
    if root is None or not os.path.isfile(path) or not os.path.isfile(os.path.join(root, "SmReimpl.slnx")):
        return False
    own = os.path.realpath(os.path.join(root, ".claude", "hooks", "agent_guard.py"))
    if os.path.normcase(path) != os.path.normcase(own):
        return False
    return not _writable_by_clerk_or_readonly(path, write_roots)


def readonly_command_reason(command, cwd=None, write_roots=None):
    """None when the command is a single read-only git command (or the guard's self-test), else why it is refused."""
    hazard = shell_hazard(command)
    if hazard:
        return "only a single command without shell features; found " + hazard
    try:
        words = shlex.split(command, posix=True)
    except ValueError:
        return "the command could not be parsed"
    if not words:
        return "empty command"
    exe = os.path.basename(words[0]).lower()
    if exe in ("python", "python3", "python.exe", "python3.exe"):
        if _is_guard_self_test(words, cwd, write_roots):
            return None
        return "python runs here only as: python -I <sm-reimpl tree>/.claude/hooks/agent_guard.py --self-test"
    if exe not in ("git", "git.exe"):
        return "only read-only git commands are allowed here (git status, diff, log, show, grep, fetch, ...)"
    i = 1
    while i < len(words) and words[i].startswith("-"):
        if words[i] == "-C" and i + 1 < len(words):
            i += 2
        elif words[i] in ("--no-pager", "-P", "--no-optional-locks"):
            i += 1
        else:
            return "git option " + words[i] + " is not allowed here (only -C <dir> and --no-pager)"
    if i >= len(words):
        return "no git subcommand"
    sub, args = words[i], words[i + 1:]
    if sub not in READONLY_GIT:
        return "git " + sub + " is not read-only (allowed: " + ", ".join(sorted(READONLY_GIT)) + ")"
    for a in args:
        name = a.split("=", 1)[0]
        if sub != "check-ignore" and (name in ALWAYS_REFUSED_ARGS or (a.startswith("-O") and sub == "grep")):
            return "git " + sub + " " + a + " writes a file, runs a program or reads files outside git"
        if name in SUB_REFUSED_ARGS.get(sub, ()):
            return "git " + sub + " " + a + " reads untracked or ignored files"
    check = READONLY_GIT[sub]
    if check is not None and not check(args):
        if sub == "fetch":
            return "git fetch only from a named remote, without a:b or +a refspecs and with listed flags only"
        if sub == "diff":
            return "git diff of paths outside the work tree (implied --no-index) is not allowed"
        if sub == "ls-remote":
            return "git ls-remote only of a named remote or a github.com repository, with listed flags only"
        return "git " + sub + " is allowed only in its listing form, with listed options"
    return None


def _ancestors(path):
    d = os.path.abspath(path)
    while True:
        yield d
        parent = os.path.dirname(d)
        if parent == d:
            return
        d = parent


def work_tree_root(path):
    """The top of the git work tree holding path (a folder with a .git file or folder), or None."""
    for d in _ancestors(path):
        if os.path.exists(os.path.join(d, ".git")):
            return d
    return None


def is_sm_reimpl_tree(path):
    root = work_tree_root(path)
    return root is not None and os.path.isfile(os.path.join(root, "SmReimpl.slnx"))


def under(path, folder):
    p, f = os.path.normcase(os.path.abspath(path)), os.path.normcase(os.path.abspath(folder))
    return p == f or p.startswith(f.rstrip("\\/") + os.sep)


def has_segment(path, name):
    """True when one folder or file name of path equals name (case-insensitive)."""
    return any(s.lower() == name for s in re.split(r"[\\/]", path))


def default_write_roots():
    """Where a read-only role may write: its notes folder lies under one of these (plus any side-session-notes path)."""
    roots = []
    local = os.environ.get("LOCALAPPDATA")
    if local:
        roots.append(os.path.join(local, "sm-reimpl", "tmp"))
    try:
        import tempfile
        roots.append(tempfile.gettempdir())
    except Exception:
        pass
    return roots


def _strings(value):
    if isinstance(value, str):
        yield value
    elif isinstance(value, (list, tuple)):
        for v in value:
            yield from _strings(v)


CLERK_FILES = (re.compile(r"state/status/[^/]+\.json"), re.compile(r"state/lead\.md"),
               re.compile(r"state/drafts/.+\.(md|json)", re.IGNORECASE))
CLERK_DATA_EXT = (".md", ".json")
TRIM_FLAGS = {"--dry-run", "--check", "--print"}


def clerk_write_reason(path, home, write_roots=None):
    """None when the clerk may write path, else why not."""
    if home and under(path, os.path.join(home, ".claude")):
        return "clerk: the Claude settings folder is not a record"
    if has_segment(path, ".git"):
        return "clerk: never write inside a .git folder"
    if not path.lower().endswith(CLERK_DATA_EXT):
        return "clerk: write only data files (.md or .json), never a script or program"
    root = work_tree_root(path)
    if root is None:
        roots = default_write_roots() if write_roots is None else write_roots
        if has_segment(path, "side-session-notes") or any(under(path, r) for r in roots):
            return None
        return ("clerk: write only records in the coordination repository or your notes folder (under a "
                "side-session-notes folder, %LOCALAPPDATA%\\sm-reimpl\\tmp or the temp folder)")
    if os.path.isfile(os.path.join(root, "SmReimpl.slnx")):
        return "clerk: never edit the game repository; the lead assigns code to a developer"
    rel = os.path.relpath(path, root).replace("\\", "/")
    if any(p.fullmatch(rel) for p in CLERK_FILES):
        return None
    return ("clerk: write only state/status/<name>.json, state/lead.md (the lines the lead dictates) and decision "
            "drafts under state/drafts/; never the dispatch ledger, protocol, policy or decision files")


def _writable_by_clerk_or_readonly(path, write_roots=None):
    roots = default_write_roots() if write_roots is None else write_roots
    return has_segment(path, "side-session-notes") or any(under(path, r) or under(path, os.path.realpath(r)) for r in roots)


def _is_state_trim_table(words, cwd, write_roots=None):
    """python -I <coordination>/operations/state_trim.py table [--check|--print|--dry-run], exactly: the script (real
    path) is an existing operations/state_trim.py at the top of its work tree, not an sm-reimpl tree, and lies under
    no root the clerk or a read-only role may write, so a planted copy is never run (review-1 F1)."""
    if len(words) not in (4, 5) or words[1] != "-I" or words[3] != "table":
        return False
    if len(words) == 5 and words[4] not in TRIM_FLAGS:
        return False
    path = os.path.realpath(words[2] if os.path.isabs(words[2]) else os.path.join(cwd or os.getcwd(), words[2]))
    root = work_tree_root(path)
    if root is None or not os.path.isfile(path) or os.path.isfile(os.path.join(root, "SmReimpl.slnx")):
        return False
    own = os.path.realpath(os.path.join(root, "operations", "state_trim.py"))
    if os.path.normcase(path) != os.path.normcase(own):
        return False
    return not _writable_by_clerk_or_readonly(path, write_roots)


def clerk_command_reason(command, cwd=None, write_roots=None):
    """None for a read-only git command or the coordination repository's own state_trim.py table, else why not."""
    hazard = shell_hazard(command)
    if hazard:
        return "only a single command without shell features; found " + hazard
    try:
        words = shlex.split(command, posix=True)
    except ValueError:
        return "the command could not be parsed"
    if words and os.path.basename(words[0]).lower() in ("python", "python3", "python.exe", "python3.exe"):
        if _is_state_trim_table(words, cwd, write_roots):
            return None
        return ("clerk: python runs here only as python -I <coordination checkout>/operations/state_trim.py table "
                "[--check|--print|--dry-run], the coordination repository's own script")
    return readonly_command_reason(command, cwd, write_roots)


def decide(mode, tool, tool_input, cwd, home, write_roots=None):
    """None to allow, else the reason for refusing. write_roots: the read-only roles' allowed roots (default:
    default_write_roots())."""
    tool_input = tool_input if isinstance(tool_input, dict) else {}
    keys = PATH_KEYS if tool in KNOWN_TOOLS else OTHER_TOOL_KEYS
    texts = [s for k in keys for s in _strings(tool_input.get(k))]
    if tool in ("Bash", "PowerShell"):
        texts.append(str(tool_input.get("command") or ""))
    if any(LOCAL_JSON.search(t) for t in texts):
        return "config/local.json holds live secrets: never open, read, grep, copy or name it (CLAUDE.md hard rules)"
    target = tool_input.get("file_path") or tool_input.get("notebook_path")
    path = None
    if tool in WRITE_TOOLS and target:
        path = os.path.abspath(target if os.path.isabs(target) else os.path.join(cwd or os.getcwd(), target))
        if has_segment(path, "steamapps"):
            return "the game install (a steamapps folder) is read-only: never write inside it (CLAUDE.md hard rules)"
    if mode == "base":
        return None

    if mode == "clerk":
        if tool in WRITE_TOOLS:
            return clerk_write_reason(path, home, write_roots) if path is not None else None
        if tool == "Bash":
            return clerk_command_reason(str(tool_input.get("command") or ""), cwd, write_roots)
        if tool == "PowerShell":
            return "clerk: use the Bash tool (read-only git and state_trim.py table)"
        return None

    if path is not None:
        if mode == "tester" and is_sm_reimpl_tree(path):
            return ("testers do not edit an sm-reimpl checkout: report the defect, the developer changes product and "
                    "test code (lead protocol section 9.1); write notes and evidence outside the repository")
        if mode == "readonly":
            if work_tree_root(path) is not None:
                return "read-only role: write only to your notes folder, never inside a git work tree"
            if home and under(path, os.path.join(home, ".claude")):
                return "read-only role: the Claude settings folder is not a notes folder"
            roots = default_write_roots() if write_roots is None else write_roots
            if not has_segment(path, "side-session-notes") and not any(under(path, r) for r in roots):
                return ("read-only role: write only to your notes folder (under a side-session-notes folder, "
                        "%LOCALAPPDATA%\\sm-reimpl\\tmp or the temp folder)")
    if mode == "readonly" and tool == "Bash":
        return readonly_command_reason(str(tool_input.get("command") or ""), cwd, write_roots)
    if mode == "readonly" and tool == "PowerShell":
        return "read-only role: use the Bash tool for read-only git commands"
    return None


def self_test():
    import tempfile
    cases = 0
    with tempfile.TemporaryDirectory() as tmp:
        repo = os.path.join(tmp, "game")
        coord = os.path.join(tmp, "coord")
        notes = os.path.join(tmp, "notes")
        home = os.path.join(tmp, "home")
        for d in (os.path.join(repo, ".git"), os.path.join(repo, ".claude", "hooks"), os.path.join(coord, ".git"),
                  notes, os.path.join(home, ".claude")):
            os.makedirs(d)
        open(os.path.join(repo, "SmReimpl.slnx"), "w").close()
        repo_guard = os.path.join(repo, ".claude", "hooks", "agent_guard.py")
        notes_guard = os.path.join(notes, "agent_guard.py")
        for f in (repo_guard, notes_guard):
            open(f, "w").close()
        game_file = os.path.join(repo, "src", "A.cs")
        status_file = os.path.join(coord, "state", "status", "x.json")
        note_file = os.path.join(notes, "review.md")

        scratch = os.path.join(tmp, "localappdata", "sm-reimpl", "tmp")
        roots = [scratch, notes]

        def expect(allowed, mode, tool, inp, cwd=tmp):
            nonlocal cases
            cases += 1
            got = decide(mode, tool, inp, cwd, home, roots)
            if (got is None) != allowed:
                raise AssertionError("case %d: %s %s %r -> %r" % (cases, mode, tool, inp, got))

        for mode in ("base", "tester", "readonly", "clerk"):
            expect(False, mode, "Read", {"file_path": os.path.join(repo, "config", "local.json")})
            expect(False, mode, "Bash", {"command": "type config\\local.json"})
            expect(False, mode, "Grep", {"pattern": "token", "path": "config/local.json"})
            expect(True, mode, "Read", {"file_path": os.path.join(repo, "config", "local.example.json")})
            expect(False, mode, "mcp__terminal__run_in_terminal", {"command": "type config\\local.json"})
            expect(False, mode, "mcp__files__read", {"paths": ["a.txt", "config/local.json"]})
            expect(True, mode, "mcp__terminal__run_in_terminal", {"command": "dir docs", "cwd": repo})
        expect(True, "base", "Write", {"file_path": game_file})
        expect(True, "base", "Write", {"file_path": game_file, "content": "mentions config/local.json in prose"})
        expect(True, "base", "Bash", {"command": "dotnet build SmReimpl.slnx && git commit -m x"})
        expect(False, "tester", "Edit", {"file_path": game_file})
        expect(True, "tester", "Write", {"file_path": status_file})
        expect(True, "tester", "Write", {"file_path": note_file})
        expect(True, "tester", "Bash", {"command": "dotnet test --filter X"})
        expect(False, "readonly", "Write", {"file_path": game_file})
        expect(False, "readonly", "Write", {"file_path": status_file})
        expect(False, "readonly", "Write", {"file_path": os.path.join(home, ".claude", "settings.json")})
        expect(True, "readonly", "Write", {"file_path": note_file})
        expect(True, "readonly", "Edit", {"file_path": note_file})
        expect(True, "readonly", "Write", {"file_path": os.path.join(scratch, "review-x", "notes.md")})
        expect(True, "readonly", "Write", {"file_path": os.path.join(tmp, "data", "side-session-notes", "s", "r.md")})
        expect(False, "readonly", "Write", {"file_path": os.path.join(tmp, "data", "side-session-notes", "..", "x.lock")})
        for elsewhere in (os.path.join(tmp, "localappdata", "sm-reimpl", "full-test.lock"),
                          os.path.join(tmp, "localappdata", "sm-reimpl", "pc-line", "slot1.json"),
                          os.path.join(tmp, "appdata", "Start Menu", "Programs", "Startup", "x.cmd"),
                          os.path.join(tmp, "localappdata", "sm-reimpl", "tmp-not", "x.md")):
            expect(False, "readonly", "Write", {"file_path": elsewhere})
        for mode in ("base", "tester", "readonly", "clerk"):
            expect(False, mode, "Write", {"file_path": os.path.join(scratch, "SteamApps", "common", "x", "a.txt")})
            expect(False, mode, "Edit", {"file_path": os.path.join(tmp, "steamapps", "common", "x", "a.ini")})
        expect(True, "base", "Read", {"file_path": os.path.join(tmp, "steamapps", "common", "x", "a.ini")})
        expect(False, "readonly", "PowerShell", {"command": "git status"})
        for ok in ("git status", "git -C ../x log --oneline -20", "git diff a36134e99..HEAD -- src",
                   "git diff origin/main...HEAD --stat", "git show HEAD:docs/commands.md", "git grep -n Foo -- '*.cs'",
                   "git grep -E \"a|b\" -- src", "git grep -E 'x;y' -- docs", "git grep a\\|b", "git branch -a",
                   "git branch -vv", "git branch -av", "git branch --contains HEAD", "git branch --list 'claude/*'",
                   "git branch --format='%(refname:short)' --sort=-committerdate", "git branch -r --merged origin/main",
                   "git worktree list", "git --no-pager log -1 --format='%H %s'", "git merge-base origin/main HEAD",
                   "git tag --list", "git tag -n5 --list 'v*'", "git tag --points-at HEAD", "git remote -v",
                   "git fetch", "git fetch origin", "git fetch --prune origin", "git fetch origin main claude/x-1211",
                   "git check-ignore -v --no-index .claude/settings.local.json", "git ls-remote --tags origin",
                   "git ls-remote --tags https://github.com/actions/checkout",
                   "git ls-remote --heads origin 'claude/*'", "git ls-remote https://github.com/actions/setup-dotnet.git"):
            expect(True, "readonly", "Bash", {"command": ok})
        expect(True, "readonly", "Bash", {"command": "python -I " + shlex.quote(repo_guard) + " --self-test"})
        expect(True, "readonly", "Bash", {"command": "python3 -I .claude/hooks/agent_guard.py --self-test"}, cwd=repo)
        # g2 addendum: a read-only role can write under its notes and scratch roots, so a fake game tree planted there
        # (.git, SmReimpl.slnx, .claude/hooks/agent_guard.py holding any Python) is never run as "the self-test".
        for base in (scratch, notes, os.path.join(tmp, "data", "side-session-notes", "s")):
            fake = os.path.join(base, "fake-game")
            for d in (os.path.join(fake, ".git"), os.path.join(fake, ".claude", "hooks")):
                os.makedirs(d, exist_ok=True)
            open(os.path.join(fake, "SmReimpl.slnx"), "w").close()
            fake_guard = os.path.join(fake, ".claude", "hooks", "agent_guard.py")
            open(fake_guard, "w").close()
            expect(False, "readonly", "Bash", {"command": "python -I " + shlex.quote(fake_guard) + " --self-test"})
            expect(False, "readonly", "Bash", {"command": "python -I .claude/hooks/agent_guard.py --self-test"}, cwd=fake)
            expect(False, "clerk", "Bash", {"command": "python -I " + shlex.quote(fake_guard) + " --self-test"})
        for bad in ("git commit -m x", "git checkout main", "git reset --hard", "git push", "git stash",
                    "git branch -D x", "git branch newbranch", "git branch --delete-merged=main",
                    "git branch --delete-merged main", "git branch -m a b", "git branch --set-upstream-to=origin/x",
                    "git branch -f x HEAD", "git branch -c a b", "git branch -dr origin/x", "git tag v1",
                    "git tag -d v1", "git tag --delete v1", "git tag -a v1 -m x", "git tag -f v1",
                    "git worktree add x", "git log | head", "git status; rm -rf x", "git diff > out.txt",
                    "git diff --output=x", "git -c core.pager=evil log", "git grep -Ovim x", "git log $(whoami)",
                    "git log \"$(whoami)\"", "git log `id`", "ls", "rm x", "git status && git push",
                    "git remote add x y", "git stash drop", "git status\ngit push",
                    "git grep --no-index -i token -- config", "git grep --untracked token",
                    "git grep --no-exclude-standard --untracked x", "git diff --no-index a b",
                    "git diff ../outside/x src/y", "git diff -- C:/x src/y", "git diff /etc/passwd README.md",
                    "git blame --contents notes.txt README.md", "git log --no-index",
                    "git grep -n Foo -- *.cs", "git ls-files config/*", "git fetch origin main:main",
                    "git fetch origin +main", "git fetch origin refs/heads/a:refs/heads/b",
                    "git fetch https://example.invalid/x", "git fetch ../other", "git fetch --upload-pack=x origin",
                    "git fetch --recurse-submodules origin", "git fetch -f origin",
                    "git ls-remote --upload-pack=evil origin", "git ls-remote https://example.invalid/x",
                    "git ls-remote ../other", "git ls-remote ext::sh", "git ls-remote http://github.com/a/b",
                    "git ls-remote --get-url origin",
                    "python x.py", "python -I " + shlex.quote(notes_guard) + " --self-test",
                    "python -I " + shlex.quote(repo_guard), "python -c 'print(1)'",
                    "python -I .claude/hooks/agent_guard.py --self-test"):
            expect(False, "readonly", "Bash", {"command": bad})
        # clerk: records only (state/status/<x>.json, state/lead.md, state/drafts/) in a coordination tree, its notes
        # folder, read-only git and state_trim.py table; never the game repo, protocol, policy, decisions or the ledger.
        trim = os.path.join(coord, "operations", "state_trim.py")
        os.makedirs(os.path.dirname(trim))
        open(trim, "w").close()
        for ok_file in (status_file, os.path.join(coord, "state", "lead.md"),
                        os.path.join(coord, "state", "drafts", "2026-12-20-x.md"),
                        os.path.join(coord, "state", "drafts", "b", "card.json"), note_file,
                        os.path.join(scratch, "clerk", "notes.md")):
            expect(True, "clerk", "Write", {"file_path": ok_file})
            expect(True, "clerk", "Edit", {"file_path": ok_file})
        for bad_file in (game_file, os.path.join(repo, "state", "status", "x.json"),
                         os.path.join(coord, "state", "status", "dispatch", "attempts.json"),
                         os.path.join(coord, "state", "status", "x.md"),
                         os.path.join(coord, "state", "active-batches.md"),
                         os.path.join(coord, "operations", "lead-protocol.md"),
                         os.path.join(coord, "operations", "policy-register.md"),
                         os.path.join(coord, "operations", "dispatch", "verify_approval.py"),
                         os.path.join(coord, "decisions", "2026-12-20-x.md"),
                         os.path.join(coord, "state", "drafts", "..", "lead-protocol.md"),
                         os.path.join(home, ".claude", "settings.json"),
                         os.path.join(tmp, "localappdata", "sm-reimpl", "full-test.lock")):
            expect(False, "clerk", "Write", {"file_path": bad_file})
        expect(False, "clerk", "Read", {"file_path": os.path.join(repo, "config", "local.json")})
        expect(False, "clerk", "PowerShell", {"command": "git status"})
        expect(True, "clerk", "Bash", {"command": "git -C ../coord log --oneline -5"})
        expect(True, "clerk", "Bash", {"command": "python -I operations/state_trim.py table"}, cwd=coord)
        expect(True, "clerk", "Bash", {"command": "python -I " + shlex.quote(trim) + " table --check"})
        expect(False, "clerk", "Bash", {"command": "python -I " + shlex.quote(trim) + " table --root " + shlex.quote(coord)})
        # review-1 F1: the clerk never runs anything it can write. Data files only (.md/.json, no .git segment), and
        # state_trim.py only as the coordination work tree's own operations/state_trim.py, outside every writable root.
        for script in (os.path.join(coord, "state", "drafts", "operations", "state_trim.py"),
                       os.path.join(notes, "operations", "state_trim.py"),
                       os.path.join(scratch, "fake", "operations", "state_trim.py"),
                       os.path.join(coord, "state", "drafts", "x.py"), os.path.join(coord, "state", "drafts", "x.txt"),
                       os.path.join(coord, "state", "drafts", "run.cmd"), os.path.join(notes, "x.ps1"),
                       os.path.join(coord, "state", "status", "x.py"), os.path.join(notes, "w", ".git", "config.json"),
                       os.path.join(notes, "w", ".git"), os.path.join(notes, "w", "SmReimpl.slnx")):
            expect(False, "clerk", "Write", {"file_path": script})
            expect(False, "clerk", "Edit", {"file_path": script})
        fake_coord = os.path.join(scratch, "fake")       # a work tree a writer could have planted under a writable root
        os.makedirs(os.path.join(fake_coord, ".git"))
        planted = [os.path.join(coord, "state", "drafts", "operations", "state_trim.py"),
                   os.path.join(notes, "operations", "state_trim.py"), os.path.join(fake_coord, "operations", "state_trim.py")]
        for f in planted:
            os.makedirs(os.path.dirname(f), exist_ok=True)
            open(f, "w").close()   # even when the planted script exists, it is not run
        expect(False, "clerk", "Bash", {"command": "python -I state/drafts/operations/state_trim.py table"}, cwd=coord)
        for f in planted + [os.path.join(coord, "state", "operations", "state_trim.py")]:
            expect(False, "clerk", "Bash", {"command": "python -I " + shlex.quote(f) + " table"})
        expect(False, "clerk", "Bash", {"command": "python -I operations/state_trim.py table"}, cwd=fake_coord)
        expect(False, "clerk", "Bash", {"command": "python -I " + shlex.quote(repo_guard) + " --self-test"})
        expect(False, "clerk", "Bash", {"command": "python -I operations/state_trim.py table --today 2026-12-20"}, cwd=coord)
        expect(False, "clerk", "Bash", {"command": "python -I operations/state_trim.py table --check --print"}, cwd=coord)
        expect(True, "clerk", "Bash", {"command": "python -I operations/state_trim.py table --print"}, cwd=coord)
        expect(True, "clerk", "Bash", {"command": "python -I operations/state_trim.py table --dry-run"}, cwd=coord)
        for bad in ("git commit -S -m x", "git push", "git merge origin/x", "python -I operations/state_trim.py all",
                    "python -I operations/state_trim.py lead", "python operations/state_trim.py table",
                    "python -I operations/dispatch/dispatch.py claim --batch b", "python -I operations/state_trim.py",
                    "python -I operations/state_trim.py table --bogus", "python -I x/state_trim.py table",
                    "python -I operations/state_trim.py table; git push", "claude --agent swarm-developer", "gh pr merge 1"):
            expect(False, "clerk", "Bash", {"command": bad}, cwd=coord)
    print("agent_guard self-test: ok (%d cases)" % cases)
    return 0


def main(argv):
    if "--self-test" in argv:
        return self_test()
    mode = argv[1] if len(argv) > 1 else "base"
    if mode not in ("base", "tester", "readonly", "clerk"):
        print("agent_guard: unknown mode " + mode, file=sys.stderr)
        return 1
    try:
        event = json.load(sys.stdin)
    except (ValueError, OSError) as e:
        print("agent_guard: unreadable hook input (" + type(e).__name__ + "); call allowed", file=sys.stderr)
        return 0
    reason = decide(mode, event.get("tool_name", ""), event.get("tool_input"), event.get("cwd"), os.path.expanduser("~"))
    if reason is None:
        return 0
    print("Refused by the project agent guard (" + mode + "): " + reason, file=sys.stderr)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
