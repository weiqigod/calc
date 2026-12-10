using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Calc.Core.Ast;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Types;
using Calc.Core.Units;

namespace Calc.IO;

/// <summary>
/// Parses a JSON data file into named <see cref="CalcValue"/> bindings (spec §11).
/// Handles vars-seed (Shape 1), plain object (Shape 2), tabular array of uniform
/// objects (Shape 3), and array of bare numbers (Shape 4).
/// </summary>
/// <remarks>
/// Pure over its inputs — no file I/O. Syntactically invalid JSON is mapped to
/// a <see cref="CalcError"/> of kind <see cref="ErrorKind.JsonParse"/> (spec §11).
/// </remarks>
public static class JsonPipeline
{
    private const int MaxNestingDepth = 50;

    /// <summary>Parses <paramref name="text"/> into ordered bindings + warnings.</summary>
    /// <param name="text">The full JSON file text.</param>
    /// <param name="fileStem">The file name without extension, for Shape 4 naming.</param>
    /// <param name="units">
    /// The unit registry to use when attaching units from vars-seed entries.
    /// Defaults to a fresh built-in registry — vars-seed only uses standard units.
    /// </param>
    /// <exception cref="CalcError">
    /// <see cref="ErrorKind.JsonParse"/> when the text is not syntactically valid JSON.
    /// </exception>
    public static JsonParseResult Process(string text, string fileStem = "file", UnitRegistry? units = null)
    {
        ValidateNestingDepth(text);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = MaxNestingDepth });
        }
        catch (JsonException ex)
        {
            // JsonException.LineNumber is 0-based and null when position is unknown.
            var line = (ex.LineNumber ?? 0) + 1;

            // System.Text.Json's full message is verbose and culture-variant, so we do not
            // surface it directly. Its "invalid start of …" family begins with the offending
            // token in single quotes (e.g. "']' is an invalid start of a property name.").
            // We extract just that token to align with the spec §11 shape:
            //   "at line N: unexpected token ']'"
            // When the message does not start with a quoted token (e.g. the trailing-comma
            // diagnostic) we fall back to the generic "invalid JSON". Position always comes
            // from the structured LineNumber field, never from parsing the message text.
            // The spec §11 error text is NOT an auto-extracted #=> golden (gen-golden.py
            // only processes ```calc fences), so this close-but-stable approximation is
            // intentional and documented here.
            var match = Regex.Match(ex.Message, @"^'(?<tok>[^']*)'");
            var detail = match.Success
                ? $"unexpected token '{match.Groups["tok"].Value}'"
                : "invalid JSON";

            throw new CalcError(
                ErrorKind.JsonParse,
                SourceSpan.None,
                $"at line {line}: {detail}",
                hint: "check for trailing commas or missing values");
        }

        using (doc)
        {
            var root = doc.RootElement;

            // Materialise everything into immutable arrays while `doc` is alive —
            // JsonElement structs become invalid after Dispose.
            return root.ValueKind switch
            {
                JsonValueKind.Object => ProcessObject(root, units ?? new UnitRegistry()),
                JsonValueKind.Array => ProcessArray(root, fileStem),
                _ => WholeFileSkip("skipped JSON: top-level value is not an object or array"),
            };
        }
    }

    // Count object/array nesting while respecting JSON string escaping. This gives the
    // documented 50-level limit a stable error instead of exposing the runtime's generic
    // max-depth JsonException, whose wording and default may change.
    private static void ValidateNestingDepth(string text)
    {
        var depth = 0;
        var inString = false;
        var escaped = false;

        foreach (var ch in text)
        {
            if (inString)
            {
                if (escaped)
                {
                    escaped = false;
                }
                else if (ch == '\\')
                {
                    escaped = true;
                }
                else if (ch == '"')
                {
                    inString = false;
                }

                continue;
            }

            if (ch == '"')
            {
                inString = true;
            }
            else if (ch is '{' or '[')
            {
                depth++;
                if (depth > MaxNestingDepth)
                {
                    throw new CalcError(
                        ErrorKind.JsonParse,
                        SourceSpan.None,
                        $"JSON nesting depth exceeds the maximum of {MaxNestingDepth} levels");
                }
            }
            else if (ch is '}' or ']')
            {
                depth--;
            }
        }
    }

    // ─────────────────────────────────────────────
    // Object dispatch (Shape 1 + Shape 2)
    // ─────────────────────────────────────────────

    private static JsonParseResult ProcessObject(JsonElement root, UnitRegistry units)
    {
        // Shape 1: {"vars":{...}} seed format (spec §11) — the only shape that attaches units.
        if (root.TryGetProperty("vars", out var vars) && vars.ValueKind == JsonValueKind.Object)
        {
            return ProcessVarsFormat(vars, units);
        }

        // Shape 2: plain object — process per-key.
        return ProcessPlainObject(root);
    }

    // Shape 1: each entry is {value, optional unit}. Values map via the existing
    // TryMapValue path; a declared "unit" string is attached via UnitValueOps (the
    // withUnit path). Entries without a usable "value", or with a bad shape, are
    // skipped with a warning. An unknown/malformed unit aborts the load (UnknownUnit/
    // Parse propagate) — matching withUnit behaviour.
    private static JsonParseResult ProcessVarsFormat(JsonElement vars, UnitRegistry units)
    {
        var bindings = ImmutableArray.CreateBuilder<ImportedBinding>();
        var warnings = ImmutableArray.CreateBuilder<string>();

        foreach (var prop in vars.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object
                || !prop.Value.TryGetProperty("value", out var valueEl))
            {
                warnings.Add($"skipped var '{prop.Name}': expected an object with a 'value' key");
                continue;
            }

            if (!TryMapValue(valueEl, out var mapped, out var skipReason))
            {
                warnings.Add($"skipped var '{prop.Name}': {skipReason}");
                continue;
            }

            var value = mapped!;
            if (prop.Value.TryGetProperty("unit", out var unitEl)
                && unitEl.ValueKind == JsonValueKind.String)
            {
                // Propagates UnknownUnit / Parse (aborts the load), matching withUnit.
                // ! justified: ValueKind == String is checked on line 127; GetString() is non-null for string-kind elements.
                value = UnitValueOps.AttachUnit(value, unitEl.GetString()!, units);
            }

            bindings.Add(new ImportedBinding(prop.Name, value));
        }

        return new JsonParseResult(bindings.ToImmutable(), warnings.ToImmutable());
    }

    private static JsonParseResult ProcessPlainObject(JsonElement obj)
    {
        var bindings = ImmutableArray.CreateBuilder<ImportedBinding>();
        var warnings = ImmutableArray.CreateBuilder<string>();

        foreach (var prop in obj.EnumerateObject())
        {
            if (TryMapValue(prop.Value, out var value, out var skipReason))
            {
                bindings.Add(new ImportedBinding(prop.Name, value!));
            }
            else
            {
                warnings.Add($"skipped key '{prop.Name}': {skipReason}");
            }
        }

        return new JsonParseResult(bindings.ToImmutable(), warnings.ToImmutable());
    }

    // ─────────────────────────────────────────────
    // Array dispatch (Shape 3 + Shape 4)
    // ─────────────────────────────────────────────

    private static JsonParseResult ProcessArray(JsonElement arr, string fileStem)
    {
        // Empty array → whole-file skip.
        if (arr.GetArrayLength() == 0)
        {
            return WholeFileSkip("empty array — nothing to import");
        }

        // Sub-classify: tabular > number-array > otherwise skip.
        if (IsTabularArray(arr))
        {
            return ProcessTabularArray(arr);
        }

        if (IsNumberArray(arr))
        {
            return ProcessNumberArray(arr, fileStem);
        }

        return WholeFileSkip(
            "skipped array: not a uniform-object table or number array");
    }

    private static bool IsNumberArray(JsonElement arr)
    {
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Number)
                return false;
        }

        return true;
    }

    private static bool IsTabularArray(JsonElement arr)
    {
        // All elements must be objects with identical key sets.
        var keySet = (HashSet<string>?)null;
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
                return false;

            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var prop in el.EnumerateObject())
            {
                keys.Add(prop.Name);
            }

            if (keySet is null)
            {
                keySet = keys;
            }
            else if (!keySet.SetEquals(keys))
            {
                return false;
            }
        }

        return keySet is not null;
    }

    // Shape 3: tabular array — each key becomes a column vector.
    // Columns with any non-numeric (non-null) cell are skipped with a warning.
    private static JsonParseResult ProcessTabularArray(JsonElement arr)
    {
        // First object defines key order (document order of first row).
        var firstObj = arr.EnumerateArray().First();
        var keys = firstObj.EnumerateObject().Select(p => p.Name).ToList();
        return ProcessTabularArrayClean(arr, keys);
    }

    private static JsonParseResult ProcessTabularArrayClean(JsonElement arr, List<string> keys)
    {
        var rows = arr.EnumerateArray().ToList();
        // Determine which columns have exclusively numeric (or null) values.
        var badColumns = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            foreach (var key in keys)
            {
                var cell = row.GetProperty(key);
                if (cell.ValueKind != JsonValueKind.Number && cell.ValueKind != JsonValueKind.Null)
                {
                    badColumns.Add(key);
                }
            }
        }

        var columns = ImmutableArray.CreateBuilder<ImportedColumn>();
        var warnings = ImmutableArray.CreateBuilder<string>();

        foreach (var key in keys)
        {
            if (badColumns.Contains(key))
            {
                warnings.Add($"skipped column '{key}': contains non-numeric values");
                continue;
            }

            var elements = ImmutableArray.CreateBuilder<CalcValue>(rows.Count);
            foreach (var row in rows)
            {
                var cell = row.GetProperty(key);
                elements.Add(cell.ValueKind == JsonValueKind.Null
                    ? new NaNValue()
                    : MapNumber(cell));
            }

            columns.Add(new ImportedColumn(key, new VectorValue(elements.ToImmutable())));
        }

        // Shape 3 routes through the column channel so the REPL renders the CSV-style
        // "loaded N columns: ..." summary (spec §11), not "loaded N bindings: ...".
        return new JsonParseResult(
            ImmutableArray<ImportedBinding>.Empty,
            warnings.ToImmutable(),
            Columns: columns.ToImmutable());
    }

    // Shape 4: array of bare numbers → single vector named after the sanitized file stem.
    private static JsonParseResult ProcessNumberArray(JsonElement arr, string fileStem)
    {
        var elements = ImmutableArray.CreateBuilder<CalcValue>(arr.GetArrayLength());
        foreach (var el in arr.EnumerateArray())
        {
            elements.Add(MapNumber(el));
        }

        var name = HeaderSanitizer.Sanitize(fileStem);
        if (string.IsNullOrEmpty(name))
        {
            name = "data";
        }

        var binding = new ImportedBinding(name, new VectorValue(elements.ToImmutable()));
        return new JsonParseResult(
            ImmutableArray.Create(binding),
            ImmutableArray<string>.Empty);
    }

    // ─────────────────────────────────────────────
    // Per-key value mapping (Shape 2)
    // ─────────────────────────────────────────────

    private static bool TryMapValue(
        JsonElement el,
        out CalcValue? mapped,
        out string? skipReason)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Number:
                mapped = MapNumber(el);
                skipReason = null;
                return true;

            case JsonValueKind.True:
                mapped = new BooleanValue(true);
                skipReason = null;
                return true;

            case JsonValueKind.False:
                mapped = new BooleanValue(false);
                skipReason = null;
                return true;

            case JsonValueKind.Array:
                return TryMapArray(el, out mapped, out skipReason);

            case JsonValueKind.Object:
                return TryMapComplex(el, out mapped, out skipReason);

            case JsonValueKind.String:
                mapped = null;
                skipReason = "string values are not supported";
                return false;

            case JsonValueKind.Null:
                mapped = null;
                skipReason = "null values are not supported";
                return false;

            default:
                mapped = null;
                skipReason = $"unsupported JSON kind: {el.ValueKind}";
                return false;
        }
    }

    private static bool TryMapArray(
        JsonElement arr,
        out CalcValue? mapped,
        out string? skipReason)
    {
        if (arr.GetArrayLength() == 0)
        {
            mapped = null;
            skipReason = "empty arrays are not supported";
            return false;
        }

        // All-number array → VectorValue.
        if (IsNumberArray(arr))
        {
            var elements = ImmutableArray.CreateBuilder<CalcValue>(arr.GetArrayLength());
            foreach (var el in arr.EnumerateArray())
            {
                elements.Add(MapNumber(el));
            }

            mapped = new VectorValue(elements.ToImmutable());
            skipReason = null;
            return true;
        }

        // All-array inner → try matrix (must be all-number rows of equal length).
        var firstEl = arr.EnumerateArray().First();
        if (firstEl.ValueKind == JsonValueKind.Array)
        {
            return TryMapMatrix(arr, out mapped, out skipReason);
        }

        // Mixed (non-number, non-array) → skip.
        mapped = null;
        skipReason = "mixed-type array is not supported";
        return false;
    }

    private static bool TryMapMatrix(
        JsonElement arr,
        out CalcValue? mapped,
        out string? skipReason)
    {
        var rows = arr.EnumerateArray().ToList();
        var firstRow = rows[0];

        // First row must be all numbers.
        if (!IsNumberArray(firstRow))
        {
            mapped = null;
            skipReason = "inner array contains non-numeric values";
            return false;
        }

        var cols = firstRow.GetArrayLength();

        // All rows must be all-number and same length.
        var elements = ImmutableArray.CreateBuilder<CalcValue>(rows.Count * cols);
        foreach (var row in rows)
        {
            if (row.ValueKind != JsonValueKind.Array
                || row.GetArrayLength() != cols
                || !IsNumberArray(row))
            {
                mapped = null;
                skipReason = "ragged or non-numeric inner arrays (not a matrix)";
                return false;
            }

            foreach (var el in row.EnumerateArray())
            {
                elements.Add(MapNumber(el));
            }
        }

        mapped = MatrixValue.FromElements(rows.Count, cols, elements.ToImmutable());
        skipReason = null;
        return true;
    }

    private static bool TryMapComplex(
        JsonElement obj,
        out CalcValue? mapped,
        out string? skipReason)
    {
        // Must have exactly two properties: "re" and "im", both numbers.
        var propCount = 0;
        var hasRe = false;
        var hasIm = false;
        decimal re = 0, im = 0;

        foreach (var prop in obj.EnumerateObject())
        {
            propCount++;
            if (propCount > 2)
                break;

            if (prop.Name == "re" && prop.Value.ValueKind == JsonValueKind.Number)
            {
                hasRe = true;
                re = ParseDecimal(prop.Value);
            }
            else if (prop.Name == "im" && prop.Value.ValueKind == JsonValueKind.Number)
            {
                hasIm = true;
                im = ParseDecimal(prop.Value);
            }
        }

        if (propCount == 2 && hasRe && hasIm)
        {
            mapped = new ComplexValue(re, im);
            skipReason = null;
            return true;
        }

        mapped = null;
        skipReason = "nested objects are not supported (did you mean {re, im} for complex?)";
        return false;
    }

    // ─────────────────────────────────────────────
    // Number mapping (spec §1.4 raw-text rule)
    // ─────────────────────────────────────────────

    private static CalcValue MapNumber(JsonElement number)
    {
        var raw = number.GetRawText();

        // If raw text contains '.', 'e', or 'E' → float ScalarValue.
        if (raw.Contains('.') || raw.Contains('e') || raw.Contains('E'))
        {
            return new ScalarValue(ParseDecimal(number), IsFloat: true);
        }

        // Try Int64 first.
        if (number.TryGetInt64(out var l))
        {
            return new IntegerValue(l);
        }

        // Overflow: large integer → ScalarValue(IsFloat:false).
        return new ScalarValue(ParseDecimal(number), IsFloat: false);
    }

    private static decimal ParseDecimal(JsonElement number) =>
        decimal.Parse(number.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture);

    // ─────────────────────────────────────────────
    // Helpers
    // ─────────────────────────────────────────────

    private static JsonParseResult WholeFileSkip(string warning) =>
        new JsonParseResult(
            ImmutableArray<ImportedBinding>.Empty,
            ImmutableArray.Create(warning));
}
