using Calc.IO;

namespace Calc.IO.Tests;

/// <summary>
/// Tests for <see cref="HeaderSanitizer.Sanitize"/>: verifies that raw CSV/TSV header
/// strings are converted to valid calc identifiers per spec §11 and engineering §9.1.
/// </summary>
public class HeaderSanitizerTests
{
    [Theory]
    [InlineData("Sensor ID", "sensor_id")]        // space->_, lowercased (spec golden)
    [InlineData("Temp (°C)", "temp_c")]           // strip '°','(',')'; "Temp _C" -> temp_c
    [InlineData("Rel. Humidity", "rel_humidity")] // '.' stripped, space->_, lowercase
    [InlineData("3d_pos", "_3d_pos")]             // leading-digit underscore (behavior 2)
    [InlineData("location", "location")]          // unchanged
    [InlineData("temp_c", "temp_c")]              // already clean (no rename)
    [InlineData("a-b", "a_b")]                    // hyphen->_
    [InlineData("  x  ", "x")]                    // trim
    [InlineData("°°°", "")]                       // all non-ASCII -> empty (edge case)
    [InlineData("café", "caf")]                   // 'é' stripped
    [InlineData("naïve", "nave")]                 // 'ï' stripped
    public void Sanitize_VariousHeaders_ProducesValidIdentifier(string raw, string expected) =>
        Assert.Equal(expected, HeaderSanitizer.Sanitize(raw));
}
