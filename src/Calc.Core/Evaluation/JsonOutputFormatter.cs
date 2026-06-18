using System.Globalization;
using System.Text;
using Calc.Core.Errors;
using Calc.Core.Types;

namespace Calc.Core.Evaluation;

/// <summary>
/// Builds the spec §10 JSON envelope from a <see cref="JsonRunResult"/>.
/// Output is compact (no spaces): <c>{"results":[…],"precision":12,"angle":"rad","errors":[]}</c>.
/// Per-result items are <c>{"expr":"…","value":…}</c> for bare expressions (with an optional
/// <c>"unit"</c> key for homogeneous-unit vectors/matrices) and
/// <c>{"name":"…","value":…}</c> for let/function bindings (only when the caller requests
/// <c>showExpr</c>). An error appears as at most one element in the <c>errors</c> array
/// (fail-fast evaluation → at most one error per run).
/// Pure string production — no I/O — so the <c>Calc.Core</c> zero-I/O boundary holds.
/// </summary>
public static class JsonOutputFormatter
{
    /// <summary>
    /// Serialises a <see cref="JsonRunResult"/> to the spec §10 compact JSON envelope.
    /// </summary>
    /// <param name="result">The structured evaluation result to serialise.</param>
    /// <returns>A single-line compact JSON string.</returns>
    public static string Format(in JsonRunResult result)
    {
        var sb = new StringBuilder();
        sb.Append("{\"results\":[");
        var first = true;
        foreach (var item in result.SafeResults)
        {
            if (!first)
            {
                sb.Append(',');
            }

            first = false;
            sb.Append('{');

            if (item.Name is { } name)
            {
                // let / function binding: emit "name":"x"
                sb.Append("\"name\":").Append(JsonValueFormatter.FormatValue(new StringValue(name)));
            }
            else
            {
                // bare expression: emit "expr":"source text"
                sb.Append("\"expr\":").Append(
                    JsonValueFormatter.FormatValue(new StringValue(item.Expr ?? string.Empty)));
            }

            sb.Append(",\"value\":").Append(JsonValueFormatter.FormatValue(item.Value, result.Precision));

            if (JsonValueFormatter.UnitOf(item.Value) is { } unit)
            {
                sb.Append(",\"unit\":").Append(JsonValueFormatter.FormatValue(new StringValue(unit)));
            }

            sb.Append('}');
        }

        sb.Append("],\"precision\":")
          .Append(result.Precision.ToString(CultureInfo.InvariantCulture));

        sb.Append(",\"angle\":").Append(JsonValueFormatter.FormatValue(new StringValue(result.Angle)));

        sb.Append(",\"errors\":[");
        if (result.Error is { } err)
        {
            // Fail-fast → at most one error. Emit a minimal error object: kind + message.
            sb.Append("{\"kind\":")
              .Append(JsonValueFormatter.FormatValue(new StringValue(ErrorFormatter.KindToken(err.Kind))))
              .Append(",\"message\":")
              .Append(JsonValueFormatter.FormatValue(new StringValue(err.Message)))
              .Append('}');
        }

        sb.Append("]}");
        return sb.ToString();
    }
}
