using System.Globalization;

namespace MyTodoApp.AssistantEvals;

/// <summary>The command line. Settings that are not given here come from user-secrets or the environment (README.md).</summary>
internal sealed record EvalArguments(
    IReadOnlyList<string> Models,
    IReadOnlyDictionary<string, ModelPrices> Prices,
    decimal? CapUsd,
    string? CasesPath,
    IReadOnlyList<string> Only,
    bool CheckOnly,
    bool Help)
{
    public const string Usage = """
        Usage: dotnet run --project tests/MyTodoApp.AssistantEvals -- [options]

          --model <deployment>             Model deployment to evaluate; repeat for several (default: Assistant:Model).
          --price <deployment>=<in>,<out>  USD per million input / output tokens for that deployment. Required for
                                           every --model except Assistant:Model, which may use
                                           Assistant:InputUsdPerMillionTokens / OutputUsdPerMillionTokens instead.
          --cap <usd>                      Hard spending cap for the whole run (default: Evals:SpendingCapUsd, else 0.50).
          --only <case-id>                 Run only this case; repeat for several.
          --cases <path>                   Case file (default: assistant-evals.json next to the program).
          --check                          Check the case file and list the cases. No sign-in, no model call.
          --help                           Show this text.
        """;

    /// <exception cref="ArgumentException">An unknown option or a bad value.</exception>
    public static EvalArguments Parse(IReadOnlyList<string> args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var models = new List<string>();
        var prices = new Dictionary<string, ModelPrices>(StringComparer.Ordinal);
        var only = new List<string>();
        decimal? cap = null;
        string? casesPath = null;
        var checkOnly = false;
        var help = false;

        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--model":
                    models.Add(Value(args, ref i));
                    break;
                case "--price":
                    var (model, modelPrices) = ParsePrice(Value(args, ref i));
                    prices[model] = modelPrices;
                    break;
                case "--cap":
                    cap = ParseUsd(Value(args, ref i), "--cap");
                    if (cap <= 0)
                    {
                        throw new ArgumentException("--cap must be above 0.");
                    }

                    break;
                case "--only":
                    only.Add(Value(args, ref i));
                    break;
                case "--cases":
                    casesPath = Value(args, ref i);
                    break;
                case "--check":
                    checkOnly = true;
                    break;
                case "--help" or "-h":
                    help = true;
                    break;
                default:
                    throw new ArgumentException($"Unknown option '{args[i]}'.");
            }
        }

        return new(models, prices, cap, casesPath, only, checkOnly, help);
    }

    private static string Value(IReadOnlyList<string> args, ref int i)
    {
        if (i + 1 >= args.Count || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith("--", StringComparison.Ordinal))
        {
            throw new ArgumentException($"{args[i]} needs a value.");
        }

        return args[++i];
    }

    private static (string Model, ModelPrices Prices) ParsePrice(string value)
    {
        var parts = value.Split('=', 2);
        var amounts = parts.Length == 2 ? parts[1].Split(',') : [];
        if (parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) || amounts.Length != 2)
        {
            throw new ArgumentException($"--price must look like <deployment>=<in>,<out>, not '{value}'.");
        }

        var prices = new ModelPrices(ParseUsd(amounts[0], "--price"), ParseUsd(amounts[1], "--price"));
        if (prices.InputUsdPerMillionTokens <= 0 || prices.OutputUsdPerMillionTokens <= 0)
        {
            throw new ArgumentException("--price amounts must be above 0.");
        }

        return (parts[0], prices);
    }

    private static decimal ParseUsd(string value, string option) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            ? amount
            : throw new ArgumentException($"{option}: '{value}' is not a number (use a dot, e.g. 0.50).");
}
