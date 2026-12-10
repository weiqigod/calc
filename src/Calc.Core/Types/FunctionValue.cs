using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Evaluation;

namespace Calc.Core.Types;

/// <summary>
/// Distinguishes the runtime representation of a first-class <see cref="FunctionValue"/>.
/// </summary>
public enum FunctionKind
{
    /// <summary>A named user-defined function created with <c>let f x = ...</c>.</summary>
    User,

    /// <summary>An anonymous closure created from an arrow or underscore lambda.</summary>
    Lambda,

    /// <summary>A first-class reference to a built-in function (e.g. <c>sin</c>, <c>sqrt</c>).</summary>
    Builtin,

    /// <summary>A first-class reference to a higher-order built-in (e.g. <c>map</c>, <c>filter</c>).</summary>
    HigherOrder,
}

/// <summary>
/// A first-class callable runtime value: a named user-defined function, an anonymous
/// lexical closure, or a reference to a built-in / higher-order built-in function.
/// User functions and lambdas capture the lexical <see cref="Evaluation.Environment"/>
/// active at definition time.
/// </summary>
/// <param name="Name">The function's name (empty for anonymous lambdas), for display and error messages.</param>
/// <param name="Parameters">The positional parameter names (empty for built-in references).</param>
/// <param name="Body">The body block for user functions and lambdas, or <see langword="null"/> for built-ins.</param>
/// <param name="Closure">The lexical environment captured at definition time.</param>
/// <param name="Kind">The kind of callable represented by this value.</param>
public sealed record FunctionValue(
    string Name,
    ImmutableArray<string> Parameters,
    FunctionBody? Body,
    Evaluation.Environment Closure,
    FunctionKind Kind = FunctionKind.User) : CalcValue
{
    /// <summary>Creates a closure from a lambda expression and its captured lexical environment.</summary>
    public static FunctionValue CreateLambda(
        ImmutableArray<string> parameters,
        Expr body,
        Evaluation.Environment closure) =>
        new(
            string.Empty,
            parameters,
            new FunctionBody(ImmutableArray<Expr>.Empty, body),
            closure,
            FunctionKind.Lambda);

    /// <summary>Creates a first-class reference to a built-in function.</summary>
    public static FunctionValue CreateBuiltin(string name) =>
        new(name, ImmutableArray<string>.Empty, null, Evaluation.Environment.Empty, FunctionKind.Builtin);

    /// <summary>Creates a first-class reference to a higher-order built-in function.</summary>
    public static FunctionValue CreateHigherOrder(string name) =>
        new(name, ImmutableArray<string>.Empty, null, Evaluation.Environment.Empty, FunctionKind.HigherOrder);
}
