#!/usr/bin/env python3
"""Validate calc task YAML files against management/schemas/task.schema.json.

Mechanism, not discipline: a malformed or invalid-status task file is rejected
the moment it is written (PostToolUse hook), on push (pre-push hook), and in CI.

Usage:
    validate-tasks.py [FILE ...]      # default: all management/tasks/*.yaml

Exit codes: 0 = all valid (warnings allowed), 1 = at least one error.

Uses `jsonschema` for full schema validation when available; otherwise falls
back to a built-in structural check covering the same hard rules. Soft style
checks (Given/When/Then, runnable observable) always run as warnings.
"""
from __future__ import annotations

import glob
import json
import os
import re
import sys

try:
    import yaml
except ImportError:
    print("ERROR: PyYAML not installed. `pip install pyyaml`", file=sys.stderr)
    sys.exit(1)


class _StrDateLoader(yaml.SafeLoader):
    """SafeLoader that keeps ISO dates as strings (e.g. 2026-06-13).

    By default PyYAML resolves `2026-06-13` to a datetime.date, which then fails
    the string-typed date checks here and in jsonschema. Dropping the timestamp
    implicit resolver keeps such scalars as plain strings.
    """


_StrDateLoader.yaml_implicit_resolvers = {
    ch: [(tag, rx) for (tag, rx) in resolvers if tag != "tag:yaml.org,2002:timestamp"]
    for ch, resolvers in yaml.SafeLoader.yaml_implicit_resolvers.items()
}

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCHEMA_PATH = os.path.join(ROOT, "management", "schemas", "task.schema.json")

REQUIRED = [
    "id", "title", "status", "priority", "created", "phase", "dependencies",
    "observable", "behaviors", "scope", "definition_of_done", "complexity",
    "estimated_effort",
]
STATUS = {"backlog", "planned", "in_progress", "review", "done", "blocked"}
COMPLEXITY = {"low", "medium", "high"}
ID_RE = re.compile(r"^P[1-5]-\d{3}$")
DATE_RE = re.compile(r"^\d{4}-\d{2}-\d{2}$")
PHASE_RE = re.compile(r"^P[1-5]: .+")
GWT_RE = re.compile(r"^\s*given\b.*\bwhen\b.*\bthen\b", re.IGNORECASE)

errors: list[str] = []
warnings: list[str] = []


def err(f: str, msg: str) -> None:
    errors.append(f"{f}: {msg}")


def warn(f: str, msg: str) -> None:
    warnings.append(f"{f}: {msg}")


def manual_check(f: str, doc: dict) -> None:
    base = os.path.basename(f)
    for key in REQUIRED:
        if key not in doc:
            err(f, f"missing required field '{key}'")

    tid = doc.get("id")
    if tid is not None:
        if not (isinstance(tid, str) and ID_RE.match(tid)):
            err(f, f"id '{tid}' must match P<1-5>-NNN")
        elif base != f"{tid}.yaml":
            err(f, f"filename must be '{tid}.yaml' (id is '{tid}')")

    if (s := doc.get("status")) is not None and s not in STATUS:
        err(f, f"status '{s}' not one of {sorted(STATUS)}")
    if (p := doc.get("priority")) is not None and not (isinstance(p, int) and 1 <= p <= 5):
        err(f, f"priority '{p}' must be an integer 1-5")
    if (c := doc.get("created")) is not None and not (isinstance(c, str) and DATE_RE.match(c)):
        err(f, f"created '{c}' must be YYYY-MM-DD")
    if (ph := doc.get("phase")) is not None and not (isinstance(ph, str) and PHASE_RE.match(ph)):
        err(f, f"phase '{ph}' must look like 'P1: Core Calculator'")
    if (cx := doc.get("complexity")) is not None and cx not in COMPLEXITY:
        err(f, f"complexity '{cx}' not one of {sorted(COMPLEXITY)}")

    deps = doc.get("dependencies")
    if deps is not None:
        if not isinstance(deps, list):
            err(f, "dependencies must be a list")
        else:
            for d in deps:
                if not (isinstance(d, str) and ID_RE.match(d)):
                    err(f, f"dependency '{d}' must match P<1-5>-NNN")

    bh = doc.get("behaviors")
    if bh is not None:
        if not isinstance(bh, list):
            err(f, "behaviors must be a list")
        else:
            if not (4 <= len(bh) <= 10):
                err(f, f"behaviors count {len(bh)} outside required 4-10")
            for b in bh:
                if not isinstance(b, str):
                    err(f, "each behavior must be a string")
                elif not GWT_RE.match(b):
                    warn(f, f"behavior not in Given/When/Then form: {b[:60]!r}")

    dod = doc.get("definition_of_done")
    if dod is not None and (not isinstance(dod, list) or len(dod) < 1):
        err(f, "definition_of_done must be a non-empty list")

    obs = doc.get("observable")
    if isinstance(obs, str) and re.search(r"\b(all )?tests pass\b", obs, re.IGNORECASE):
        warn(f, "observable looks like a quality gate ('tests pass'), not a runnable command")

    if doc.get("status") == "done":
        for k in ("completed_date", "verified_by"):
            if k not in doc:
                err(f, f"status is 'done' but '{k}' is missing")


def main() -> int:
    files = sys.argv[1:] or sorted(glob.glob(os.path.join(ROOT, "management", "tasks", "*.yaml")))
    files = [f for f in files if not f.endswith(".gitkeep")]
    if not files:
        print("validate-tasks: no task files yet — nothing to validate.")
        return 0

    schema = None
    validator = None
    try:
        import jsonschema  # type: ignore
        with open(SCHEMA_PATH) as fh:
            schema = json.load(fh)
        validator = jsonschema.Draft202012Validator(schema)
    except Exception:
        validator = None  # fall back to manual checks only

    for f in files:
        try:
            with open(f) as fh:
                doc = yaml.load(fh, Loader=_StrDateLoader)
        except yaml.YAMLError as e:
            err(f, f"YAML parse error: {e}")
            continue
        if not isinstance(doc, dict):
            err(f, "top-level document must be a mapping")
            continue

        if validator is not None:
            for e in sorted(validator.iter_errors(doc), key=lambda e: list(e.path)):
                loc = "/".join(str(p) for p in e.path) or "(root)"
                err(f, f"schema: {loc}: {e.message}")
        manual_check(f, doc)

    for w in warnings:
        print(f"WARN  {w}")
    for e in errors:
        print(f"ERROR {e}", file=sys.stderr)

    n = len(files)
    if errors:
        print(f"\nvalidate-tasks: FAIL — {len(errors)} error(s) across {n} file(s).", file=sys.stderr)
        return 1
    print(f"validate-tasks: OK — {n} file(s) valid"
          + (f", {len(warnings)} warning(s)." if warnings else "."))
    return 0


if __name__ == "__main__":
    sys.exit(main())
