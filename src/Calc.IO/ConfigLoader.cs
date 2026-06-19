namespace Calc.IO;

using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Tommy;

/// <summary>Best-effort loader for <c>$XDG_CONFIG_HOME/calc/config.toml</c> (spec §15).
/// Never throws and never fails the process: a whole-file parse error becomes a single
/// <c>Warning[config]</c>; a bad/unknown/out-of-range key becomes one warning and that key
/// falls back. Recognized-future sections/keys (<c>[units]</c>, <c>implicit_multiply</c>)
/// are ignored silently. Precedence (flags &gt; config &gt; defaults) is applied by the caller.</summary>
public static class ConfigLoader
{
    /// <summary>Resolves <c>$XDG_CONFIG_HOME/calc/config.toml</c> with the <c>~/.config</c>
    /// fallback, mirroring <see cref="Calc.Repl.HistoryFile"/> but on <c>XDG_CONFIG_HOME</c>.</summary>
    public static string ResolvePath() =>
        System.IO.Path.Combine(ResolveCalcConfigDir(), "config.toml");

    /// <summary>Resolves <c>$XDG_CONFIG_HOME/calc/init.calc</c> (the REPL startup script,
    /// spec §15) with the same <c>~/.config</c> fallback as <see cref="ResolvePath"/>.</summary>
    public static string ResolveInitScriptPath() =>
        System.IO.Path.Combine(ResolveCalcConfigDir(), "init.calc");

    // "$XDG_CONFIG_HOME/calc" with the ~/.config fallback. Shared by ResolvePath and
    // ResolveInitScriptPath so config.toml and init.calc always resolve in the same dir.
    private static string ResolveCalcConfigDir()
    {
        // Fully-qualified to avoid clash with Calc.Core.Evaluation.Environment.
        var configHome = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(configHome))
        {
            var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            configHome = System.IO.Path.Combine(home, ".config");
        }

        return System.IO.Path.Combine(configHome, "calc");
    }

    /// <summary>Loads config from the resolved path (production entry).</summary>
    public static ConfigResult Load() => Load(ResolvePath());

    /// <summary>Loads from an explicit path (test seam). Missing file → <see cref="ConfigResult.Empty"/>,
    /// no warning. Unreadable file → Empty, no warning (best-effort, mirrors HistoryFile).</summary>
    public static ConfigResult Load(string path)
    {
        if (!System.IO.File.Exists(path)) return ConfigResult.Empty;
        string text;
        try { text = System.IO.File.ReadAllText(path); }
        catch (System.IO.IOException) { return ConfigResult.Empty; }
        catch (System.UnauthorizedAccessException) { return ConfigResult.Empty; }
        return Parse(text);
    }

    /// <summary>Parses TOML text into an overlay (test seam — no filesystem).</summary>
    public static ConfigResult Parse(string toml)
    {
        TomlTable doc;
        try
        {
            doc = TOML.Parse(new System.IO.StringReader(toml));
        }
        catch (System.Exception ex) // Tommy's TomlParseException on syntax errors
        {
            return new ConfigResult(null, null, null, null,
                new[] { new CalcWarning("config", $"ignoring config.toml ({ex.Message}); using defaults") });
        }

        var warnings = new List<CalcWarning>();
        int? precision = null;
        NotationMode? notation = null;
        AngleMode? angleMode = null;
        int? historySize = null;

        // Recognized top-level section names. Unknown sections produce a warning.
        // [units] and [behavior] implicit_multiply are recognized-future: no warning.
        foreach (var sectionKey in doc.Keys)
        {
            switch (sectionKey)
            {
                case "display":
                    ParseDisplaySection(doc["display"].AsTable, warnings,
                        ref precision, ref notation, ref angleMode);
                    break;
                case "behavior":
                    ParseBehaviorSection(doc["behavior"].AsTable, warnings, ref historySize);
                    break;
                case "units":
                    // Recognized-future section: silently ignored per plan §6.
                    break;
                default:
                    warnings.Add(new CalcWarning("config", $"ignoring unknown section '[{sectionKey}]'; using defaults"));
                    break;
            }
        }

        return new ConfigResult(precision, notation, angleMode, historySize, warnings);
    }

    private static void ParseDisplaySection(
        TomlTable? table,
        List<CalcWarning> warnings,
        ref int? precision,
        ref NotationMode? notation,
        ref AngleMode? angleMode)
    {
        if (table is null) return;

        foreach (var key in table.Keys)
        {
            switch (key)
            {
                case "precision":
                    var precNode = table[key].AsInteger;
                    if (precNode is null)
                    {
                        warnings.Add(new CalcWarning("config", "ignoring 'precision': expected an integer; using default"));
                    }
                    else
                    {
                        var v = (long)precNode.Value;          // cast to long first (Tommy yields Int64)
                        if (v is >= 1 and <= 999)              // range check as long; 999 = .NET "F" specifier ceiling
                        {
                            precision = (int)v;                // only cast to int AFTER range check
                        }
                        else
                        {
                            warnings.Add(new CalcWarning("config", $"ignoring 'precision = {v}': must be in [1, 999]; using default"));
                        }
                    }
                    break;

                case "notation":
                    var notStr = table[key].AsString?.Value;
                    if (notStr is null)
                    {
                        warnings.Add(new CalcWarning("config", "ignoring 'notation': expected a string; using default"));
                    }
                    else
                    {
                        notation = notStr switch
                        {
                            "auto" => NotationMode.Auto,
                            "scientific" => NotationMode.Scientific,
                            "engineering" => NotationMode.Engineering,
                            _ => null,
                        };
                        if (notation is null)
                        {
                            warnings.Add(new CalcWarning("config", $"ignoring 'notation = \"{notStr}\"': valid values: auto, scientific, engineering; using default"));
                        }
                    }
                    break;

                case "angle":
                    var angleStr = table[key].AsString?.Value;
                    if (angleStr is null)
                    {
                        warnings.Add(new CalcWarning("config", "ignoring 'angle': expected a string; using default"));
                    }
                    else
                    {
                        angleMode = angleStr switch
                        {
                            "rad" => AngleMode.Radians,
                            "deg" => AngleMode.Degrees,
                            "grad" => AngleMode.Gradians,
                            _ => null,
                        };
                        if (angleMode is null)
                        {
                            warnings.Add(new CalcWarning("config", $"ignoring 'angle = \"{angleStr}\"': valid values: rad, deg, grad; using default"));
                        }
                    }
                    break;

                default:
                    warnings.Add(new CalcWarning("config", $"ignoring unknown key '[display] {key}'; using defaults"));
                    break;
            }
        }
    }

    private static void ParseBehaviorSection(
        TomlTable? table,
        List<CalcWarning> warnings,
        ref int? historySize)
    {
        if (table is null) return;

        foreach (var key in table.Keys)
        {
            switch (key)
            {
                case "history_size":
                    var hsNode = table[key].AsInteger;
                    if (hsNode is null)
                    {
                        warnings.Add(new CalcWarning("config", "ignoring 'history_size': expected an integer; using default"));
                    }
                    else
                    {
                        var v = (long)hsNode.Value;
                        if (v is >= 1 and <= 1_000_000)
                        {
                            historySize = (int)v;
                        }
                        else
                        {
                            warnings.Add(new CalcWarning("config", $"ignoring 'history_size = {v}': must be in [1, 1000000]; using default"));
                        }
                    }
                    break;

                case "implicit_multiply":
                    // Recognized-future key: silently ignored per plan §6.
                    break;

                default:
                    warnings.Add(new CalcWarning("config", $"ignoring unknown key '[behavior] {key}'; using defaults"));
                    break;
            }
        }
    }
}
