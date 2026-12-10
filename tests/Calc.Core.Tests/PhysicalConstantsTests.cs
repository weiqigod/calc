using System.Globalization;
using Calc.Core.Errors;
using Calc.Core.Evaluation;

namespace Calc.Core.Tests;

public sealed class PhysicalConstantsTests
{
    private static SessionResult Eval(string source, bool float64 = false)
    {
        var session = new Session();
        if (float64)
        {
            session.ApplySettings(session.Settings with { UseFloat64 = true });
        }

        return session.Evaluate(source);
    }

    [Theory]
    [InlineData("1 A * 1 s", "1 C")]
    [InlineData("1 C / (1 s)", "1.0 A")]
    [InlineData("1 / (1 s)", "1.0 Hz")]
    [InlineData("1000 Hz => kHz", "1.0 kHz")]
    [InlineData("1 MHz => Hz", "1000000.0 Hz")]
    public void Units_CoulombAndHertz_NormalizeAndConvert(string source, string expected)
    {
        var res = Eval(source);
        Assert.Null(res.Error);
        Assert.Equal(expected, res.Output);
    }

    [Fact]
    public void Phys_ContainsAll14Codata2022Constants()
    {
        var res = Eval("keys phys");
        Assert.Null(res.Error);
        var expectedKeys = new[]
        {
            "c", "g0", "h", "hbar", "kB", "NA", "R", "G", "qe", "me", "mp", "eps0", "mu0", "sigma",
        };
        foreach (var k in expectedKeys)
        {
            Assert.Contains(k, res.Output);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Phys_BlackbodyShowcase_ComputesWavelengthInMetresAndMicrons(bool float64)
    {
        var metres = Eval("phys.h * phys.c / (phys.kB * 5778 K)", float64);
        Assert.Null(metres.Error);
        Assert.EndsWith(" m", metres.Output);
        var numPart = metres.Output[..^2];
        var val = double.Parse(numPart, CultureInfo.InvariantCulture);
        Assert.InRange(val, 2.489e-6, 2.491e-6);

        var microns = Eval("phys.h * phys.c / (phys.kB * 5778 K) => µm", float64);
        Assert.Null(microns.Error);
        Assert.EndsWith(" µm", microns.Output);
        var umVal = double.Parse(microns.Output[..^3], CultureInfo.InvariantCulture);
        Assert.InRange(umVal, 2.489, 2.491);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Phys_DimensionalAndNumericalIdentities_Hold(bool float64)
    {
        // NA * kB == R
        var gas = Eval("abs ((phys.NA * phys.kB => J/(mol*K)) - phys.R) < 1e-10 J/(mol*K)", float64);
        Assert.Null(gas.Error);
        Assert.Equal("true", gas.Output);

        // 1 / sqrt(eps0 * mu0) == c
        var light = Eval("abs ((1 / sqrt (phys.eps0 * phys.mu0)) - phys.c) < 1 m/s", float64);
        Assert.Null(light.Error);
        Assert.Equal("true", light.Output);

        // h / (2 * pi) == hbar (relative error < 1e-14 and exact J*s dimension cancellation)
        var planck = Eval("abs ((phys.h / (2 * pi)) / phys.hbar - 1) < 1e-14", float64);
        Assert.Null(planck.Error);
        Assert.Equal("true", planck.Output);

        // qe * 1 V => J (1 eV = 1.602176634e-19 J)
        var ev = Eval("abs ((phys.qe * 1 V => J) / (1.602176634e-19 J) - 1) < 1e-14", float64);
        Assert.Null(ev.Error);
        Assert.Equal("true", ev.Output);

        // mp / me (dimensionless proton-to-electron mass ratio ~1836.15267)
        var massRatio = Eval("abs (phys.mp / phys.me - 1836.1526734) < 1e-4", float64);
        Assert.Null(massRatio.Error);
        Assert.Equal("true", massRatio.Output);

        // Stefan-Boltzmann radiative flux at solar surface (~6.32e7 W/m^2)
        var flux = Eval("let f = phys.sigma * (5778 K)^4 => W/m^2; f > 6.3e7 W/m^2 && f < 6.4e7 W/m^2", float64);
        Assert.Null(flux.Error);
        Assert.Equal("true", flux.Output);

        // Photon energy: h * 500 THz => J (~3.313e-19 J)
        var photon = Eval("let E = phys.h * 500 THz => J; E > 3.3e-19 J && E < 3.4e-19 J", float64);
        Assert.Null(photon.Error);
        Assert.Equal("true", photon.Output);
    }

    [Fact]
    public void Phys_SubDecimalAutoPromotion_WorksInBuiltinsAndVectorBroadcast()
    {
        var absMe = Eval("abs (-phys.me) == phys.me");
        Assert.Null(absMe.Error);
        Assert.Equal("true", absMe.Output);

        var vec = Eval("([1, 2] * phys.h)[1] == 2 * phys.h");
        Assert.Null(vec.Error);
        Assert.Equal("true", vec.Output);

        var logKb = Eval("ln (phys.kB / (1 J/K)) < -50");
        Assert.Null(logKb.Error);
        Assert.Equal("true", logKb.Output);
    }

    [Fact]
    public void Phys_JsonOutput_DoesNotEmitBogusZeroReprForSubDecimalConstants()
    {
        var json = JsonOutputFormatter.Format(Interpreter.TryRunJson("phys.h"));
        Assert.DoesNotContain("\"repr\":\"0\"", json);
        Assert.Contains("6.62607015e-34", json);
        Assert.Contains("\"unit\":\"J*s\"", json);
    }

    [Fact]
    public void Phys_NeverCollidesWithUserVariables()
    {
        var res = Eval("let c = 10; let h = 20; let G = 30; (c + h + G == 60) && (phys.c == 299792458 m/s)");
        Assert.Null(res.Error);
        Assert.Equal("true", res.Output);
    }

    [Fact]
    public void Phys_UnknownConstant_SuggestsClosestMatch()
    {
        var res = Eval("phys.kb");
        Assert.NotNull(res.Error);
        Assert.Equal(ErrorKind.Undefined, res.Error.Kind);
        Assert.Equal("kB", res.Error.Suggestion);
    }
}
