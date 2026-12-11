"""PreToolUse guard for the project's agents (.claude/agents/*.md, audit item 9, 2026-12-11).

A seatbelt on top of the briefs, not a hard gate: Claude Code runs it before each tool call of an agent whose
frontmatter names it, and exit code 2 refuses the call (the reason goes back to the agent). If Python is missing the
hook fails open, so the hard rules in CLAUDE.md and the worker rules still apply in full.

Modes (first argument):
  base      every agent: no tool call may name config/local.json (it holds live tokens; CLAUDE.md hard rules).
  tester    base, and Write/Edit never land in an sm-reimpl checkout or worktree (testers report defects; product and
            test code go back to the developer, lead protocol section 9.1). Notes, evidence and agent-coordination
            status files stay writable.
  readonly  base, and Bash runs only read-only git commands (no shell operators), and Write/Edit never land in any
            git work tree or the user's Claude settings folder: the reviewer and the architect write only to their
            notes folder.

python -I agent_guard.py --self-test   runs the built-in cases and prints "agent_guard self-test: ok (N cases)".
"""

import json
import os
import re
import shlex
import sys

LOCAL_JSON = re.compile(r"(?<![\w.-])local\.json(?![\w.-])", re.IGNORECASE)
SHELL_OPERATORS = re.compile(r"[;&|<>`\r\n]|\$\(")
WRITE_TOOLS = {"Write", "Edit", "MultiEdit", "NotebookEdit"}
PATH_KEYS = ("file_path", "notebook_path", "path", "glob", "pattern")

# Read-only git: subcommand -> extra check of its arguments (None: any arguments except the always-refused ones).
ALWAYS_REFUSED_ARGS = ("--output", "--ext-diff", "-O", "--open-files-in-pager", "--exec", "--upload-pack", "--receive-pack")
BRANCH_LIST_FLAGS = {"--list", "-l", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at"}
BRANCH_WRITE_FLAGS = {"-d", "-D", "--delete", "-m", "-M", "--move", "-c", "-C", "--copy", "-f", "--force", "-u",
                      "--set-upstream-to", "--unset-upstream", "--edit-description", "-t", "--track", "--no-track"}


def _branch_ok(args):
    if any(a.split("=", 1)[0] in BRANCH_WRITE_FLAGS for a in args):
        return False
    positional = [a for a in args if not a.startswith("-")]
    return not positional or any(a.split("=", 1)[0] in BRANCH_LIST_FLAGS for a in args)


def _tag_ok(args):
    positional = [a for a in args if not a.startswith("-")]
    list_flags = {"-l", "--list", "--contains", "--no-contains", "--merged", "--no-merged", "--points-at", "-n"}
    if any(a.split("=", 1)[0] in {"-d", "--delete", "-a", "-s", "-u", "-f", "--force", "-m", "-F"} for a in args):
        return False
    return not positional or any(a.split("=", 1)[0] in list_flags for a in args)


READONLY_GIT = {
    "status": None, "diff": None, "log": None, "show": None, "rev-parse": None, "rev-list": None, "ls-files": None,
    "ls-tree": None, "grep": None, "blame": None, "merge-base": None, "cat-file": None, "describe": None,
    "shortlog": None, "name-rev": None, "range-diff": None, "show-ref": None, "for-each-ref": None, "diff-tree": None,
    "show-branch": None, "whatchanged": None, "cherry": None,
    "branch": _branch_ok,
    "tag": _tag_ok,
    "worktree": lambda a: a[:1] == ["list"],
    "stash": lambda a: a[:1] in (["list"], ["show"]),
    "remote": lambda a: all(x in ("-v", "--verbose") for x in a),
}


def readonly_git_reason(command):
    """None when the command is a single read-only git command, else the reason it is refused."""
    if SHELL_OPERATORS.search(command):
        return "only a single git command, without ; & | < > ` $( or a line break"
    try:
        words = shlex.split(command, posix=True)
    except ValueError:
        return "the command could not be parsed"
    if not words or os.path.basename(words[0]).lower() not in ("git", "git.exe"):
        return "only read-only git commands are allowed here (git status, diff, log, show, grep, ...)"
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
        if a.split("=", 1)[0] in ALWAYS_REFUSED_ARGS or (a.startswith("-O") and sub == "grep"):
            return "git " + sub + " " + a + " writes a file or runs a program"
    check = READONLY_GIT[sub]
    if check is not None and not check(args):
        return "git " + sub + " is allowed only in its listing form"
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


def decide(mode, tool, tool_input, cwd, home):
    """None to allow, else the reason for refusing."""
    tool_input = tool_input if isinstance(tool_input, dict) else {}
    texts = [str(tool_input.get(k)) for k in PATH_KEYS if tool_input.get(k)]
    if tool in ("Bash", "PowerShell"):
        texts.append(str(tool_input.get("command") or ""))
    if any(LOCAL_JSON.search(t) for t in texts):
        return "config/local.json holds live tokens: never open, read, grep, copy or name it (CLAUDE.md hard rules)"
    if mode == "base":
        return None

    target = tool_input.get("file_path") or tool_input.get("notebook_path")
    if tool in WRITE_TOOLS and target:
        path = target if os.path.isabs(target) else os.path.join(cwd or os.getcwd(), target)
        if mode == "tester" and is_sm_reimpl_tree(path):
            return ("testers do not edit an sm-reimpl checkout: report the defect, the developer changes product and "
                    "test code (lead protocol section 9.1); write notes and evidence outside the repository")
        if mode == "readonly":
            if work_tree_root(path) is not None:
                return "read-only role: write only to your notes folder, never inside a git work tree"
            if home and under(path, os.path.join(home, ".claude")):
                return "read-only role: the Claude settings folder is not a notes folder"
    if mode == "readonly" and tool == "Bash":
        return readonly_git_reason(str(tool_input.get("command") or ""))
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
        for d in (os.path.join(repo, ".git"), os.path.join(coord, ".git"), notes, os.path.join(home, ".claude")):
            os.makedirs(d)
        open(os.path.join(repo, "SmReimpl.slnx"), "w").close()
        game_file = os.path.join(repo, "src", "A.cs")
        status_file = os.path.join(coord, "state", "status", "x.json")
        note_file = os.path.join(notes, "review.md")

        def expect(allowed, mode, tool, inp):
            nonlocal cases
            cases += 1
            got = decide(mode, tool, inp, tmp, home)
            if (got is None) != allowed:
                raise AssertionError("case %d: %s %s %r -> %r" % (cases, mode, tool, inp, got))

        for mode in ("base", "tester", "readonly"):
            expect(False, mode, "Read", {"file_path": os.path.join(repo, "config", "local.json")})
            expect(False, mode, "Bash", {"command": "type config\\local.json"})
            expect(False, mode, "Grep", {"pattern": "token", "path": "config/local.json"})
            expect(True, mode, "Read", {"file_path": os.path.join(repo, "config", "local.example.json")})
        expect(True, "base", "Write", {"file_path": game_file})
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
        expect(False, "readonly", "PowerShell", {"command": "git status"})
        for ok in ("git status", "git -C ../x log --oneline -20", "git diff a36134e99..HEAD -- src",
                   "git show HEAD:docs/commands.md", "git grep -n Foo -- '*.cs'", "git branch -a",
                   "git branch --contains HEAD", "git worktree list", "git --no-pager log -1 --format='%H %s'",
                   "git merge-base origin/main HEAD", "git tag --list", "git remote -v"):
            expect(True, "readonly", "Bash", {"command": ok})
        for bad in ("git commit -m x", "git checkout main", "git reset --hard", "git push", "git fetch",
                    "git stash", "git branch -D x", "git branch newbranch", "git tag v1", "git worktree add x",
                    "git log | head", "git status; rm -rf x", "git diff > out.txt", "git diff --output=x",
                    "git -c core.pager=evil log", "git grep -Ovim x", "git log $(whoami)", "ls", "rm x",
                    "git status && git push", "git remote add x y", "git stash drop"):
            expect(False, "readonly", "Bash", {"command": bad})
    print("agent_guard self-test: ok (%d cases)" % cases)
    return 0


def main(argv):
    if "--self-test" in argv:
        return self_test()
    mode = argv[1] if len(argv) > 1 else "base"
    if mode not in ("base", "tester", "readonly"):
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
