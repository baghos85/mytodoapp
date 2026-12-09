using System.Globalization;
using MyTodoApp.Application.Assistant.Common;

namespace MyTodoApp.Application.UnitTests.Assistant.Common;

public sealed class NanoUsdTests
{
    [Theory]
    [InlineData("2", 2_000_000_000)]
    [InlineData("0.10", 100_000_000)]
    [InlineData("0.000000001", 1)]
    [InlineData("0.0000000019", 1)]
    [InlineData("0", 0)]
    public void FromUsd_Amount_IsWholeNanoDollars(string usd, long expected)
    {
        Assert.Equal(expected, NanoUsd.FromUsd(decimal.Parse(usd, CultureInfo.InvariantCulture)));
    }
}
