#!/usr/bin/env python3
"""
Generate a standalone, visually polished HTML5 version of docs/USER_GUIDE.md.

Zero external dependencies (Python 3 stdlib only). Optionally invokes a `calc`
(or `cmdcalc`) binary to render live inline SVG plot illustrations embedded in
the Plotting & Monte Carlo chapter.

Usage:
  python scripts/gen-user-guide-html.py
  python scripts/gen-user-guide-html.py --out docs/USER_GUIDE.html --calc-bin C:\\tools\\cmdcalc\\cmdcalc.exe
"""

from __future__ import annotations

import argparse
import html
import os
import re
import shutil
import subprocess
import sys
import tempfile
from dataclasses import dataclass, field
from pathlib import Path
from typing import List, Optional, Tuple


# ---------------------------------------------------------------------------
# Sidebar grouping for USER_GUIDE.md H2 chapters
# ---------------------------------------------------------------------------

SECTION_GROUPS: List[Tuple[str, List[str]]] = [
    ("Getting Started", [
        "running-calc",
        "numbers-and-literals",
        "operators-and-precedence",
        "booleans-and-comparisons",
    ]),
    ("Language Core", [
        "bindings-let-and-ans",
        "conditionals",
        "functions",
        "lambdas",
        "pipelines-records-and-closures",
    ]),
    ("Units & Constants", [
        "units",
        "physical-constants-phys",
    ]),
    ("Collections & Statistics", [
        "vectors-and-matrices",
        "ranges-and-construction",
        "higher-order-functions-and-comprehensions",
        "statistics-and-probability",
    ]),
    ("Scientific Computing", [
        "complex-special-and-bitwise-math",
        "numerical-calculus-roots-and-odes",
        "advanced-linear-algebra-polynomials-and-fft",
        "automatic-differentiation-and--uncertainty",
        "monte-carlo-simulation-and-plotting",
    ]),
    ("Output, I/O & Tooling", [
        "output-formats-and-notebooks",
        "data-import-csv--tsv--json",
        "batch-mode-and-pipelines",
        "the-repl",
        "editor-integration-vs-code--lsp",
        "configuration",
    ]),
    ("Reference", [
        "function-reference",
        "errors-and-exit-codes",
        "cli-flag-reference",
        "not-yet-supported",
    ]),
]


# ---------------------------------------------------------------------------
# Calc syntax highlighting
# ---------------------------------------------------------------------------

CALC_KEYWORDS = {
    "let", "if", "then", "else", "for", "in", "unit", "load", "true", "false",
    "NaN", "withUnit", "and", "or",
}

CALC_CONSTANTS = {"pi", "tau", "e", "phi", "ans", "phys"}

CALC_BUILTINS = {
    "sqrt", "cbrt", "abs", "sign", "floor", "ceil", "round", "trunc", "fract",
    "sin", "cos", "tan", "asin", "acos", "atan", "atan2", "hypot",
    "sinh", "cosh", "tanh", "asinh", "acosh", "atanh",
    "exp", "ln", "log", "log10", "log2", "logb",
    "clamp", "lerp", "gcd", "lcm", "rem", "mod",
    "bitAnd", "bitOr", "bitXor", "bitNot", "shl", "shr", "popcount",
    "factorial", "nCr", "nPr",
    "re", "im", "conj", "arg", "polar",
    "gamma", "lgamma", "erf", "erfc", "beta",
    "toK", "toCelsius", "toFahrenheit",
    "transpose", "conjTranspose", "ctranspose", "det", "inv", "norm", "dot",
    "cross", "solve", "trace", "diag", "outer", "hstack", "vstack", "submatrix",
    "qr", "chol", "lstsq", "eigvals", "eig", "svd", "pinv", "rank", "cond",
    "zeros", "ones", "identity", "linspace",
    "shape", "length", "first", "last", "reverse", "take", "drop", "sort",
    "unique", "zip", "flatten", "contains", "keys",
    "map", "filter", "reduce", "zipWith", "sortBy",
    "sum", "mean", "count", "min", "max", "median", "variance", "stdev",
    "nansum", "nanmean", "nanmedian", "nanstdev", "any", "all",
    "percentile", "quantile", "iqr", "cov", "corr", "cumsum", "diff", "weightedMean",
    "normPdf", "normCdf", "normInv", "binomPmf", "poissonPmf", "tCdf",
    "randSeed", "rand", "randUniform", "randNorm",
    "deriv", "deriv2", "grad", "integrate", "trapz",
    "root", "minimize", "fsolve", "rk4", "rk4Trace", "ode",
    "autodiff", "adGrad", "adJacobian", "pm", "nominal", "uncertainty", "relErr",
    "polyval", "polyder", "polyint", "polyroots", "polyfit",
    "fft", "ifft", "fftfreq", "convolve", "hann", "hamming",
    "plot", "plotXY", "plotMulti", "semilogx", "loglog", "hist", "bode", "saveSvg",
}

CALC_UNITS = {
    "mm", "cm", "m", "km", "nm", "pm", "µm", "um", "inch", "ft", "yard", "mile",
    "mg", "g", "kg", "tonne", "oz", "lb", "ton",
    "ms", "µs", "us", "ns", "s", "min", "h", "day", "week", "month", "year", "Hz", "kHz", "MHz", "GHz",
    "K", "degC", "degF", "deltaC", "deltaF",
    "mol", "mmol", "kmol",
    "mL", "L", "gal", "qt", "pt", "cup", "fl_oz",
    "mph", "knot",
    "N", "kN", "MN", "lbf", "kgf",
    "J", "kJ", "MJ", "cal", "kcal", "Wh", "kWh",
    "W", "kW", "MW", "hp",
    "Pa", "kPa", "MPa", "bar", "psi", "atm",
    "acre", "hectare",
    "B", "KB", "MB", "GB", "TB",
    "A", "mA", "C", "V", "mV", "kV", "Ohm", "kOhm", "MOhm", "F", "µF", "uF", "nF", "pF", "H", "mH", "µH",
    "rad", "deg", "grad", "fortnight", "min2",
}

CALC_TOKEN_RE = re.compile(
    r'(?P<comment>#[^\n]*)'
    r'|(?P<string>"(?:\\.|[^"\\])*")'
    r'|(?P<phys>phys\.[A-Za-z_][A-Za-z0-9_]*)'
    r'|(?P<number>(?:0x[0-9a-fA-F]+|0b[01]+|0o[0-7]+|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)(?:i\b)?)'
    r'|(?P<op>\|>|=>|->|\+-|±|\.\+|\.-|\.\*|\./|\.\^|\.\.|==|!=|<=|>=|&&|\|\||[+\-*/^%<>!=:])'
    r'|(?P<ident>[A-Za-z_µ][A-Za-z0-9_µ]*)'
)


def highlight_calc(code: str) -> str:
    """Syntax-highlight a calc expression or statement (HTML-escaped)."""
    out: List[str] = []
    pos = 0
    prev_kind = ""
    for m in CALC_TOKEN_RE.finditer(code):
        if m.start() > pos:
            out.append(html.escape(code[pos:m.start()]))
        kind = m.lastgroup or ""
        text = m.group(0)
        esc = html.escape(text)
        if kind == "comment":
            out.append(f'<span class="tok-com">{esc}</span>')
        elif kind == "string":
            out.append(f'<span class="tok-str">{esc}</span>')
        elif kind == "phys":
            out.append(f'<span class="tok-const">{esc}</span>')
        elif kind == "number":
            out.append(f'<span class="tok-num">{esc}</span>')
        elif kind == "op":
            cls = "tok-pipe" if text in ("|>", "=>", "->", "+-", "±") else "tok-op"
            out.append(f'<span class="{cls}">{esc}</span>')
        elif kind == "ident":
            if text in CALC_KEYWORDS:
                out.append(f'<span class="tok-kw">{esc}</span>')
            elif text in CALC_BUILTINS:
                out.append(f'<span class="tok-fn">{esc}</span>')
            elif text in CALC_UNITS and (
                prev_kind in ("number", "unit", "op_unit")
                or (len(text) > 1 and text not in CALC_CONSTANTS)
                or text in ("m", "s", "g", "K", "N", "J", "W", "V", "A", "C", "F", "H", "L", "B")
                and prev_kind in ("number", "op_unit", "unit")
            ):
                out.append(f'<span class="tok-unit">{esc}</span>')
                kind = "unit"
            elif text in CALC_CONSTANTS:
                out.append(f'<span class="tok-const">{esc}</span>')
            else:
                out.append(esc)
        else:
            out.append(esc)

        if kind == "op" and text in ("=>", "/", "*", "^"):
            prev_kind = "op_unit"
        else:
            prev_kind = kind
        pos = m.end()

    if pos < len(code):
        out.append(html.escape(code[pos:]))
    return "".join(out)


def highlight_console(code: str) -> str:
    """Highlight terminal / REPL console sessions."""
    lines_out: List[str] = []
    for raw in code.splitlines():
        esc = html.escape(raw)
        if raw.startswith("$ "):
            lines_out.append(f'<span class="tok-prompt">$</span> <span class="tok-cmd">{html.escape(raw[2:])}</span>')
        elif re.match(r'^calc(?:\([^)]*\))?>\s*', raw):
            m = re.match(r'^(calc(?:\([^)]*\))?>\s*)(.*)$', raw)
            assert m is not None
            prompt, rest = m.group(1), m.group(2)
            if rest.startswith(":"):
                rest_html = f'<span class="tok-kw">{html.escape(rest)}</span>'
            else:
                rest_html = highlight_calc(rest)
            lines_out.append(f'<span class="tok-prompt">{html.escape(prompt)}</span>{rest_html}')
        elif raw.startswith("Error["):
            lines_out.append(f'<span class="tok-err">{esc}</span>')
        elif raw.startswith("Warning["):
            lines_out.append(f'<span class="tok-warn">{esc}</span>')
        elif raw.lstrip().startswith("hint:"):
            lines_out.append(f'<span class="tok-hint">{esc}</span>')
        elif raw.lstrip().startswith("^") and set(raw.strip()) <= {"^"}:
            lines_out.append(f'<span class="tok-err">{esc}</span>')
        else:
            lines_out.append(f'<span class="tok-out">{esc}</span>')
    return "\n".join(lines_out)


def highlight_bash(code: str) -> str:
    """Highlight bash command snippets with optional inline `#=>` outputs."""
    rows: List[str] = []
    for raw in code.splitlines():
        if "#=>" in raw:
            left, right = raw.split("#=>", 1)
            right_clean = right.strip()
            rows.append(
                f'<div class="code-row">'
                f'<span class="code-expr"><span class="tok-cmd">{html.escape(left.rstrip())}</span></span>'
                f'<span class="code-result" title="Output"><span class="res-arrow">⇒</span>{html.escape(right_clean)}</span>'
                f'</div>'
            )
        elif raw.lstrip().startswith("#"):
            rows.append(f'<div class="code-row code-comment-row"><span class="tok-com">{html.escape(raw)}</span></div>')
        elif "#" in raw and not raw.lstrip().startswith("#"):
            # Split trailing comment outside quotes
            m = re.match(r'^((?:[^"#]|"[^"]*"|\'[^\']*\')*?)(\s+#.*)$', raw)
            if m:
                cmd, com = m.group(1), m.group(2)
                rows.append(
                    f'<div class="code-row"><span class="code-expr">'
                    f'<span class="tok-cmd">{html.escape(cmd)}</span>'
                    f'<span class="tok-com">{html.escape(com)}</span>'
                    f'</span></div>'
                )
            else:
                rows.append(f'<div class="code-row"><span class="code-expr"><span class="tok-cmd">{html.escape(raw)}</span></span></div>')
        else:
            rows.append(f'<div class="code-row"><span class="code-expr"><span class="tok-cmd">{html.escape(raw)}</span></span></div>')
    return "".join(rows)


def highlight_toml(code: str) -> str:
    out: List[str] = []
    for raw in code.splitlines():
        if re.match(r'^\s*\[[^\]]+\]\s*$', raw):
            out.append(f'<span class="tok-kw">{html.escape(raw)}</span>')
        elif "=" in raw:
            k, rest = raw.split("=", 1)
            com = ""
            if "#" in rest:
                val, com = rest.split("#", 1)
                com = f'<span class="tok-com">#{html.escape(com)}</span>'
            else:
                val = rest
            val_esc = html.escape(val)
            if '"' in val:
                val_html = f'<span class="tok-str">{val_esc}</span>'
            else:
                val_html = f'<span class="tok-num">{val_esc}</span>'
            out.append(f'<span class="tok-fn">{html.escape(k)}</span><span class="tok-op">=</span>{val_html}{com}')
        else:
            out.append(html.escape(raw))
    return "\n".join(out)


def render_calc_block(code: str) -> Tuple[str, str]:
    """
    Render a `.calc` fenced block with aligned `#=>` output pills.
    Returns (inner_html, clean_copy_text).
    """
    rows: List[str] = []
    copy_lines: List[str] = []
    has_results = any("#=>" in line for line in code.splitlines())

    for raw in code.splitlines():
        if not raw.strip():
            rows.append('<div class="code-row code-blank-row">&nbsp;</div>')
            copy_lines.append("")
            continue

        if raw.lstrip().startswith("#"):
            rows.append(
                f'<div class="code-row code-comment-row">'
                f'<span class="tok-com">{html.escape(raw)}</span></div>'
            )
            copy_lines.append(raw)
            continue

        if "#=>" in raw:
            expr_part, res_part = raw.split("#=>", 1)
            expr_clean = expr_part.rstrip()
            copy_lines.append(expr_clean)

            # Check for a trailing comment after the result (e.g. `#=> 255   # hexadecimal`)
            trailing_comment = ""
            m_com = re.search(r'\s{2,}(#.*)$', res_part)
            if m_com:
                res_text = res_part[:m_com.start()].strip()
                trailing_comment = m_com.group(1).strip()
            else:
                res_text = res_part.strip()

            note_html = (
                f' <span class="res-note">{html.escape(trailing_comment)}</span>'
                if trailing_comment
                else ""
            )
            rows.append(
                f'<div class="code-row has-result">'
                f'<span class="code-expr">{highlight_calc(expr_clean)}</span>'
                f'<span class="code-result"><span class="res-arrow">⇒</span>'
                f'<span class="res-val">{html.escape(res_text)}</span>{note_html}</span>'
                f'</div>'
            )
        else:
            copy_lines.append(raw)
            rows.append(
                f'<div class="code-row">'
                f'<span class="code-expr">{highlight_calc(raw)}</span>'
                f'</div>'
            )

    grid_cls = "calc-rows with-results" if has_results else "calc-rows"
    return f'<div class="{grid_cls}">{"".join(rows)}</div>', "\n".join(copy_lines).strip()


# ---------------------------------------------------------------------------
# Slug & Inline Markdown rendering
# ---------------------------------------------------------------------------

def github_slug(text: str) -> str:
    """Generate GitHub-compatible heading anchor ID matching USER_GUIDE.md TOC."""
    plain = re.sub(r'`([^`]*)`', r'\1', text)
    plain = re.sub(r'[*_~]', '', plain)
    plain = plain.lower().strip()
    out: List[str] = []
    for ch in plain:
        if ch.isalnum() or ch in ("-", "_"):
            # Skip non-ASCII symbols like ± so "and ± uncertainty" -> "and--uncertainty"
            if ch.isascii():
                out.append(ch)
        elif ch == " ":
            out.append("-")
    return "".join(out)


INLINE_RE = re.compile(
    r'(?P<code>`[^`]+`)'
    r'|(?P<link>\[(?P<ltext>[^\]]+)\]\((?P<lurl>[^)]+)\))'
    r'|(?P<bold>\*\*(?P<btext>[^*]+)\*\*)'
    r'|(?P<italic>(?<!\*)\*(?!\*)(?P<itext>[^*]+)\*(?!\*))'
)


def render_inline(text: str) -> str:
    out: List[str] = []
    pos = 0
    for m in INLINE_RE.finditer(text):
        if m.start() > pos:
            out.append(html.escape(text[pos:m.start()]))
        if m.group("code"):
            inner = m.group("code")[1:-1]
            out.append(f'<code>{html.escape(inner)}</code>')
        elif m.group("link"):
            ltext = render_inline(m.group("ltext"))
            lurl = m.group("lurl")
            ext = ' target="_blank" rel="noopener"' if lurl.startswith(("http://", "https://")) else ""
            out.append(f'<a href="{html.escape(lurl, quote=True)}"{ext}>{ltext}</a>')
        elif m.group("bold"):
            out.append(f'<strong>{render_inline(m.group("btext"))}</strong>')
        elif m.group("italic"):
            out.append(f'<em>{render_inline(m.group("itext"))}</em>')
        pos = m.end()
    if pos < len(text):
        out.append(html.escape(text[pos:]))
    return "".join(out)


# ---------------------------------------------------------------------------
# Live SVG generation via cmdcalc / calc
# ---------------------------------------------------------------------------

def strip_svg_style(svg_text: str) -> str:
    """Remove embedded <style> block so page CSS themes the SVG cleanly."""
    cleaned = re.sub(r'<style>.*?</style>\s*', '', svg_text, flags=re.DOTALL)
    # Ensure responsive scaling via viewBox (remove fixed width/height attributes)
    cleaned = re.sub(r'\s+width="720"\s+height="420"', '', cleaned, count=1)
    return cleaned.strip()


def generate_live_svgs(calc_bin: Optional[str]) -> List[Tuple[str, str, str, str]]:
    """
    Generate real SVG plots from calc_bin.
    Returns list of (title, caption, expr, svg_markup).
    """
    candidates = []
    if calc_bin:
        candidates.append(calc_bin)
    candidates.extend([
        r"C:\tools\cmdcalc\cmdcalc.exe",
        shutil.which("cmdcalc") or "",
        shutil.which("calc") or "",
    ])

    exe: Optional[str] = None
    for cand in candidates:
        if not cand or not os.path.isfile(cand):
            continue
        # Never accidentally invoke Windows Calculator!
        if os.path.normcase(cand).endswith(os.path.normcase(r"\system32\calc.exe")):
            continue
        exe = cand
        break

    if not exe:
        return []

    specs = [
        (
            "Damped Harmonic Oscillation",
            "plot (t -> exp(-0.4 * (t / 1 s)) * cos(2 * pi * (t / 1 s))) (0 s) (4 s)",
            "Unit-bearing time axis [s] with automatic zero line and grid ticks.",
        ),
        (
            "Monte Carlo Tolerance Stack-Up (1,000 trials)",
            "let _s = randSeed 42; hist (randNorm 1000 (25 mm) (0.05 mm)) 15",
            "Deterministic Xoshiro256** normal sample carrying millimeter units [mm].",
        ),
        (
            "RC Low-Pass Filter Bode Plot (R = 1 kΩ, C = 1 µF)",
            "let H f = 1 / (1 + (0+1i) * 2 * pi * f * (1 kOhm) * (1 µF)); bode H (10 Hz) (10000 Hz)",
            "Two-panel logarithmic frequency response: Magnitude (dB) and unwrapped Phase (deg).",
        ),
    ]

    results: List[Tuple[str, str, str, str]] = []
    with tempfile.TemporaryDirectory(prefix="calc-guide-svg-") as tmp:
        for idx, (title, expr, caption) in enumerate(specs):
            svg_path = Path(tmp) / f"plot_{idx}.svg"
            posix_path = svg_path.as_posix()
            # Wrap expression cleanly to capture plot in `p` then saveSvg
            if ";" in expr:
                prefix, last = expr.rsplit(";", 1)
                full_expr = f'{prefix}; let _p = {last.strip()}; saveSvg "{posix_path}" _p'
            else:
                full_expr = f'let _p = {expr}; saveSvg "{posix_path}" _p'
            proc = subprocess.run(
                [exe, "-e", full_expr],
                capture_output=True,
                text=True,
                timeout=30,
            )
            if proc.returncode == 0 and svg_path.is_file():
                raw_svg = svg_path.read_text(encoding="utf-8")
                results.append((title, caption, expr, strip_svg_style(raw_svg)))
    return results


def render_svg_gallery(svgs: List[Tuple[str, str, str, str]]) -> str:
    if not svgs:
        return ""
    cards: List[str] = []
    for idx, (title, caption, expr, markup) in enumerate(svgs):
        wide = " plot-card-wide" if idx == 2 else ""
        cards.append(
            f'<figure class="plot-card{wide}">'
            f'  <div class="plot-card-head">'
            f'    <span class="plot-card-title">{html.escape(title)}</span>'
            f'    <span class="plot-card-badge">Live SVG</span>'
            f'  </div>'
            f'  <div class="plot-svg-wrap">{markup}</div>'
            f'  <figcaption>'
            f'    <div class="plot-caption">{html.escape(caption)}</div>'
            f'    <code class="plot-expr">{highlight_calc(expr)}</code>'
            f'  </figcaption>'
            f'</figure>'
        )
    return (
        '<div class="plot-gallery-section">'
        '  <div class="plot-gallery-label">Rendered directly by <code>calc</code> (native light &amp; dark SVG)</div>'
        f'  <div class="plot-gallery">{"".join(cards)}</div>'
        '</div>'
    )


# ---------------------------------------------------------------------------
# Markdown -> Structured Sections Parser
# ---------------------------------------------------------------------------

@dataclass
class Section:
    id: str
    title: str
    body_html: List[str] = field(default_factory=list)
    subsections: List[Tuple[str, str]] = field(default_factory=list)


def split_table_row(line: str) -> List[str]:
    stripped = line.strip()
    if stripped.startswith("|"):
        stripped = stripped[1:]
    if stripped.endswith("|"):
        stripped = stripped[:-1]
    # Handle escaped \| inside cells
    cells = re.split(r'(?<!\\)\|', stripped)
    return [c.replace(r'\|', '|').strip() for c in cells]


def render_table(
    headers: List[str],
    rows: List[List[str]],
    section_id: str,
) -> str:
    is_exit_codes = headers == ["Code", "Meaning"]
    is_fn_ref = section_id == "function-reference" and headers == ["Group", "Functions"]
    is_unit_cat = section_id == "units" and headers == ["Category", "Units"]

    extra_controls = ""
    table_id_attr = ""
    if is_fn_ref:
        table_id_attr = ' id="fn-ref-table"'
        extra_controls = (
            '<div class="table-filter-bar">'
            '  <input type="search" id="fn-filter" class="table-filter-input" '
            'placeholder="Filter 170+ functions (e.g. svd, norm, ode, fft, erf)..." '
            'aria-label="Filter built-in functions" />'
            '  <span class="table-filter-count" id="fn-filter-count"></span>'
            '</div>'
        )

    th_html = "".join(f"<th>{render_inline(h)}</th>" for h in headers)
    tr_html_list: List[str] = []

    for row in rows:
        tds: List[str] = []
        for idx, cell in enumerate(row):
            if is_exit_codes and idx == 0:
                code_num = cell.strip().strip("`")
                badge_cls = {
                    "0": "exit-ok",
                    "2": "exit-parse",
                    "3": "exit-runtime",
                    "4": "exit-io",
                    "5": "exit-timeout",
                    "130": "exit-sigint",
                }.get(code_num, "exit-other")
                tds.append(f'<td><span class="exit-badge {badge_cls}">{html.escape(code_num)}</span></td>')
            elif is_fn_ref and idx == 1:
                # Render space-separated backticked functions as neat chips
                chips = re.sub(
                    r'`([^`]+)`',
                    lambda m: f'<code class="fn-chip">{html.escape(m.group(1))}</code>',
                    cell,
                )
                # Preserve parenthetical notes like (base-10)
                chips = re.sub(r'(\([^)]+\))', r'<span class="fn-note">\1</span>', chips)
                tds.append(f'<td class="fn-chips-cell">{chips}</td>')
            elif is_unit_cat and idx == 1:
                chips = " ".join(
                    f'<code class="unit-chip">{html.escape(u.strip())}</code>'
                    for u in cell.split(",")
                    if u.strip()
                )
                tds.append(f'<td class="unit-chips-cell">{chips}</td>')
            else:
                tds.append(f"<td>{render_inline(cell)}</td>")
        tr_html_list.append(f'<tr>{"".join(tds)}</tr>')

    return (
        f'{extra_controls}'
        f'<div class="table-wrap"><table class="doc-table"{table_id_attr}>'
        f'<thead><tr>{th_html}</tr></thead>'
        f'<tbody>{"".join(tr_html_list)}</tbody>'
        f'</table></div>'
    )


def render_code_card(lang: str, code: str) -> str:
    lang_norm = (lang or "calc").strip().lower()
    badge_label = {
        "calc": "calc",
        "bash": "shell",
        "console": "terminal",
        "toml": "config.toml",
        "": "calc",
    }.get(lang_norm, lang_norm)

    if lang_norm in ("calc", ""):
        inner_html, copy_text = render_calc_block(code)
        body_cls = "code-body code-body-calc"
    elif lang_norm == "bash":
        inner_html = f'<div class="calc-rows">{highlight_bash(code)}</div>'
        copy_text = "\n".join(line.split("#=>")[0].rstrip() for line in code.splitlines()).strip()
        body_cls = "code-body code-body-bash"
    elif lang_norm == "console":
        inner_html = f'<pre class="code-pre"><code>{highlight_console(code)}</code></pre>'
        copy_text = code.strip()
        body_cls = "code-body code-body-console"
    elif lang_norm == "toml":
        inner_html = f'<pre class="code-pre"><code>{highlight_toml(code)}</code></pre>'
        copy_text = code.strip()
        body_cls = "code-body code-body-toml"
    else:
        inner_html = f'<pre class="code-pre"><code>{html.escape(code)}</code></pre>'
        copy_text = code.strip()
        body_cls = "code-body"

    copy_attr = html.escape(copy_text, quote=True)
    return (
        f'<div class="code-card" data-lang="{html.escape(badge_label)}">'
        f'  <div class="code-card-bar">'
        f'    <span class="code-lang-pill">{html.escape(badge_label)}</span>'
        f'    <button type="button" class="copy-btn" data-copy="{copy_attr}" aria-label="Copy code">'
        f'      <span class="copy-label">Copy</span>'
        f'    </button>'
        f'  </div>'
        f'  <div class="{body_cls}">{inner_html}</div>'
        f'</div>'
    )


def parse_user_guide(md_text: str, svg_gallery_html: str) -> Tuple[str, str, str, List[Section]]:
    """
    Parse docs/USER_GUIDE.md into:
      (doc_title, intro_html, scope_callout_html, sections)
    Skips the Markdown `## Contents` TOC (replaced by the interactive sidebar).
    """
    lines = md_text.replace("\r\n", "\n").split("\n")
    doc_title = "calc — User Guide"
    intro_parts: List[str] = []
    scope_callout = ""
    sections: List[Section] = []
    current: Optional[Section] = None
    in_contents_toc = False

    i = 0
    n = len(lines)

    while i < n:
        line = lines[i]
        stripped = line.strip()

        # H1 title
        if line.startswith("# ") and not sections and current is None:
            doc_title = line[2:].strip()
            i += 1
            continue

        # H2 section
        if line.startswith("## "):
            title = line[3:].strip()
            sid = github_slug(title)
            if sid == "contents":
                in_contents_toc = True
                current = None
                i += 1
                continue
            in_contents_toc = False
            current = Section(id=sid, title=title)
            sections.append(current)
            i += 1
            continue

        if in_contents_toc:
            i += 1
            continue

        # Skip horizontal rules (section cards already create clean separation)
        if stripped == "---":
            i += 1
            continue

        # Blank line
        if not stripped:
            i += 1
            continue

        # H3 subsection
        if line.startswith("### ") and current is not None:
            sub_title = line[4:].strip()
            sub_id = github_slug(sub_title)
            current.subsections.append((sub_id, sub_title))
            current.body_html.append(
                f'<h3 id="{html.escape(sub_id)}" class="sub-heading">'
                f'{render_inline(sub_title)}'
                f'<a class="anchor-link" href="#{html.escape(sub_id)}" aria-label="Link to section">#</a>'
                f'</h3>'
            )
            i += 1
            continue

        # Fenced code block
        if line.startswith("```"):
            lang = line[3:].strip()
            i += 1
            code_lines: List[str] = []
            while i < n and not lines[i].startswith("```"):
                code_lines.append(lines[i])
                i += 1
            if i < n:
                i += 1  # consume closing ```
            card = render_code_card(lang, "\n".join(code_lines))
            if current is not None:
                current.body_html.append(card)
                # Insert live SVG gallery right after the plotting code block
                if (
                    current.id == "monte-carlo-simulation-and-plotting"
                    and "saveSvg" in "\n".join(code_lines)
                    and svg_gallery_html
                ):
                    current.body_html.append(svg_gallery_html)
            else:
                intro_parts.append(card)
            continue

        # Blockquote (callout)
        if line.startswith(">"):
            bq_lines: List[str] = []
            while i < n and lines[i].startswith(">"):
                bq_lines.append(lines[i][1:].lstrip())
                i += 1
            bq_text = " ".join(bq_lines).strip()
            kind = "note"
            if "Windows note" in bq_text:
                kind = "tip"
            elif "Scope" in bq_text:
                kind = "scope"
            callout_html = (
                f'<aside class="callout callout-{kind}">'
                f'<p>{render_inline(bq_text)}</p>'
                f'</aside>'
            )
            if current is None:
                scope_callout = callout_html
            else:
                current.body_html.append(callout_html)
            continue

        # Markdown table
        if (
            line.startswith("|")
            and i + 1 < n
            and re.match(r'^\|[\s:|-]+\|?\s*$', lines[i + 1].strip())
        ):
            headers = split_table_row(line)
            i += 2  # skip header + separator
            trows: List[List[str]] = []
            while i < n and lines[i].strip().startswith("|"):
                trows.append(split_table_row(lines[i]))
                i += 1
            tbl_html = render_table(headers, trows, current.id if current else "")
            if current is not None:
                current.body_html.append(tbl_html)
            else:
                intro_parts.append(tbl_html)
            continue

        # Unordered list
        if line.startswith("- "):
            items: List[str] = []
            while i < n and (lines[i].startswith("- ") or (lines[i].startswith("  ") and items)):
                if lines[i].startswith("- "):
                    items.append(lines[i][2:].strip())
                else:
                    items[-1] += " " + lines[i].strip()
                i += 1
            li_html = "".join(f"<li>{render_inline(item)}</li>" for item in items)
            ul_html = f'<ul class="doc-list">{li_html}</ul>'
            if current is not None:
                current.body_html.append(ul_html)
            else:
                intro_parts.append(ul_html)
            continue

        # Paragraph
        para_lines: List[str] = []
        while (
            i < n
            and lines[i].strip()
            and not lines[i].startswith(("# ", "## ", "### ", "```", ">", "- ", "|"))
            and lines[i].strip() != "---"
        ):
            para_lines.append(lines[i].strip())
            i += 1
        para_html = f'<p>{render_inline(" ".join(para_lines))}</p>'
        if current is not None:
            current.body_html.append(para_html)
        else:
            intro_parts.append(para_html)

    return doc_title, "\n".join(intro_parts), scope_callout, sections


# ---------------------------------------------------------------------------
# Full HTML5 Assembly
# ---------------------------------------------------------------------------

def build_sidebar_html(sections: List[Section]) -> str:
    by_id = {s.id: s for s in sections}
    placed = set()
    groups_html: List[str] = []

    for group_name, ids in SECTION_GROUPS:
        links: List[str] = []
        for sid in ids:
            sec = by_id.get(sid)
            if not sec:
                continue
            placed.add(sid)
            links.append(
                f'<li><a class="nav-link" href="#{html.escape(sec.id)}" data-section="{html.escape(sec.id)}">'
                f'{render_inline(sec.title)}</a></li>'
            )
        if links:
            groups_html.append(
                f'<div class="nav-group">'
                f'  <div class="nav-group-title">{html.escape(group_name)}</div>'
                f'  <ul class="nav-list">{"".join(links)}</ul>'
                f'</div>'
            )

    # Catch any future/unmapped H2 sections
    leftovers = [s for s in sections if s.id not in placed]
    if leftovers:
        links = [
            f'<li><a class="nav-link" href="#{html.escape(s.id)}" data-section="{html.escape(s.id)}">'
            f'{render_inline(s.title)}</a></li>'
            for s in leftovers
        ]
        groups_html.append(
            f'<div class="nav-group">'
            f'  <div class="nav-group-title">More</div>'
            f'  <ul class="nav-list">{"".join(links)}</ul>'
            f'</div>'
        )

    return "\n".join(groups_html)


def build_sections_html(sections: List[Section]) -> str:
    parts: List[str] = []
    for idx, sec in enumerate(sections, start=1):
        parts.append(
            f'<section class="doc-section" id="{html.escape(sec.id)}" data-title="{html.escape(sec.title.lower(), quote=True)}">'
            f'  <div class="section-header">'
            f'    <span class="section-num">{idx:02d}</span>'
            f'    <h2>{render_inline(sec.title)}'
            f'      <a class="anchor-link" href="#{html.escape(sec.id)}" aria-label="Link to section">#</a>'
            f'    </h2>'
            f'  </div>'
            f'  <div class="section-body">'
            f'    {"".join(sec.body_html)}'
            f'  </div>'
            f'</section>'
        )
    return "\n".join(parts)


HTML_STYLESHEET = r"""
:root {
  color-scheme: light;
  --bg: #f6f8fb;
  --bg-accent: radial-gradient(circle at 12% 0%, rgba(37, 99, 235, 0.08), transparent 44%),
               radial-gradient(circle at 90% 8%, rgba(15, 118, 110, 0.08), transparent 40%);
  --surface: #ffffff;
  --surface-alt: #f1f5f9;
  --surface-hover: #e8eef6;
  --sidebar-bg: #ffffff;
  --border: #e2e8f0;
  --border-strong: #cbd5e1;
  --text: #0f172a;
  --text-secondary: #334155;
  --text-muted: #64748b;
  --accent: #2563eb;
  --accent-hover: #1d4ed8;
  --accent-soft: rgba(37, 99, 235, 0.09);
  --teal: #0f766e;
  --teal-soft: rgba(15, 118, 110, 0.10);
  --code-bg: #f8fafc;
  --code-bar: #f1f5f9;
  --console-bg: #0f172a;
  --console-bar: #1e293b;
  --console-text: #e2e8f0;
  --shadow-sm: 0 1px 2px rgba(15, 23, 42, 0.05);
  --shadow-md: 0 8px 24px -10px rgba(15, 23, 42, 0.10), 0 2px 6px -2px rgba(15, 23, 42, 0.05);

  /* Syntax colors (light) */
  --tok-kw: #7c3aed;
  --tok-fn: #1d4ed8;
  --tok-num: #0369a1;
  --tok-str: #047857;
  --tok-unit: #b45309;
  --tok-const: #be185d;
  --tok-op: #475569;
  --tok-pipe: #0f766e;
  --tok-com: #64748b;

  /* Callouts */
  --note-bg: #eff6ff;
  --note-border: #3b82f6;
  --tip-bg: #ecfdf5;
  --tip-border: #10b981;
  --scope-bg: #f8fafc;
  --scope-border: #94a3b8;

  /* SVG Plot theme (light) */
  --svg-bg: #ffffff;
  --svg-frame: #fafbfc;
  --svg-frame-stroke: #cbd5e1;
  --svg-grid: #e2e8f0;
  --svg-zero: #94a3b8;
  --svg-tick: #475569;
  --svg-label: #1e293b;
  --svg-title: #0f172a;

  --mono: ui-monospace, SFMono-Regular, "Cascadia Code", "JetBrains Mono", Menlo, Monaco, Consolas, monospace;
  --sans: -apple-system, BlinkMacSystemFont, "Segoe UI", Inter, Roboto, Helvetica, Arial, sans-serif;
  --sidebar-w: 280px;
}

@media (prefers-color-scheme: dark) {
  :root[data-theme="auto"] {
    color-scheme: dark;
    --bg: #090e1a;
    --bg-accent: radial-gradient(circle at 12% 0%, rgba(59, 130, 246, 0.14), transparent 44%),
                 radial-gradient(circle at 88% 8%, rgba(45, 212, 191, 0.10), transparent 40%);
    --surface: #111827;
    --surface-alt: #182234;
    --surface-hover: #1f2c43;
    --sidebar-bg: #0d1424;
    --border: #1e293b;
    --border-strong: #334155;
    --text: #f1f5f9;
    --text-secondary: #cbd5e1;
    --text-muted: #94a3b8;
    --accent: #60a5fa;
    --accent-hover: #93c5fd;
    --accent-soft: rgba(96, 165, 250, 0.14);
    --teal: #2dd4bf;
    --teal-soft: rgba(45, 212, 191, 0.12);
    --code-bg: #0d1424;
    --code-bar: #162033;
    --console-bg: #070b14;
    --console-bar: #11192b;
    --console-text: #e2e8f0;
    --shadow-sm: 0 1px 2px rgba(0, 0, 0, 0.35);
    --shadow-md: 0 12px 28px -12px rgba(0, 0, 0, 0.55);

    --tok-kw: #c084fc;
    --tok-fn: #60a5fa;
    --tok-num: #38bdf8;
    --tok-str: #34d399;
    --tok-unit: #fbbf24;
    --tok-const: #f472b6;
    --tok-op: #94a3b8;
    --tok-pipe: #2dd4bf;
    --tok-com: #64748b;

    --note-bg: rgba(59, 130, 246, 0.12);
    --note-border: #60a5fa;
    --tip-bg: rgba(16, 185, 129, 0.12);
    --tip-border: #34d399;
    --scope-bg: rgba(148, 163, 184, 0.08);
    --scope-border: #475569;

    --svg-bg: #0d1424;
    --svg-frame: #111b2e;
    --svg-frame-stroke: #334155;
    --svg-grid: #1e293b;
    --svg-zero: #64748b;
    --svg-tick: #94a3b8;
    --svg-label: #e2e8f0;
    --svg-title: #f8fafc;
  }
}

:root[data-theme="dark"] {
  color-scheme: dark;
  --bg: #090e1a;
  --bg-accent: radial-gradient(circle at 12% 0%, rgba(59, 130, 246, 0.14), transparent 44%),
               radial-gradient(circle at 88% 8%, rgba(45, 212, 191, 0.10), transparent 40%);
  --surface: #111827;
  --surface-alt: #182234;
  --surface-hover: #1f2c43;
  --sidebar-bg: #0d1424;
  --border: #1e293b;
  --border-strong: #334155;
  --text: #f1f5f9;
  --text-secondary: #cbd5e1;
  --text-muted: #94a3b8;
  --accent: #60a5fa;
  --accent-hover: #93c5fd;
  --accent-soft: rgba(96, 165, 250, 0.14);
  --teal: #2dd4bf;
  --teal-soft: rgba(45, 212, 191, 0.12);
  --code-bg: #0d1424;
  --code-bar: #162033;
  --console-bg: #070b14;
  --console-bar: #11192b;
  --console-text: #e2e8f0;
  --shadow-sm: 0 1px 2px rgba(0, 0, 0, 0.35);
  --shadow-md: 0 12px 28px -12px rgba(0, 0, 0, 0.55);

  --tok-kw: #c084fc;
  --tok-fn: #60a5fa;
  --tok-num: #38bdf8;
  --tok-str: #34d399;
  --tok-unit: #fbbf24;
  --tok-const: #f472b6;
  --tok-op: #94a3b8;
  --tok-pipe: #2dd4bf;
  --tok-com: #64748b;

  --note-bg: rgba(59, 130, 246, 0.12);
  --note-border: #60a5fa;
  --tip-bg: rgba(16, 185, 129, 0.12);
  --tip-border: #34d399;
  --scope-bg: rgba(148, 163, 184, 0.08);
  --scope-border: #475569;

  --svg-bg: #0d1424;
  --svg-frame: #111b2e;
  --svg-frame-stroke: #334155;
  --svg-grid: #1e293b;
  --svg-zero: #64748b;
  --svg-tick: #94a3b8;
  --svg-label: #e2e8f0;
  --svg-title: #f8fafc;
}

* { box-sizing: border-box; }

html {
  scroll-behavior: smooth;
  scroll-padding-top: 24px;
}

body {
  margin: 0;
  background-color: var(--bg);
  background-image: var(--bg-accent);
  background-attachment: fixed;
  color: var(--text);
  font-family: var(--sans);
  font-size: 15px;
  line-height: 1.65;
  -webkit-font-smoothing: antialiased;
}

/* Layout shell */
.layout {
  display: flex;
  min-height: 100vh;
}

/* Sidebar */
.sidebar {
  position: fixed;
  top: 0;
  left: 0;
  bottom: 0;
  width: var(--sidebar-w);
  background: var(--sidebar-bg);
  border-right: 1px solid var(--border);
  display: flex;
  flex-direction: column;
  z-index: 40;
  transition: transform 0.22s ease;
}

.sidebar-top {
  padding: 18px 18px 14px;
  border-bottom: 1px solid var(--border);
}

.brand {
  display: flex;
  align-items: center;
  gap: 10px;
  text-decoration: none;
  color: var(--text);
  margin-bottom: 14px;
}

.brand-icon {
  width: 34px;
  height: 34px;
  border-radius: 9px;
  background: linear-gradient(135deg, #2563eb 0%, #0f766e 100%);
  color: #ffffff;
  display: grid;
  place-items: center;
  font-family: var(--mono);
  font-weight: 700;
  font-size: 16px;
  box-shadow: 0 4px 12px rgba(37, 99, 235, 0.28);
  flex-shrink: 0;
}

.brand-text {
  display: flex;
  flex-direction: column;
  line-height: 1.2;
}

.brand-name {
  font-weight: 700;
  font-size: 16px;
  letter-spacing: -0.02em;
}

.brand-sub {
  font-size: 11.5px;
  color: var(--text-muted);
}

.brand-ver {
  margin-left: auto;
  font-family: var(--mono);
  font-size: 11px;
  font-weight: 600;
  padding: 2px 7px;
  border-radius: 999px;
  background: var(--teal-soft);
  color: var(--teal);
}

.search-box {
  position: relative;
}

.search-input {
  width: 100%;
  padding: 7px 34px 7px 11px;
  border-radius: 8px;
  border: 1px solid var(--border-strong);
  background: var(--surface-alt);
  color: var(--text);
  font-family: var(--sans);
  font-size: 13px;
  outline: none;
  transition: border-color 0.15s, box-shadow 0.15s, background 0.15s;
}

.search-input:focus {
  border-color: var(--accent);
  background: var(--surface);
  box-shadow: 0 0 0 3px var(--accent-soft);
}

.search-kbd {
  position: absolute;
  right: 8px;
  top: 50%;
  transform: translateY(-50%);
  font-family: var(--mono);
  font-size: 11px;
  color: var(--text-muted);
  border: 1px solid var(--border-strong);
  background: var(--surface);
  border-radius: 4px;
  padding: 0 5px;
  line-height: 1.5;
  pointer-events: none;
}

.sidebar-nav {
  flex: 1;
  overflow-y: auto;
  padding: 12px 12px 24px;
}

.nav-group {
  margin-bottom: 16px;
}

.nav-group-title {
  font-size: 10.5px;
  font-weight: 700;
  text-transform: uppercase;
  letter-spacing: 0.08em;
  color: var(--text-muted);
  padding: 4px 10px 6px;
}

.nav-list {
  list-style: none;
  margin: 0;
  padding: 0;
}

.nav-link {
  display: block;
  padding: 5.5px 10px;
  border-radius: 7px;
  text-decoration: none;
  color: var(--text-secondary);
  font-size: 13px;
  line-height: 1.35;
  border-left: 2px solid transparent;
  transition: background 0.12s, color 0.12s, border-color 0.12s;
}

.nav-link code {
  font-size: 12px;
  background: transparent;
  border: none;
  padding: 0;
  color: inherit;
}

.nav-link:hover {
  background: var(--surface-alt);
  color: var(--text);
}

.nav-link.active {
  background: var(--accent-soft);
  color: var(--accent);
  font-weight: 600;
  border-left-color: var(--accent);
}

.sidebar-footer {
  padding: 10px 14px;
  border-top: 1px solid var(--border);
  display: flex;
  gap: 8px;
}

.ctrl-btn {
  flex: 1;
  cursor: pointer;
  border: 1px solid var(--border-strong);
  background: var(--surface-alt);
  color: var(--text);
  border-radius: 7px;
  padding: 6px 8px;
  font-family: var(--sans);
  font-size: 12px;
  font-weight: 500;
  transition: border-color 0.15s, background 0.15s;
}

.ctrl-btn:hover {
  border-color: var(--accent);
  background: var(--surface-hover);
}

/* Mobile bar */
.mobile-bar {
  display: none;
  position: sticky;
  top: 0;
  z-index: 30;
  align-items: center;
  justify-content: space-between;
  padding: 10px 16px;
  background: var(--sidebar-bg);
  border-bottom: 1px solid var(--border);
}

.menu-btn {
  cursor: pointer;
  border: 1px solid var(--border-strong);
  background: var(--surface-alt);
  color: var(--text);
  border-radius: 7px;
  padding: 6px 10px;
  font-size: 13px;
  font-weight: 600;
}

.backdrop {
  display: none;
  position: fixed;
  inset: 0;
  background: rgba(2, 6, 23, 0.52);
  z-index: 35;
}

/* Main content */
.main {
  margin-left: var(--sidebar-w);
  flex: 1;
  min-width: 0;
  padding: 32px 40px 80px;
}

.content-inner {
  max-width: 900px;
  margin: 0 auto;
}

/* Hero */
.hero {
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 16px;
  padding: 34px 36px 30px;
  margin-bottom: 28px;
  box-shadow: var(--shadow-md);
  position: relative;
  overflow: hidden;
}

.hero::before {
  content: "";
  position: absolute;
  top: 0;
  left: 0;
  right: 0;
  height: 4px;
  background: linear-gradient(90deg, #2563eb 0%, #0f766e 55%, #7c3aed 100%);
}

.hero-eyebrow {
  display: inline-flex;
  align-items: center;
  gap: 8px;
  font-family: var(--mono);
  font-size: 12px;
  font-weight: 600;
  color: var(--teal);
  background: var(--teal-soft);
  padding: 3px 10px;
  border-radius: 999px;
  margin-bottom: 14px;
}

.hero h1 {
  margin: 0 0 12px;
  font-size: clamp(28px, 3.6vw, 38px);
  line-height: 1.15;
  letter-spacing: -0.03em;
  color: var(--text);
}

.hero-lead p {
  margin: 0 0 22px;
  font-size: 16px;
  color: var(--text-secondary);
  max-width: 68ch;
}

.hero-stats {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: 12px;
  margin-bottom: 20px;
}

.stat-card {
  background: var(--surface-alt);
  border: 1px solid var(--border);
  border-radius: 10px;
  padding: 12px 14px;
}

.stat-val {
  font-family: var(--mono);
  font-size: 18px;
  font-weight: 700;
  color: var(--text);
  line-height: 1.2;
}

.stat-lbl {
  font-size: 12px;
  color: var(--text-muted);
  margin-top: 3px;
}

.hero-quick {
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  align-items: center;
  padding-top: 16px;
  border-top: 1px solid var(--border);
  font-size: 12.5px;
  color: var(--text-muted);
}

.hero-quick code {
  font-size: 12px;
}

/* Search status banner */
.search-status {
  display: none;
  align-items: center;
  justify-content: space-between;
  padding: 10px 14px;
  margin-bottom: 20px;
  border-radius: 10px;
  background: var(--accent-soft);
  border: 1px solid var(--accent);
  font-size: 13.5px;
}

.search-status.visible {
  display: flex;
}

.search-clear {
  cursor: pointer;
  border: none;
  background: var(--accent);
  color: #ffffff;
  border-radius: 6px;
  padding: 4px 10px;
  font-size: 12px;
  font-weight: 600;
}

/* Document Sections */
.doc-section {
  background: var(--surface);
  border: 1px solid var(--border);
  border-radius: 14px;
  padding: 26px 32px 28px;
  margin-bottom: 22px;
  box-shadow: var(--shadow-sm);
}

.doc-section.search-hidden {
  display: none;
}

.section-header {
  display: flex;
  align-items: baseline;
  gap: 12px;
  padding-bottom: 14px;
  margin-bottom: 18px;
  border-bottom: 1px solid var(--border);
}

.section-num {
  font-family: var(--mono);
  font-size: 12px;
  font-weight: 700;
  color: var(--accent);
  background: var(--accent-soft);
  padding: 2px 7px;
  border-radius: 6px;
  flex-shrink: 0;
}

.section-header h2 {
  margin: 0;
  font-size: 22px;
  line-height: 1.25;
  letter-spacing: -0.02em;
  color: var(--text);
}

.sub-heading {
  margin: 26px 0 10px;
  font-size: 16.5px;
  font-weight: 650;
  letter-spacing: -0.01em;
  color: var(--text);
}

.anchor-link {
  margin-left: 8px;
  text-decoration: none;
  color: var(--text-muted);
  opacity: 0;
  font-weight: 400;
  transition: opacity 0.12s, color 0.12s;
}

h2:hover .anchor-link,
h3:hover .anchor-link {
  opacity: 1;
}

.anchor-link:hover {
  color: var(--accent);
}

.section-body p {
  margin: 0 0 14px;
  color: var(--text-secondary);
}

.section-body p:last-child {
  margin-bottom: 0;
}

.section-body a {
  color: var(--accent);
  text-decoration: none;
  font-weight: 500;
}

.section-body a:hover {
  text-decoration: underline;
}

code {
  font-family: var(--mono);
  font-variant-ligatures: none;
  font-size: 0.875em;
  background: var(--surface-alt);
  border: 1px solid var(--border);
  border-radius: 5px;
  padding: 1px 5px;
  color: var(--text);
}

a code {
  text-decoration: none;
  transition: border-color 0.12s, color 0.12s;
}

a:hover code {
  border-color: var(--accent);
  color: var(--accent);
}

.doc-list {
  margin: 0 0 16px;
  padding-left: 20px;
  color: var(--text-secondary);
}

.doc-list li {
  margin-bottom: 6px;
}

/* Callouts */
.callout {
  border-left: 3.5px solid var(--note-border);
  background: var(--note-bg);
  border-radius: 0 10px 10px 0;
  padding: 12px 16px;
  margin: 16px 0;
  font-size: 14px;
}

.callout p {
  margin: 0 !important;
  color: var(--text) !important;
}

.callout-tip {
  border-left-color: var(--tip-border);
  background: var(--tip-bg);
}

.callout-scope {
  border-left-color: var(--scope-border);
  background: var(--scope-bg);
  margin: 18px 0 0;
}

/* Code Cards */
.code-card {
  border: 1px solid var(--border);
  border-radius: 10px;
  overflow: hidden;
  margin: 14px 0 18px;
  background: var(--code-bg);
}

.code-card[data-lang="terminal"] {
  background: var(--console-bg);
  border-color: #1e293b;
}

.code-card-bar {
  display: flex;
  align-items: center;
  justify-content: space-between;
  padding: 6px 12px;
  background: var(--code-bar);
  border-bottom: 1px solid var(--border);
}

.code-card[data-lang="terminal"] .code-card-bar {
  background: var(--console-bar);
  border-bottom-color: #1e293b;
}

.code-lang-pill {
  font-family: var(--mono);
  font-size: 11px;
  font-weight: 600;
  text-transform: uppercase;
  letter-spacing: 0.06em;
  color: var(--text-muted);
}

.code-card[data-lang="terminal"] .code-lang-pill {
  color: #94a3b8;
}

.copy-btn {
  cursor: pointer;
  border: 1px solid var(--border-strong);
  background: var(--surface);
  color: var(--text-secondary);
  border-radius: 6px;
  padding: 2px 9px;
  font-family: var(--sans);
  font-size: 11.5px;
  font-weight: 500;
  transition: border-color 0.12s, color 0.12s, background 0.12s;
}

.code-card[data-lang="terminal"] .copy-btn {
  background: #1e293b;
  border-color: #334155;
  color: #cbd5e1;
}

.copy-btn:hover {
  border-color: var(--accent);
  color: var(--accent);
}

.copy-btn.copied {
  border-color: var(--teal);
  color: var(--teal);
}

.code-body {
  overflow-x: auto;
  padding: 12px 14px;
  font-family: var(--mono);
  font-variant-ligatures: none;
  font-size: 13px;
  line-height: 1.65;
}

.code-pre {
  margin: 0;
  font-family: var(--mono);
  font-variant-ligatures: none;
  font-size: 13px;
  line-height: 1.6;
}

.code-pre code {
  background: transparent;
  border: none;
  padding: 0;
  font-size: inherit;
  color: inherit;
}

.code-body-console .code-pre {
  color: var(--console-text);
}

/* Aligned expression => result rows */
.calc-rows {
  display: flex;
  flex-direction: column;
  gap: 3px;
}

.code-row {
  display: flex;
  flex-wrap: wrap;
  align-items: baseline;
  justify-content: space-between;
  column-gap: 16px;
  row-gap: 4px;
  padding: 2px 6px;
  border-radius: 5px;
}

.code-row.has-result:hover {
  background: var(--accent-soft);
}

.code-blank-row {
  height: 8px;
  padding: 0;
}

.code-expr {
  color: var(--text);
  white-space: pre-wrap;
  word-break: break-word;
}

.code-result {
  display: inline-flex;
  align-items: baseline;
  gap: 6px;
  margin-left: auto;
  padding: 1px 9px;
  border-radius: 6px;
  background: var(--teal-soft);
  color: var(--teal);
  font-weight: 600;
  flex-shrink: 0;
}

.res-arrow {
  opacity: 0.72;
  font-weight: 500;
}

.res-note {
  color: var(--text-muted);
  font-weight: 400;
  font-size: 12px;
  margin-left: 6px;
}

/* Syntax token classes */
.tok-kw    { color: var(--tok-kw); font-weight: 600; }
.tok-fn    { color: var(--tok-fn); }
.tok-num   { color: var(--tok-num); }
.tok-str   { color: var(--tok-str); }
.tok-unit  { color: var(--tok-unit); font-weight: 500; }
.tok-const { color: var(--tok-const); font-weight: 500; }
.tok-op    { color: var(--tok-op); }
.tok-pipe  { color: var(--tok-pipe); font-weight: 700; }
.tok-com   { color: var(--tok-com); font-style: italic; }

.tok-prompt { color: #38bdf8; font-weight: 700; }
.tok-cmd    { color: var(--text); }
.code-body-console .tok-cmd { color: #f8fafc; }
.tok-out    { color: #2dd4bf; }
.tok-err    { color: #f87171; font-weight: 600; }
.tok-warn   { color: #fbbf24; font-weight: 600; }
.tok-hint   { color: #94a3b8; font-style: italic; }

/* Tables */
.table-wrap {
  overflow-x: auto;
  border: 1px solid var(--border);
  border-radius: 10px;
  margin: 14px 0 18px;
}

.doc-table {
  width: 100%;
  border-collapse: collapse;
  font-size: 13.5px;
}

.doc-table thead th {
  text-align: left;
  padding: 10px 14px;
  background: var(--surface-alt);
  color: var(--text);
  font-weight: 650;
  border-bottom: 1px solid var(--border-strong);
  white-space: nowrap;
}

.doc-table tbody td {
  padding: 9px 14px;
  border-bottom: 1px solid var(--border);
  vertical-align: top;
  color: var(--text-secondary);
}

.doc-table tbody tr:last-child td {
  border-bottom: none;
}

.doc-table tbody tr:hover {
  background: var(--surface-alt);
}

.doc-table tbody td:first-child {
  font-weight: 600;
  color: var(--text);
  white-space: nowrap;
}

.fn-chips-cell,
.unit-chips-cell {
  line-height: 2.05;
}

.fn-chip {
  display: inline-block;
  margin: 1px 4px 1px 0;
  padding: 1px 7px;
  font-size: 12px;
  color: var(--accent);
  background: var(--accent-soft);
  border: 1px solid transparent;
  border-radius: 6px;
}

.unit-chip {
  display: inline-block;
  margin: 1px 4px 1px 0;
  padding: 1px 7px;
  font-size: 12px;
  color: var(--tok-unit);
  background: var(--surface-alt);
  border: 1px solid var(--border);
  border-radius: 6px;
}

.fn-note {
  font-size: 12px;
  color: var(--text-muted);
  margin-right: 6px;
}

.table-filter-bar {
  display: flex;
  align-items: center;
  gap: 12px;
  margin: 12px 0 8px;
}

.table-filter-input {
  flex: 1;
  max-width: 380px;
  padding: 7px 12px;
  border-radius: 8px;
  border: 1px solid var(--border-strong);
  background: var(--surface-alt);
  color: var(--text);
  font-size: 13px;
  outline: none;
}

.table-filter-input:focus {
  border-color: var(--accent);
  background: var(--surface);
  box-shadow: 0 0 0 3px var(--accent-soft);
}

.table-filter-count {
  font-size: 12.5px;
  color: var(--text-muted);
  font-family: var(--mono);
}

/* Exit code badges */
.exit-badge {
  display: inline-block;
  min-width: 34px;
  text-align: center;
  font-family: var(--mono);
  font-size: 12px;
  font-weight: 700;
  padding: 2px 8px;
  border-radius: 999px;
}
.exit-ok      { background: rgba(16, 185, 129, 0.16); color: #059669; }
.exit-parse   { background: rgba(245, 158, 11, 0.18); color: #d97706; }
.exit-runtime { background: rgba(239, 68, 68, 0.16);  color: #dc2626; }
.exit-io      { background: rgba(249, 115, 22, 0.18); color: #ea580c; }
.exit-timeout { background: rgba(139, 92, 246, 0.18); color: #7c3aed; }
.exit-sigint  { background: rgba(100, 116, 139, 0.18); color: #475569; }

:root[data-theme="dark"] .exit-ok      { color: #34d399; }
:root[data-theme="dark"] .exit-parse   { color: #fbbf24; }
:root[data-theme="dark"] .exit-runtime { color: #f87171; }
:root[data-theme="dark"] .exit-io      { color: #fb923c; }
:root[data-theme="dark"] .exit-timeout { color: #a78bfa; }
:root[data-theme="dark"] .exit-sigint  { color: #cbd5e1; }
@media (prefers-color-scheme: dark) {
  :root[data-theme="auto"] .exit-ok      { color: #34d399; }
  :root[data-theme="auto"] .exit-parse   { color: #fbbf24; }
  :root[data-theme="auto"] .exit-runtime { color: #f87171; }
  :root[data-theme="auto"] .exit-io      { color: #fb923c; }
  :root[data-theme="auto"] .exit-timeout { color: #a78bfa; }
  :root[data-theme="auto"] .exit-sigint  { color: #cbd5e1; }
}

/* Live SVG Plot Gallery */
.plot-gallery-section {
  margin-top: 22px;
}

.plot-gallery-label {
  font-size: 12px;
  font-weight: 650;
  text-transform: uppercase;
  letter-spacing: 0.06em;
  color: var(--text-muted);
  margin-bottom: 12px;
}

.plot-gallery {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 16px;
}

.plot-card {
  margin: 0;
  border: 1px solid var(--border);
  border-radius: 12px;
  overflow: hidden;
  background: var(--code-bg);
  display: flex;
  flex-direction: column;
}

.plot-card-wide {
  grid-column: 1 / -1;
}

.plot-card-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 8px;
  padding: 9px 14px;
  background: var(--code-bar);
  border-bottom: 1px solid var(--border);
}

.plot-card-title {
  font-size: 13px;
  font-weight: 650;
  color: var(--text);
}

.plot-card-badge {
  font-family: var(--mono);
  font-size: 10.5px;
  font-weight: 600;
  color: var(--teal);
  background: var(--teal-soft);
  padding: 2px 8px;
  border-radius: 999px;
  white-space: nowrap;
  flex-shrink: 0;
}

.plot-svg-wrap {
  padding: 10px;
  background: var(--svg-bg);
}

.plot-svg-wrap svg {
  display: block;
  width: 100%;
  height: auto;
}

/* Native light/dark theme styling for calc-generated SVGs */
.plot-svg-wrap .calc-bg    { fill: var(--svg-bg); }
.plot-svg-wrap .calc-frame { fill: var(--svg-frame); stroke: var(--svg-frame-stroke); stroke-width: 1; }
.plot-svg-wrap .calc-grid  { stroke: var(--svg-grid); stroke-width: 1; stroke-dasharray: 3,3; }
.plot-svg-wrap .calc-zero  { stroke: var(--svg-zero); stroke-width: 1.2; }
.plot-svg-wrap .calc-tick  { fill: var(--svg-tick); font-family: var(--mono); font-size: 11px; }
.plot-svg-wrap .calc-label { fill: var(--svg-label); font-family: var(--sans); font-size: 12px; font-weight: 600; }
.plot-svg-wrap .calc-title { fill: var(--svg-title); font-family: var(--sans); font-size: 14px; font-weight: 700; }
.plot-svg-wrap .calc-legend { fill: var(--svg-label); font-family: var(--sans); font-size: 11px; }

:root[data-theme="dark"] .plot-svg-wrap polyline[stroke="#2563eb"],
:root[data-theme="dark"] .plot-svg-wrap path[stroke="#2563eb"] { stroke: #60a5fa; }
:root[data-theme="dark"] .plot-svg-wrap rect[fill="#2563eb"],
:root[data-theme="dark"] .plot-svg-wrap rect[fill="#3b82f6"] { fill: #60a5fa; }
@media (prefers-color-scheme: dark) {
  :root[data-theme="auto"] .plot-svg-wrap polyline[stroke="#2563eb"],
  :root[data-theme="auto"] .plot-svg-wrap path[stroke="#2563eb"] { stroke: #60a5fa; }
  :root[data-theme="auto"] .plot-svg-wrap rect[fill="#2563eb"],
  :root[data-theme="auto"] .plot-svg-wrap rect[fill="#3b82f6"] { fill: #60a5fa; }
}

.plot-card figcaption {
  padding: 10px 14px 12px;
  border-top: 1px solid var(--border);
  background: var(--surface);
}

.plot-caption {
  font-size: 12.5px;
  color: var(--text-muted);
  margin-bottom: 6px;
}

.plot-expr {
  display: block;
  font-size: 11.5px;
  line-height: 1.5;
  white-space: pre-wrap;
  word-break: break-word;
  padding: 6px 9px;
}

/* Footer */
.doc-footer {
  margin-top: 32px;
  padding: 20px 24px;
  border-top: 1px solid var(--border);
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  font-size: 13px;
  color: var(--text-muted);
}

.doc-footer a {
  color: var(--accent);
  text-decoration: none;
}

.doc-footer a:hover {
  text-decoration: underline;
}

/* Responsive */
@media (max-width: 980px) {
  .mobile-bar { display: flex; }
  .sidebar { transform: translateX(-100%); }
  .sidebar.open { transform: translateX(0); }
  .backdrop.open { display: block; }
  .main { margin-left: 0; padding: 20px 16px 64px; }
  .hero { padding: 24px 20px; }
  .hero-stats { grid-template-columns: repeat(2, minmax(0, 1fr)); }
  .doc-section { padding: 20px 18px; }
  .plot-gallery { grid-template-columns: 1fr; }
}

@media (max-width: 560px) {
  .code-row { flex-direction: column; gap: 4px; white-space: pre-wrap; }
  .code-result { margin-left: 0; }
}

/* Print / PDF */
@media print {
  .sidebar, .mobile-bar, .backdrop, .copy-btn, .table-filter-bar, .search-status, .anchor-link {
    display: none !important;
  }
  body { background: #ffffff; color: #0f172a; font-size: 11pt; }
  .main { margin-left: 0; padding: 0; }
  .content-inner { max-width: 100%; }
  .hero, .doc-section { box-shadow: none; break-inside: avoid-page; }
  .code-card, .plot-card { break-inside: avoid; }
}
"""

HTML_SCRIPT = r"""
(function () {
  const root = document.documentElement;
  const themes = ['auto', 'light', 'dark'];
  let themeIdx = 0;

  try {
    const saved = localStorage.getItem('calc-guide-theme');
    if (saved && themes.includes(saved)) {
      themeIdx = themes.indexOf(saved);
      root.setAttribute('data-theme', saved);
    }
  } catch (_) {}

  const themeBtns = [
    document.getElementById('btn-theme'),
    document.getElementById('btn-theme-mobile'),
  ].filter(Boolean);

  function syncThemeLabels() {
    const cur = themes[themeIdx];
    const label = 'Theme: ' + cur.charAt(0).toUpperCase() + cur.slice(1);
    themeBtns.forEach((b) => { b.textContent = label; });
  }
  syncThemeLabels();

  themeBtns.forEach((btn) => {
    btn.addEventListener('click', () => {
      themeIdx = (themeIdx + 1) % themes.length;
      const next = themes[themeIdx];
      root.setAttribute('data-theme', next);
      try { localStorage.setItem('calc-guide-theme', next); } catch (_) {}
      syncThemeLabels();
    });
  });

  const printBtn = document.getElementById('btn-print');
  if (printBtn) {
    printBtn.addEventListener('click', () => window.print());
  }

  // Mobile drawer
  const sidebar = document.getElementById('sidebar');
  const backdrop = document.getElementById('backdrop');
  const menuBtn = document.getElementById('btn-menu');

  function closeDrawer() {
    sidebar && sidebar.classList.remove('open');
    backdrop && backdrop.classList.remove('open');
  }
  if (menuBtn) {
    menuBtn.addEventListener('click', () => {
      sidebar && sidebar.classList.toggle('open');
      backdrop && backdrop.classList.toggle('open');
    });
  }
  if (backdrop) {
    backdrop.addEventListener('click', closeDrawer);
  }
  document.querySelectorAll('.nav-link').forEach((a) => {
    a.addEventListener('click', closeDrawer);
  });

  // Copy buttons
  document.querySelectorAll('.copy-btn').forEach((btn) => {
    btn.addEventListener('click', async () => {
      const text = btn.getAttribute('data-copy') || '';
      const label = btn.querySelector('.copy-label');
      try {
        await navigator.clipboard.writeText(text);
        btn.classList.add('copied');
        if (label) label.textContent = 'Copied';
        setTimeout(() => {
          btn.classList.remove('copied');
          if (label) label.textContent = 'Copy';
        }, 1400);
      } catch (_) {
        const ta = document.createElement('textarea');
        ta.value = text;
        document.body.appendChild(ta);
        ta.select();
        document.execCommand('copy');
        document.body.removeChild(ta);
        btn.classList.add('copied');
        if (label) label.textContent = 'Copied';
        setTimeout(() => {
          btn.classList.remove('copied');
          if (label) label.textContent = 'Copy';
        }, 1400);
      }
    });
  });

  // Sidebar search filter
  const searchInput = document.getElementById('guide-search');
  const searchStatus = document.getElementById('search-status');
  const searchSummary = document.getElementById('search-summary');
  const searchClear = document.getElementById('search-clear');
  const sections = Array.from(document.querySelectorAll('.doc-section'));
  const navLinks = Array.from(document.querySelectorAll('.nav-link'));
  const navGroups = Array.from(document.querySelectorAll('.nav-group'));

  function applySearch(rawQuery) {
    const q = (rawQuery || '').trim().toLowerCase();
    if (!q) {
      sections.forEach((s) => s.classList.remove('search-hidden'));
      navLinks.forEach((a) => { a.parentElement.style.display = ''; });
      navGroups.forEach((g) => { g.style.display = ''; });
      searchStatus && searchStatus.classList.remove('visible');
      return;
    }

    let matchedCount = 0;
    const matchedIds = new Set();
    sections.forEach((sec) => {
      const hay = (sec.getAttribute('data-title') + ' ' + sec.textContent).toLowerCase();
      const hit = hay.includes(q);
      sec.classList.toggle('search-hidden', !hit);
      if (hit) {
        matchedCount++;
        matchedIds.add(sec.id);
      }
    });

    navLinks.forEach((a) => {
      const sid = a.getAttribute('data-section');
      a.parentElement.style.display = matchedIds.has(sid) ? '' : 'none';
    });
    navGroups.forEach((g) => {
      const anyVisible = Array.from(g.querySelectorAll('.nav-link')).some(
        (a) => a.parentElement.style.display !== 'none'
      );
      g.style.display = anyVisible ? '' : 'none';
    });

    if (searchStatus && searchSummary) {
      searchSummary.textContent =
        matchedCount === 0
          ? 'No sections match "' + rawQuery.trim() + '".'
          : 'Showing ' + matchedCount + ' of ' + sections.length + ' sections matching "' + rawQuery.trim() + '".';
      searchStatus.classList.add('visible');
    }
  }

  if (searchInput) {
    searchInput.addEventListener('input', (e) => applySearch(e.target.value));
    document.addEventListener('keydown', (e) => {
      if ((e.key === '/' && document.activeElement.tagName !== 'INPUT') || ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k')) {
        e.preventDefault();
        searchInput.focus();
        searchInput.select();
      } else if (e.key === 'Escape' && document.activeElement === searchInput) {
        searchInput.value = '';
        applySearch('');
        searchInput.blur();
      }
    });
  }
  if (searchClear && searchInput) {
    searchClear.addEventListener('click', () => {
      searchInput.value = '';
      applySearch('');
      searchInput.focus();
    });
  }

  // Function reference table filter
  const fnFilter = document.getElementById('fn-filter');
  const fnTable = document.getElementById('fn-ref-table');
  const fnCount = document.getElementById('fn-filter-count');
  if (fnFilter && fnTable) {
    const rows = Array.from(fnTable.querySelectorAll('tbody tr'));
    const updateFnFilter = () => {
      const q = fnFilter.value.trim().toLowerCase();
      let visibleRows = 0;
      let visibleChips = 0;
      rows.forEach((tr) => {
        const chips = Array.from(tr.querySelectorAll('.fn-chip'));
        if (!q) {
          tr.style.display = '';
          chips.forEach((c) => { c.style.opacity = ''; });
          visibleRows++;
          visibleChips += chips.length;
          return;
        }
        const rowText = tr.textContent.toLowerCase();
        const show = rowText.includes(q);
        tr.style.display = show ? '' : 'none';
        if (show) {
          visibleRows++;
          chips.forEach((c) => {
            const match = c.textContent.toLowerCase().includes(q);
            c.style.opacity = match ? '1' : '0.32';
            if (match) visibleChips++;
          });
        }
      });
      if (fnCount) {
        fnCount.textContent = q
          ? visibleChips + ' matching function(s) in ' + visibleRows + ' group(s)'
          : visibleChips + ' functions · ' + visibleRows + ' groups';
      }
    };
    fnFilter.addEventListener('input', updateFnFilter);
    updateFnFilter();
  }

  // Scroll-spy for sidebar
  const linkById = new Map(navLinks.map((a) => [a.getAttribute('data-section'), a]));
  let activeId = null;
  function setActive(id) {
    if (!id || id === activeId) return;
    if (activeId && linkById.has(activeId)) {
      linkById.get(activeId).classList.remove('active');
    }
    activeId = id;
    const link = linkById.get(id);
    if (link) {
      link.classList.add('active');
    }
  }

  if ('IntersectionObserver' in window && sections.length) {
    const observer = new IntersectionObserver(
      (entries) => {
        const visible = entries
          .filter((e) => e.isIntersecting)
          .sort((a, b) => a.boundingClientRect.top - b.boundingClientRect.top);
        if (visible.length) {
          setActive(visible[0].target.id);
        }
      },
      { rootMargin: '-8% 0px -75% 0px', threshold: 0 }
    );
    sections.forEach((s) => observer.observe(s));
    setActive(sections[0].id);
  }
})();
"""


def build_html_document(
    doc_title: str,
    intro_html: str,
    scope_callout: str,
    sections: List[Section],
) -> str:
    sidebar_nav = build_sidebar_html(sections)
    sections_html = build_sections_html(sections)

    return f"""<!DOCTYPE html>
<html lang="en" data-theme="auto">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1" />
  <title>{html.escape(doc_title)} (v2.0)</title>
  <style>
{HTML_STYLESHEET}
  </style>
</head>
<body>
  <div class="mobile-bar">
    <button type="button" class="menu-btn" id="btn-menu" aria-label="Toggle contents">☰ Contents</button>
    <strong>calc — User Guide</strong>
    <button type="button" class="menu-btn" id="btn-theme-mobile">Theme: Auto</button>
  </div>
  <div class="backdrop" id="backdrop"></div>

  <div class="layout">
    <aside class="sidebar" id="sidebar" aria-label="Guide navigation">
      <div class="sidebar-top">
        <a class="brand" href="#top">
          <span class="brand-icon" aria-hidden="true">∫</span>
          <span class="brand-text">
            <span class="brand-name">calc</span>
            <span class="brand-sub">User Guide</span>
          </span>
          <span class="brand-ver">v2.0</span>
        </a>
        <div class="search-box">
          <input type="search" id="guide-search" class="search-input" placeholder="Search guide..." aria-label="Search guide" />
          <span class="search-kbd">/</span>
        </div>
      </div>

      <nav class="sidebar-nav">
        {sidebar_nav}
      </nav>

      <div class="sidebar-footer">
        <button type="button" class="ctrl-btn" id="btn-theme">Theme: Auto</button>
        <button type="button" class="ctrl-btn" id="btn-print">Print / PDF</button>
      </div>
    </aside>

    <main class="main" id="top">
      <div class="content-inner">
        <header class="hero">
          <div class="hero-eyebrow">Scientific &amp; Engineering CLI Calculator · v2.0</div>
          <h1>{html.escape(doc_title)}</h1>
          <div class="hero-lead">{intro_html}</div>

          <div class="hero-stats">
            <div class="stat-card">
              <div class="stat-val">170+</div>
              <div class="stat-lbl">Built-in functions</div>
            </div>
            <div class="stat-card">
              <div class="stat-val">75+ / 14</div>
              <div class="stat-lbl">Units &amp; CODATA phys.*</div>
            </div>
            <div class="stat-card">
              <div class="stat-val">28 digits</div>
              <div class="stat-lbl">Exact base-10 decimal</div>
            </div>
            <div class="stat-card">
              <div class="stat-val">Offline</div>
              <div class="stat-lbl">Single NativeAOT binary</div>
            </div>
          </div>

          <div class="hero-quick">
            <span>Quick try:</span>
            <code>calc -e "9.8 m/s^2 * 3 s"</code>
            <code>calc -e "(10 +- 0.1) m / (2 +- 0.05) s =&gt; km/h"</code>
            <code>calc -f model.calc --format html --open</code>
          </div>

          {scope_callout}
        </header>

        <div class="search-status" id="search-status" role="status" aria-live="polite">
          <span id="search-summary"></span>
          <button type="button" class="search-clear" id="search-clear">Clear</button>
        </div>

        {sections_html}

        <footer class="doc-footer">
          <span><strong>calc v2.0</strong> — offline, self-contained scientific calculator &amp; notebook engine.</span>
          <span>Run <code>calc --help</code> (or <code>cmdcalc --help</code> on Windows) for the live CLI &amp; unit catalog.</span>
        </footer>
      </div>
    </main>
  </div>

  <script>
{HTML_SCRIPT}
  </script>
</body>
</html>
"""


def main() -> int:
    repo_root = Path(__file__).resolve().parent.parent
    parser = argparse.ArgumentParser(description="Generate standalone HTML version of docs/USER_GUIDE.md.")
    parser.add_argument(
        "--src",
        default=str(repo_root / "docs" / "USER_GUIDE.md"),
        help="Input Markdown path (default: docs/USER_GUIDE.md)",
    )
    parser.add_argument(
        "--out",
        default=str(repo_root / "docs" / "USER_GUIDE.html"),
        help="Output HTML path (default: docs/USER_GUIDE.html)",
    )
    parser.add_argument(
        "--calc-bin",
        default=None,
        help="Path to calc/cmdcalc binary for rendering live SVG plots",
    )
    args = parser.parse_args()

    src_path = Path(args.src)
    out_path = Path(args.out)

    md_text = src_path.read_text(encoding="utf-8")
    svgs = generate_live_svgs(args.calc_bin)
    svg_gallery_html = render_svg_gallery(svgs)

    doc_title, intro_html, scope_callout, sections = parse_user_guide(md_text, svg_gallery_html)
    full_html = build_html_document(doc_title, intro_html, scope_callout, sections)

    out_path.parent.mkdir(parents=True, exist_ok=True)
    out_path.write_text(full_html, encoding="utf-8", newline="\n")
    print(
        f"gen-user-guide-html: wrote {out_path} ({out_path.stat().st_size:,} bytes, "
        f"{len(sections)} sections, {len(svgs)} live SVG plots)"
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
