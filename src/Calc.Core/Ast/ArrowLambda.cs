using System.Collections.Immutable;

namespace Calc.Core.Ast;

/// <summary>
/// A lambda <c>(params -&gt; body)</c> (spec §8a). NOT a value: lambdas are inline-only
/// arguments to higher-order functions and may not be named, returned, or evaluated
/// standalone (spec §12). Underscore lambdas <c>(_ * 2)</c> are desugared by the parser
/// into this node with a single synthetic parameter, so the evaluator never sees an
/// underscore form. Evaluating one directly raises
/// <see cref="Errors.ErrorKind.LambdaNotValue"/>.
/// </summary>
/// <param name="Params">The positional parameter names (≥ 1).</param>
/// <param name="Body">The lambda body expression.</param>
public sealed record ArrowLambda(ImmutableArray<string> Params, Expr Body) : Expr;
