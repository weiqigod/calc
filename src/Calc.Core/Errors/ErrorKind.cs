namespace Calc.Core.Errors;

/// <summary>
/// The canonical, closed set of user-facing failure modes. Each value renders to
/// kebab-case in error messages (e.g. <see cref="UnitMismatch"/> becomes
/// <c>unit-mismatch</c>). The enum grows as later slices introduce new failures.
/// </summary>
public enum ErrorKind
{
    /// <summary>Lexing or parsing failure (malformed input).</summary>
    Parse,

    /// <summary>An otherwise-unclassified evaluation failure.</summary>
    Runtime,

    /// <summary>Incompatible units in an operation or conversion.</summary>
    UnitMismatch,

    /// <summary>Division (or modulo) by zero.</summary>
    DivisionByZero,

    /// <summary>Reference to a name with no binding in scope.</summary>
    Undefined,

    /// <summary>Use of a reserved word or built-in name as a user identifier.</summary>
    ReservedWord,

    /// <summary>An operation applied to a value of the wrong type (e.g. a
    /// non-boolean <c>if</c> condition, or arithmetic on a boolean).</summary>
    Type,

    /// <summary>An argument outside a function's mathematical domain (e.g.
    /// <c>sqrt</c> of a negative number in real mode).</summary>
    Domain,

    /// <summary>A numeric result that is too large to represent in the target
    /// type (e.g. <c>floor</c> or <c>ceil</c> of a value outside the 64-bit
    /// integer range).</summary>
    Overflow,

    /// <summary>A function applied to the wrong number of arguments
    /// (over- or under-application).</summary>
    Arity,

    /// <summary>A file passed to <c>load</c> / <c>:load</c> does not exist.</summary>
    FileNotFound,

    /// <summary>A file passed to <c>load</c> / <c>:load</c> has an extension other than
    /// the supported <c>.calc</c>, <c>.csv</c>, <c>.tsv</c>, or <c>.json</c>.</summary>
    UnsupportedFormat,

    /// <summary>A file attempts to load itself, directly or transitively
    /// (cycle detected via the active load-stack).</summary>
    CircularLoad,

    /// <summary>A unit name used in a unit expression that is not registered
    /// in the <c>UnitRegistry</c> (e.g. <c>5 zorp</c>). Renders as <c>unknown-unit</c>.</summary>
    UnknownUnit,

    /// <summary>A <c>unit NAME = …</c> definition that collides with a built-in
    /// unit (cannot redefine a built-in) or re-defines an existing user unit.
    /// Renders as <c>unit-redefinition</c> (spec §391-392).</summary>
    UnitRedefinition,

    /// <summary>A <c>unit</c> statement appearing inside a function body; <c>unit</c>
    /// is top-level only (spec §1630-1632). Renders as <c>unit-in-function-body</c>.</summary>
    UnitInFunctionBody,

    /// <summary>A <c>withUnit</c> applied to a value that already carries a unit
    /// (spec §417-422, §1668). Renders as <c>already-has-unit</c>.</summary>
    AlreadyHasUnit,

    /// <summary>An index outside a vector's valid range (0 ≤ i &lt; length), or a
    /// negative index (no negative indexing in v1). Renders as <c>index-out-of-bounds</c>.</summary>
    IndexOutOfBounds,

    /// <summary>An operation on collections whose shapes are incompatible — ragged
    /// matrix-literal rows, or (later) mismatched operand dimensions. Renders as
    /// <c>dimension-mismatch</c>.</summary>
    DimensionMismatch,

    /// <summary>An operation requiring a non-singular matrix was given one whose
    /// determinant is zero (e.g. <c>inv</c> / <c>solve</c> of a singular system).
    /// Renders as <c>singular-matrix</c>.</summary>
    SingularMatrix,

    /// <summary>A lambda used where a value is required — assigned to a name, returned
    /// from a function, or evaluated standalone. Lambdas are inline-only (spec §8a, §12).
    /// Renders as <c>lambda-not-value</c>.</summary>
    LambdaNotValue,

    /// <summary>An aggregate (mean/median/…) that requires a non-empty collection was
    /// given an empty one. Renders as <c>empty-collection</c> (spec §7).</summary>
    EmptyCollection,

    /// <summary>A CSV/TSV data file whose data rows do not all match the header's column
    /// count (or is otherwise malformed) during <c>load</c>. Renders as <c>csv-parse</c>
    /// (spec §11). Carries the offending 1-based row number in its message.</summary>
    CsvParse,

    /// <summary>A JSON data file that is not syntactically valid JSON during
    /// <c>load</c>. Renders as <c>json-parse</c> (spec §11). Carries the offending
    /// 1-based line number and a trailing-comma hint in its message.</summary>
    JsonParse,

    /// <summary>Evaluation exceeded the <c>--timeout</c> budget (spec §3, §13).
    /// Renders as <c>timeout</c>; the CLI maps it to exit code 5.</summary>
    Timeout,

    /// <summary>
    /// A requested language version (via <c>--lang-version</c> or a
    /// <c>#!calc lang=</c> pragma) is not supported by this build (spec §12,
    /// Language Versioning). Renders as <c>unsupported</c>; the CLI maps it to
    /// exit code 2 (usage error).
    /// </summary>
    Unsupported,

    /// <summary>
    /// Evaluation exceeded the maximum user-function call depth (spec §17: 1,000
    /// calls). Raised before the .NET call stack overflows so a deeply nested or
    /// unbounded call chain fails as a modelled error instead of an uncatchable
    /// <c>StackOverflowException</c>. Renders as <c>recursion-limit</c>; the CLI
    /// maps it to exit code 3 (runtime error).
    /// </summary>
    RecursionLimit,

    /// <summary>
    /// An I/O error while reading or writing a file (e.g. <c>saveSvg</c> or <c>:plot-save</c>).
    /// Renders as <c>io</c>; the CLI maps it to exit code 4.
    /// </summary>
    Io,
}
