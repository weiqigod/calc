# Golden Examples

Curated, hand-verified input→output examples that lock calc's behaviour to the
specification. `scripts/gen-golden.py` extracts these into the golden-test
corpus; `Calc.Golden.Tests` runs them against the real evaluator.

## Convention

Golden assertions live only in code fences tagged `calc` (a deliberate opt-in —
plain fences and prose are never scanned). Inside such a fence, an assertion is
**one line**: the input, the `#=>` marker, then the expected output.

For example, a `calc`-tagged fence containing `2 + 2   #=> 4` becomes one golden
test. A plain `#` is just a comment (the spec uses `123  # integer` for
descriptions), so it's never mistaken for an assertion. One input, one expected
output, single line.

As `calc-unified-spec.md` adopts `` ```calc `` fences with `#=>` on its examples,
those flow into the corpus automatically — this file is the curated seed.

> **Provisional outputs.** These expected values follow the spec's documented
> formatting rules. The number formatter lands in Phase 1 (P1); the first golden
> run reconciles any formatting detail, and from then on the corpus is the lock.

## Arithmetic and precedence (spec §5)

```calc
2 + 2          #=> 4
2 * 3 + 1      #=> 7
(1 + 2) * 3    #=> 9
2 ^ 10         #=> 1024
2 ^ 3 ^ 2      #=> 512
10 - 4 - 3     #=> 3
7 % 3          #=> 1
abs(-5)        #=> 5
sqrt(144)      #=> 12
```

## Comparison and logic (spec §4, §12)

```calc
3 < 5          #=> true
3 == 3         #=> true
2 + 2 == 5     #=> false
true && false  #=> false
!false         #=> true
```
