namespace Calc.Core.Ast;

/// <summary>
/// A complex-number literal (<c>3+4i</c>, <c>5i</c>). The real and imaginary
/// components are pre-parsed by the lexer (spec §12 "Complex Literal Parsing").
/// </summary>
/// <param name="Real">The real component.</param>
/// <param name="Imaginary">The imaginary component.</param>
/// <param name="RawText">The original literal text, retained for float64 parsing.</param>
/// <param name="IsOverflow">
/// Whether either component exceeded decimal range while lexing. The float64 engine
/// may still accept the literal; the default engine reports overflow.
/// </param>
public sealed record ComplexLiteral(
    decimal Real,
    decimal Imaginary,
    string? RawText = null,
    bool IsOverflow = false) : Expr;
