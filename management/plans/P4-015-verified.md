# P4-015 Verification

PASS. CSV/TSV/JSON and nested `.calc` import warnings now flow through direct, script,
and nested load paths exactly once and in source order. `ScriptLoaderTests`, real-CLI
warning tests, and the full CI gate pass without changing successful exit codes.
