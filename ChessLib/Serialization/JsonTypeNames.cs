using System.Collections.Generic;

namespace ChessLib.Serialization
{
    /// <summary>
    /// Type discriminators of the polymorphic types.
    /// The values are the type names written by Newtonsoft.Json (TypeNameHandling.Objects),
    /// so files saved by older versions can be read and new files can be read by older versions.
    /// </summary>
    public static class JsonTypeNames
    {
        public const string HumanPlayer = "ChessLib.HumanPlayer, ChessLib";
        public const string EnginePlayer = "ChessLib.EnginePlayer, ChessLib";

        public const string Uci = "ChessLib.Engines.Uci, ChessLib";
        public const string Cecp = "ChessLib.Engines.Cecp, ChessLib";
        public const string TheKing = "ChessLib.Engines.TheKing, ChessLib";

        /// <summary>
        /// The discriminators: every other "$type" in old files is removed before reading
        /// </summary>
        public static readonly HashSet<string> All = new HashSet<string>
        {
            HumanPlayer,
            EnginePlayer,
            Uci,
            Cecp,
            TheKing
        };
    }
}
