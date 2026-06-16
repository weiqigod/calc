namespace Calc.Core.Errors;

/// <summary>
/// A single call-stack frame attached to a <see cref="CalcError"/> raised inside a
/// user function body: the function's name and the source line of the call site.
/// Rendered by <see cref="ErrorFormatter"/> as the middle line
/// <c>in function 'NAME', called at line N</c> (spec §13).
/// </summary>
/// <param name="FunctionName">The name of the function whose body raised the error.</param>
/// <param name="CallLine">The 1-based source line of the call site.</param>
public readonly record struct CallFrame(string FunctionName, int CallLine);
