namespace Calc.Repl;

/// <summary>Append-only sink for REPL input history (file-backed in production).</summary>
public interface IHistorySink
{
    /// <summary>Records one input line in history.</summary>
    void Append(string line);

    /// <summary>Loads retained history entries from oldest to newest. Sinks without
    /// readable storage may return an empty list.</summary>
    /// <returns>The retained history entries.</returns>
    IReadOnlyList<string> Load() => Array.Empty<string>();
}
