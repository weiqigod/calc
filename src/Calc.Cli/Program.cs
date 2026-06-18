using Calc.Core;
using Calc.Core.Errors;

return Execute(args);

// Dispatch the command-line arguments. Returns the process exit code:
// 0 ok, 2 parse error / bad usage, 3 runtime error (spec section 3).
static int Execute(string[] args)
{
    try
    {
        // Guard: no-args dispatch first (avoids args[0] IndexOutOfRange below).
        if (args.Length == 0)
        {
            // Bare `calc`: at an interactive terminal, open the REPL. When stdin is
            // redirected (a pipe, `<file`, or heredoc), treat the piped input as a
            // script — equivalent to `-f -` (spec section 3): the whole stream is one
            // program, evaluated in a single shared scope, not line-by-line.
            return Console.IsInputRedirected ? RunStdinScript() : RunRepl();
        }

        if (args[0] is "--help" or "-h")
        {
            return PrintHelp();
        }

        if (args[0] == "-e")
        {
            return EvaluateExpression(args.Length > 1 ? args[1] : string.Empty);
        }

        if (args[0] == "--repl")
        {
            return RunRepl();
        }

        Console.Error.WriteLine($"unknown option '{args[0]}'; try --help");
        return 2;
    }
    catch (Exception ex)
    {
        // Safety net: never dump a stack trace. Modeled failures are caught as
        // CalcError well before here; anything else maps to a clean runtime error.
        Console.Error.WriteLine($"Error[runtime] {ex.Message}");
        return 3;
    }
}

static int PrintHelp()
{
    Console.Out.WriteLine(HelpText());
    return 0;
}

static int RunRepl()
{
    var engine = new Calc.Repl.ReplEngine(
        Console.In, Console.Out, Console.Error, new Calc.Repl.HistoryFile());
    return engine.Run();
}

static int EvaluateExpression(string source) => RunSource(source);

// Run a complete source program through the shared pipeline and map the outcome
// to an exit code: 0 success, 2 parse error, 3 any other runtime error.
// Output (one result per line) goes to stdout; a modelled error goes to stderr.
// Non-fatal warnings (e.g. built-in shadowing) also go to stderr without
// affecting the exit code (spec §"Reserved Words").
// This is the single source of truth for the 0/2/3 contract, shared by `-e`
// and piped-stdin (`-f -` semantics, spec section 3).
static int RunSource(string source)
{
    var result = Interpreter.TryRun(source);
    if (result.Error is { } error)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(error));
        return error.Kind == ErrorKind.Parse ? 2 : 3;
    }

    // Non-fatal warnings (e.g. shadowing a built-in) go to stderr and do NOT
    // change the exit code (spec §"Reserved Words").
    foreach (var warning in result.SafeWarnings)
    {
        Console.Error.WriteLine(warning.ToString());
    }

    if (result.Output.Length > 0)
    {
        Console.Out.WriteLine(result.Output);
    }

    return 0;
}

// Read all of stdin and evaluate it as a single script (the `-f -` / piped-input
// semantics, spec section 3). Outcome maps to 0/2/3 via the shared RunSource.
static int RunStdinScript() => RunSource(Console.In.ReadToEnd());

static string HelpText() =>
    """
    calc - a command-line calculator

    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
      calc --repl             Start the interactive REPL (reads expressions until EOF)
      calc                    Start the REPL at an interactive terminal
      echo "..." | calc       Evaluate piped stdin as a script (one shared scope)
      calc --help, -h         Show this help

    Examples:
      calc -e "2 + 3 * 4"            # prints 14
      calc -e "(2 + 3) * 4"          # prints 20
      calc -e "1 + 1; 2 + 2"         # prints 2 then 4 (one result per line)
      calc -e "let x = 5; x ^ 2"     # prints 25 (let bindings are silent)
      calc -e "if true then 1 else 2" # prints 1 (if/then/else is an expression)
      calc -e "pi"                    # prints 3.14159265359 (built-in constant)
      calc -e "sqrt 49"               # prints 7 (built-in math function)
      calc -e "abs -42"               # prints 42 (space-separated argument)
      calc -e "3 < 5"                 # prints true (comparison operator)
      calc -e "let f x y = x + y; f 2 3"  # prints 5 (user-defined function)

    Separate statements with ';' or a newline; '#' starts a comment.
    Use 'let name = expr' to bind a name; later bindings shadow earlier ones.
    Define functions with 'let name params = body'; call them 'f x y' or 'f(x)'.
    A function body may also span multiple indented lines (use consistent spaces):
        let f x =
            let y = x * 2     # local let binding — scoped to the body
            let g z = z + 1   # nested function definition — also scoped to the body
            g y
    Conditionals require both branches: 'if cond then expr else expr'.

    Comparisons: ==  !=  <  <=  >  >=  (yield true/false; feed an 'if' condition)
    Constants:  pi  tau  e  phi
    Special values: NaN (not-a-number; propagates through arithmetic; NaN != NaN)
    Functions:  sqrt  cbrt  abs  sign  floor  ceil
    (Function application: f x  or  f(x) — binds tighter than operators)

    Units: attach a unit to a number with a space — `<number> <unit>` (e.g. 5 m,
    9.8 m/s^2, 30 km/h). Compound units use * / and ^. Unknown units error (exit 3).
    Supported units (this release): m  km  s  h  ft  kg
    Unit arithmetic: operators combine dimensions (10 m * 5 s → 50 m*s,
    10 m / 5 s → 2.0 m/s, (5 m)^2 → 25 m^2, 10 m / 2 m → 5.0 dimensionless).
    Adding mismatched dimensions (e.g. 3 m + 2 s) is an error (exit 3).
    Unit conversion: use => to convert between compatible units (e.g. 10 ft => m
    prints 3.048 m). Converting incompatible dimensions (e.g. 10 m => kg) is an
    error (exit 3). Example: `calc -e "10 ft => m"` prints 3.048 m.

    Temperature: Celsius and Fahrenheit are offset scales, so '=>' cannot convert
    them (20 degC => degF is an error, exit 3). Use toK, toCelsius, or toFahrenheit
    instead (e.g. `calc -e "toK(20 degC)"` prints 293.15 K).
    Supported: K  degC  degF  deltaC  deltaF

    Custom units: define your own with `unit NAME = [coefficient] <unit-expr>` at the
    top level (e.g. `unit min2 = 60 s`, `unit myforce = kg*m/s^2`). User units then work
    in arithmetic and '=>' conversions. Definitions are top-level only (not inside a
    function body) and cannot redefine a built-in unit or an existing user unit.

    Attach a unit to a dimensionless value with `withUnit <unit> <value>` (e.g.
    `withUnit K 20.1` prints 20.1 K, `withUnit kg*m/s^2 5` prints 5 N). withUnit
    asserts the value is already in that unit — it does NOT convert the magnitude.
    Attaching a unit to a value that already has one is an error (exit 3).

    Piped input: when stdin is not a terminal (a pipe, '<file', or heredoc), the
    whole stream is evaluated as one script in a shared scope — e.g.
    'echo "sqrt(144)" | calc' prints 12 and 'printf "let x=5\nx^2\n" | calc' prints 25.
    Use '--repl' to force the interactive REPL even when stdin is piped.

    Exit codes: 0 success, 2 parse error, 3 runtime error.

    REPL: run `calc --repl` (or just `calc` in a terminal) to evaluate expressions
    interactively. `let` bindings and `ans` persist across lines; errors are printed
    and the session continues. Press Ctrl-D (EOF) to exit. Input history is saved to
    $XDG_STATE_HOME/calc/history.

    REPL commands (type at the prompt): :help (list commands), :vars (list bindings),
    :type EXPR (show an expression's type), :info NAME (show a built-in's arity/description),
    :clear (remove all bindings and ans), :undo (revert the last binding or :clear),
    :quit (exit), :load FILE (run a .calc script into the session),
    :reload (re-run the last loaded file), :watch FILE (re-run on save),
    :unwatch (stop watching), :reset (clear bindings and re-run the file).
    An unknown :command prints an error and the session continues.

    Multiline input: when a line is incomplete — an unclosed '(', a 'let name … ='
    header, an 'if … then …' without 'else', or a trailing operator — the prompt
    changes to '....>' and reading continues. A trailing '\' forces the next line
    even when the line is otherwise complete. Inside an indented function body, a
    blank line submits the block; at any other '....>' prompt a blank line cancels
    the input and returns to the main prompt. A multiline entry is one history item.

    Vectors: [1, 2, 3] is a vector; index with [i] (0-based): [1, 2, 3][0] is 1.
    The empty vector is []. An out-of-range or non-integer index is an error (exit 3).
    Vectors support elementwise + - (same length) and scalar broadcasting for + - * /
    ([1, 2, 3] * 2 gives [2, 4, 6]). Length mismatches are a dimension-mismatch error.

    Ranges: [1..5] is [1, 2, 3, 4, 5] (inclusive). Step ranges: [0..2..10] gives
    [0, 2, 4, 6, 8, 10]. Bare form: 1..5 is also valid. [5..1] gives [] (empty when
    start > end with positive step). Descending: [10..-2..0] gives [10, 8, 6, 4, 2, 0].
    Zero step is a domain error; over 1,000,000 elements is an overflow error (exit 3).

    Matrices: [1, 2; 3, 4] is a 2×2 matrix (';' separates rows); index with [i, j];
    transpose, shape, length.
    Linear algebra: det M, inv M (square matrices), norm v (Euclidean), dot v w,
    cross v w (3-vectors), solve A b (solves A x = b). A singular matrix is an error.

    Statistics: sum v, mean v (float-promoted), count v (non-NaN count) over a vector;
      min and max take a vector (min [3,1,4] is 1) or two scalars (min 3 7 is 3).
      sum [] is 0; mean [] is an empty-collection error; sum/mean propagate NaN.
      median v, variance v (sample, n-1), stdev v (= sqrt variance); variance/stdev
      need >= 2 elements (single element is an error); all three propagate NaN.
      nansum/nanmean/nanmedian/nanstdev skip NaN elements then apply the base stat
      (nansum [1, NaN, 3] is 4); nanmean/nanmedian/nanstdev on an all-NaN vector are
      empty-collection errors. any v / all v aggregate a boolean vector (any [] is
      false, all [] is true; a non-boolean element is a type error).

    Construction: zeros n and ones n build length-n vectors ([0,...] / [1,...]);
      identity n is the n*n identity matrix; linspace a b n gives n evenly-spaced
      points from a to b (linspace 0 1 5 is [0, 0.25, 0.5, 0.75, 1]). n must be a
      non-negative integer; a vector over 1,000,000 elements or a matrix over
      1000x1000 is an error (exit 3).

    Collection ops: length v, first v / last v, reverse v, take n v, drop n v,
      sort v, unique v, zip a b, flatten c, contains v x
      (first/last on [] errors; take/drop clamp: take 10 [1,2,3] is [1, 2, 3],
       drop 10 [1,2,3] is []; a negative or non-integer count is an error (exit 3);
       sort/unique on [] is []; zip needs equal lengths (else dimension-mismatch, exit 3);
       flatten concatenates a vector-of-vectors or a matrix; contains tests membership)

    Higher-order: map, filter, reduce, zipWith, and sortBy apply a function to a collection.
    The function may be a lambda (map (x -> x * 2) [1, 2, 3]), an underscore form (map (_ * 2) v),
    or a named function (let double x = x * 2; map double v). filter keeps elements whose
    predicate is true (filter (_ > 0) [-1, 0, 1] is [1]); no matches gives [].
    map on a matrix applies the function element-wise (map (_ * 2) [1, 2; 3, 4] is [2, 4; 6, 8]).
    reduce folds a 2-argument function over a vector with an initial accumulator
      (reduce (x y -> x + y) 0 [1, 2, 3, 4] is 10; reduce f init [] is init).
    zipWith combines two equal-length vectors element-by-element
      (zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6] is [5, 7, 9]); unequal lengths are an error.
    sortBy orders a vector ascending by a computed key
      (sortBy (_ * -1) [3, 1, 4] is [4, 3, 1]).
    """;
