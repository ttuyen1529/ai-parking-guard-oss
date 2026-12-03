using System.Text.Json.Serialization;

namespace Apg.Connectors;

/// <summary>Bản gốc của một sự kiện, gắn vào <c>NvrEvent.Raw</c> để debug.</summary>
internal sealed record RawBody(string Format, string Body);

[JsonSerializable(typeof(RawBody))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class RawBodyContext : JsonSerializerContext;
