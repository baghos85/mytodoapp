using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace MyTodoApp.Api.IntegrationTests.Common;

public sealed class OpenApiTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task GetOpenApiDocument_Development_Returns200()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetOpenApiDocument_TaskListDto_DescribesBothTaskCounts()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        using var document = JsonDocument.Parse(json);
        var properties = document.RootElement
            .GetProperty("components").GetProperty("schemas").GetProperty("TaskListDto").GetProperty("properties");
        Assert.Equal(
            ["id", "name", "isDefault", "openTaskCount", "completedTaskCount", "createdAt", "updatedAt"],
            properties.EnumerateObject().Select(p => p.Name));
        var completed = properties.GetProperty("completedTaskCount");
        Assert.Equal("int32", completed.GetProperty("format").GetString());
        Assert.Equal(properties.GetProperty("openTaskCount").ToString(), completed.ToString());
    }

    [Fact]
    public async Task GetOpenApiDocument_Production_Returns404()
    {
        await using var production = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = production.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
