using Calc.Core;
using Calc.Core.Errors;

return Execute(args);

// Dispatch the command-line arguments. Returns the process exit code:
// 0 ok, 2 parse error / bad usage, 3 runtime error (spec section 3).
static int Execute(string[] args)
{
    try
    {
        if (args.Length == 0 || args[0] is "--help" or "-h")
        {
            Console.Out.WriteLine(HelpText());
            return 0;
        }

        if (args[0] == "-e")
        {
            return EvaluateExpression(args.Length > 1 ? args[1] : string.Empty);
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

static int EvaluateExpression(string source)
{
    var result = Interpreter.TryRun(source);
    if (result.Error is { } error)
    {
        Console.Error.WriteLine(ErrorFormatter.Format(error));
        return error.Kind == ErrorKind.Parse ? 2 : 3;
    }

    if (result.Output.Length > 0)
    {
        Console.Out.WriteLine(result.Output);
    }

    return 0;
}

static string HelpText() =>
    """
    calc - a command-line calculator

    Usage:
      calc -e <expression>    Evaluate <expression> and print the result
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

    Separate statements with ';' or a newline; '#' starts a comment.
    Use 'let name = expr' to bind a name; later bindings shadow earlier ones.
    Conditionals require both branches: 'if cond then expr else expr'.

    Constants:  pi  tau  e  phi
    Functions:  sqrt  cbrt  abs  sign  floor  ceil
    (Function application: f x  or  f(x) — binds tighter than operators)
    """;
