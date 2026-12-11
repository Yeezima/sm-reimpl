"""classic-ui-1210 M1 review repairs: compares the failures of two UI self-test logs (client --ui-selftest --log <file>), by the whole message.

A check that fails on a branch is only "known" when the baseline (origin/main) fails it with the same words: the same check failing for a
different reason (another measurement, "no compact text" instead of a gap) counts as changed, which a comparison by check name alone missed
(the Armoury card captions in M1: same name, different failure). Lines are "SELFTEST FAIL <name> - <detail>"; the name is the text before the
first " - ", used only to tell a changed failure from a new one.

usage: python -I selftest_compare.py <baseline.log> <candidate.log> [--numbers]
  --numbers   treat every number in a detail as equal (for checks whose figures move run to run; off by default: exact words)
Prints new, changed and fixed failures; exit code 1 when there is a new or changed failure, 0 otherwise.
"""
import argparse
import re
import sys
from collections import Counter

PREFIX = 'SELFTEST FAIL '


def failures(path, numbers):
    out = []
    with open(path, encoding='utf-8', errors='replace') as f:
        for line in f:
            at = line.find(PREFIX)
            if at < 0:
                continue
            msg = line[at + len(PREFIX):].rstrip('\r\n')
            if numbers:
                msg = re.sub(r'-?\d+(\.\d+)?', '#', msg)
            out.append(msg)
    return out


def name_of(msg):
    return msg.split(' - ', 1)[0]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('baseline')
    ap.add_argument('candidate')
    ap.add_argument('--numbers', action='store_true')
    a = ap.parse_args()
    base, cand = Counter(failures(a.baseline, a.numbers)), Counter(failures(a.candidate, a.numbers))
    extra = cand - base       # failures (with their words) the candidate has and the baseline does not
    gone = base - cand        # the baseline's failures the candidate no longer has in those words
    gone_names = Counter(name_of(m) for m in gone.elements())
    new, changed = [], []
    for m in extra.elements():
        n = name_of(m)
        if gone_names[n] > 0:
            gone_names[n] -= 1
            was = next(g for g in gone.elements() if name_of(g) == n)
            gone[was] -= 1
            changed.append((m, was))
        else:
            new.append(m)
    fixed = list((+gone).elements())
    print(f'baseline {sum(base.values())} failures, candidate {sum(cand.values())}: {len(new)} new, {len(changed)} changed, {len(fixed)} fixed')
    for m in new:
        print('NEW      ' + m)
    for m, was in changed:
        print('CHANGED  ' + m)
        print('    was  ' + was)
    for m in fixed:
        print('FIXED    ' + m)
    return 1 if new or changed else 0


if __name__ == '__main__':
    sys.exit(main())
