using static MyTodoApp.AssistantEvals.UnitTests.EvalTestData;

namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class ArgExpectationTests
{
    [Theory]
    [InlineData("\"today\"", "\"Today \"", true)]
    [InlineData("\"today\"", "\"upcoming\"", false)]
    [InlineData("\"2026-12-18\"", "\"2026-12-18\"", true)]
    [InlineData("true", "true", true)]
    [InlineData("true", "false", false)]
    [InlineData("true", "\"true\"", false)]
    [InlineData("{ \"contains\": \"MILK\" }", "\"Buy milk\"", true)]
    [InlineData("{ \"contains\": \"milk\" }", "\"Buy bread\"", false)]
    [InlineData("{ \"oneOf\": [\"a\", \"b\"] }", "\"B\"", true)]
    [InlineData("{ \"oneOf\": [\"a\", \"b\"] }", "\"c\"", false)]
    [InlineData("{ \"present\": true }", "42", true)]
    [InlineData("{ \"absent\": true }", "\"x\"", false)]
    [InlineData("\"high\"", "3", false)]
    public void Mismatch_GivenValue_MatchesAsWritten(string expectation, string actual, bool matches)
    {
        var mismatch = ArgExpectation.Parse(Json(expectation)).Mismatch(Json(actual));

        Assert.Equal(matches, mismatch is null);
    }

    [Theory]
    [InlineData("\"today\"", false)]
    [InlineData("{ \"absent\": true }", true)]
    [InlineData("{ \"present\": true }", false)]
    [InlineData("{ \"equals\": \"x\", \"allowAbsent\": true }", true)]
    [InlineData("{ \"contains\": \"x\" }", false)]
    public void Mismatch_ArgumentLeftOut_OnlyAbsentOrAllowAbsentMatch(string expectation, bool matches)
    {
        var mismatch = ArgExpectation.Parse(Json(expectation)).Mismatch(null);

        Assert.Equal(matches, mismatch is null);
    }

    [Theory]
    [InlineData("{ \"contain\": \"x\" }")]
    [InlineData("{ }")]
    [InlineData("{ \"equals\": \"x\", \"contains\": \"x\" }")]
    [InlineData("{ \"absent\": true, \"allowAbsent\": true }")]
    [InlineData("{ \"allowAbsent\": true }")]
    [InlineData("42")]
    [InlineData("null")]
    public void Parse_InvalidExpectation_Throws(string expectation)
    {
        Assert.Throws<InvalidDataException>(() => ArgExpectation.Parse(Json(expectation)));
    }
}
