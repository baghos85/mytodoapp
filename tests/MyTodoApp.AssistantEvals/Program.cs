using System.Globalization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace MyTodoApp.AssistantEvals;

/// <summary>
/// Hand-run evals of the assistant against the real model (SPEC 11.16, issue #115). Never in CI and never in
/// <c>dotnet test</c>: every run costs money and uses the owner's own Azure sign-in. How to run it: README.md.
/// </summary>
internal static class Program
{
    public const string UserSecretsId = "mytodoapp-assistant-evals";

    private const int Ok = 0;
    private const int SomeCasesFailed = 1;
    private const int Unusable = 2;

    public static async Task<int> Main(string[] args)
    {
        EvalArguments arguments;
        try
        {
            arguments = EvalArguments.Parse(args);
        }
        catch (ArgumentException exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            await Console.Error.WriteLineAsync(EvalArguments.Usage);
            return Unusable;
        }

        if (arguments.Help)
        {
            Console.WriteLine(EvalArguments.Usage);
            return Ok;
        }

        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(UserSecretsId)
            .AddEnvironmentVariables()
            .Build();

        var file = EvalFile.Load(arguments.CasesPath ?? Path.Combine(AppContext.BaseDirectory, EvalFile.FileName));
        var problems = EvalFileValidator.Validate(file, SimulatedTools.RealDeclarations());
        foreach (var problem in problems)
        {
            await Console.Error.WriteLineAsync($"Invalid eval file: {problem}");
        }

        if (problems.Count > 0)
        {
            return Unusable;
        }

        var unknown = arguments.Only.Where(id => file.Cases.All(c => c.Id != id)).ToList();
        if (unknown.Count > 0)
        {
            await Console.Error.WriteLineAsync($"Unknown case id(s): {string.Join(", ", unknown)}");
            return Unusable;
        }

        var cases = arguments.Only.Count == 0 ? file.Cases : [.. file.Cases.Where(c => arguments.Only.Contains(c.Id))];
        if (arguments.CheckOnly)
        {
            foreach (var evalCase in cases)
            {
                Console.WriteLine($"{evalCase.Id} ({evalCase.Category}): {evalCase.Prompt}");
            }

            Console.WriteLine($"{cases.Count} case(s), file is valid. No model was called.");
            return Ok;
        }

        EvalSettings settings;
        try
        {
            settings = EvalSettings.Resolve(arguments, configuration);
        }
        catch (ArgumentException exception)
        {
            await Console.Error.WriteLineAsync(exception.Message);
            return Unusable;
        }

        var models = settings.Models;
        var cap = new SpendingCap(settings.CapUsd);

        using var stop = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            stop.Cancel();
        };

        Console.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{cases.Count} case(s) × {models.Count} model(s), spending cap ${cap.CapUsd:0.00}. Ctrl+C stops."));

        var runner = new EvalRunner(file.Fixture, cap, Console.Out);
        var results = new List<ModelResult>();
        try
        {
            foreach (var model in models)
            {
                using var claude = ClaudeModel.Create(configuration, model);
                results.Add(await runner.RunAsync(model, claude.Client, settings.Prices[model], cases, stop.Token));
            }
        }
        catch (Exception exception) when (SignIn.Failed(exception))
        {
            await Console.Error.WriteLineAsync(
                $"Azure sign-in failed ({exception.GetType().Name}): run 'az login' and check your role on the Foundry resource (README.md).");
            return Unusable;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            await Console.Error.WriteLineAsync("Stopped.");
        }
        catch (Exception exception) when (exception is InvalidOperationException or OptionsValidationException)
        {
            // Settings missing or invalid (Assistant:ResourceName, Assistant:Model).
            await Console.Error.WriteLineAsync(exception.Message);
            return Unusable;
        }

        Console.WriteLine();
        Console.WriteLine(EvalReport.Summary(results, cap));

        var allPassed = results.Count == models.Count
            && results.All(r => r.Cases.All(c => c.Status == CaseStatus.Passed));
        return allPassed ? Ok : SomeCasesFailed;
    }
}
