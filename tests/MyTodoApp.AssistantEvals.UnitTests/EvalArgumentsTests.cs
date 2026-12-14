namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class EvalArgumentsTests
{
    [Fact]
    public void Parse_AllOptions_AreRead()
    {
        var args = EvalArguments.Parse(
        [
            "--model", "haiku", "--model", "other", "--price", "other=0.25,1.25", "--cap", "0.20",
            "--only", "view-today", "--cases", "x.json", "--check",
        ]);

        Assert.Equal(["haiku", "other"], args.Models);
        Assert.Equal(new ModelPrices(0.25m, 1.25m), args.Prices["other"]);
        Assert.Equal(0.20m, args.CapUsd);
        Assert.Equal(["view-today"], args.Only);
        Assert.Equal(("x.json", true, false), (args.CasesPath, args.CheckOnly, args.Help));
    }

    [Fact]
    public void Parse_Nothing_UsesSettingsLater()
    {
        var args = EvalArguments.Parse([]);

        Assert.Empty(args.Models);
        Assert.Null(args.CapUsd);
    }

    [Theory]
    [InlineData("--cap", "0")]
    [InlineData("--cap", "-1")]
    [InlineData("--cap", "abc")]
    [InlineData("--cap", "0,50")]
    [InlineData("--cap", "1,000")]
    [InlineData("--price", "haiku=0.1;0.5")]
    [InlineData("--price", "haiku=0.1")]
    [InlineData("--price", "haiku=0,0.5")]
    [InlineData("--model", "--cap")]
    [InlineData("--unknown", "x")]
    public void Parse_BadValue_Throws(string option, string value)
    {
        Assert.Throws<ArgumentException>(() => EvalArguments.Parse([option, value]));
    }

    [Fact]
    public void Parse_OptionWithoutValue_Throws()
    {
        Assert.Throws<ArgumentException>(() => EvalArguments.Parse(["--model"]));
    }
}
