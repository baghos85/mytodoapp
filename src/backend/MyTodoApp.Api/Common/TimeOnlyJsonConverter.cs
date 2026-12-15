using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyTodoApp.Api.Common;

/// <summary>
/// Writes <see cref="TimeOnly"/> as <c>"HH:mm"</c> (24-hour, no seconds), the contract format of <c>dueTime</c>
/// (SPEC 4.2); the default would be <c>"HH:mm:ss"</c>. Reads the same format only. Requests bind <c>dueTime</c> as a
/// string and validate it themselves, so reading is not used by the task endpoints.
/// </summary>
internal sealed class TimeOnlyJsonConverter : JsonConverter<TimeOnly>
{
    private const string Format = "HH:mm";

    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var value = reader.GetString();
        return value is { Length: 5 }
            && TimeOnly.TryParseExact(value, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : throw new JsonException("The time must be HH:mm (24-hour).");
    }

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString(Format, CultureInfo.InvariantCulture));
}
