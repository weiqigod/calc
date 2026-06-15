namespace Calc.Core.Errors;

/// <summary>
/// Renders a <see cref="CalcError"/> to the single-line form the CLI and REPL
/// print. The kind is shown in kebab-case; the line number is omitted for
/// single-line (<c>-e</c>) input and included for file input.
/// </summary>
public static class ErrorFormatter
{
    /// <summary>
    /// Formats an error as <c>Error[{kind}] at col {col}: {message}</c>
    /// (or <c>... at line {line}, col {col}: ...</c> when the line is not 1).
    /// </summary>
    /// <param name="error">The error to render.</param>
    /// <returns>The rendered, user-facing message.</returns>
    public static string Format(CalcError error) => throw new NotImplementedException();

    /// <summary>
    /// Converts an <see cref="ErrorKind"/> to its kebab-case token
    /// (e.g. <see cref="ErrorKind.DivisionByZero"/> -> <c>division-by-zero</c>).
    /// </summary>
    /// <param name="kind">The error kind.</param>
    /// <returns>The kebab-case rendering of the kind.</returns>
    public static string KindToken(ErrorKind kind) => throw new NotImplementedException();
}
