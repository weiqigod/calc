# Code Review: P5-008

**Task:** Language versioning: --lang-version flag and #!calc lang=X.Y script pragma
**Reviewer:** AI
**Date:** 2026-06-19
**Branch:** feature/P5-008-lang-version

## Verdict: PASS

## Findings

No findings.

## Standards Compliance

| Category | Status | Notes |
|----------|--------|-------|
| Error Handling | PASS | All error paths use `CalcError` with `ErrorKind.Unsupported` and `SourceSpan.None`; rendered via `ErrorFormatter.Format` ensuring byte-identical output from flag and pragma paths. `ExitCodeFor` correctly maps `Unsupported → 2`. The "missing argument" plain-string path is consistent with all other flags in ParseArgs. |
| Input Validation | PASS | `LanguagePragma.Detect` guards empty/null (guards `string.IsNullOrEmpty`), BOM, CRLF, empty version string, case sensitivity, second-line pragma, and generic shebangs. `LanguageVersion.IsSupported` uses exact-match membership. |
| Naming | PASS | `PascalCase` types/members, `camelCase` locals, `_camelCase` private fields. `LanguageVersion`, `LanguagePragma`, `PragmaResult` are well-named with no stuttering. XML `///` doc comments on all public types, properties, and methods. |
| Code Organization | PASS | `LanguageVersion` in `Calc.Core.Evaluation` and `LanguagePragma` in `Calc.Core.Lexing` — both pure (no I/O). All file/stdin reading remains in `Calc.Cli`. `ReconcilePragma` is a private static helper in `Program.cs`. Boundary is respected. |
| Correctness | PASS | All seven task behaviors implemented and verified. The conflict branch in `ReconcilePragma` (`flagVersion is not null && declared != flagVersion`) is technically dead code with only one supported version (1.0 flag validated at parse time = only valid value = equals any supported pragma), but it is forward-looking scaffolding for future version additions and does not cause incorrect behavior. The three pragma insertion points (`.calc` file branch, bare-stdin via `RunSource`, trailing-stdin guarded by `req.Expr is null`) correctly cover all script paths without touching `-e` expressions (decision 6). |
| Test Quality | PASS | Unit tests cover all `LanguageVersion` policy cases (6 IsSupported variants + Latest + SupportedList + UnsupportedMessage). `LanguagePragmaTests` covers 6 positive and 8 negative detection cases plus a totality/never-throws FsCheck-style sweep. Integration tests cover all 7 task behaviors, including exact-string assertion on the observable stderr for the unsupported-version case. Golden tests in `LanguageVersionGoldenTests` lock the byte-identical `Error[unsupported]` string at the Core seam. |

## Test Coverage
- Coverage: 94.4% (well above 80% minimum)
- Missing coverage: None identified for changed code

## Summary

The implementation is clean, correct, and complete. The three new files (`LanguageVersion.cs`, `LanguagePragma.cs`, `ErrorKind.Unsupported`) are well-factored pure-Core additions with zero I/O. `ReconcilePragma` in `Program.cs` provides a single reconciliation point invoked consistently across all three script entry paths. All seven behaviors from the task YAML are covered by integration tests, and the golden test locks the exact observable error string. CI is green at 94.4% coverage.
