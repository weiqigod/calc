# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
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
