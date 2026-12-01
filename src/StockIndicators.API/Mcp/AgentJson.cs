using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Newtonsoft.Json.Linq;

namespace StockIndicators.Mcp;

/// <summary>
/// How a tool's arguments and results are read and written.
/// <para>
/// The protocol speaks System.Text.Json while the web API in front of the same use cases speaks
/// Newtonsoft, and the DTOs in between carry Newtonsoft document types (<see cref="JToken"/> for a
/// rule's indicator parameters). This is where that difference is paid for: property names and enum
/// spellings are kept identical to the web API's, because an agent that read a field name out of
/// <c>docs/AGENT-API.md</c> or a REST response must find the same word here, and a document type is
/// written as the JSON it holds instead of as the .NET object graph behind it.
/// </para>
/// </summary>
public static class AgentJson
{
  /// <summary>Candles/points an answer keeps when it trims, newest first: enough to see what a rule is looking at.</summary>
  public const int KeepLastPoints = 24;

  public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
  {
    // The resolver is named rather than left to the defaults: the protocol library builds a tool's
    // JSON schema out of these options and reads them in a path that requires a resolver to already
    // be attached. Left empty, the first tools/list of a process throws instead of answering.
    TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
    Converters = { new JsonStringEnumConverter(), new NewtonsoftDocumentConverterFactory() },
  };

  /// <summary>
  /// The result as one JSON text, with long series cut to their newest
  /// <paramref name="keepLastPoints"/> items.
  /// <para>
  /// A rule's snapshot is indicator series over hundreds of candles per instrument; handed over raw
  /// it would fill an agent's context with the price of a year ago. Cutting at the JSON level (rather
  /// than per DTO) is what keeps this a property of the surface instead of a change of mind in a use
  /// case the dashboard also uses - the browser still gets the whole window.
  /// </para>
  /// </summary>
  public static string Compact(object value, int keepLastPoints = KeepLastPoints)
  {
    var node = JsonSerializer.SerializeToNode(value, Options)!;

    var trimmed = Trim(node, keepLastPoints);

    if (trimmed > 0 && node is JsonObject root)
      root["_trim"] = $"long series cut to their newest {keepLastPoints} points ({trimmed} arrays were cut)";

    return node.ToJsonString(Options);
  }

  /// <summary>Cuts every array deeper than the root; returns how many arrays were cut.</summary>
  private static int Trim(JsonNode? node, int keepLastPoints)
  {
    switch (node)
    {
      case JsonArray array:
      {
        var trimmed = 0;

        foreach (var item in array)
          trimmed += Trim(item, keepLastPoints);

        // Only the outermost series is cut: an array of candle tuples (open/high/low/close) would be
        // mangled by treating its own items as a series.
        if (array.Count > keepLastPoints && !array.All(item => item is JsonArray))
        {
          var keep = array.Skip(array.Count - keepLastPoints).Select(Clone).ToArray();

          array.Clear();

          foreach (var item in keep)
            array.Add(item);

          return trimmed + 1;
        }

        return trimmed;
      }
      case JsonObject obj:
      {
        var trimmed = 0;

        foreach (var property in obj)
          trimmed += Trim(property.Value, keepLastPoints);

        return trimmed;
      }
      default:
        return 0;
    }
  }

  private static JsonNode? Clone(JsonNode? node) => node?.DeepClone();

  /// <summary>
  /// Writes Newtonsoft's document types as the JSON they contain, for every type derived from
  /// <see cref="JToken"/>: System.Text.Json does not hand a converter registered for a base type to
  /// its subtypes, and a rule's parameters are declared both as <see cref="JToken"/> (a condition's
  /// indicator parameters) and as <see cref="JObject"/> (an action's payload).
  /// </summary>
  private sealed class NewtonsoftDocumentConverterFactory : JsonConverterFactory
  {
    public override bool CanConvert(Type typeToConvert) => typeof(JToken).IsAssignableFrom(typeToConvert);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
      (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert))!;

    private sealed class Converter<T> : JsonConverter<T> where T : JToken
    {
      public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        throw new NotSupportedException("Indicator parameters are written by this server and taken as plain JSON objects in a tool's arguments.");

      public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
      {
        using var document = JsonDocument.Parse(value.ToString(Newtonsoft.Json.Formatting.None));

        document.RootElement.WriteTo(writer);
      }
    }
  }
}
