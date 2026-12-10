using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Application.Assistant.Common;
using MyTodoApp.Application.Assistant.SendMessage;
using MyTodoApp.Application.Common;
using MyTodoApp.Infrastructure.Assistant;

namespace MyTodoApp.Api.IntegrationTests.Assistant.Common;

/// <summary>What happens to a send request right after the handler stored the turn and returned its stream.</summary>
public enum AfterHandler
{
    /// <summary>Nothing: the normal case.</summary>
    Nothing,

    /// <summary>The client is gone before the endpoint returns its result.</summary>
    AbortRequest,

    /// <summary>The response has already started, so the event stream result fails before it reads any event.</summary>
    StartResponse,
}

/// <summary>
/// The app on the factory's database with the scripted model (<c>Assistant:UseFakeModel</c>, every user allowed; SPEC
/// 11.16), for endpoint 22. It tells tests, without waiting a fixed time, when the model was called and when a send
/// request has finished on the server; it can hold model calls at a gate, and it can interfere with each
/// send request right after the handler (<see cref="AfterHandler"/>).
/// </summary>
public sealed class AssistantTestHost : IAsyncDisposable
{
    // Only a safety net against a hanging test: every wait normally ends at once.
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private readonly SemaphoreSlim _modelCalled = new(0);
    private readonly SemaphoreSlim _sendFinished = new(0);
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _modelCalls;

    private AssistantTestHost(ApiFactory factory, bool holdModelCalls, AfterHandler afterHandler)
    {
        if (!holdModelCalls)
        {
            _gate.SetResult();
        }

        App = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Assistant:UseFakeModel", "true")
            .ConfigureTestServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new SendFinishedFilter(_sendFinished));
                services.AddKeyedSingleton<IChatClient>(
                    AssistantModel.ServiceKey, (_, _) => new ObservedChatClient(new ScriptedChatClient(), this));
                if (afterHandler != AfterHandler.Nothing)
                {
                    services.AddScoped<SendMessageHandler>();
                    services.RemoveAll<ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>>();
                    services.AddScoped<ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>>(
                        provider => new InterferingHandler(
                            provider.GetRequiredService<SendMessageHandler>(),
                            provider.GetRequiredService<IHttpContextAccessor>(),
                            afterHandler));
                }
            }));
        Time = factory.Time;
    }

    public WebApplicationFactory<Program> App { get; }

    public FixedTimeProvider Time { get; }

    /// <summary>How many model calls have started.</summary>
    public int ModelCalls => Volatile.Read(ref _modelCalls);

    /// <param name="factory">The class's factory: its database and clock.</param>
    /// <param name="holdModelCalls">Model calls wait until <see cref="ReleaseModelCalls"/>.</param>
    /// <param name="afterHandler">What happens to every send request right after the handler returned its stream.</param>
    public static AssistantTestHost Create(
        ApiFactory factory, bool holdModelCalls = false, AfterHandler afterHandler = AfterHandler.Nothing) =>
        new(factory, holdModelCalls, afterHandler);

    /// <summary>Registers a new user and signs a client of this host in as them.</summary>
    public async Task<(CookieClient Client, TestUser User)> SignInAsync()
    {
        var client = App.CreateCookieClient(Time);
        var user = await client.RegisterAndLoginAsync(App);
        return (client, user);
    }

    public void ReleaseModelCalls() => _gate.TrySetResult();

    /// <summary>Waits until one more model call has started.</summary>
    public Task WaitForModelCallAsync() => WaitAsync(_modelCalled);

    /// <summary>Waits until one more send request has finished on the server, its handler and stream included.</summary>
    public Task WaitForSendFinishedAsync() => WaitAsync(_sendFinished);

    public async ValueTask DisposeAsync()
    {
        _gate.TrySetResult();
        await App.DisposeAsync();
        _modelCalled.Dispose();
        _sendFinished.Dispose();
    }

    private static async Task WaitAsync(SemaphoreSlim signal)
    {
        if (!await signal.WaitAsync(MaxWait, TestContext.Current.CancellationToken))
        {
            throw new TimeoutException("The server did not get there.");
        }
    }

    /// <summary>The scripted model, counting its calls and optionally holding them at the gate.</summary>
    private sealed class ObservedChatClient(IChatClient model, AssistantTestHost host) : DelegatingChatClient(model)
    {
        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref host._modelCalls);
            host._modelCalled.Release();
            await host._gate.Task.WaitAsync(cancellationToken);

            await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken)
                .WithCancellation(cancellationToken))
            {
                yield return update;
            }
        }
    }

    /// <summary>The real handler; then the request is disturbed before the endpoint returns its result.</summary>
    private sealed class InterferingHandler(
        SendMessageHandler handler, IHttpContextAccessor httpContextAccessor, AfterHandler afterHandler)
        : ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>
    {
        public async Task<IAsyncEnumerable<AssistantEvent>> HandleAsync(SendMessageCommand command, CancellationToken ct)
        {
            var events = await handler.HandleAsync(command, ct);
            var httpContext = httpContextAccessor.HttpContext!;
            if (afterHandler == AfterHandler.AbortRequest)
            {
                httpContext.Abort();
            }
            else
            {
                await httpContext.Response.StartAsync(ct);
            }

            return events;
        }
    }

    /// <summary>Outermost middleware: signals when a send request has finished on the server.</summary>
    private sealed class SendFinishedFilter(SemaphoreSlim finished) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                try
                {
                    await nextMiddleware(context);
                }
                finally
                {
                    if (HttpMethods.IsPost(context.Request.Method) && context.Request.Path == AssistantApi.MessagesPath)
                    {
                        finished.Release();
                    }
                }
            });
            next(app);
        };
    }
}
