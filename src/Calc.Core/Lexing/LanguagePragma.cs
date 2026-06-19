using System;

namespace Calc.Core.Lexing;

/// <summary>The outcome of inspecting a script's first line for a calc language pragma.</summary>
/// <param name="DeclaredVersion">The version from a <c>#!calc lang=X.Y</c> pragma, or
/// <c>null</c> when the first line is not a calc pragma (absent, a generic shebang, an
/// ordinary comment, or ordinary source).</param>
public readonly record struct PragmaResult(string? DeclaredVersion);

/// <summary>
/// Recognises an optional first-line <c>#!calc lang=X.Y</c> pragma (spec §12). Pure
/// (string in, result out): the lexer already discards any <c>#</c>-leading line as a
/// comment, so this only <em>extracts the declared version</em>; a generic shebang
/// (<c>#!/usr/bin/env calc</c>) or any non-pragma first line yields a null version.
/// </summary>
public static class LanguagePragma
{
    private const string Prefix = "#!calc";
    private const string LangKey = "lang=";

    /// <summary>Inspects the first physical line of <paramref name="source"/> for a calc pragma.</summary>
    public static PragmaResult Detect(string source)
    {
        if (string.IsNullOrEmpty(source))
        {
            return new PragmaResult(null);
        }

        // Tolerate a leading UTF-8 BOM; inspect only the first physical line.
        var start = source[0] == '﻿' ? 1 : 0;
        var newline = source.IndexOf('\n', start);
        var firstLine = (newline < 0 ? source[start..] : source[start..newline])
            .TrimEnd('\r')
            .TrimEnd();

        if (!firstLine.StartsWith(Prefix, StringComparison.Ordinal))
        {
            return new PragmaResult(null);
        }

        // A generic "#!/usr/bin/env calc" starts with "#!/", not "#!calc", so never reaches here.
        var rest = firstLine[Prefix.Length..].Trim();
        if (!rest.StartsWith(LangKey, StringComparison.Ordinal))
        {
            return new PragmaResult(null);
        }

        var version = rest[LangKey.Length..].Trim();
        return new PragmaResult(version.Length == 0 ? null : version);
    }
}
