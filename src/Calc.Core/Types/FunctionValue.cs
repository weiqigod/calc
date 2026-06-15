using System.Collections.Immutable;
using Calc.Core.Ast;
using Calc.Core.Evaluation;

namespace Calc.Core.Types;

/// <summary>
/// A user-defined function captured as a closure: its parameter names, body
/// block, and the environment that existed at definition time. The closure is
/// captured at definition time, so a function cannot reference itself —
/// recursion raises <see cref="Errors.ErrorKind.Undefined"/> (spec §12
/// "Recursion"). Functions are not first-class printable values: a bare
/// reference is a zero-argument application and raises
/// <see cref="Errors.ErrorKind.Arity"/>.
/// </summary>
/// <param name="Name">The function's name, for error messages.</param>
/// <param name="Parameters">The positional parameter names.</param>
/// <param name="Body">The body block (local lets + return expression).</param>
/// <param name="Closure">The environment captured at definition time.</param>
public sealed record FunctionValue(
    string Name,
    ImmutableArray<string> Parameters,
    FunctionBody Body,
    Evaluation.Environment Closure) : CalcValue;
