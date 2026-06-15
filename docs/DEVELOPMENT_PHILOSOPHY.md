# Development Philosophy: Always Runnable

## The Core Commitment

At every point during development, the application must run. Not "run in theory." Not "run if you set up these five things first." Actually run — accept input, do something meaningful with it, and produce output. If a developer checks out any commit on the main branch, they can build `calc` and use it.

This is the single non-negotiable constraint that governs how work is sequenced, how features are introduced, and how incompleteness is handled.

## Why This Matters

A runnable application is the only honest measure of progress. Code that exists but doesn't run is inventory, not product. It carries integration risk, assumption risk, the risk that what you built doesn't behave the way you thought it would when it meets the rest of the system.

Keeping calc always runnable forces integration from day one, makes design problems visible early when they're cheap to fix, and ensures that "done" means "the tool computes this now" — not "the function exists." It gives you a feedback loop with the actual artifact you're shipping, not a simulation of it.

## What "Runnable" Means, Precisely

A runnable build of calc satisfies all of the following:

**It builds cleanly.** A single command (`dotnet build`) produces the binary. No manual steps, no "just comment out this line for now."

**It starts without errors.** `calc` with no arguments opens the REPL or prints help. It does not throw, crash, or emit warnings about missing configuration.

**It does what it claims to do.** Every operator, function, flag, and REPL command the tool advertises actually works. There are no flags that exist in the help text but fail at runtime. If a feature isn't ready, it isn't visible.

**It fails clearly when it should.** Invalid input produces a useful error — `Error[kind] at line L, col C: message` with a caret and, where possible, a hint. The user is never left guessing whether something went wrong or just isn't built yet.

**It can be tested by a human in under a minute.** Someone unfamiliar with the current state can build calc, run `calc -e "2 + 2"` or a small `.calc` script, and see results. No setup guide, no config files required for the core path.

## Vertical Slices, Not Horizontal Layers

The specification is organised by feature area: lexing, parsing, units, collections, I/O. This is the right way to document a product. It is the wrong way to build one under an always-runnable constraint.

Horizontal layers produce long stretches where nothing works end to end. You build a complete parser that can't evaluate anything. A full unit system with nothing to attach units to. An output formatter with no values to format. Each layer is "done" in isolation, but the tool doesn't work until they're all wired together — and that deferred integration is where the surprises live.

Vertical slices cut through every layer, but thinly. Each slice delivers a narrow piece of functionality that works from input to output. The lexer handles one token class, the parser one construct, the evaluator one operation, the formatter one value shape — wired together so `calc -e "..."` produces a real result. The slice is narrow, but it's real. You can run it.

calc grows by accumulating slices, not by stacking layers. At every point it's a working calculator that does fewer things than the final product — but everything it does, it does completely.

## The Completeness Contract

Every slice must honour a completeness contract before it's considered done:

**Input to output.** The slice begins with something the user provides (an expression, a flag, a script file) and ends with something the user sees (terminal output, a JSON document, an exit code). If the path from input to output is incomplete, the slice isn't done.

**Error handling included.** The happy path and the sad path ship together. If the slice adds an operator, it also handles the domain errors that operator can raise (division by zero, dimension mismatch, arity). Error handling is not a follow-up task.

**Help and REPL text updated.** If the slice adds a function, flag, or REPL command, the help text and `:help` output reflect it. The tool's self-description is always accurate. This is a forcing function — if you can't describe the feature, you may not understand the slice well enough to ship it.

**Tests that exercise the real binary.** Not just unit tests of internal functions — at least one integration test that launches `calc`, feeds it input, and asserts on stdout/stderr and the exit code. This catches wiring failures unit tests miss, and it's something a human could reproduce by hand.

## Test-First: Red, Green, Refactor

The slices above describe *what* ships; test-driven development is *how* it gets written. Every change to calc — without exception — begins with a failing test. This is not a stylistic preference bolted onto the always-runnable constraint; it is what keeps "done" honest. A test written first is a contract: it states the behaviour a slice must produce before any code exists to produce it, so there is no room to quietly retrofit the definition of success to whatever the code happened to do.

The cycle is three beats, repeated per behaviour:

**Red.** Write a failing test that pins down the next increment of behaviour — a specific input and the exact value, error kind, or exit code it must produce. Run it and watch it fail for the *right* reason: the feature is missing, not the test miswired. A test that passes on its first run proved nothing.

**Green.** Write the minimum code that makes the test pass — no more. Not the general case, not the feature you can see coming three slices out; just enough to turn this test green without breaking the others. Over-building here is exactly how unrun inventory creeps back in.

**Refactor.** With the test green, improve the code — extract a helper, collapse a duplicated branch, sharpen a name — then re-run the suite to confirm nothing regressed. The tests are the safety net that makes refactoring a routine step instead of a gamble.

This rhythm is why the completeness contract is achievable rather than aspirational: the sad path ships with the happy path because the error case was a red test of its own, and the integration test that launches the real binary was written before the wiring it verifies. Test-first is also the natural partner of one-thing-at-a-time — you cannot have two half-written features in flight when every line of implementation has to be summoned by a failing test.

The operational mechanics — the commit pattern (`test(...)` before `feat(...)`), the per-cycle quality gate — live in CLAUDE.md's TDD rules and the `/execute` command. The principle they serve is the one stated here: no implementation code without a failing test first.

## Handling What Doesn't Exist Yet

An always-runnable build has, at any point, a large surface of things it doesn't do yet. How it handles those boundaries is a design decision that must be settled early and applied consistently.

### Invisible, not broken

Features that aren't built yet are invisible, not present-but-broken. If matrices aren't implemented, the parser shouldn't accept matrix literals and then fail in the evaluator. If `--format json` isn't ready, the flag shouldn't exist. The absence of a feature is silent — the tool simply doesn't offer it, and the help text at any commit is an accurate picture of what calc can do right now.

This means the surface area grows over time. Operators, functions, units, flags, and REPL commands expand as slices land.

### Graceful boundaries in parsing

There is a tension specific to a language tool: a stable file format is valuable, but the evaluator grows incrementally. The recommended approach mirrors engineering §"Hard Parsing Problems": the parser may recognise syntax slightly ahead of the evaluator, but any construct without an evaluator must produce a clean, specific error (`Error[unsupported] ...`) identifying the construct — never a crash, never a silent wrong answer. Prefer keeping parser and evaluator in lockstep per slice; only run the parser ahead deliberately, and always with a clear boundary error.

### No network, no hidden state

calc is self-contained and offline. There is no backend, no daemon, no implicit cache that must be running. "Runnable" never depends on anything outside the single binary and the file(s) the user names on the command line. Keep it that way: `Calc.Core` has zero I/O dependencies, and the CLI's core path needs no environment variables.

## The Sample Project

From the first commit that produces a runnable binary, example `.calc` scripts live alongside the source (an `examples/` or `sample/` directory). These are the canonical "does it work?" artifacts: they contain expressions, function definitions, and — once data import lands — CSV/JSON inputs that the current build supports.

The samples grow with the tool. When a slice adds units, a sample starts using units. When comprehensions land, a sample builds a vector with one. They double as living documentation and as a regression detector — if a new slice breaks something a sample relies on, you find out immediately, not three slices later.

## One Thing at a Time

Under this philosophy there is strong pressure to limit work in progress. Multiple incomplete slices are worse than one complete slice, because incomplete slices don't run — they're inventory.

The discipline: pick a slice, complete it (input to output, errors handled, tests passing, help text updated), integrate it, verify calc still runs, then pick the next slice. Resist starting the next feature before the current one is solid. The feedback loop only works if you actually use it — run the tool, see the result, confirm it works.

## What This Philosophy Does Not Prescribe

This document defines the development constraint and the principles for satisfying it. It deliberately does not prescribe how slices are sized (a planning exercise against the spec), project-management cadence, specific CI tooling, or release cadence to external users. Those are downstream of the core commitment. Get the constraint right — calc always runs — and those decisions become easier, because you always have a working artifact to reason about.
