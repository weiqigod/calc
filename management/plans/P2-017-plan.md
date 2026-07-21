# Implementation Plan: P2-017

## Goal and clarified contract

Implement `--units on|off`. The existing spec table names the toggle but does not define
`off`; this plan makes the observable unambiguous: unit syntax remains parseable so one
script can run in either mode, but attachments and `withUnit` metadata are discarded and
`=>` conversions become identity operations. Thus `--units off -e "5 m + 3"` prints `8`.
The default and explicit `on` preserve all current dimensional checking.

## TDD sequence

1. Add Core session tests for default/on behavior and dimensionless off behavior.
2. Add real-CLI tests for off, on, invalid/missing values, and help.
3. Add `CalcSettings.UnitsEnabled`, parse the flag, and thread the setting into Evaluator.
4. Make unit attachment, conversion, and `withUnit` conditional at their AST seams.
5. Document exact semantics in the CLI reference and user guide; add a locked golden-style
   integration case.
6. Run Core and Integration tests plus final full CI.
