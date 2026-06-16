namespace Calc.Core.Ast;

/// <summary>
/// A complex-number literal (<c>3+4i</c>, <c>5i</c>). The real and imaginary
/// components are pre-parsed by the lexer (spec §12 "Complex Literal Parsing").
/// </summary>
/// <param name="Real">The real component.</param>
/// <param name="Imaginary">The imaginary component.</param>
public sealed record ComplexLiteral(decimal Real, decimal Imaginary) : Expr;
