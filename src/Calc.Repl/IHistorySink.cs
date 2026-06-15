namespace Calc.Repl;

/// <summary>Append-only sink for REPL input history (file-backed in production).</summary>
public interface IHistorySink
{
    /// <summary>Records one input line in history.</summary>
    void Append(string line);
}
