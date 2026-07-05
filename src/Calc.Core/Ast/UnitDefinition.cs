namespace Calc.Core.Ast;

/// <summary>
/// A top-level custom-unit definition: <c>unit NAME = [coefficient] UnitExpr</c>
/// (spec §6 "Custom Units"). The right-hand side is an optional leading numeric
/// coefficient (<c>60</c> in <c>60 s</c>, <c>0.001</c> in <c>0.001 m^3</c>) times a
/// compound <see cref="UnitExpr"/>. Evaluating a definition is silent — it registers
/// the name in the unit namespace and produces no output (like <c>let</c>).
/// </summary>
/// <param name="Name">The new unit name.</param>
/// <param name="Coefficient">
/// The constant-foldable coefficient expression (the literal <c>1</c> when absent).
/// Parsed but not folded — <c>Evaluator.RegisterUserUnit</c> evaluates it against an
/// empty environment to produce the real scale factor at registration time.
/// </param>
/// <param name="Definition">The compound unit expression on the right-hand side.</param>
public sealed record UnitDefinition(
    string Name,
    Expr Coefficient,
    UnitExpr Definition) : Expr;
