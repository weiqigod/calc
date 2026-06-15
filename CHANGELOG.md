# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **Statement separators and `#` comments (P1-003).** `calc -e` now evaluates
  programs with multiple statements: separate them with `;` or a newline and
  each result prints on its own line (`1 + 1; 2 + 2; 3 + 3` → `2`, `4`, `6`).
  Trailing and redundant separators (`2+2;`, `;;2+2;;`) are tolerated. `#`
  starts a line comment to end-of-line (`5 # note` → `5`); a comment-only
  program prints nothing and exits 0. `\r\n` line endings are handled (single
  separator). This establishes the statement loop for future `let`/`if`/function
  slices.
- **Power, floored modulo, and unary minus (P1-002).** `calc -e` now evaluates
  `^` (right-associative exponentiation: `2 ^ 3 ^ 2` → `512`), `%` (floored
  modulo, result takes the sign of the divisor: `-7 % 3` → `2`), and prefix
  unary `-` (`-2^2` → `-4`, `(-2)^2` → `4`). Negative exponents yield a float
  (`5 ^ -1` → `0.2`). Modulo by zero raises `Error[division-by-zero]` on stderr
  with exit code 3. Full arithmetic precedence: power binds tightest, then unary
  minus, then `* / %` (left-assoc), then `+ -`.
- **Arithmetic via `calc -e` (P1-001).** First vertical slice: the .NET 10 /
  C# 14 solution scaffold (`Calc.Core` → `Calc.IO` → `Calc.Repl` → `Calc.Cli`,
  building the single `calc` binary) plus end-to-end additive/multiplicative
  arithmetic. `calc -e "<expr>"` evaluates `+ - * /` with correct precedence,
  parentheses, and left-associativity; integers stay exact and promote to
  decimal on overflow, while division always yields a decimal (`5 / 2` → `2.5`).
  Parse errors render as `Error[parse] at col N: …` on stderr with exit code 2;
  `--help`/`-h`/no-args print help advertising `-e`. Spec examples are locked as
  golden tests and the real binary is covered by integration tests.
- Development workflow harness: task-managed lifecycle (`/plan` → `/execute` →
  `/review` → `/improve` → `/verify`, plus `/backlog`, `/pipeline`, `/status`,
  `/spec`, `/test`, `/commit`), TDD discipline, vertical-slice philosophy, and
  the `management/` task system. Adapted for .NET 10 / C# 14.
