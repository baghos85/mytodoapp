namespace MyTodoApp.AssistantEvals.UnitTests;

public sealed class UsdAmountTests
{
    [Theory]
    [InlineData("0.50", 0.50)]
    [InlineData("2", 2)]
    [InlineData("0.000001", 0.000001)]
    [InlineData(".5", 0.5)]
    public void Parse_DotDecimal_IsRead(string value, double expected)
    {
        Assert.Equal((decimal)expected, UsdAmount.Parse(value, "--cap"));
    }

    [Theory]
    [InlineData("0,50")]
    [InlineData("0,10")]
    [InlineData("1,5")]
    [InlineData("5,")]
    [InlineData("1,000")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("1e3")]
    [InlineData(" 0.50")]
    [InlineData("0.50 ")]
    [InlineData("$0.50")]
    [InlineData("")]
    [InlineData(null)]
    public void Parse_AnythingElse_IsRejected(string? value)
    {
        var exception = Assert.Throws<ArgumentException>(() => UsdAmount.Parse(value, "--cap"));

        Assert.Contains("Use a dot as decimal separator, e.g. 0.50; commas are not allowed.", exception.Message, StringComparison.Ordinal);
    }
}
