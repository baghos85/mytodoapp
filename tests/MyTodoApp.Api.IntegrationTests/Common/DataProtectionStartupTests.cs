using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MyTodoApp.Infrastructure.Common;

namespace MyTodoApp.Api.IntegrationTests.Common;

/// <summary>
/// Start-up must not wait for the Data Protection key ring (#28): it lives in SQL (ADR-020), and a cold start with
/// auto-paused SQL kept <c>/health</c> waiting for the resume. The key ring loads on first use instead.
/// </summary>
public sealed class DataProtectionStartupTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Startup_HealthRequest_DoesNotReadTheKeyRing()
    {
        var repository = new CountingXmlRepository();
        await using var host = CreateHost(repository);
        using var client = host.CreateClient();

        using var response = await client.GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, repository.ReadCount);
    }

    [Fact]
    public async Task FirstProtect_AfterStartup_LoadsTheKeyRingLazily()
    {
        var repository = new CountingXmlRepository();
        await using var host = CreateHost(repository);
        using var client = host.CreateClient();
        var protector = host.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("tests");

        var protectedValue = protector.Protect("hello");

        Assert.Equal("hello", protector.Unprotect(protectedValue));
        Assert.True(repository.ReadCount > 0);
    }

    [Fact]
    public void AddDataProtection_FrameworkPreloadService_HasTheNameAddInfrastructureRemoves()
    {
        // Guards the by-name match: if the framework renames its preload service, this fails instead of the
        // removal silently doing nothing.
        var services = new ServiceCollection();

        services.AddDataProtection();

        Assert.Contains(services, d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType?.FullName == DependencyInjection.DataProtectionPreloadServiceName);
    }

    private Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> CreateHost(CountingXmlRepository repository) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Configure<KeyManagementOptions>(options => options.XmlRepository = repository)));

    private sealed class CountingXmlRepository : IXmlRepository
    {
        private readonly List<XElement> _elements = [];
        private int _readCount;

        public int ReadCount => Volatile.Read(ref _readCount);

        public IReadOnlyCollection<XElement> GetAllElements()
        {
            Interlocked.Increment(ref _readCount);
            lock (_elements)
            {
                return [.. _elements];
            }
        }

        public void StoreElement(XElement element, string friendlyName)
        {
            lock (_elements)
            {
                _elements.Add(element);
            }
        }
    }
}
