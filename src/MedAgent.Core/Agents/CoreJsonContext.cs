using System.Text.Json.Serialization;

namespace MedAgent.Core.Agents;

/// <summary>Serializzazione generata a compilazione per i tipi che MedAgent salva nello stato di una sessione.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ConversationSettings))]
internal sealed partial class CoreJsonContext : JsonSerializerContext;
