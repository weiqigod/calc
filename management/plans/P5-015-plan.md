# P5-015 Implementation Plan

1. Add table-driven tests covering every BuiltinFunctions error site that inserts an indefinite article before a runtime type name.
2. Centralize article selection in one helper and route all nine sites through it.
3. Verify vowel-starting `integer` uses `an` while consonant-starting types retain `a`.
