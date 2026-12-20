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
            (python -I <tree>/.claude/hooks/agent_guard.py --self-test). Write/Edit never land in any git work tree or
            the user's Claude settings folder: the reviewer and the architect write only to their notes folder, which
            must lie under an allowed root (a folder with a side-session-notes segment, %LOCALAPPDATA%/sm-reimpl/tmp,
            or the temp folder); a lock file, pc-line state or a Startup folder elsewhere is refused.
  clerk     base, and no shell at all: every Bash and PowerShell call, and every tool other than Read, Grep, Glob,
            Write, Edit and MultiEdit, is refused (the lead runs commands such as state_trim.py table). Write/Edit land
            only on data files of the agent-coordination checkout, judged on the resolved real path (no link, no hard
            link): state/status/<name>.json, state/drafts/**/<name>.md or .json (no operations, decisions, .claude or
            dot segment) and state/lead.md. Since nothing runs, a file the clerk writes is never executed by the clerk.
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


def _is_guard_self_test(words, cwd):
    """python -I <sm-reimpl tree>/.claude/hooks/agent_guard.py --self-test, exactly."""
    if len(words) != 4 or words[1] != "-I" or words[3] != "--self-test":
        return False
    path = words[2] if os.path.isabs(words[2]) else os.path.join(cwd or os.getcwd(), words[2])
    path = os.path.abspath(path)
    hooks = os.path.dirname(path)
    root = os.path.dirname(os.path.dirname(hooks))
    return (os.path.basename(path) == "agent_guard.py" and os.path.basename(hooks) == "hooks"
            and os.path.basename(os.path.dirname(hooks)) == ".claude" and os.path.isfile(path)
            and os.path.exists(os.path.join(root, ".git")) and os.path.isfile(os.path.join(root, "SmReimpl.slnx")))


def readonly_command_reason(command, cwd=None):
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
        if _is_guard_self_test(words, cwd):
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


CLERK_READ_TOOLS = {"Read", "Grep", "Glob"}
CLERK_DATA_EXT = (".md", ".json")
CLERK_BAD_DRAFT_SEGMENTS = {"operations", "decisions", ".claude", ".git"}


def is_coordination_tree(root):
    """The agent-coordination checkout: a git work tree with state/lead.md and operations/dispatch/dispatch.py."""
    return (os.path.exists(os.path.join(root, ".git")) and os.path.isfile(os.path.join(root, "state", "lead.md"))
            and os.path.isfile(os.path.join(root, "operations", "dispatch", "dispatch.py")))


def clerk_write_reason(target, cwd):
    """None when the clerk may write target: a data file at state/status/<name>.json, state/drafts/**/<name>.md|json
    or state/lead.md of the coordination checkout, judged on the resolved real path; else why it is refused."""
    refused = ("clerk: write only data files in the agent-coordination checkout (state/status/<name>.json, "
               "state/drafts/**.md or .json, state/lead.md)")
    if not target:
        return refused
    raw = target if os.path.isabs(target) else os.path.join(cwd or os.getcwd(), target)
    name = os.path.basename(raw)
    if ":" in os.path.splitdrive(raw)[1] or name != name.rstrip(". ") or not name.lower().endswith(CLERK_DATA_EXT):
        return refused + "; " + (name or target) + " is not a plain .md or .json name"
    real = os.path.realpath(raw)
    if os.path.normcase(real) != os.path.normcase(os.path.abspath(raw)):
        return refused + "; the path goes through a link"
    if os.path.isfile(real) and os.stat(real).st_nlink > 1:
        return refused + "; the file is a hard link"
    root = work_tree_root(real)
    if root is None or not is_coordination_tree(root):
        return refused
    parts = [s.lower() for s in re.split(r"[\\/]", os.path.relpath(real, root))]
    ext = os.path.splitext(parts[-1])[1]
    if parts == ["state", "lead.md"]:
        return None
    if len(parts) == 3 and parts[:2] == ["state", "status"] and ext == ".json":
        return None
    if len(parts) >= 3 and parts[:2] == ["state", "drafts"] and not any(
            p in CLERK_BAD_DRAFT_SEGMENTS or p.startswith(".") for p in parts[2:]):
        return None
    return refused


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
        if tool in ("Write", "Edit", "MultiEdit"):
            return clerk_write_reason(target, cwd)
        if tool in CLERK_READ_TOOLS:
            return None
        return ("clerk: no shell and no other tools (Read, Grep, Glob, and Write/Edit of data files only); "
                "the lead runs commands such as state_trim.py table")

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
        return readonly_command_reason(str(tool_input.get("command") or ""), cwd)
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

        for mode in ("base", "tester", "readonly"):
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
        for mode in ("base", "tester", "readonly"):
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

        # clerk: data files (.md/.json) at fixed places in the coordination checkout, no shell at all (review-1 F1:
        # a script written under state/drafts/ or the notes folder could then be run; with no shell nothing runs).
        for d in (os.path.join(coord, "operations", "dispatch"), os.path.join(coord, "state", "status", "dispatch"),
                  os.path.join(coord, "state", "drafts")):
            os.makedirs(d)
        for f in (os.path.join(coord, "operations", "dispatch", "dispatch.py"), os.path.join(coord, "state", "lead.md")):
            open(f, "w").close()

        def c(*parts):
            return os.path.join(coord, *parts)

        for ok in (c("state", "status", "process-overhaul-1220.json"), c("state", "status", "ship.json"),
                   c("state", "lead.md"), c("state", "drafts", "2026-12-20-x.md"),
                   c("state", "drafts", "lead64", "card-answers.json")):
            expect(True, "clerk", "Write", {"file_path": ok})
            expect(True, "clerk", "Edit", {"file_path": ok})
        expect(True, "clerk", "Write", {"file_path": "state/drafts/d.md"}, cwd=coord)
        expect(True, "clerk", "MultiEdit", {"file_path": c("state", "lead.md")})
        for bad in (c("state", "drafts", "operations", "state_trim.py"), c("state", "drafts", "x.py"),
                    c("state", "drafts", "x.ps1"), c("state", "drafts", "x.cmd"), c("state", "drafts", "x.sh"),
                    c("state", "drafts", "x.bat"), c("state", "status", "x.py"), c("state", "status", "x.md"),
                    c("state", "status", "dispatch", "attempts.json"), c("state", "status", "sub", "x.json"),
                    c("state", "drafts", "operations", "x.md"), c("state", "drafts", "decisions", "x.md"),
                    c("state", "drafts", ".claude", "settings.json"), c("state", "drafts", ".git", "x.json"),
                    c("state", "lead.md.py"), c("state", "lead.json"), c("state", "briefs", "b.md"),
                    c("state", "packets", "p.json"), c("state", "active-batches.md"),
                    c("operations", "state_trim.py"), c("operations", "clerk.md"), c("operations", "x.json"),
                    c("decisions", "2026-12-20-x.md"), c(".claude", "settings.json"), c(".git", "hooks", "pre-commit"),
                    c("state", "status", "..", "..", "operations", "x.md"), c("state", "drafts", "x.md:evil.py"),
                    c("state", "drafts", "x.md."), c("state", "drafts", "x.json "), c("state", "drafts", "x.md::$DATA"),
                    os.path.join(tmp, "elsewhere", "state", "drafts", "x.md"), note_file, os.path.join(notes, "x.py"),
                    game_file, os.path.join(repo, "state", "drafts", "x.md"), os.path.join(home, ".claude", "x.json")):
            expect(False, "clerk", "Write", {"file_path": bad})
        expect(False, "clerk", "NotebookEdit", {"notebook_path": c("state", "drafts", "x.ipynb")})
        expect(False, "clerk", "Write", {})
        # a hard link (or symbolic link) from a data name to another file is refused
        target = c("operations", "dispatch", "dispatch.py")
        hard = c("state", "drafts", "hard.md")
        try:
            os.link(target, hard)
        except (OSError, AttributeError):
            hard = None
        if hard:
            expect(False, "clerk", "Edit", {"file_path": hard})
        link = c("state", "drafts", "linked")
        try:
            os.symlink(c("operations"), link, target_is_directory=True)
        except (OSError, NotImplementedError):
            link = None
        if link:
            expect(False, "clerk", "Write", {"file_path": os.path.join(link, "x.md")})
        # write-then-run: whatever was written, no shell runs it
        for cwd in (coord, c("state", "drafts"), notes, repo, tmp):
            for cmd in ("python -I operations/state_trim.py table", "python -I state/drafts/operations/state_trim.py table",
                        "python -I " + shlex.quote(os.path.join(notes, "x.py")), "git --no-pager status", "git status",
                        "dir", "ls", "echo ok", ""):
                expect(False, "clerk", "Bash", {"command": cmd}, cwd=cwd)
                expect(False, "clerk", "PowerShell", {"command": cmd}, cwd=cwd)
        for tool, inp in (("mcp__terminal__run_in_terminal", {"command": "git status", "cwd": coord}),
                          ("mcp__files__write", {"path": c("state", "drafts", "x.md")}), ("Agent", {"prompt": "x"}),
                          ("Task", {"prompt": "x"}), ("Skill", {"skill": "x"}), ("WebFetch", {"url": "https://x"})):
            expect(False, "clerk", tool, inp)
        for tool, inp in (("Read", {"file_path": c("operations", "lead-protocol.md")}),
                          ("Read", {"file_path": game_file}), ("Grep", {"pattern": "UPDATE", "path": coord}),
                          ("Glob", {"pattern": "state/status/*.json", "path": coord})):
            expect(True, "clerk", tool, inp)
        expect(False, "clerk", "Read", {"file_path": os.path.join(repo, "config", "local.json")})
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
