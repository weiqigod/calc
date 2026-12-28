# Task Template

## YAML Schema

```yaml
id: P1-NNN                   # e.g., P1-001, P1-015
title: "Short descriptive title"
status: backlog              # backlog | planned | in_progress | review | done | blocked
priority: <1-5>              # 1 = highest
created: YYYY-MM-DD
phase: "P<N>: <Phase Name>"  # e.g. "P1: Core Calculator"

dependencies:                # Task IDs that must be done first
  - <TASK-ID>

observable: |
  Concrete, runnable verification. Use actual commands:
  - `dotnet run --project src/Calc.Cli -- -e "2 + 2"` prints `4`
  - `dotnet test --filter "FullyQualifiedName~ParserTests"` passes
  - `echo "sqrt(144)" | dotnet run --project src/Calc.Cli` prints `12`

behaviors:
  - "Given <condition>, when <action>, then <result>"
  - "Each behavior maps to one or more test cases"
  - "4-10 behaviors per task"

scope: |
  What needs to be built. Reference specific projects, namespaces, and types
  (e.g. Calc.Core/Parser, CalcValue, UnitDimension). 2-5 sentences.

definition_of_done:
  - "All behavior tests pass"
  - "Observable output works as specified"
  - "Test coverage >= 80%"
  - "No build warnings or analyzer errors"
  - "Help / REPL text updated (if user-facing)"
  - "Golden test added for any new spec example"
  - "Integration test exercises the real binary (if user-facing)"

complexity: low              # low | medium | high
estimated_effort: "2-3 hours"  # low: 1-3h, medium: 3-6h, high: 6-12h
```

## Behavior Guidelines

### Good Behaviors (Specific, Testable)
- "Given the expression `2 ^ 3 ^ 2`, when evaluated, then the result is `512` (right-associative)"
- "Given `5 m + 3 s`, when evaluated, then a `CalcError` with `ErrorKind.UnitMismatch` is raised"
- "Given the `--version` flag, when the binary runs, then it prints the version and exits 0"

### Bad Behaviors (Vague, Untestable)
- "The parser works correctly" — what does "correctly" mean?
- "Errors are handled" — which errors? how?
- "Output is formatted" — what format? what content?

### Sources for Deriving Behaviors
1. **Spec examples** — every code block in `calc-unified-spec.md` with an expected output
2. **`ErrorKind` values** — each failure mode the slice can produce is a behavior
3. **Operator precedence / associativity** — each level the slice touches
4. **Edge cases** — empty input, zero, negative, NaN, overflow, unit mismatch, unicode
5. **CLI surface** — each flag, exit code, and REPL command the slice adds

### Observable Examples by Task Type

**Evaluator slice:** `calc -e "<expr>"` prints a specific value
**Parser slice:** a precedence/associativity case evaluates to the documented result
**Units slice:** `calc -e "(10 ft) => m"` prints the converted value
**REPL slice:** a scripted REPL session (piped) produces the documented transcript
**I/O slice:** `calc -f sample.csv -f analysis.calc` produces a specific result
**Integration slice:** end-to-end with a fixture under `testdata/`, asserting output + exit code

### Complexity Guidelines

| Complexity | Slice Type | Behaviors | Effort |
|-----------|-----------|-----------|--------|
| low | Single type/method, one namespace | 4-6 | 1-3 hours |
| medium | Multiple types, cross-namespace | 6-8 | 3-6 hours |
| high | New subsystem or cross-project wiring | 8-10 | 6-12 hours |

## Common Pitfalls

### Behaviors that are not testable
- "The feature is robust" — what does robust mean operationally?
- "Handles errors gracefully" — which errors? what `ErrorKind`? what message?
- "Performs well" — what target? measured how?

### Observables that are not runnable
- "All tests pass" — that's the quality gate, not an observable
- "The function works" — not a command
- "User can compute X" — name the exact expression and expected output

### Slices that are not vertical
- "Add the `MatrixValue` type to Calc.Core" — that's a layer, not a slice
- "Refactor the lexer" — that's maintenance, not a capability
- "Wire up error formatting" — that's plumbing; bundle it into a feature slice

### Behaviors must use Given/When/Then

Every entry in `behaviors:` must parse as:

    Given <precondition>, when <action>, then <observable outcome>

If you cannot state a precondition, promote the input to the precondition.
If you cannot state an outcome a test harness can observe, it is not a behavior.
