using System;
using System.Text.Json.Serialization;
using ChessLib.Serialization;

namespace ChessLib
{
    /// <summary>
    /// A player
    /// </summary>
    [JsonPolymorphic]
    [JsonDerivedType(typeof(HumanPlayer), JsonTypeNames.HumanPlayer)]
    [JsonDerivedType(typeof(EnginePlayer), JsonTypeNames.EnginePlayer)]
    public abstract class Player : IdObject
    {
        public Player(Game.Colors color, string name, int? elo)
            : base()
        {
            Color = color;
            Name = name;
            Elo = elo;
        }

        public string Name { get; set; }
        public int? Elo { get; set; }
        public Game.Colors Color { get; set; }
        public string DisplayName {
            get {
                if (Elo.HasValue)
                    return $"{Name} ({Elo})";
                return Name;
            }
        }
    } // Player

    /// <summary>
    /// An engine player
    /// </summary>
    public class EnginePlayer : Player
    {
        public EnginePlayer(Game.Colors color, string name, int? elo)
            : base(color, name, elo)
        {
        }

        public Engines.EngineBase Engine { get; set; }
        public string Personality { get; set; }
        public Engines.TheKing.Personality TheKingPersonality { get; set; }
        public string OpeningBookFileName {get; set; }

        [JsonIgnore]
        public Books.IBook OpeningBook { get; set; }
    } // EnginePlayer

    /// <summary>
    /// A human player
    /// </summary>
    public class HumanPlayer : Player
    {
        public HumanPlayer(Game.Colors color, string name, int? elo)
            : base(color, name, elo)
        {
        }
    } // HumanPlayer
}