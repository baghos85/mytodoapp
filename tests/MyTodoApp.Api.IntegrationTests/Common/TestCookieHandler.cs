using Microsoft.Net.Http.Headers;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// A minimal cookie jar for the test <see cref="HttpClient"/>: stores cookies from <c>Set-Cookie</c> and sends them
/// back. Unlike <see cref="System.Net.CookieContainer"/> it decides expiry with the test's <see cref="TimeProvider"/>
/// (the app's clock), not the machine clock, so the tests don't start failing once the real date passes the fixed
/// test date + 14 days. A cookie whose <c>expires</c> is not after "now" (e.g. sign-out's 1970 date) is removed.
/// </summary>
public sealed class TestCookieHandler(TimeProvider time) : DelegatingHandler
{
    private readonly Dictionary<string, string> _cookies = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, string> Cookies => _cookies;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (_cookies.Count > 0 && !request.Headers.Contains(HeaderNames.Cookie))
        {
            request.Headers.Add(HeaderNames.Cookie, string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await base.SendAsync(request, ct);

        if (response.Headers.TryGetValues(HeaderNames.SetCookie, out var values))
        {
            foreach (var cookie in SetCookieHeaderValue.ParseList(values.ToList()))
            {
                var name = cookie.Name.ToString();
                if (cookie.Expires is { } expires && expires <= time.GetUtcNow())
                {
                    _cookies.Remove(name);
                }
                else
                {
                    _cookies[name] = cookie.Value.ToString();
                }
            }
        }

        return response;
    }
}
