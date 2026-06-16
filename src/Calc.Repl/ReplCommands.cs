using System.Text;
using Calc.Core.Evaluation;

namespace Calc.Repl;

/// <summary>
/// Dispatches REPL meta-commands (lines beginning with <c>:</c>) against a
/// <see cref="Session"/>. Pure with respect to I/O: it returns the text to print and a
/// signal for whether the loop should continue or exit — the loop owns the actual writing.
/// </summary>
public static class ReplCommands
{
    /// <summary>Whether the input line is a meta-command (starts with <c>:</c>).</summary>
    public static bool IsCommand(string line) => line.TrimStart().StartsWith(':');

    /// <summary>
    /// Executes a meta-command against <paramref name="session"/>.
    /// </summary>
    /// <param name="line">The raw command line (leading/trailing whitespace tolerated).</param>
    /// <param name="session">The session whose state the command may inspect or mutate.</param>
    /// <returns>The outcome: text for stdout, text for stderr, and the loop action.</returns>
    public static CommandOutcome Dispatch(string line, Session session)
    {
        var name = line.Trim();
        return name switch
        {
            ":quit" => CommandOutcome.Quit(),
            ":help" => CommandOutcome.Ok(HelpText()),
            ":vars" => CommandOutcome.Ok(RenderVars(session)),
            ":clear" => Clear(session),
            ":undo" => Undo(session),
            _ => CommandOutcome.Fail($"Error[unknown-command] '{name}' is not a REPL command; try :help"),
        };
    }

    private static CommandOutcome Clear(Session session)
    {
        session.Clear();
        return CommandOutcome.Ok("cleared all bindings");
    }

    private static CommandOutcome Undo(Session session) =>
        session.TryUndo()
            ? CommandOutcome.Ok("undone")
            : CommandOutcome.Fail("Error[undo] nothing to undo");

    // Render the :vars listing per spec §9: a 2-space indent, names left-padded to the
    // widest name, then " = ", then the value summary. Empty session → a short notice.
    private static string RenderVars(Session session)
    {
        var rows = session.Bindings;
        if (rows.Count == 0)
        {
            return "  (no bindings)";
        }

        var width = rows.Max(r => r.Name.Length);
        var sb = new StringBuilder();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append("  ").Append(rows[i].Name.PadRight(width)).Append(" = ").Append(rows[i].Summary);
        }

        return sb.ToString();
    }

    // The :help listing reflects the current feature surface (the five commands shipped
    // in this slice). It grows as later slices add commands (:type, :info, :load, …).
    private static string HelpText() =>
        """
        REPL commands:
          :help    show this help
          :vars    list bound variables and functions
          :clear   remove all bindings (and ans)
          :undo    revert the last binding/clear
          :quit    exit the REPL

        Enter expressions to evaluate them; `let` bindings and `ans` persist across lines.
        """;
}
