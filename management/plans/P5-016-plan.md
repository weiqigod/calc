# P5-016 Implementation Plan

1. Add boundary tests for 255/256-character identifiers and 10,000/10,001-character lines.
2. Add boundary tests for 1,000/1,001 CSV columns and 50/51 JSON nesting levels.
3. Add a pre-read 100 MB file-size guard shared by ScriptLoader and CLI `-f`, with a sparse-file integration test.
4. Preserve the existing 1,000,000-element vector guard and run all Core, IO, golden, and CLI regressions.
