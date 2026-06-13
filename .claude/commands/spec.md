Look up specification details for: $ARGUMENTS

---

## Step 1: Map Topic to Section

The product specification is `calc-unified-spec.md` (behaviour, authoritative). The engineering companion is `calc-engineering-design.md` (implementation strategy). Use targeted searches — do not read either file end to end unless necessary.

### Topic-to-Section Mapping

| Topic Keywords | Spec section (`calc-unified-spec.md`) | Engineering (`calc-engineering-design.md`) |
|---------------|----------------------------------------|---------------------------------------------|
| `lexer`, `token`, `number literal`, `hex`, `binary`, `complex literal` | §4 Language at a Glance, §12 | §3 Lexer Design |
| `parser`, `precedence`, `binding power`, `grammar`, `ambiguity` | §5 Operator Precedence, §20 Grammar Sketch | §4 Parser Design |
| `operator`, `arithmetic`, `modulo`, `power`, `unary minus` | §5, §12 | §5.3 Operator Dispatch |
| `let`, `binding`, `scope`, `environment`, `shadowing`, `ans` | §4 Bindings, §12 | §5.2 Environment |
| `if`, `then`, `else`, `conditional` | §8 Functions, §12 | §5.1 Evaluator |
| `function`, `lambda`, `arrow`, `underscore`, `recursion` | §8, §8a Lambdas, §12 | §5.4 Function Evaluation |
| `unit`, `dimension`, `conversion`, `=>`, `SI prefix`, `custom unit` | §6 Units System | §2.2 UnitDimension, §6 Unit System Internals |
| `temperature`, `toK`, `deltaC`, `Celsius` | §6 Temperature Conversions | §5.6 Temperature Function Evaluation |
| `vector`, `matrix`, `range`, `comprehension`, `linear algebra` | §7 Collections | §2 Types |
| `statistics`, `mean`, `stdev`, `nan-skipping` | §7 Statistical Functions | — |
| `complex`, `imaginary`, `impedance` | §6 Complex with Units, §12 | §2.1 CalcValue |
| `NaN`, `division by zero`, `overflow`, `infinity` | §12 Special Values | §14 Known Hard Problems |
| `repl`, `:vars`, `:type`, `:watch`, `:load`, `multiline`, `history` | §9 REPL | §8 REPL Architecture |
| `output`, `format`, `json`, `notation`, `scientific`, `engineering` | §10 Output Formats | §10 Output Formatting |
| `csv`, `tsv`, `json import`, `load`, `withUnit`, `data` | §11 Data Import | §9 Data Import Implementation |
| `cli`, `flag`, `-e`, `-f`, `--precision`, `--angle`, `exit code` | §3 CLI Reference | §12 Phase Notes |
| `error`, `error model`, `hint`, `did you mean` | §13 Error Model | §7 Error System |
| `strict`, `config`, `config.toml`, `init.calc` | §15 Configuration | §12 Phase 5 |
| `phase`, `milestone`, `roadmap`, `definition of done` | §21 Implementation Phases, §22 | §12 Phase-by-Phase Notes |
| `design decision`, `why`, `rationale` | §25 Design Decisions Log | §16 Open Questions |

---

## Step 2: Extract Details

Read the matched section(s) now. Do NOT work from memory. Extract and organize:

1. **Requirements** — statements with MUST, SHOULD, MAY (quote exactly)
2. **Data Structures** — value shapes, type definitions, field descriptions
3. **Algorithms** — processing rules, resolution order, precedence, dispatch
4. **Edge Cases** — boundary conditions, error states, empty inputs, NaN, units
5. **Error Conditions** — what fails, the `ErrorKind`, the exit code
6. **Examples** — calc expressions with their expected output

---

## Step 3: Cross-reference

Check related sections for requirements that affect the topic. For example:
- Operator precedence (§5) affects parsing, evaluation, and unit attachment
- The unit system (§6) affects arithmetic, comparison, collections, and output
- The error model (§13) applies across every feature
- Output formatting (§10) affects how every value is displayed and JSON-serialized
- Numeric promotion and precision (§12) affect every arithmetic path

If the spec and the engineering doc disagree on **behaviour**, the product spec wins.

---

## Step 4: Summarize

Present findings using this structure:

```markdown
## Specification: <Topic>

### Requirements
- **MUST**: ...
- **SHOULD**: ...
- **MAY**: ...

### Data Structures
<value shapes, types, fields>

### Processing Rules
<algorithms, resolution order, precedence, dispatch>

### Edge Cases
<boundary conditions, empty inputs, NaN, unit mismatch, limits>

### Error Conditions
<what fails, ErrorKind, exit codes>

### Examples
<calc expressions and expected output>

### Cross-references
<related requirements from other sections>
```

---

## Notes

- If the topic is ambiguous, list the possible section matches and ask for clarification.
- If neither document covers the topic, say so explicitly — do not invent requirements.
- When quoting requirements, include the exact MUST/SHOULD/MAY language and the section number.
- Exit-code taxonomy (spec §3): 0 ok, 2 parse error, 3 runtime error, 4 IO error, 5 timeout, 130 SIGINT.
