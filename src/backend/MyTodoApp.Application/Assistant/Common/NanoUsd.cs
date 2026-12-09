namespace MyTodoApp.Application.Assistant.Common;

/// <summary>Money in whole nano-dollars (1 USD = 1,000,000,000), so budgets never round (SPEC 11.9).</summary>
public static class NanoUsd
{
    public const long PerUsd = 1_000_000_000;

    /// <summary>Converts US dollars; anything below one nano-dollar is dropped.</summary>
    public static long FromUsd(decimal usd) => checked((long)(usd * PerUsd));
}
