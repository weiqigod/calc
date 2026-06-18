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
/// <c>showExpr</c>). In fail-fast mode the <c>errors</c> array contains at most one element;
/// under <c>--continue</c> it may carry multiple error objects (one per failing statement).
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

            // Spec §10: a decimal that loses precision when round-tripped through double emits a
            // lossless "repr" string BEFORE the machine "value" number. The normal path is unchanged.
            // ReprOf is computed once and forwarded to MachineValue to avoid a second IsLossyThroughDouble call.
            if (JsonValueFormatter.ReprOf(item.Value) is { } repr)
            {
                sb.Append(",\"repr\":").Append(JsonValueFormatter.FormatValue(new StringValue(repr)));
                sb.Append(",\"value\":").Append(
                    JsonValueFormatter.MachineValue(item.Value, result.Precision, repr, result.Notation));
            }
            else
            {
                sb.Append(",\"value\":").Append(
                    JsonValueFormatter.FormatValue(item.Value, result.Precision, result.Notation));
            }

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
        var firstErr = true;
        foreach (var err in result.SafeErrors)
        {
            if (!firstErr) sb.Append(',');
            firstErr = false;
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
