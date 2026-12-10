namespace Calc.IO;

/// <summary>
/// Routes a file to the correct import pipeline based on its extension.
/// The single internal entry point behind REPL <c>:load</c>, in-script <c>load</c>,
/// and (in a later phase) CLI <c>-f</c> re-plumb.
/// </summary>
public static class DataImporter
{
    /// <summary>Supported import kinds, keyed by file extension.</summary>
    public enum ImportKind
    {
        /// <summary>A <c>.calc</c> script file — evaluated statement by statement.</summary>
        Calc,
        /// <summary>A comma-separated values file (<c>.csv</c>).</summary>
        Csv,
        /// <summary>A tab-separated values file (<c>.tsv</c>).</summary>
        Tsv,
        /// <summary>A JSON data file (<c>.json</c>).</summary>
        Json,
        /// <summary>An extension that has no registered importer (raises UnsupportedFormat).</summary>
        Unsupported,
    }

    /// <summary>
    /// Returns the <see cref="ImportKind"/> for <paramref name="path"/> based solely on
    /// its file extension. Case-insensitive.
    /// </summary>
    /// <param name="path">The file path (extension only is inspected).</param>
    /// <returns>The matching <see cref="ImportKind"/>.</returns>
    public static ImportKind Classify(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.ToLowerInvariant() switch
        {
            ".calc" => ImportKind.Calc,
            ".csv" => ImportKind.Csv,
            ".tsv" => ImportKind.Tsv,
            ".json" => ImportKind.Json,
            _ => ImportKind.Unsupported,
        };
    }

    /// <summary>
    /// Processes a JSON data file's text into named bindings (spec §11).
    /// </summary>
    /// <param name="text">The full JSON file text.</param>
    /// <param name="fileStem">The file name without extension (Shape 4 naming).</param>
    public static JsonParseResult ProcessJson(string text, string fileStem) =>
        JsonPipeline.Process(text, fileStem);

    /// <summary>
    /// Processes a data file's text content through the appropriate pipeline.
    /// Only handles data kinds (<see cref="ImportKind.Csv"/> and
    /// <see cref="ImportKind.Tsv"/>); calling with <see cref="ImportKind.Calc"/> or
    /// <see cref="ImportKind.Unsupported"/> is a programmer bug.
    /// </summary>
    /// <param name="text">The full file text.</param>
    /// <param name="kind">The data kind (must be Csv or Tsv).</param>
    /// <returns>
    /// A <see cref="CsvParseResult"/> carrying the imported columns and any advisory
    /// warnings (renamed headers, skipped non-numeric columns, duplicate disambiguation).
    /// </returns>
    /// <exception cref="CalcError">
    /// Thrown with <see cref="Calc.Core.Errors.ErrorKind.CsvParse"/> when the file has
    /// ragged rows.
    /// </exception>
    public static CsvParseResult ProcessData(string text, ImportKind kind)
    {
        var delimiter = kind switch
        {
            ImportKind.Csv => ',',
            ImportKind.Tsv => '\t',
            _ => throw new InvalidOperationException(
                $"ProcessData only handles CSV/TSV; got {kind}"),
        };

        return CsvPipeline.Process(text, delimiter);
    }

    /// <summary>
    /// Streams a UTF-8 CSV or TSV byte <paramref name="stream"/> directly into packed
    /// column vectors without materializing a whole-file UTF-16 string.
    /// </summary>
    /// <param name="stream">Readable UTF-8 byte stream.</param>
    /// <param name="kind">The data kind (must be Csv or Tsv).</param>
    /// <param name="useFloat64">
    /// Whether fractional numeric columns should pack directly into binary64 (<see cref="double"/>).
    /// </param>
    /// <returns>A <see cref="CsvParseResult"/> carrying imported columns and advisory warnings.</returns>
    public static CsvParseResult ProcessData(Stream stream, ImportKind kind, bool useFloat64 = false)
    {
        var delimiter = kind switch
        {
            ImportKind.Csv => ',',
            ImportKind.Tsv => '\t',
            _ => throw new InvalidOperationException(
                $"ProcessData only handles CSV/TSV; got {kind}"),
        };

        return CsvPipeline.ProcessUtf8(stream, delimiter, useFloat64);
    }
}
