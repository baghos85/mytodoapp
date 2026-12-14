using System.Globalization;
using Microsoft.Extensions.Configuration;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// The models, their prices and the cap of one run, checked before any model call. The cap is only as hard as the
/// prices, so no price is ever guessed: every model needs its own <c>--price</c>, except the one
/// <c>Assistant:Model</c> names, which may use <c>Assistant:InputUsdPerMillionTokens</c> and
/// <c>Assistant:OutputUsdPerMillionTokens</c>. Those must then be set, and every price must be above 0.
/// </summary>
internal sealed record EvalSettings(
    IReadOnlyList<string> Models, IReadOnlyDictionary<string, ModelPrices> Prices, decimal CapUsd)
{
    public const decimal DefaultCapUsd = 0.50m;

    /// <exception cref="ArgumentException">A model without a price, a price not above 0, or a bad cap.</exception>
    public static EvalSettings Resolve(EvalArguments arguments, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(configuration);

        var configuredModel = configuration["Assistant:Model"];
        IReadOnlyList<string> models = arguments.Models.Count > 0
            ? [.. arguments.Models.Distinct(StringComparer.Ordinal)]
            : string.IsNullOrWhiteSpace(configuredModel) ? [] : [configuredModel];
        if (models.Count == 0)
        {
            throw new ArgumentException("No model: pass --model <deployment> or set Assistant:Model (README.md).");
        }

        foreach (var model in arguments.Prices.Keys.Where(m => !models.Contains(m, StringComparer.Ordinal)))
        {
            throw new ArgumentException($"--price is given for '{model}', which is not a model of this run.");
        }

        var prices = new Dictionary<string, ModelPrices>(StringComparer.Ordinal);
        foreach (var model in models)
        {
            if (arguments.Prices.TryGetValue(model, out var given))
            {
                prices[model] = Checked(given, $"--price {model}");
            }
            else if (model == configuredModel)
            {
                prices[model] = Checked(
                    new ModelPrices(
                        Usd(configuration, "Assistant:InputUsdPerMillionTokens"),
                        Usd(configuration, "Assistant:OutputUsdPerMillionTokens")),
                    "Assistant:InputUsdPerMillionTokens / OutputUsdPerMillionTokens");
            }
            else
            {
                throw new ArgumentException(
                    $"No price for '{model}': pass --price {model}=<in>,<out> (USD per million tokens). Only Assistant:Model may use the configured prices.");
            }
        }

        var cap = arguments.CapUsd
            ?? (configuration["Evals:SpendingCapUsd"] is null ? DefaultCapUsd : Usd(configuration, "Evals:SpendingCapUsd"));
        if (cap <= 0)
        {
            throw new ArgumentException("The spending cap must be above 0.");
        }

        return new(models, prices, cap);
    }

    private static ModelPrices Checked(ModelPrices prices, string source) =>
        prices.InputUsdPerMillionTokens > 0 && prices.OutputUsdPerMillionTokens > 0
            ? prices
            : throw new ArgumentException($"{source}: prices must be above 0.");

    private static decimal Usd(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{key} is not set.");
        }

        return decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : throw new ArgumentException($"{key}: '{value}' is not a number (use a dot, e.g. 0.50).");
    }
}
