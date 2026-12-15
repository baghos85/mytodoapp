using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyTodoApp.Api.Common;

public static class JsonSetup
{
    /// <summary>
    /// JSON conventions for every Minimal API request and response (SPEC 4.1, 10.3): camelCase properties
    /// (the web default), enums as camelCase strings (e.g. <c>"medium"</c>) and times as <c>"HH:mm"</c> (e.g.
    /// <c>dueTime</c>, ADR-037). Unknown properties are ignored (default).
    /// </summary>
    public static IServiceCollection AddApiJson(this IServiceCollection services)
    {
        return services.ConfigureHttpJsonOptions(options =>
        {
            options.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
            options.SerializerOptions.Converters.Add(new TimeOnlyJsonConverter());
        });
    }
}
