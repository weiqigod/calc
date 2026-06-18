namespace Calc.Golden.Tests;

/// <summary>
/// Hand-written golden test for the spec §10 "Batch Error Handling" example:
/// <c>--continue</c> collects all results AND every error in one JSON envelope.
/// The spec gives no <c>#=&gt;</c> example (multi-statement JSON cannot be expressed in
/// the single-line corpus), so this locks the canonical shape directly via the
/// Core continue path (see <see cref="CalcRunner.EvaluateJsonContinue"/>).
/// </summary>
public class JsonContinueGoldenTests
{
    [Fact]
    public void ContinueJson_ResultsAndErrorsArray_MatchesSpec10()
    {
        // The continue path evaluates each statement separately. "1 + 1" and "3 + 3"
        // succeed and produce items; "undefined_name" fails and its error lands in
        // the errors array. The locked message comes from the evaluator's Undefined
        // error: "undefined name '<name>'".
        var json = CalcRunner.EvaluateJsonContinue("1 + 1\nundefined_name\n3 + 3");
        Assert.Equal(
            "{\"results\":[{\"expr\":\"1 + 1\",\"value\":2},{\"expr\":\"3 + 3\",\"value\":6}]," +
            "\"precision\":12,\"angle\":\"rad\"," +
            "\"errors\":[{\"kind\":\"undefined\",\"message\":\"undefined name 'undefined_name'\"}]}",
            json);
    }
}
