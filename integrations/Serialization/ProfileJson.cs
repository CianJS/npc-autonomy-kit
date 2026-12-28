using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Npc.Engine;

namespace Npc.Adapters;

[JsonSourceGenerationOptions(IncludeFields = true, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(ActorConfig))]
[JsonSerializable(typeof(ActorSave))]
internal partial class ProfileJson : JsonSerializerContext
{
    internal static ActorConfig ReadProfile(string text) =>
        JsonSerializer.Deserialize(text, Default.ActorConfig) ?? throw new InvalidDataException("Missing profile.");

    internal static ActorSave ReadSave(string text) =>
        JsonSerializer.Deserialize(text, Default.ActorSave) ?? throw new InvalidDataException("Missing NPC data.");

    internal static string Save(EngineAgent actor) => JsonSerializer.Serialize(actor.Capture(), Default.ActorSave);
}
