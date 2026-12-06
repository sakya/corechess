using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace CoreChess.Utils
{
    /// <summary>
    /// A release returned by the GitHub REST API (only the used fields)
    /// https://docs.github.com/en/rest/releases/releases
    /// </summary>
    public class Release
    {
        [JsonPropertyName("tag_name")]
        public string TagName { get; set; }

        [JsonPropertyName("body")]
        public string Body { get; set; }

        [JsonPropertyName("assets")]
        public List<ReleaseAsset> Assets { get; set; }
    } // Release

    /// <summary>
    /// A file attached to a GitHub release
    /// </summary>
    public class ReleaseAsset
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string BrowserDownloadUrl { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }
    } // ReleaseAsset
}
