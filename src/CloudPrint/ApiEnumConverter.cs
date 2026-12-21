using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudPrint;

// Every API enum is a single exact value. The built-in string converter also accepts
// comma-separated flags on non-flag enums, e.g. "reserved,printing" becomes Printed.
internal sealed class ApiEnumConverter : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsEnum;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(ApiEnum<>).MakeGenericType(typeToConvert))!;
}

internal sealed class ApiEnum<T> : JsonConverter<T> where T : struct, Enum
{
    private static readonly Dictionary<T, string> Names = Enum.GetValues<T>().ToDictionary(value => value,
        value => typeof(T).GetField(value.ToString())!.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name
            ?? JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString()));

    private static readonly Dictionary<string, T> Values = Names.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);

    internal static string Name(T value) => Names.TryGetValue(value, out var name) ? name : throw new JsonException();
    internal static T Parse(string name) => Values.TryGetValue(name, out var value) ? value : throw new JsonException();

    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? Parse(reader.GetString()!) : throw new JsonException();

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
        writer.WriteStringValue(Name(value));
}
