#!/usr/bin/env python3
"""Generate (or check freshness of) editors/vscode/syntaxes/calc.tmLanguage.json
from the live Calc.Core registries (BuiltinFunctions.cs, HigherOrderFunctions.cs,
Constants.cs, and units.tsv) so the TextMate grammar never drifts from the binary.

Usage:
  python3 scripts/gen-vscode-grammar.py          # write grammar
  python3 scripts/gen-vscode-grammar.py --check  # exit 1 if stale
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BUILTINS_CS = ROOT / "src" / "Calc.Core" / "Functions" / "BuiltinFunctions.cs"
HIGHER_ORDER_CS = ROOT / "src" / "Calc.Core" / "Functions" / "HigherOrderFunctions.cs"
CONSTANTS_CS = ROOT / "src" / "Calc.Core" / "Functions" / "Constants.cs"
UNITS_TSV = ROOT / "src" / "Calc.Core" / "Units" / "units.tsv"
OUTPUT_PATH = ROOT / "editors" / "vscode" / "syntaxes" / "calc.tmLanguage.json"

SI_PREFIXES = ["da", "T", "G", "M", "k", "h", "d", "c", "m", "µ", "n", "p"]


def extract_builtins() -> list[str]:
    text = BUILTINS_CS.read_text(encoding="utf-8")
    table_match = re.search(
        r"private static readonly IReadOnlyDictionary<string,\s*Func<.*?>>\s*Table\s*=\s*new Dictionary<.*?>\s*\{(.*?)\n\s*\};",
        text,
        re.DOTALL,
    )
    if not table_match:
        raise RuntimeError(f"Could not locate BuiltinFunctions.Table in {BUILTINS_CS}")
    names = re.findall(r'\["([A-Za-z_][A-Za-z0-9_]*)"\]\s*=', table_match.group(1))
    return sorted(set(names), key=lambda s: (-len(s), s))


def extract_higher_order() -> list[str]:
    text = HIGHER_ORDER_CS.read_text(encoding="utf-8")
    m = re.search(r"new HashSet<string>\([^)]*\)\s*\{([^}]*)\}", text)
    if not m:
        raise RuntimeError(f"Could not locate HigherOrderFunctions.All in {HIGHER_ORDER_CS}")
    names = re.findall(r'"([A-Za-z_][A-Za-z0-9_]*)"', m.group(1))
    return sorted(set(names), key=lambda s: (-len(s), s))


def extract_constants() -> list[str]:
    text = CONSTANTS_CS.read_text(encoding="utf-8")
    names = re.findall(r'\["([A-Za-z_][A-Za-z0-9_]*)"\]\s*=', text)
    return sorted(set(names), key=lambda s: (-len(s), s))


def extract_units() -> list[str]:
    names: list[str] = []
    for raw_line in UNITS_TSV.read_text(encoding="utf-8").splitlines():
        line = raw_line.strip()
        if not line or line.startswith("#"):
            continue
        unit_name = line.split("\t", 1)[0].strip()
        if unit_name:
            names.append(unit_name)
    return sorted(set(names), key=lambda s: (-len(s), s))


def alt(words: list[str]) -> str:
    return "|".join(re.escape(w) for w in words)


def build_grammar() -> dict:
    builtins = extract_builtins()
    higher_order = extract_higher_order()
    all_funcs = sorted(set(builtins) | set(higher_order), key=lambda s: (-len(s), s))
    constants = extract_constants()
    units = extract_units()

    # Built-in unit atom: exact catalog name OR SI prefix + catalog name (excluding offset scales).
    prefixable_units = [u for u in units if u not in ("degC", "degF", "deltaC", "deltaF")]
    unit_atom = (
        f"(?:{alt(units)}|(?:{alt(SI_PREFIXES)})(?:{alt(prefixable_units)}))"
    )
    # Compound unit expression after `=>`, `withUnit`, or a numeric literal.
    # Matches atoms like `m`, `km/h`, `kg*m/s^2`, `µs`, or custom unit identifiers after `=>`/`withUnit`.
    compound_known_unit = (
        rf"{unit_atom}(?:\^\-?\d+)?(?:\s*[*/]\s*{unit_atom}(?:\^\-?\d+)?)*"
    )
    compound_any_unit = (
        r"[A-Za-zµ][A-Za-z0-9_µ]*(?:\^\-?\d+)?(?:\s*[*/]\s*[A-Za-zµ][A-Za-z0-9_µ]*(?:\^\-?\d+)?)*"
    )

    return {
        "$schema": "https://raw.githubusercontent.com/martinring/tmlanguage/master/tmlanguage.json",
        "name": "Calc",
        "scopeName": "source.calc",
        "fileTypes": ["calc"],
        "firstLineMatch": r"^#!calc\b",
        "patterns": [
            {"include": "#pragma"},
            {"include": "#comments"},
            {"include": "#directives"},
            {"include": "#strings"},
            {"include": "#declarations"},
            {"include": "#unit-forms"},
            {"include": "#numbers-with-units"},
            {"include": "#numbers"},
            {"include": "#keywords"},
            {"include": "#constants"},
            {"include": "#builtins"},
            {"include": "#operators"},
            {"include": "#punctuation"},
            {"include": "#placeholder"},
        ],
        "repository": {
            "pragma": {
                "name": "meta.preprocessor.pragma.calc",
                "match": r"^(#!calc)\b(.*)$",
                "captures": {
                    "1": {"name": "keyword.control.directive.pragma.calc"},
                    "2": {"name": "string.unquoted.pragma.calc"},
                },
            },
            "comments": {
                "name": "comment.line.number-sign.calc",
                "match": r"#.*$",
            },
            "directives": {
                "name": "meta.directive.calc",
                "match": r"^(\s*)(:(?:precision|angle|base))\b(.*)$",
                "captures": {
                    "2": {"name": "keyword.control.directive.calc"},
                    "3": {
                        "patterns": [
                            {"include": "#comments"},
                            {
                                "name": "constant.language.directive-arg.calc",
                                "match": r"\b(?:rad|deg|grad)\b",
                            },
                            {"include": "#numbers"},
                        ]
                    },
                },
            },
            "strings": {
                "name": "string.quoted.double.calc",
                "begin": '"',
                "end": '"',
                "patterns": [
                    {
                        "name": "constant.character.escape.calc",
                        "match": r"\\.",
                    }
                ],
            },
            "declarations": {
                "patterns": [
                    {
                        "name": "meta.definition.unit.calc",
                        "match": r"^(\s*)(unit)\s+([A-Za-zµ][A-Za-z0-9_µ]*)\s*(=)",
                        "captures": {
                            "2": {"name": "keyword.declaration.unit.calc"},
                            "3": {"name": "entity.name.type.unit.calc"},
                            "4": {"name": "keyword.operator.assignment.calc"},
                        },
                    },
                    {
                        "name": "meta.definition.function.calc",
                        "match": r"^(\s*)(let)\s+([A-Za-z_][A-Za-z0-9_]*)((?:\s+[A-Za-z_][A-Za-z0-9_]*)+)\s*(=)",
                        "captures": {
                            "2": {"name": "keyword.declaration.let.calc"},
                            "3": {"name": "entity.name.function.calc"},
                            "4": {
                                "patterns": [
                                    {
                                        "name": "variable.parameter.calc",
                                        "match": r"\b[A-Za-z_][A-Za-z0-9_]*\b",
                                    }
                                ]
                            },
                            "5": {"name": "keyword.operator.assignment.calc"},
                        },
                    },
                    {
                        "name": "meta.definition.variable.calc",
                        "match": r"^(\s*)(let)\s+([A-Za-z_][A-Za-z0-9_]*)\s*(=)",
                        "captures": {
                            "2": {"name": "keyword.declaration.let.calc"},
                            "3": {"name": "variable.other.binding.calc"},
                            "4": {"name": "keyword.operator.assignment.calc"},
                        },
                    },
                    {
                        "name": "meta.import.load.calc",
                        "match": r"^(\s*)(load)\b",
                        "captures": {
                            "2": {"name": "keyword.control.import.calc"},
                        },
                    },
                ]
            },
            "unit-forms": {
                "patterns": [
                    {
                        "name": "meta.unit-conversion.calc",
                        "match": rf"(=>)\s*({compound_any_unit})",
                        "captures": {
                            "1": {"name": "keyword.operator.conversion.calc"},
                            "2": {"patterns": [{"include": "#unit-expression"}]},
                        },
                    },
                    {
                        "name": "meta.with-unit.calc",
                        "match": rf"\b(withUnit)\s+({compound_any_unit})",
                        "captures": {
                            "1": {"name": "keyword.other.with-unit.calc"},
                            "2": {"patterns": [{"include": "#unit-expression"}]},
                        },
                    },
                ]
            },
            "unit-expression": {
                "patterns": [
                    {
                        "name": "keyword.operator.unit.calc",
                        "match": r"[*/^]",
                    },
                    {
                        "name": "constant.numeric.integer.exponent.calc",
                        "match": r"-?\d+",
                    },
                    {
                        "name": "support.type.unit.calc",
                        "match": r"[A-Za-zµ][A-Za-z0-9_µ]*",
                    },
                ]
            },
            "numbers-with-units": {
                "match": rf"(\b\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)\s+({compound_known_unit})(?![A-Za-z0-9_µ])",
                "captures": {
                    "1": {"patterns": [{"include": "#numbers"}]},
                    "2": {"patterns": [{"include": "#unit-expression"}]},
                },
            },
            "numbers": {
                "patterns": [
                    {
                        "name": "constant.numeric.complex.calc",
                        "match": r"\b\d+(?:\.\d+)?(?:[eE][+-]?\d+)?[+-]\d+(?:\.\d+)?(?:[eE][+-]?\d+)?i\b|\b\d+(?:\.\d+)?(?:[eE][+-]?\d+)?i\b",
                    },
                    {
                        "name": "constant.numeric.hex.calc",
                        "match": r"\b0[xX][0-9a-fA-F_]+\b",
                    },
                    {
                        "name": "constant.numeric.binary.calc",
                        "match": r"\b0[bB][01_]+\b",
                    },
                    {
                        "name": "constant.numeric.octal.calc",
                        "match": r"\b0[oO][0-7_]+\b",
                    },
                    {
                        "name": "constant.numeric.float.calc",
                        "match": r"\b\d+\.\d+(?:[eE][+-]?\d+)?\b|\b\d+[eE][+-]?\d+\b",
                    },
                    {
                        "name": "constant.numeric.integer.calc",
                        "match": r"\b\d+\b",
                    },
                ]
            },
            "keywords": {
                "patterns": [
                    {
                        "name": "keyword.control.calc",
                        "match": r"\b(?:if|then|else|for|in)\b",
                    },
                    {
                        "name": "keyword.declaration.let.calc",
                        "match": r"\blet\b",
                    },
                    {
                        "name": "constant.language.boolean.calc",
                        "match": r"\b(?:true|false)\b",
                    },
                    {
                        "name": "constant.language.nan.calc",
                        "match": r"\bNaN\b",
                    },
                ]
            },
            "constants": {
                "name": "constant.language.math.calc",
                "match": rf"\b(?:{alt(constants)})\b",
            },
            "builtins": {
                "name": "support.function.builtin.calc",
                "match": rf"\b(?:{alt(all_funcs)})\b",
            },
            "operators": {
                "patterns": [
                    {
                        "name": "keyword.operator.pipeline.calc",
                        "match": r"\|>",
                    },
                    {
                        "name": "keyword.operator.conversion.calc",
                        "match": r"=>",
                    },
                    {
                        "name": "storage.type.function.arrow.calc",
                        "match": r"->",
                    },
                    {
                        "name": "keyword.operator.range.calc",
                        "match": r"\.\.",
                    },
                    {
                        "name": "keyword.operator.elementwise.calc",
                        "match": r"\.[+\-*/^]",
                    },
                    {
                        "name": "punctuation.accessor.calc",
                        "match": r"\.",
                    },
                    {
                        "name": "keyword.operator.comparison.calc",
                        "match": r"==|!=|<=|>=|<|>",
                    },
                    {
                        "name": "keyword.operator.logical.calc",
                        "match": r"&&|\|\||!",
                    },
                    {
                        "name": "keyword.operator.uncertainty.calc",
                        "match": r"\+-|±",
                    },
                    {
                        "name": "keyword.operator.arithmetic.calc",
                        "match": r"[+\-*/^%]",
                    },
                    {
                        "name": "keyword.operator.assignment.calc",
                        "match": r"=",
                    },
                ]
            },
            "punctuation": {
                "patterns": [
                    {
                        "name": "punctuation.separator.statement.calc",
                        "match": r";",
                    },
                    {
                        "name": "punctuation.separator.comma.calc",
                        "match": r",",
                    },
                    {
                        "name": "punctuation.separator.colon.calc",
                        "match": r":",
                    },
                    {
                        "name": "punctuation.section.braces.calc",
                        "match": r"[{}]",
                    },
                    {
                        "name": "punctuation.section.brackets.calc",
                        "match": r"[\[\]]",
                    },
                    {
                        "name": "punctuation.section.parens.calc",
                        "match": r"[()]",
                    },
                ]
            },
            "placeholder": {
                "name": "variable.language.placeholder.calc",
                "match": r"(?<![A-Za-z0-9_])_(?![A-Za-z0-9_])",
            },
        },
    }


def main(argv: list[str]) -> int:
    check = "--check" in argv
    grammar = build_grammar()
    rendered = json.dumps(grammar, indent=2, ensure_ascii=False) + "\n"

    if check:
        if not OUTPUT_PATH.exists():
            print(f"gen-vscode-grammar: missing {OUTPUT_PATH}", file=sys.stderr)
            return 1
        existing = OUTPUT_PATH.read_text(encoding="utf-8").replace("\r\n", "\n")
        if existing != rendered:
            print(
                f"gen-vscode-grammar: {OUTPUT_PATH} is out of date; run python3 scripts/gen-vscode-grammar.py",
                file=sys.stderr,
            )
            return 1
        print(f"gen-vscode-grammar: fresh ({OUTPUT_PATH.relative_to(ROOT)})")
        return 0

    OUTPUT_PATH.parent.mkdir(parents=True, exist_ok=True)
    OUTPUT_PATH.write_text(rendered, encoding="utf-8", newline="\n")
    print(f"gen-vscode-grammar: wrote {OUTPUT_PATH.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main(sys.argv[1:]))
