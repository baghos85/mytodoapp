using Azure.Identity;

namespace MyTodoApp.AssistantEvals;

/// <summary>Recognises a failed Azure sign-in, also when the SDK wraps it in its own exception.</summary>
internal static class SignIn
{
    /// <summary>Whether <paramref name="exception"/> or any of its inner exceptions is a failed sign-in.</summary>
    public static bool Failed(Exception? exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is AuthenticationFailedException
                || (current is AggregateException aggregate && aggregate.InnerExceptions.Any(Failed)))
            {
                return true;
            }
        }

        return false;
    }
}
