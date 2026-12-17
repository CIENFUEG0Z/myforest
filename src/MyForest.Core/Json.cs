using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MyForest.Core;

/// Opciones JSON compatibles con el `JSONEncoder` de la versión Swift: fechas ISO 8601 en UTC sin
/// fracción de segundo (el `.iso8601` de Foundation rechaza fracciones al leer), UUID en mayúsculas
/// y `nil` omitido.
public static class Json
{
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions());

    public static JsonSerializerOptions Configure(JsonSerializerOptions o)
    {
        o.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        o.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
        o.WriteIndented = true;
        o.PropertyNameCaseInsensitive = true;
        o.Converters.Add(new SwiftDateConverter());
        o.Converters.Add(new UpperGuidConverter());
        return o;
    }

    public static string FormatDate(DateTime d) =>
        d.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

public sealed class SwiftDateConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        DateTime.Parse(reader.GetString()!, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Json.FormatDate(value));
}

public sealed class UpperGuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Guid.Parse(reader.GetString()!);

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
}
