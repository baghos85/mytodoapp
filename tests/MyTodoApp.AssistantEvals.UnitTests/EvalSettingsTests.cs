using Microsoft.Extensions.Configuration;

namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class EvalSettingsTests
{
    [Fact]
    public void Resolve_ConfiguredModelWithConfiguredPrices_UsesThemAndTheDefaultCap()
    {
        var settings = EvalSettings.Resolve(EvalArguments.Parse([]), Config(model: "haiku", input: "0.10", output: "0.50"));

        Assert.Equal(["haiku"], settings.Models);
        Assert.Equal(new ModelPrices(0.10m, 0.50m), settings.Prices["haiku"]);
        Assert.Equal(EvalSettings.DefaultCapUsd, settings.CapUsd);
    }

    [Fact]
    public void Resolve_OtherModelWithItsOwnPrice_UsesIt()
    {
        var settings = EvalSettings.Resolve(
            EvalArguments.Parse(["--model", "haiku", "--model", "sonnet", "--price", "sonnet=2,10"]),
            Config(model: "haiku", input: "0.10", output: "0.50"));

        Assert.Equal(new ModelPrices(0.10m, 0.50m), settings.Prices["haiku"]);
        Assert.Equal(new ModelPrices(2m, 10m), settings.Prices["sonnet"]);
    }

    [Fact]
    public void Resolve_PriceOnTheCommandLine_WinsOverConfiguration()
    {
        var settings = EvalSettings.Resolve(
            EvalArguments.Parse(["--price", "haiku=0.20,1"]), Config(model: "haiku", input: "0.10", output: "0.50"));

        Assert.Equal(new ModelPrices(0.20m, 1m), settings.Prices["haiku"]);
    }

    [Fact]
    public void Resolve_OtherModelWithoutPrice_Throws()
    {
        // The configured prices belong to Assistant:Model only: never a guess for another model.
        var exception = Assert.Throws<ArgumentException>(() => EvalSettings.Resolve(
            EvalArguments.Parse(["--model", "sonnet"]), Config(model: "haiku", input: "0.10", output: "0.50")));

        Assert.StartsWith("No price for 'sonnet'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "0.50")]
    [InlineData("0.10", null)]
    [InlineData("0", "0.50")]
    [InlineData("0.10", "-1")]
    [InlineData("abc", "0.50")]
    [InlineData("0,10", "0.50")]
    [InlineData("0.10", "0,50")]
    public void Resolve_ConfiguredPriceMissingOrNotAboveZero_Throws(string? input, string? output)
    {
        Assert.Throws<ArgumentException>(
            () => EvalSettings.Resolve(EvalArguments.Parse([]), Config(model: "haiku", input: input, output: output)));
    }

    [Fact]
    public void Resolve_CommandLinePriceNotAboveZero_Throws()
    {
        // EvalArguments already refuses it; EvalSettings checks again, so no path skips the check.
        var arguments = EvalArguments.Parse(["--model", "sonnet"]) with
        {
            Prices = new Dictionary<string, ModelPrices> { ["sonnet"] = new(0m, 10m) },
        };

        Assert.Throws<ArgumentException>(() => EvalSettings.Resolve(arguments, Config()));
    }

    [Fact]
    public void Resolve_PriceForAModelNotInTheRun_Throws()
    {
        Assert.Throws<ArgumentException>(() => EvalSettings.Resolve(
            EvalArguments.Parse(["--price", "sonet=2,10"]), Config(model: "haiku", input: "0.10", output: "0.50")));
    }

    [Fact]
    public void Resolve_NoModel_Throws()
    {
        Assert.Throws<ArgumentException>(() => EvalSettings.Resolve(EvalArguments.Parse([]), Config()));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-0.5")]
    [InlineData("lots")]
    [InlineData("0,50")]
    public void Resolve_ConfiguredCapNotAboveZero_Throws(string cap)
    {
        var configuration = Config(model: "haiku", input: "0.10", output: "0.50", cap: cap);

        Assert.Throws<ArgumentException>(() => EvalSettings.Resolve(EvalArguments.Parse([]), configuration));
    }

    [Fact]
    public void Resolve_CapOnTheCommandLine_WinsOverConfiguration()
    {
        var settings = EvalSettings.Resolve(
            EvalArguments.Parse(["--cap", "0.20"]), Config(model: "haiku", input: "0.10", output: "0.50", cap: "1"));

        Assert.Equal(0.20m, settings.CapUsd);
    }

    private static IConfiguration Config(
        string? model = null, string? input = null, string? output = null, string? cap = null) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Assistant:Model"] = model,
                ["Assistant:InputUsdPerMillionTokens"] = input,
                ["Assistant:OutputUsdPerMillionTokens"] = output,
                ["Evals:SpendingCapUsd"] = cap,
            })
            .Build();
}
