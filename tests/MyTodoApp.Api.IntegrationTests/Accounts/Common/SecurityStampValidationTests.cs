using System.Net;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using MyTodoApp.Api.IntegrationTests.Common;
using MyTodoApp.Infrastructure.Identity;

namespace MyTodoApp.Api.IntegrationTests.Accounts.Common;

/// <summary>
/// Cookies stay stateless in v1, but are re-checked against the user's security stamp every 5 minutes (SPEC 7.2,
/// ADR-010 update 2026-11-30): a deleted account's cookie stops working within 5 minutes. Each test moves its own
/// clock, so it runs on its own host.
/// </summary>
public sealed class SecurityStampValidationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void ValidationInterval_IsFiveMinutes()
    {
        var options = factory.Services.GetRequiredService<IOptions<SecurityStampValidatorOptions>>().Value;

        Assert.Equal(Interval, options.ValidationInterval);
    }

    [Fact]
    public async Task DeletedAccountCookie_StopsWorkingAfterFiveMinutes()
    {
        var time = new FixedTimeProvider();
        await using var host = CreateHost(time);
        using var client = host.CreateCookieClient(time);
        var user = await client.RegisterAndLoginAsync(host);
        var oldCookie = AuthApi.CookieName + "=" + client.Cookies.Cookies[AuthApi.CookieName];
        using (var deleted = await client.Http.DeleteMeWithPasswordAsync(user.Password))
        {
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }

        // Known v1 limitation: until the next stamp check the cookie still authenticates (no data is left).
        time.Advance(Interval - TimeSpan.FromSeconds(1));
        using (var beforeCheck = await GetListsAsync(client, oldCookie))
        {
            Assert.Equal(HttpStatusCode.OK, beforeCheck.StatusCode);
        }

        time.Advance(TimeSpan.FromSeconds(2));
        using var afterCheck = await GetListsAsync(client, oldCookie);

        await AuthApi.ReadProblemAsync(afterCheck, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ChangedSecurityStamp_OldCookieStopsWorkingAfterFiveMinutes()
    {
        var time = new FixedTimeProvider();
        await using var host = CreateHost(time);
        using var client = host.CreateCookieClient(time);
        var user = await client.RegisterAndLoginAsync(host);
        var oldCookie = AuthApi.CookieName + "=" + client.Cookies.Cookies[AuthApi.CookieName];
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<User>>();
            var entity = await userManager.FindByIdAsync(user.Id.ToString());
            Assert.NotNull(entity);
            Assert.True((await userManager.UpdateSecurityStampAsync(entity)).Succeeded);
        }

        time.Advance(Interval - TimeSpan.FromSeconds(1));
        using (var beforeCheck = await GetListsAsync(client, oldCookie))
        {
            Assert.Equal(HttpStatusCode.OK, beforeCheck.StatusCode);
        }

        time.Advance(TimeSpan.FromSeconds(2));
        using var afterCheck = await GetListsAsync(client, oldCookie);

        await AuthApi.ReadProblemAsync(afterCheck, HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task UnchangedSecurityStamp_CookieKeepsWorkingAfterTheCheck()
    {
        var time = new FixedTimeProvider();
        await using var host = CreateHost(time);
        using var client = host.CreateCookieClient(time);
        await client.RegisterAndLoginAsync(host);

        time.Advance(Interval + TimeSpan.FromMinutes(1));
        using var response = await client.Http.GetListsAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private WebApplicationFactory<Program> CreateHost(FixedTimeProvider time) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(time);
        }));

    // Sends the given cookie explicitly, so a renewed cookie in the client's jar can't hide the old one.
    private static Task<HttpResponseMessage> GetListsAsync(CookieClient client, string cookie)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, TaskListsApi.Prefix);
        request.Headers.Add(HeaderNames.Cookie, cookie);
        return client.Http.SendAsync(request, Ct);
    }
}
