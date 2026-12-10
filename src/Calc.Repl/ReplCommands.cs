using System.Text;
using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.Core.Functions;
using Calc.IO;
using System.Globalization;

namespace Calc.Repl;

/// <summary>
/// Dispatches REPL meta-commands (lines beginning with <c>:</c>) against a
/// <see cref="Session"/>. Pure with respect to I/O: it returns the text to print and a
/// signal for whether the loop should continue or exit — the loop owns the actual writing.
/// </summary>
public static class ReplCommands
{
    /// <summary>All REPL command names — the canonical completion source for <c>:</c> commands.</summary>
    public static readonly System.Collections.Immutable.ImmutableArray<string> CommandNames =
    [
        ":quit", ":help", ":vars", ":units", ":clear", ":undo", ":type", ":info",
        ":precision", ":angle", ":base", ":load", ":reload", ":watch", ":unwatch", ":reset",
        ":complex", ":strict", ":plot-save",
    ];

    /// <summary>Whether the input line is a meta-command (starts with <c>:</c>).</summary>
    public static bool IsCommand(string line) => line.TrimStart().StartsWith(':');

    /// <summary>
    /// Executes a meta-command against <paramref name="session"/>.
    /// Script-related commands (<c>:load</c>, <c>:reload</c>, <c>:watch</c>,
    /// <c>:unwatch</c>, <c>:reset</c>) are delegated to <paramref name="scripts"/>.
    /// </summary>
    /// <param name="line">The raw command line (leading/trailing whitespace tolerated).</param>
    /// <param name="session">The session whose state the command may inspect or mutate.</param>
    /// <param name="scripts">The stateful handler for script-related commands.</param>
    /// <param name="fileSystem">Optional filesystem used by <c>:plot-save</c> (defaults to <see cref="FileSystem.Default"/>).</param>
    /// <returns>The outcome: text for stdout, text for stderr, and the loop action.</returns>
    public static CommandOutcome Dispatch(string line, Session session, ScriptCommands? scripts = null,
        IFileSystem? fileSystem = null)
    {
        var trimmed = line.Trim();

        // Split on first whitespace to get the command name and optional argument.
        var spaceIdx = trimmed.IndexOf(' ');
        var name = spaceIdx < 0 ? trimmed : trimmed[..spaceIdx];
        var arg = spaceIdx < 0 ? string.Empty : trimmed[(spaceIdx + 1)..].TrimStart();

        return name switch
        {
            ":quit" => CommandOutcome.Quit(),
            ":help" => CommandOutcome.Ok(HelpText()),
            ":vars" => CommandOutcome.Ok(RenderVars(session)),
            ":units" => CommandOutcome.Ok(RenderUnits(session)),
            ":clear" => Clear(session),
            ":undo" => Undo(session),
            ":type" => TypeOf(arg, session),
            ":info" => Info(arg),
            ":precision" => SetPrecision(arg, session),
            ":angle" => SetAngle(arg, session),
            ":base" => SetBase(arg, session),
            // P5-007: complex-mode and strict-mode toggles.
            ":complex" => SetComplex(arg, session),
            ":strict" => SetStrict(arg, session),
            ":plot-save" => PlotSave(arg, session, fileSystem ?? FileSystem.Default),
            ":load" when scripts is not null => scripts.Load(arg, session),
            ":reload" when scripts is not null => scripts.Reload(session),
            ":watch" when scripts is not null => scripts.Watch(arg, session),
            ":unwatch" when scripts is not null => scripts.Unwatch(),
            ":reset" when scripts is not null => scripts.Reset(session),
            _ => CommandOutcome.Fail($"Error[unknown-command] '{trimmed}' is not a REPL command; try :help"),
        };
    }

    private static CommandOutcome PlotSave(string arg, Session session, IFileSystem fileSystem)
    {
        var path = arg.Trim();
        if (path.Length >= 2 && path[0] == '"' && path[^1] == '"')
        {
            path = path[1..^1].Trim();
        }

        if (path.Length == 0)
        {
            return CommandOutcome.Fail("Error[usage] :plot-save requires a file path, e.g. :plot-save plot.svg");
        }

        if (session.LastPlot is not { } plot)
        {
            return CommandOutcome.Fail("Error[runtime] no plot to save; evaluate a plot expression first");
        }

        try
        {
            var exporter = new PlotExporter(fileSystem);
            exporter.SaveSvg(path, plot.RenderSvg());
            return CommandOutcome.Ok($"saved SVG plot to {path}");
        }
        catch (CalcError err)
        {
            return CommandOutcome.Fail(ErrorFormatter.Format(err));
        }
    }

    private static CommandOutcome SetAngle(string arg, Session session) =>
        arg.Trim() switch
        {
            "rad" => Ack(session, s => s.SetAngleMode(AngleMode.Radians), "angle mode set to rad"),
            "deg" => Ack(session, s => s.SetAngleMode(AngleMode.Degrees), "angle mode set to deg"),
            "grad" => Ack(session, s => s.SetAngleMode(AngleMode.Gradians), "angle mode set to grad"),
            _ => CommandOutcome.Fail("Error[usage] :angle expects one of rad, deg, grad"),
        };

    // P5-007: :complex on|off — toggle complex-number promotion.
    private static CommandOutcome SetComplex(string arg, Session session) =>
        arg.Trim() switch
        {
            "on" => Ack(session, s => s.SetComplex(true), "complex mode on"),
            "off" => Ack(session, s => s.SetComplex(false), "complex mode off"),
            _ => CommandOutcome.Fail("Error[usage] :complex expects on or off"),
        };

    // P5-007: :strict on|off — toggle strict evaluation mode.
    private static CommandOutcome SetStrict(string arg, Session session) =>
        arg.Trim() switch
        {
            "on" => Ack(session, s => s.SetStrict(true), "strict mode on"),
            "off" => Ack(session, s => s.SetStrict(false), "strict mode off"),
            _ => CommandOutcome.Fail("Error[usage] :strict expects on or off"),
        };

    private static CommandOutcome SetBase(string arg, Session session)
    {
        if (int.TryParse(arg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var b)
            && b is 2 or 8 or 10 or 16)
        {
            session.SetIntegerBase(b);
            return CommandOutcome.Ok($"base set to {b}");
        }

        return CommandOutcome.Fail("Error[usage] :base expects one of 2, 8, 10, 16");
    }

    private static CommandOutcome SetPrecision(string arg, Session session)
    {
        if (int.TryParse(arg.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var p)
            && p >= 1)
        {
            session.SetPrecision(p);
            return CommandOutcome.Ok($"precision set to {p}");
        }

        return CommandOutcome.Fail("Error[usage] :precision expects a positive integer (≥ 1)");
    }

    // Apply a mutation to the session and return an acknowledgement message.
    private static CommandOutcome Ack(Session session, Action<Session> mutate, string message)
    {
        mutate(session);
        return CommandOutcome.Ok(message);
    }

    private static CommandOutcome TypeOf(string arg, Session session)
    {
        if (arg.Length == 0)
        {
            return CommandOutcome.Fail("Error[usage] :type requires an expression, e.g. :type x");
        }

        var result = session.TypeOf(arg);
        return result.Error is { } error
            ? CommandOutcome.Fail(ErrorFormatter.Format(error, arg))
            : CommandOutcome.Ok($"  {arg} : {result.Name}");
    }

    private static CommandOutcome Info(string arg)
    {
        if (arg.Length == 0)
        {
            return CommandOutcome.Fail("Error[usage] :info requires a built-in name, e.g. :info sqrt");
        }

        if (BuiltinFunctions.TryGetInfo(arg, out var info))
        {
            var signature = BuiltinFunctions.RenderSignature(arg);
            return CommandOutcome.Ok(
                $"  {arg} : built-in function, signature: {signature}, arity: {info.Arity}\n  {info.Description}");
        }

        if (HigherOrderFunctions.TryGetInfo(arg, out var hoInfo))
        {
            var signature = HigherOrderFunctions.RenderSignature(arg);
            return CommandOutcome.Ok(
                $"  {arg} : built-in higher-order function, signature: {signature}, arity: {hoInfo.Arity}\n  {hoInfo.Description}");
        }

        var suggestion = BuiltinFunctions.ClosestBuiltin(arg) ?? HigherOrderFunctions.ClosestHigherOrder(arg);
        return CommandOutcome.Ok(suggestion is null
            ? $"  '{arg}' is not a built-in"
            : $"  '{arg}' is not a built-in\n  did you mean '{suggestion}'?");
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

    // Render the :units listing: built-in categories with their members (2-space indent,
    // category name, colon, comma-separated members), then any user-defined units under
    // a "user-defined" heading. Mirrors the :vars rendering style.
    private static string RenderUnits(Session session)
    {
        var sb = new StringBuilder();
        var first = true;
        foreach (var (category, members) in session.UnitCategories)
        {
            if (!first) sb.Append('\n');
            first = false;
            sb.Append("  ").Append(category).Append(": ").Append(string.Join(", ", members));
        }

        var userUnits = session.UserDefinedUnits;
        if (userUnits.Count > 0)
        {
            if (!first) sb.Append('\n');
            sb.Append("  user-defined: ").Append(string.Join(", ", userUnits));
        }

        return sb.Length > 0 ? sb.ToString() : "  (no units)";
    }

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

    private static string HelpText() =>
        """
        REPL commands:
          :help            show this help
          :vars            list bound variables and functions
          :type EXPR       show the type of an expression or binding
          :info NAME       show a built-in's signature, arity, and description
          :units           list built-in unit categories and any user-defined units
          :clear           remove all bindings (and ans)
          :undo            revert the last binding/clear
          :quit            exit the REPL
          :load FILE       load a .calc, .csv, .tsv, or .json file into the session
          :reload          re-run the last loaded file (clears prior bindings first)
          :watch FILE      load FILE and re-run it automatically on each save
          :unwatch         stop watching the current file
          :reset           clear all bindings and re-run the loaded/watched file
          :plot-save FILE  export the most recent plot in this session as standalone SVG
          :precision <n>   set significant digits (e.g. :precision 4)
          :angle <mode>    set angle mode: rad | deg | grad
          :base <radix>    set integer display base: 2 | 8 | 10 | 16
          :complex on|off  toggle complex-number promotion (off: sqrt(-1) → Error[domain])
          :strict on|off   toggle strict mode: no implicit complex promotion; trig/exp/log
                           require dimensionless input; underflow to zero emits Warning[underflow]

        Enter expressions to evaluate them; `let` bindings and `ans` persist across lines.

        Collection ops: length v, first v, last v, reverse v, take n v, drop n v,
          sort v, unique v, zip a b, flatten c, contains v x
          (first/last on [] is an empty-collection error; take/drop clamp to bounds —
           take 10 [1,2,3] is [1, 2, 3], drop 10 [1,2,3] is []; a negative or
           non-integer count is an error; sort/unique on [] is []; zip needs equal
           lengths (else dimension-mismatch); flatten concatenates a vector-of-vectors
           or a matrix; contains tests membership)

        Higher-order functions (map, filter, reduce, zipWith, sortBy) take a lambda (x -> ...),
          an underscore form (_ * 2), or a named function — e.g. map (_ * 2) [1, 2, 3], filter (_ > 0) v.
          reduce folds a 2-argument function over a vector with an initial accumulator
            (reduce (x y -> x + y) 0 [1, 2, 3, 4] is 10; reduce f init [] is init).
          zipWith combines two equal-length vectors element-by-element
            (zipWith (x y -> x + y) [1, 2, 3] [4, 5, 6] is [5, 7, 9]); unequal lengths are an error.
          sortBy orders a vector ascending by a computed key
            (sortBy (_ * -1) [3, 1, 4] is [4, 3, 1]).

        Multiline input: a continuation prompt (....>) appears when the input is incomplete.
          Press Enter on a blank line to cancel a continuation, or submit an indented body.

        Tab completion: press Tab to complete function names, variable names, unit names,
          REPL commands, and file paths after :load/:watch.
        Line editing: Up/Down recall retained history; Left/Right and Home/End move the caret.
        """;
}
