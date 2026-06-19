using Calc.Core.Errors;
using Calc.Core.Evaluation;
using Calc.IO;

namespace Calc.IO.Tests;

public class ConfigLoaderTests
{
    // ─── Happy-path overlay ────────────────────────────────────────────────────

    [Fact]
    public void Parse_DisplayAngleDeg_PrecisionSix_MapsBoth()
    {
        var toml = """
            [display]
            angle = "deg"
            precision = 6
            """;
        var result = ConfigLoader.Parse(toml);

        Assert.Equal(AngleMode.Degrees, result.AngleMode);
        Assert.Equal(6, result.Precision);
        Assert.Empty(result.Warnings);
    }

    [Theory]
    [InlineData("[display]\nnotation = \"auto\"", NotationMode.Auto)]
    [InlineData("[display]\nnotation = \"scientific\"", NotationMode.Scientific)]
    [InlineData("[display]\nnotation = \"engineering\"", NotationMode.Engineering)]
    public void Parse_Notation_Maps(string toml, NotationMode expected)
    {
        var result = ConfigLoader.Parse(toml);
        Assert.Equal(expected, result.Notation);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Parse_BehaviorHistorySize_Maps()
    {
        var toml = """
            [behavior]
            history_size = 500
            """;
        var result = ConfigLoader.Parse(toml);

        Assert.Equal(500, result.HistorySize);
        Assert.Empty(result.Warnings);
    }

    // ─── Angle values ──────────────────────────────────────────────────────────

    [Theory]
    [InlineData("[display]\nangle = \"rad\"", AngleMode.Radians)]
    [InlineData("[display]\nangle = \"deg\"", AngleMode.Degrees)]
    [InlineData("[display]\nangle = \"grad\"", AngleMode.Gradians)]
    public void Parse_Angle_Maps(string toml, AngleMode expected)
    {
        var result = ConfigLoader.Parse(toml);
        Assert.Equal(expected, result.AngleMode);
        Assert.Empty(result.Warnings);
    }

    // ─── Best-effort / warnings ────────────────────────────────────────────────

    [Fact]
    public void Parse_SyntaxError_SingleWarning_AllNull()
    {
        var result = ConfigLoader.Parse("bad toml === garbage");

        Assert.Null(result.Precision);
        Assert.Null(result.Notation);
        Assert.Null(result.AngleMode);
        Assert.Null(result.HistorySize);
        Assert.Single(result.Warnings);
        Assert.Equal("config", result.Warnings[0].Kind);
        Assert.Contains("Warning[config]", result.Warnings[0].ToString());
    }

    [Fact]
    public void Parse_UnknownKey_WarnsAndIgnores()
    {
        var toml = """
            [display]
            frobnicate = 1
            """;
        var result = ConfigLoader.Parse(toml);

        Assert.Single(result.Warnings);
        Assert.Equal("config", result.Warnings[0].Kind);
        Assert.Contains("frobnicate", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_UnknownSection_WarnsAndIgnores()
    {
        var toml = """
            [bogus]
            value = 1
            """;
        var result = ConfigLoader.Parse(toml);

        Assert.Single(result.Warnings);
        Assert.Equal("config", result.Warnings[0].Kind);
        Assert.Contains("bogus", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_PrecisionZero_RejectedWithWarning_NullPrecision()
    {
        var toml = "[display]\nprecision = 0";
        var result = ConfigLoader.Parse(toml);

        Assert.Null(result.Precision);
        Assert.Single(result.Warnings);
        Assert.Equal("config", result.Warnings[0].Kind);
        Assert.Contains("precision", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_PrecisionNegative_Rejected()
    {
        var toml = "[display]\nprecision = -1";
        var result = ConfigLoader.Parse(toml);

        Assert.Null(result.Precision);
        Assert.Single(result.Warnings);
        Assert.Equal("config", result.Warnings[0].Kind);
    }

    [Fact]
    public void Parse_PrecisionWrongType_Rejected()
    {
        var toml = "[display]\nprecision = \"high\"";
        var result = ConfigLoader.Parse(toml);

        Assert.Null(result.Precision);
        Assert.Single(result.Warnings);
        Assert.Contains("precision", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_AngleWrongCase_Rejected()
    {
        var toml = "[display]\nangle = \"DEG\"";
        var result = ConfigLoader.Parse(toml);

        Assert.Null(result.AngleMode);
        Assert.Single(result.Warnings);
        Assert.Contains("angle", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_AngleRadiansWord_Rejected()
    {
        var toml = "[display]\nangle = \"radians\"";
        var result = ConfigLoader.Parse(toml);

        Assert.Null(result.AngleMode);
        Assert.Single(result.Warnings);
        Assert.Contains("angle", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_HistorySizeHuge_Rejected()
    {
        var toml = "[behavior]\nhistory_size = 9999999";
        var result = ConfigLoader.Parse(toml);

        Assert.Null(result.HistorySize);
        Assert.Single(result.Warnings);
        Assert.Contains("history_size", result.Warnings[0].Message);
    }

    [Fact]
    public void Parse_EmptyString_ReturnsEmpty_NoWarning()
    {
        var result = ConfigLoader.Parse(string.Empty);

        Assert.Null(result.Precision);
        Assert.Null(result.Notation);
        Assert.Null(result.AngleMode);
        Assert.Null(result.HistorySize);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Parse_UnitsSection_SilentlyIgnored_NoWarning()
    {
        var toml = """
            [units]
            some_unit = "m"
            """;
        var result = ConfigLoader.Parse(toml);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void Parse_ImplicitMultiply_SilentlyIgnored_NoWarning()
    {
        var toml = """
            [behavior]
            implicit_multiply = true
            """;
        var result = ConfigLoader.Parse(toml);
        Assert.Empty(result.Warnings);
    }

    // ─── Path resolution ────────────────────────────────────────────────────────

    [Fact]
    public void ResolvePath_UsesXdgConfigHome_WhenSet()
    {
        var original = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        try
        {
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", "/custom/config");
            var path = ConfigLoader.ResolvePath();
            Assert.Equal("/custom/config/calc/config.toml", path);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", original);
        }
    }

    [Fact]
    public void ResolvePath_FallsBackToHomeConfig_WhenUnset()
    {
        var original = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        try
        {
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
            var path = ConfigLoader.ResolvePath();
            var home = System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile);
            Assert.Equal(System.IO.Path.Combine(home, ".config", "calc", "config.toml"), path);
        }
        finally
        {
            System.Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", original);
        }
    }

    // ─── Load (file I/O) ────────────────────────────────────────────────────────

    [Fact]
    public void Load_MissingFile_ReturnsEmpty_NoWarning()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString(), "calc", "config.toml");
        var result = ConfigLoader.Load(path);

        Assert.Same(ConfigResult.Empty, result);
    }

    [Fact]
    public void Load_FixtureFile_MapsValues()
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString());
        var calcDir = System.IO.Path.Combine(dir, "calc");
        System.IO.Directory.CreateDirectory(calcDir);
        var path = System.IO.Path.Combine(calcDir, "config.toml");
        System.IO.File.WriteAllText(path, "[display]\nangle = \"deg\"\nprecision = 4\n");

        try
        {
            var result = ConfigLoader.Load(path);
            Assert.Equal(AngleMode.Degrees, result.AngleMode);
            Assert.Equal(4, result.Precision);
            Assert.Empty(result.Warnings);
        }
        finally
        {
            System.IO.Directory.Delete(dir, recursive: true);
        }
    }
}
