using System.Collections.Generic;
using System.Text.Json.Serialization;

[JsonSourceGenerationOptions(WriteIndented = false, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(List<GameSystem>))]
[JsonSerializable(typeof(Dictionary<int, List<Game>>))]
[JsonSerializable(typeof(Game))]
[JsonSerializable(typeof(LibraryState))]
public partial class CacheJsonContext : JsonSerializerContext
{
}
