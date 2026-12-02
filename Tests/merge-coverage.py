"""Fails when the merge-expression channel list and the hadEvents list drift apart.

Both lists are hand-written inside `MergeEvents`, and they had already drifted by 22 channels plus `Hediffs`: a
frame carrying only one of the missing channels was discarded whole, taking that one-shot event with it. A comment
cannot enforce that invariant, so this test compares the two lists literally.
"""

from __future__ import annotations

import io
import pathlib
import re
import sys

SOURCE = pathlib.Path(__file__).resolve().parents[1] / "Source" / "AuthoritativeReplica.cs"
lines = io.open(SOURCE, encoding="utf-8-sig").read().splitlines()

start = next(i for i, line in enumerate(lines) if "var hadEvents" in line)
end = next(i for i, line in enumerate(lines) if "if (!hadEvents) return newer" in line)
merged_start = next(i for i, line in enumerate(lines) if "return newer with" in line)
merged_end = next(i for i, line in enumerate(lines) if "HistoryEvents = historyEvents" in line)

had = {name.lower() for name in re.findall(r"older\.([A-Za-z]+)", "\n".join(lines[start:end]))}
assigned = {name.lower() for name in
            re.findall(r"\b([A-Za-z]+) = ", "\n".join(lines[merged_start:merged_end + 1]))}
# Locals, markers and the channels handled by their own dedicated blocks above the `with` expression.
skip = {"autoslaughter", "have", "gone", "created", "removed", "zones", "zonesremoved"}

missing = sorted(assigned - had - skip)
if missing:
    print("MISSING from hadEvents: " + ", ".join(missing))
    sys.exit(1)
print(f"merge coverage ok: {len(assigned - skip)} merged channels all tested by hadEvents")
