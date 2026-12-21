"""Fail closed without echoing private values. Run from the repository root."""
import os
import re
import subprocess
import sys

def git(*args):
    return subprocess.check_output(["git", *args])

def refuse(reason):
    sys.exit("Privacy check blocked publication (" + reason + "). Use GitHub noreply and redact personal data.")

def identity(line):
    address = line.strip().split(b"@")[-1].lower()
    if address not in (b"users.noreply.github.com", b"noreply.github.com", b"github.com", b"example.com", b"localhost"):
        refuse("author or committer address")

email = re.compile(rb"[\w.+-]{1,70}@([\w.-]+\.[a-z]{2,})\b", re.I)
home = re.compile(rb"(?:[a-z]:[\\/]+users|/home|/users)[\\/]+([\w.-]+)", re.I)
local = [os.environ.get(k, "").lower().encode() for k in ("USERNAME", "COMPUTERNAME")]
def content(data, message=False):
    data = data.lower()
    for v in local:
        if len(v) >= 4 and v not in (b"runner", b"admin", b"root", b"user", b"ubuntu", b"developer", b"build", b"owner", b"local", b"docker"):
            if v in data and re.search(rb"(?<![\w-])" + re.escape(v) + rb"(?![\w-])", data):
                refuse("local account or computer name")
    if b"@" in data:
        for match in email.finditer(data):
            domain = match[1]
            if domain in (b"users.noreply.github.com", b"noreply.github.com", b"example.com", b"example.org", b"example.net"):
                continue
            if message and match[0] in (b"noreply@" + b"anthropic.com", b"noreply@" + b"openai.com"):
                continue
            if domain in (b"gmail.com", b"outlook.com", b"hotmail.com", b"yahoo.com", b"icloud.com", b"proton.me") or message:
                refuse("personal email")
    if b"users" in data or b"/home/" in data:
        for m in home.finditer(data):
            if m[1] not in (b"test", b"example", b"runner", b"user", b"username", b"public", b"player"):
                refuse("home folder")
    if re.search(rb"7656119\d{10}|discord(?:app)?\.com/api/webhooks/\d{16,}/[\w-]{25,}|github_pat_\w{30,}|gh[pousr]_\w{30,}", data):
        refuse("identifier or token")
    if b":\\" in data or b":/" in data:
        if re.search(rb"\b[a-z]:[\\/]+sm-reimpl\b", data):
            refuse("local project path")

def additions(diff):
    for line in diff.splitlines():
        if line.startswith(b"+"):
            content(line[1:])

def metadata(*refs):
    for record in git("log", "--format=%ae%x00%ce%x00%B%x00%x00", *refs).split(b"\0\0"):
        if record.strip():
            author, committer, body = record.strip().split(b"\0", 2)
            identity(author)
            identity(committer)
            content(body, True)

def main():
    mode = sys.argv[1]
    if mode == "commit":
        for role in ("AUTHOR", "COMMITTER"):
            identity(git("var", "GIT_" + role + "_IDENT").split(b"<")[-1].split(b">")[0])
        additions(git("diff", "--cached", "--no-ext-diff", "--no-textconv", "-U0"))
    elif mode == "message":
        with open(sys.argv[2], "rb") as stream:
            content(stream.read(), True)
    elif mode == "push":
        for line in sys.stdin:
            _, oid, ref, old = line.split()
            if not oid.strip("0"):
                continue
            content(ref.encode())
            if git("cat-file", "-t", oid).strip() == b"tag":
                content(git("cat-file", "tag", oid), True)
            target = git("rev-parse", "--verify", oid + "^{commit}").strip().decode()
            if "private" not in sys.argv:
                metadata(target)
            base = ["^" + old] if old.strip("0") and not subprocess.call(
                ["git", "cat-file", "-e", old], stderr=subprocess.DEVNULL) else ["--not", "--remotes=" + sys.argv[2]]
            if "private" in sys.argv:
                metadata(target, *base)
            additions(git("log", "-p", "--diff-merges=first-parent", "--format=", "--no-ext-diff", "--no-textconv", "-U0", target, *base))
    elif mode == "release":
        metadata(sys.argv[2])
        for role in ("AUTHOR", "COMMITTER"):
            identity(git("var", "GIT_" + role + "_IDENT").split(b"<")[-1].split(b">")[0])
    else:
        refuse("invalid check mode")

if __name__ == "__main__":
    main()
