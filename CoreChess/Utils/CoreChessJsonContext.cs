using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CoreChess.Utils
{
    /// <summary>
    /// Source generated serialization of the CoreChess types (trimming and native AOT safe)
    /// </summary>
    [JsonSourceGenerationOptions(
        WriteIndented = true,
        PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(Settings))]
    [JsonSerializable(typeof(WindowSize))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    [JsonSerializable(typeof(List<Release>))]
    public partial class CoreChessJsonContext : JsonSerializerContext
    {
    }
}
