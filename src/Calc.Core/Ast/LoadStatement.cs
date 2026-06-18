namespace Calc.Core.Ast;

/// <summary>
/// A <c>load "PATH"</c> statement (spec §11): loads a data file at <paramref name="Path"/>
/// into the current scope. The path must be a string literal in source. Silent — like a
/// <see cref="LetBinding"/>, it advances the environment but returns no value.
/// Evaluation depends on an import-resolver delegate injected into the evaluator/session;
/// when unset (bare <see cref="Interpreter.Run"/> path), this raises
/// <see cref="Errors.ErrorKind.UnsupportedFormat"/> — the feature stays invisible-not-broken
/// outside the REPL/script path.
/// </summary>
/// <param name="Path">The file path string literal (verbatim from source, without quotes).</param>
public sealed record LoadStatement(string Path) : Expr;
