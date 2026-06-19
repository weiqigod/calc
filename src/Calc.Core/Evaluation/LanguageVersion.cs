using System.Collections.Immutable;

namespace Calc.Core.Evaluation;

/// <summary>
/// The set of language versions this build supports, and the policy for validating
/// a requested version (spec §12, Language Versioning). Pure; no I/O. Shared by the
/// <c>--lang-version</c> flag and the <c>#!calc lang=</c> script pragma.
/// </summary>
public static class LanguageVersion
{
    /// <summary>The versions this build accepts, in display order.</summary>
    public static readonly ImmutableArray<string> Supported = ImmutableArray.Create("1.0");

    /// <summary>The latest (default) version, used when none is pinned.</summary>
    public static string Latest => Supported[^1];

    /// <summary>True when <paramref name="version"/> is exactly one of the supported versions.</summary>
    public static bool IsSupported(string version) => Supported.Contains(version);

    /// <summary>The supported-versions list rendered for messages (e.g. <c>1.0</c>).</summary>
    public static string SupportedList => string.Join(", ", Supported);

    /// <summary>The canonical unsupported-version message body (no <c>Error[...]</c> prefix).</summary>
    public static string UnsupportedMessage(string version) =>
        $"language version '{version}' is not supported; this build supports {SupportedList}";
}
