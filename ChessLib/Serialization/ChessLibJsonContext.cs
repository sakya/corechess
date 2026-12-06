using System.Text.Json.Serialization;
using ChessLib.Engines;

namespace ChessLib.Serialization
{
    /// <summary>
    /// Source generated serialization of the ChessLib types
    /// </summary>
    [JsonSourceGenerationOptions(
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonSerializable(typeof(Game))]
    [JsonSerializable(typeof(EngineBase))]
    public partial class ChessLibJsonContext : JsonSerializerContext
    {
    }
}
