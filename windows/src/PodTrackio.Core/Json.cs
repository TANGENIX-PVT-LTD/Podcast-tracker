using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PodTrackio.Core;

/// <summary>
/// Serializer settings that reproduce the macOS encoders. No naming policy is applied:
/// every wire field carries its exact key in a [JsonPropertyName] attribute.
/// </summary>
public static class Json
{
    /// Local JSON cache (Swift JSONEncoder with .iso8601 dates; nil optionals omitted).
    public static readonly JsonSerializerOptions Local = Create(indented: true);

    /// Supabase PostgREST/RPC payloads (DTOs carry the snake_case keys explicitly).
    public static readonly JsonSerializerOptions Remote = Create(indented: false);

    /// Compact encoding used for change detection, the equivalent of macOS SyncDiff.
    public static readonly JsonSerializerOptions Fingerprint = Create(indented: false);

    private static JsonSerializerOptions Create(bool indented)
    {
        var options = new JsonSerializerOptions
        {
            WriteIndented = indented,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNameCaseInsensitive = false,
            NumberHandling = JsonNumberHandling.AllowReadingFromString,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };
        options.Converters.Add(new SwiftDateConverter());
        options.Converters.Add(new SwiftGuidConverter());
        return options;
    }

    public static string Serialize<T>(T value, JsonSerializerOptions? options = null) =>
        JsonSerializer.Serialize(value, options ?? Remote);

    public static T? Deserialize<T>(string json, JsonSerializerOptions? options = null) =>
        JsonSerializer.Deserialize<T>(json, options ?? Remote);
}

/// <summary>Swift's .iso8601 strategy: whole seconds, UTC, "Z". Reads any ISO-8601 value (PostgREST sends offsets and fractions).</summary>
public sealed class SwiftDateConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var text = reader.GetString() ?? throw new JsonException("Expected a date string");
        return Parse(text);
    }

    public static DateTimeOffset Parse(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Format(value));

    public static string Format(DateTimeOffset value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}

/// <summary>Swift encodes UUIDs as upper-case strings.</summary>
public sealed class SwiftGuidConverter : JsonConverter<Guid>
{
    public override Guid Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        Guid.Parse(reader.GetString() ?? throw new JsonException("Expected a UUID string"));

    public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
}

public static class Clock
{
    /// Overridable for tests.
    public static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// Whole-second precision, matching what survives a round trip through Swift/PostgREST.
    public static DateTimeOffset Truncate(DateTimeOffset value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerSecond, value.Offset);
}
