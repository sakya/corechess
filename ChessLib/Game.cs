using ChessLib.Exceptions;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ChessLib.Engines;
using ChessLib.Extensions;

namespace ChessLib
{
    public class Game : IdObject, IDisposable
    {
        #region classes
        public class GameSettings
        {
            public GameSettings()
            {
                Event = "Casual Game";
                Players = new List<Player>();
                Date = DateTime.UtcNow.Date;
                DrawForRepetition = 5;
            }

            public string Event { get; set; }
            public List<Player> Players { get; set; }
            public Player WhitePlayer
            {
                get {
                    return Players.FirstOrDefault(p => p.Color == Colors.White);
                }
            }
            public string WhitePlayerName
            {
                get {
                    return Players.FirstOrDefault(p => p.Color == Colors.White)?.Name;
                }
            }
            public string WhitePlayerDisplayName
            {
                get {
                    return Players.FirstOrDefault(p => p.Color == Colors.White)?.DisplayName;
                }
            }
            public Player BlackPlayer
            {
                get {
                    return Players.FirstOrDefault(p => p.Color == Colors.Black);
                }
            }
            public string BlackPlayerName
            {
                get {
                    return Players.FirstOrDefault(p => p.Color == Colors.Black)?.Name;
                }
            }
            public string BlackPlayerDisplayName
            {
                get {
                    return Players.FirstOrDefault(p => p.Color == Colors.Black)?.DisplayName;
                }
            }
            public bool TrainingMode { get; set; }
            public DateTime? Date { get; set; }
            public bool IsChess960 { get; set; }
            /// <summary>
            /// Get the human player color. If there's no human player or two human player null is returned
            /// </summary>
            /// <value></value>
            public Colors? HumanPlayerColor
            {
                get {
                    List<Player> hp = Players.Where(p => p is HumanPlayer).ToList();
                    if (hp.Count == 1)
                        return hp[0].Color;
                    return null;
                }
            }
            public string InitialFenPosition { get; set; }
            public TimeSpan? MaximumTime { get; set; }
            public TimeSpan? MaxEngineThinkingTime { get; set; }
            public TimeSpan? TimeIncrement { get; set; }
            public int? EngineDepth { get; set; }
            public int DrawForRepetition { get; set; }
        } // GameSettings

        public class Move
        {
            public Move(Piece piece, Board.Square from, Board.Square to)
            {
                Piece = piece;
                From = from;
                To = to;
            }
            public Piece Piece { get; set; }
            public Piece CapturedPiece { get; set; }
            public Board.Square From { get; set; }
            public Board.Square To { get; set; }
            public string CoordinateNotation { get; set; }
            public DateTime Timestamp { get; set; }
        } // Move

        public class GameStatus
        {
            public int HalfMoveClock { get; set; }
            public int FullMoveNumber { get; set; }

            /// <summary>
            /// King castling allowed by color
            /// </summary>
            public List<Colors> KingCastling { get; set; }
            /// <summary>
            /// Queen castling allowed by color
            /// </summary>
            public List<Colors> QueenCastling { get; set; }

            /// <summary>
            /// Milliseconds left for white
            /// </summary>
            public int? WhiteTimeLeftMilliSecs { get; set; }
            /// <summary>
            /// Milliseconds left for black
            /// </summary>
            public int? BlackTimeLeftMilliSecs { get; set; }

            /// <summary>
            /// Milliseconds passed for white
            /// </summary>
            public int WhiteTimeMilliSecs { get; set; }
            /// <summary>
            /// Milliseconds passed for black
            /// </summary>
            public int BlackTimeMilliSecs { get; set; }

            /// <summary>
            /// Last move valid for en passant
            /// </summary>
            public string EnPassant { get; set; }
        } // GameStatus

        public class MoveNotation
        {
            /// <summary>
            /// Move index (a white and a black move has the same index)
            /// </summary>
            public int Index { get; set; }
            public Colors? Color { get; set; }

            /// <summary>
            /// Short algebraic notation (eg. e4)
            /// </summary>
            public string ShortAlgebraic { get; set; }
            /// <summary>
            /// Long algebraic notation (eg. Nb1c3)
            /// </summary>
            public string LongAlgebraic { get; set; }
            /// <summary>
            /// Coordinate notation (eg. e2e4)
            /// </summary>
            public string Coordinate { get; set; }
            public string Comment { get; set; }

            /// <summary>
            /// ?? (Blunder)
            /// ? (Mistake)
            /// ?! (Dubious move)
            /// !? (Interesting move)
            /// ! (Good move)
            /// !! (Brilliant move)
            /// </summary>
            /// <value></value>
            public string Annotation { get; set; }
            /// <summary>
            /// The FEN position after this move
            /// </summary>
            /// <value></value>
            public string Fen { get; set; }

            public GameStatus GameStatus { get; set; }
        } // MoveNotation

        private class MoveResult
        {
            public MoveResult()
            {
                Moves = new List<Move>();
                Promoted = false;
                Ambiguous = new List<Board.Square>();
            }

            public string Move { get; set; }
            public List<Move> Moves { get; set; }
            public bool Promoted { get; set; }
            public Piece CapturedPiece { get; set; }
            public List<Board.Square> Ambiguous { get; set; }
        } // MoveResult

        class PonderData
        {
            public EnginePlayer Player { get; set; }
            public string PonderingMove { get; set; }
            public Task<EngineBase.BestMove> PonderTask { get; set; }
        } // PonderData

        #endregion
        public enum Statuses
        {
            None,
            InProgress,
            Paused,
            Ended,
            Stopped
        }

        public enum GameTypes
        {
            None,
            HumanVsHuman,
            HumanVsEngine,
            EngineVsEngine
        }

        public enum Colors
        {
            White,
            Black
        }

        public enum Results
        {
            Checkmate,
            Resignation,
            Timeout,

            Stalemate,
            Draw,
            Aborted
        }

        public const string StandardInitialFenPosition = "rnbqkbnr/pppppppp/8/8/8/8/PPPPPPPP/RNBQKBNR w KQkq - 0 1";
        private static readonly JsonSerializerSettings m_SerializerSettings = new JsonSerializerSettings() { TypeNameHandling = TypeNameHandling.Objects, NullValueHandling = NullValueHandling.Ignore };
        /// <summary>
        /// Clock of the player to move: the timer only refreshes it, the elapsed time comes from <see cref="m_ClockWatch"/>
        /// </summary>
        private readonly System.Timers.Timer m_ClockTimer = new System.Timers.Timer(100);
        private readonly Stopwatch m_ClockWatch = new Stopwatch();
        private readonly object m_ClockLock = new object();
        private Colors? m_RunningClock;
        private readonly Random m_Rnd = new Random();

        private readonly List<PonderData> m_PonderData = new List<PonderData>();
        private readonly SemaphoreSlim m_PonderDataSema = new SemaphoreSlim(1, 1);
        private CancellationTokenSource m_EngineMoveCts;

        #region events
        public event EventHandler WhiteTimer;
        public event EventHandler BlackTimer;

        public class PromotionArgs : EventArgs
        {
            public PromotionArgs(Move move, Player player)
            {
                Move = move;
                Player = player;
            }

            public Move Move { get; private set; }
            public Player Player { get; private set; }
        }
        public delegate Task<Piece.Pieces> PromotionHandler(object sender, PromotionArgs e);
        /// <summary>
        /// Raised when the player promotes a pawn. Must return the piece to promote to
        /// </summary>
        public event PromotionHandler PlayerPromotion;

        public delegate bool PromotedHandler(object sender, PromotionArgs e);
        /// <summary>
        /// Raised when a pawn is promoted
        /// </summary>
        public event PromotedHandler Promoted;

        public delegate Task<bool> CastlingConfirmHandler(object sender, EventArgs e);
        /// <summary>
        /// Raised when the player must confirm castling (Chess960)
        /// </summary>
        public event CastlingConfirmHandler CastlingConfirm;

        public delegate void EngineErrorHandler(object sender, string error);
        public event EngineErrorHandler EngineError;
        #endregion

        public Game()
        {
            Version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString();
            Winner = null;
            Board = new Board();
            Moves = new List<MoveNotation>();
            ToMove = Colors.White;
            KingCastling = new List<Colors>();
            QueenCastling = new List<Colors>();
            FullMoveNumber = 1;

            m_ClockTimer.Elapsed += OnClockTimerElapsed;
        }

        public void Dispose()
        {
            StopClock();
            m_ClockTimer.Dispose();
        } // Dispose

        #region public properties
        public GameTypes GameType
        {
            get {
                if (Settings?.Players == null || Settings.Players.Count == 0)
                    return GameTypes.None;
                var w = GetPlayer(Colors.White);
                var b = GetPlayer(Colors.Black);
                if (w is HumanPlayer && b is HumanPlayer)
                    return GameTypes.HumanVsHuman;
                if (w is EnginePlayer && b is EnginePlayer)
                    return GameTypes.EngineVsEngine;
                return GameTypes.HumanVsEngine;
            }
        }

        public string Version { get; set; }

        /// <summary>
        /// The game initial position (FEN)
        /// </summary>
        public string InitialFenPosition { get; set; }

        /// <summary>
        /// The king castling move notation
        /// </summary>
        public string WhiteKingCastlingMove { get; set; }
        public string BlackKingCastlingMove { get; set; }

        /// <summary>
        /// The queen castling move notation
        /// </summary>
        public string WhiteQueenCastlingMove { get; set; }
        public string BlackQueenCastlingMove { get; set; }

        public string GameTypeName
        {
            get {
                string res = string.Empty;
                if (Settings.IsChess960)
                    res = "Chess960 - ";

                if (Settings.MaximumTime.HasValue) {
                    if (Settings.MaximumTime.Value <= TimeSpan.FromMinutes(3))
                        res = $"{res}Lightening";
                    else if (Settings.MaximumTime.Value < TimeSpan.FromMinutes(15))
                        res = $"{res}Blitz";
                    else
                        res = $"{res}Standard";
                } else {
                    res = $"{res}Untimed";
                }

                if (Settings.TrainingMode)
                    res = $"{res} (training)";
                return res;
            }
        }

        /// <summary>
        /// The name of the file this game has been loaded from or saved to
        /// </summary>
        /// <value></value>
        [JsonIgnore]
        public string FileName { get; set; }
        public GameSettings Settings { get; set; }
        public DateTime StartedTime { get; set; }
        public Statuses Status { get; set; }
        public string ECO { get; set; }
        public bool Ended
        {
            get {
                return Status == Statuses.Ended || Status == Statuses.Stopped;
            }
        }
        public Results? Result { get; set; }
        public Colors? Winner { get; set; }
        public Board Board { get; set; }
        public Colors ToMove { get; set; }
        public Player ToMovePlayer
        {
            get {
                return GetPlayer(ToMove);
            }
        }
        public List<Colors> KingCastling { get; set; }
        public List<Colors> QueenCastling { get; set; }
        public string EnPassant { get; set; }
        public Dictionary<string, int> Positions = new Dictionary<string, int>();

        /// <summary>
        /// The list of moves.
        /// </summary>
        public List<MoveNotation> Moves { get; set; }

        public int HalfMoveClock { get; set; }
        public int FullMoveNumber { get; set; }

        public int WhiteTimeMilliSecs { get; set; }
        public int? WhiteTimeLeftMilliSecs { get; set; }
        public int WhiteIncrementMilliSecs { get; set; }
        public int BlackTimeMilliSecs { get; set; }
        public int? BlackTimeLeftMilliSecs { get; set; }
        public int BlackIncrementMilliSecs { get; set; }
        public List<EngineBase.AnalyzeResult> AnalyzeResults { get; set; }

        public int? LastWhiteTimeLeftMilliSecs
        {
            get {
                if (Moves.Count > 0)
                    return Moves.Last().GameStatus.WhiteTimeLeftMilliSecs;
                if (Settings.MaximumTime.HasValue)
                    return (int)Settings.MaximumTime.Value.TotalMilliseconds;
                return null;
            }
        }
        public int? LastBlackTimeLeftMilliSecs
        {
            get {
                if (Moves.Count > 0)
                    return Moves.Last().GameStatus.BlackTimeLeftMilliSecs;
                if (Settings.MaximumTime.HasValue)
                    return (int)Settings.MaximumTime.Value.TotalMilliseconds;
                return null;
            }
        }
        #endregion

        public List<Piece> GetCapturedPieces(int moveIndex)
        {
            var res = new List<Piece>();

            var board = new Board();
            if (moveIndex >= 0 && moveIndex < Moves.Count) {
                var move = Moves[moveIndex];
                board.InitFromFenString(move.Fen);
            } else if (moveIndex == -1) {
                board.InitFromFenString(InitialFenPosition);
            }
            res.AddRange(GetCapturedPieces(board.GetPieces(Colors.White)));
            res.AddRange(GetCapturedPieces(board.GetPieces(Colors.Black)));
            return res;
        } // GetCapturedPieces

        /// <summary>
        /// Initializes the game
        /// </summary>
        /// <param name="settings">The <see cref="GameSettings"/></param>
        public void Init(GameSettings settings)
        {
            if (settings == null)
                throw new ArgumentNullException(nameof(settings));

            // Check players
            if (settings.Players == null || settings.Players.Count != 2 || settings.Players.Count(p => p.Color == Colors.White) != 1)
                throw new Exception("Invalid players");

            if (string.IsNullOrEmpty(settings.InitialFenPosition)) {
                Board.Init(settings.IsChess960);
                KingCastling = new List<Colors>() { Colors.White, Colors.Black };
                QueenCastling = new List<Colors>() { Colors.White, Colors.Black };
                FullMoveNumber = 1;
                InitialFenPosition = GetFenString();
            } else {
                string fenString = settings.InitialFenPosition.Trim();
                while (fenString.IndexOf("  ", StringComparison.Ordinal) >= 0)
                    fenString = fenString.Replace("  ", " ");

                InitialFenPosition = fenString;
                SetStatusFromFen(fenString);
            }

            var kingSquare = Board.GetKingSquare(Colors.White);
            if (KingCastling.Contains(Colors.White))
                WhiteKingCastlingMove = $"{kingSquare.Notation.ToLower()}g1";
            if (QueenCastling.Contains(Colors.White))
                WhiteQueenCastlingMove = $"{kingSquare.Notation.ToLower()}c1";
            kingSquare = Board.GetKingSquare(Colors.Black);
            if (KingCastling.Contains(Colors.Black))
                BlackKingCastlingMove = $"{kingSquare.Notation.ToLower()}g8";
            if (QueenCastling.Contains(Colors.Black))
                BlackQueenCastlingMove = $"{kingSquare.Notation.ToLower()}c8";

            if (settings.MaximumTime.HasValue) {
                WhiteTimeLeftMilliSecs = (int)settings.MaximumTime.Value.TotalMilliseconds;
                BlackTimeLeftMilliSecs = (int)settings.MaximumTime.Value.TotalMilliseconds;
            }

            if (settings.TimeIncrement.HasValue) {
                WhiteIncrementMilliSecs = (int)settings.TimeIncrement.Value.TotalMilliseconds;
                BlackIncrementMilliSecs = (int)settings.TimeIncrement.Value.TotalMilliseconds;
            }
            Settings = settings;
        } // Init

        public async Task<bool> Start()
        {
            if (!Ended) {
                await InitEnginePlayers();

                StartedTime = DateTime.UtcNow;
                RaiseClockEvent(Colors.Black);
                RaiseClockEvent(Colors.White);
                // The clock starts after the first move
                if (Moves.Count > 0)
                    StartClock(ToMove);

                Status = Statuses.InProgress;
            }
            return true;
        } // Start

        public async Task<bool> Stop()
        {
            StopClock();

            Status = Statuses.Stopped;

            // Cancel the running search before stopping the engines
            try {
                m_EngineMoveCts?.Cancel();
            } catch (ObjectDisposedException) {
                // The search just ended
            }

            await StopPondering();
            foreach (var p in Settings.Players) {
                if (p is EnginePlayer) {
                    var ep = p as EnginePlayer;
                    if (ep.Engine != null)
                        await ep.Engine.Stop();
                }
            }
            return true;
        } // Stop

        public bool Pause()
        {
            if (!Ended) {
                Status = Statuses.Paused;
                // An engine keeps thinking, so its clock keeps running
                if (ToMovePlayer is HumanPlayer)
                    StopClock();
                return true;
            }
            return false;
        } // Pause

        public bool Resume()
        {
            if (Status == Statuses.Paused) {
                Status = Statuses.InProgress;
                if (ToMovePlayer is HumanPlayer && Moves.Count > 0)
                    StartClock(ToMove);
                return true;
            }
            return false;
        } // Resume

        public async Task<List<Move>> DoHumanPlayerMove(string move)
        {
            if (!(ToMovePlayer is HumanPlayer))
                throw new Exception("Not a human player");
            var res = await DoMove(move);
            if (ToMovePlayer is EnginePlayer ep)
                await ep.Engine.ForceMove(res[0].CoordinateNotation.ToLower());
            return res;
        } // DoHumanPlayerMove

        public async Task<List<Move>> DoEnginePlayerMove(Action<EngineBase, string> outputCallback = null)
        {
            if (!(ToMovePlayer is EnginePlayer))
                throw new Exception("Not an engine player");

            List<Move> res = null;
            EngineBase.BestMove engineMove = null;
            var enginePlayer = ToMovePlayer as EnginePlayer;

            List<string> moves = new List<string>();
            foreach (var m in Moves) {
                moves.Add(m.Coordinate);
            }

            await m_PonderDataSema.WaitAsync();
            var ponderData = m_PonderData.FirstOrDefault(p => p.Player == ToMovePlayer);
            m_PonderDataSema.Release();
            if (ponderData != null) {
                // Pondering
                if (Moves.Last().Coordinate == ponderData.PonderingMove) {
                    await enginePlayer.Engine.Ponderhit();
                    engineMove = await ponderData.PonderTask;
                } else {
                    await enginePlayer.Engine.StopCommand();
                    await ponderData.PonderTask;
                }
                ponderData.PonderTask.Dispose();

                await m_PonderDataSema.WaitAsync();
                m_PonderData.Remove(ponderData);
                m_PonderDataSema.Release();
            } else {
                // Search opening book
                if (enginePlayer.OpeningBook != null && !enginePlayer.Engine.IsOwnBookEnabled() && !Settings.IsChess960) {
                    List<Books.IBookEntry> bookMoves = null;
                    if (enginePlayer.OpeningBook.SupportGetFromFen())
                        bookMoves = enginePlayer.OpeningBook.GetMovesFromFen(GetFenString());
                    else if (enginePlayer.OpeningBook.SupportGetFromMoves())
                        bookMoves = enginePlayer.OpeningBook.GetMovesFromMoves(moves);

                    if (bookMoves != null && bookMoves.Count > 0) {
                        string bookMove;
                        if (bookMoves.Count == 1) {
                            bookMove = bookMoves[0].GetMove();
                        } else {
                            int totPriority = bookMoves.Sum(bm => bm.GetPriority());
                            List<int> probs = new List<int>();
                            foreach (var bm in bookMoves) {
                                probs.Add((int)Math.Round(bm.GetPriority() / (double)totPriority * 100.0, 0));
                            }
                            bookMove = bookMoves[m_Rnd.GetAlias(probs)].GetMove();
                        }

                        res = await DoMove(bookMove);
                        await enginePlayer.Engine.ForceMove(bookMove);
                    }
                }
            }

            if (res == null) {
                if (engineMove == null) {
                    m_EngineMoveCts = new CancellationTokenSource();
                    try {
                        await enginePlayer.Engine.SetPosition(InitialFenPosition, moves);
                        engineMove = await enginePlayer.Engine.GetBestMove(WhiteTimeLeftMilliSecs ?? 0, WhiteIncrementMilliSecs, BlackTimeLeftMilliSecs ?? 0,
                            BlackIncrementMilliSecs, Settings.EngineDepth,
                            Settings.MaxEngineThinkingTime > TimeSpan.Zero ? Settings.MaxEngineThinkingTime : null,
                            m_EngineMoveCts.Token, null,
                            (output) => outputCallback?.Invoke(enginePlayer.Engine, output));
                    } finally {
                        // Undo waits for m_EngineMoveCts to be null, also when the engine fails
                        m_EngineMoveCts.Dispose();
                        m_EngineMoveCts = null;
                    }
                    if (engineMove == null)
                        return null;

                    if (enginePlayer.Engine is Cecp) {
                        // CECP returns moves in short algebraic, convert it to coordinate
                        char promotion;
                        string saMove = GetCoordinateNotation(enginePlayer.Color, engineMove.Move, out promotion, out _);
                        if (promotion != '\0')
                            engineMove.Move = $"{saMove}{promotion}";
                        else
                            engineMove.Move = saMove;
                    }
                }

                // Ended is set to true when Stop() is called (eg: new game while the engine is thinking)
                if (Ended)
                    return null;
                res = await DoMove(engineMove.Move);
            }

            // Start pondering
            if (engineMove != null && !string.IsNullOrEmpty(engineMove.Ponder) && engineMove.Ponder != "0000" && enginePlayer.Engine is Uci && enginePlayer.Engine.IsPonderingEnabled()) {
                await m_PonderDataSema.WaitAsync();
                ponderData = new PonderData()
                {
                    Player = enginePlayer,
                    PonderTask = PonderMove(enginePlayer, engineMove.Ponder, outputCallback),
                    PonderingMove = engineMove.Ponder
                };
                m_PonderData.Add(ponderData);
                m_PonderDataSema.Release();
            }
            return res;
        } // DoEnginePlayerMove

        public async Task<List<Move>> DoMove(string move, bool checkEndGame = true, bool skipAvailableSquaresCheck = false)
        {
            // Check move
            if (string.IsNullOrEmpty(move))
                throw new InvalidMoveException(move, "empty", GetFenString());

            int moveIndex;
            if (Moves.Count == 0)
                moveIndex = 1;
            else {
                if (Moves.Count % 2 == 0)
                    moveIndex = Moves.Last().Index + 1;
                else
                    moveIndex = Moves.Last().Index;
            }

            bool promoted = false;
            var res = new List<Move>();
            move = move.Trim().ToLower();

            // Remove "="
            int idx = move.IndexOf("=", StringComparison.Ordinal);
            if (idx >= 0)
                move = move.Remove(idx, 1);

            List<Board.Square> ambiguous = null;
            // Check castling
            if (move == WhiteKingCastlingMove || move == BlackKingCastlingMove || move == WhiteQueenCastlingMove || move == BlackQueenCastlingMove) {
                var tempSquare = Board.GetSquare(move.Substring(0, 2));
                if (tempSquare.Piece?.Type == Piece.Pieces.King) {
                    bool confirmed = true;

                    if (Settings.IsChess960 && ToMovePlayer is HumanPlayer) {
                        if (CastlingConfirm != null)
                            confirmed = await CastlingConfirm.Invoke(this, EventArgs.Empty);
                    }

                    // Not confirmed: normal king move
                    if (confirmed)
                        move = move == WhiteKingCastlingMove || move == BlackKingCastlingMove ? "0-0" : "0-0-0";
                }
            }

            MoveResult moveRes;
            if (move == "0-0" || move == "0-0-0")
                moveRes = DoMoveCastling(move, move == "0-0");
            else
                moveRes = await DoMoveNormal(move, skipAvailableSquaresCheck);
            move = moveRes.Move;
            promoted = moveRes.Promoted;
            ambiguous = moveRes.Ambiguous;
            res.AddRange(moveRes.Moves);

            // The mover's clock stops when the move is done
            var mover = ToMove;
            StopClock();

            // Update the status for the next player
            ToMove = mover == Colors.White ? Colors.Black : Colors.White;
            if (mover == Colors.Black)
                FullMoveNumber++;
            if (res.Count == 1 && (res[0].CapturedPiece != null || res[0].Piece.Type == Piece.Pieces.Pawn || promoted))
                HalfMoveClock = 0;
            else
                HalfMoveClock++;

            // Count the position for the draw
            CountPosition(GetPositionKey(GetFenString()));

            if (checkEndGame) {
                // Check game ended
                var inCheck = IsInCheck(ToMove);
                var hasValidMoves = HasValidMoves(ToMove);
                if (inCheck && !hasValidMoves) {
                    Status = Statuses.Ended;
                    Result = Results.Checkmate;
                    Winner = mover;
                } else if (!hasValidMoves) {
                    Status = Statuses.Ended;
                    Result = Results.Stalemate;
                    Winner = null;
                } else if (IsDraw()) {
                    Status = Statuses.Ended;
                    Result = Results.Draw;
                    Winner = null;
                }

                if (Ended)
                    await StopPondering();
            }

            if (Status == Statuses.InProgress || Status == Statuses.Paused) {
                if (mover == Colors.White)
                    WhiteTimeLeftMilliSecs += WhiteIncrementMilliSecs;
                else
                    BlackTimeLeftMilliSecs += BlackIncrementMilliSecs;
                if (Status == Statuses.InProgress)
                    StartClock(ToMove);
                RaiseClockEvent(mover);
            }

            var timeStamp = DateTime.UtcNow;
            foreach (var m in res)
                m.Timestamp = timeStamp;

            MoveNotation moveNotation = new MoveNotation()
            {
                Coordinate = move,
                Index = moveIndex,
                Color = res[0].Piece.Color
            };

            // Algebraic notation
            SetAlgebraicNotation(moveNotation, move, res, promoted, ambiguous);

            moveNotation.Fen = GetFenString();
            // Copies: the live lists change with the next moves
            moveNotation.GameStatus = new GameStatus()
            {
                KingCastling = new List<Colors>(KingCastling),
                QueenCastling = new List<Colors>(QueenCastling),
                WhiteTimeMilliSecs = WhiteTimeMilliSecs,
                BlackTimeMilliSecs = BlackTimeMilliSecs,
                WhiteTimeLeftMilliSecs = WhiteTimeLeftMilliSecs,
                BlackTimeLeftMilliSecs = BlackTimeLeftMilliSecs,
                HalfMoveClock = HalfMoveClock,
                FullMoveNumber = FullMoveNumber,
                EnPassant = EnPassant
            };
            Moves.Add(moveNotation);
            return res;
        } // DoMove

        public async Task<bool> UndoLastHumanPlayerMove()
        {
            if (Ended || Moves.Count == 0)
                return false;

            var ep = Settings.Players.FirstOrDefault(p => p is EnginePlayer) as EnginePlayer;
            int toRemove = 1;
            if (ToMovePlayer is HumanPlayer && ep != null)
                toRemove = 2;
            if (toRemove > Moves.Count)
                return false;

            StopClock();

            if (m_EngineMoveCts != null) {
                m_EngineMoveCts.Cancel();
                // m_EngineMoveCts is set to null in DoEnginePlayerMove
                while (m_EngineMoveCts != null)
                    await Task.Delay(10);
            }
            // The engine is pondering a position that will not exist anymore
            await StopPondering();

            // CECP
            if (ep?.Engine is Cecp cecp) {
                if (toRemove == 1)
                    await cecp.Undo();
                else
                    await cecp.Remove();
            }

            Moves.RemoveRange(Moves.Count - toRemove, toRemove);

            // Restore board, side to move, castling, en passant and counters
            // from the FEN of the last move (or the initial position)
            var lastMove = Moves.LastOrDefault();
            SetStatusFromFen(lastMove?.Fen ?? InitialFenPosition);
            RebuildPositions();

            int? initialTime = Settings.MaximumTime.HasValue ? (int)Settings.MaximumTime.Value.TotalMilliseconds : (int?)null;
            WhiteTimeMilliSecs = lastMove?.GameStatus.WhiteTimeMilliSecs ?? 0;
            BlackTimeMilliSecs = lastMove?.GameStatus.BlackTimeMilliSecs ?? 0;
            WhiteTimeLeftMilliSecs = lastMove != null ? lastMove.GameStatus.WhiteTimeLeftMilliSecs : initialTime;
            BlackTimeLeftMilliSecs = lastMove != null ? lastMove.GameStatus.BlackTimeLeftMilliSecs : initialTime;

            if (Moves.Count > 0)
                StartClock(ToMove);
            RaiseClockEvent(Colors.Black);
            RaiseClockEvent(Colors.White);
            return true;
        } // UndoLastHumanPlayerMove

        public async Task<bool> Resign()
        {
            if (!Ended) {
                await EndGame(Results.Resignation, ToMove == Colors.White ? Colors.Black : Colors.White);
                return true;
            }

            return false;
        } // Resign

        /// <summary>
        /// Get the FEN board position
        /// https://en.wikipedia.org/wiki/Forsyth%E2%80%93Edwards_Notation
        /// </summary>
        /// <returns></returns>
        public string GetFenString()
        {
            StringBuilder sb = new StringBuilder();

            // Board
            sb.Append(Board.GetFenString());

            // Turn
            sb.Append(" ");
            sb.Append(ToMove == Colors.White ? "w" : "b");

            // Castling
            sb.Append(" ");
            if (QueenCastling.Count == 0 && KingCastling.Count == 0) {
                sb.Append("-");
            } else {
                if (KingCastling.Contains(Colors.White))
                    sb.Append("K");
                if (QueenCastling.Contains(Colors.White))
                    sb.Append("Q");

                if (KingCastling.Contains(Colors.Black))
                    sb.Append("k");
                if (QueenCastling.Contains(Colors.Black))
                    sb.Append("q");
            }

            // En passant
            sb.Append(" ");
            if (string.IsNullOrEmpty(EnPassant))
                sb.Append("-");
            else
                sb.Append(EnPassant.ToLower());

            // HalfMove clock
            sb.Append($" {HalfMoveClock}");

            // FullMove number
            sb.Append($" {(FullMoveNumber == 0 ? 1 : FullMoveNumber)}");

            return sb.ToString();
        } // GetFenString

        /// <summary>
        /// Get available squares to move for a piece from a a starting square.
        /// </summary>
        /// <param name="startSquare">The starting square</param>
        /// <returns>A list of <see cref="Board.Square"/></returns>
        public List<Board.Square> GetAvailableSquares(Board.Square startSquare)
        {
            var res = GetAvailableSquaresPrimitive(startSquare, false);
            // Check for check
            foreach (var square in new List<Board.Square>(res)) {
                if (square.Notation == startSquare.Notation)
                    continue;

                Board.Square enPassantSquare = null;
                Piece enPassantCapture = null;

                var toSquare = Board.GetSquare(square.Notation);

                var wasMoved = startSquare.Piece.Moved;
                var toSquarePiece = toSquare.Piece;

                toSquare.Piece = startSquare.Piece;
                toSquare.Piece.Moved = true;
                startSquare.Piece = null;

                // EnPassant capture (direction from the pawn color: ToMove can be the other player)
                if (toSquare.Notation == EnPassant && toSquare.Piece.Type == Piece.Pieces.Pawn) {
                    if (toSquare.Piece.Color == Colors.White)
                        enPassantSquare = Board.GetSquare($"{toSquare.File}{toSquare.Rank - 1}");
                    else
                        enPassantSquare = Board.GetSquare($"{toSquare.File}{toSquare.Rank + 1}");
                    enPassantCapture = enPassantSquare.Piece;
                    enPassantSquare.Piece = null;
                }

                var kingSquare = Board.GetKingSquare(toSquare.Piece.Color);
                if (IsAttacked(kingSquare, kingSquare.Piece.Color))
                    res.Remove(square);

                // Revert move
                startSquare.Piece = toSquare.Piece;
                startSquare.Piece.Moved = wasMoved;
                toSquare.Piece = toSquarePiece;
                if (enPassantSquare != null)
                    enPassantSquare.Piece = enPassantCapture;
            }
            return res;
        } // GetAvailableSquares

        /// <summary>
        /// Check if a <see cref="Board.Square"/> is attacked by a piece of the opposite color of the given one
        /// </summary>
        /// <param name="square">The <see cref="Board.Square"/> to check</param>
        /// <param name="pieceColor">The color</param>
        /// <returns></returns>
        public bool IsAttacked(Board.Square square, Colors pieceColor)
        {
            var attackerColor = pieceColor == Colors.White ? Colors.Black : Colors.White;
            return GetAttackers(square, attackerColor).Any();
        } // IsAttacked

        /// <summary>
        /// Get count of pieces attacking a square, grouped by color
        /// </summary>
        /// <param name="square">The square to check</param>
        /// <returns>Dictionary with attack counts per color</returns>
        public Dictionary<Colors, int> GetSquareAttackCount(Board.Square square)
        {
            return new Dictionary<Colors, int>
            {
                { Colors.White, GetAttackers(square, Colors.White).Count() },
                { Colors.Black, GetAttackers(square, Colors.Black).Count() }
            };
        } // GetSquareAttackCount

        /// <summary>
        /// Get all pieces attacking a square for a specific color
        /// </summary>
        /// <param name="square">The square to check</param>
        /// <param name="attackerColor">The color of attacking pieces</param>
        /// <returns>List of pieces that can attack this square</returns>
        public List<Piece> GetAttackingPieces(Board.Square square, Colors attackerColor)
        {
            return GetAttackers(square, attackerColor).Select(s => s.Piece).ToList();
        } // GetAttackingPieces

        /// <summary>
        /// Get the squares of the pieces of the given color attacking a square
        /// </summary>
        private IEnumerable<Board.Square> GetAttackers(Board.Square square, Colors attackerColor)
        {
            return Board.Squares
                .Where(s => s.Piece != null && s.Piece.Color == attackerColor)
                .ToList()
                .Where(s => GetAttackedSquares(s).Contains(square));
        } // GetAttackers

        /// <summary>
        /// Get the squares attacked by a piece.
        /// Unlike the available squares, pawns attack only diagonally (also empty squares) and kings do not castle.
        /// </summary>
        private List<Board.Square> GetAttackedSquares(Board.Square square)
        {
            var piece = square.Piece;
            if (piece.Type != Piece.Pieces.Pawn)
                return GetAvailableSquaresPrimitive(square, true);

            var res = new List<Board.Square>();
            var rank = square.Rank + (piece.Color == Colors.White ? 1 : -1);
            if (rank < 1 || rank > 8)
                return res;

            foreach (var file in new[] { Board.GetPreviousFile(square.File), Board.GetNextFile(square.File) }) {
                if (file == null)
                    continue;
                var target = Board.GetSquare($"{file}{rank}");
                if (target.Piece == null || target.Piece.Color != piece.Color)
                    res.Add(target);
            }
            return res;
        } // GetAttackedSquares

        /// <summary>
        /// Check if the given color is in checkmate
        /// </summary>
        /// <param name="color"></param>
        /// <returns></returns>
        public Task<bool> IsCheckmate(Colors color)
        {
            return Task.FromResult(IsInCheck(color) && !HasValidMoves(color));
        } // IsCheckmate

        /// <summary>
        /// Check if the given color is in stall
        /// </summary>
        /// <param name="color"></param>
        /// <returns></returns>
        public Task<bool> IsStalemate(Colors color)
        {
            return Task.FromResult(!IsInCheck(color) && !HasValidMoves(color));
        } // IsStalemate

        /// <summary>
        /// Check if the current position is a draw
        /// (repetition, 75-move rule, insufficient material)
        /// </summary>
        public bool IsDraw()
        {
            // Position repetition
            if (Settings.DrawForRepetition > 0 && Positions.TryGetValue(GetPositionKey(GetFenString()), out var count)) {
                if (count >= Settings.DrawForRepetition)
                    return true;
            }

            // 75-move rule (automatic draw, like the fivefold repetition)
            if (HalfMoveClock >= 150)
                return true;

            var white = Board.GetPieces(Colors.White);
            var black = Board.GetPieces(Colors.Black);

            // King vs King
            if (white.Count == 1 && black.Count == 1)
                return true;

            // King and Bishop vs King
            if ((white.Count == 1 && black.Count == 2 && black.Count(p => p.Type == Piece.Pieces.Bishop) == 1) ||
                (black.Count == 1 && white.Count == 2 && white.Count(p => p.Type == Piece.Pieces.Bishop) == 1))
                return true;

            // King and Knight vs King
            if ((white.Count == 1 && black.Count == 2 && black.Count(p => p.Type == Piece.Pieces.Knight) == 1) ||
                (black.Count == 1 && white.Count == 2 && white.Count(p => p.Type == Piece.Pieces.Knight) == 1))
                return true;

            // King and Bishop vs King and Bishop with bishops on the same color
            if (white.Count == 2 && black.Count == 2) {
                var bBishop = black.FirstOrDefault(p => p.Type == Piece.Pieces.Bishop);
                var wBishop = white.FirstOrDefault(p => p.Type == Piece.Pieces.Bishop);
                if (bBishop != null && wBishop != null && bBishop.InitialSquareColor == wBishop.InitialSquareColor)
                    return true;
            }
            return false;
        } // IsDraw

        /// <summary>
        /// Save the current game to a file
        /// </summary>
        /// <param name="file">The file path</param>
        /// <returns></returns>
        public async Task<bool> Save(string file)
        {
            using (Stream sw = new FileStream(file, FileMode.Create, FileAccess.Write)) {
                Version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString();

                var content = JsonConvert.SerializeObject(this, m_SerializerSettings);
                var data = Zip(content);
                await sw.WriteAsync(data, 0, data.Length);
            }
            FileName = file;
            return true;
        } // Save

        /// <summary>
        /// Load a game from a file
        /// </summary>
        /// <param name="file">The file path</param>
        /// <returns></returns>
        public static async Task<Game> Load(string file)
        {
            using (Stream sr = new FileStream(file, FileMode.Open, FileAccess.Read))
            using (var ms = new MemoryStream()) {
                // A single ReadAsync is not guaranteed to read the whole file
                await sr.CopyToAsync(ms);
                var str = UnZip(ms.ToArray());
                var res = JsonConvert.DeserializeObject<Game>(str, m_SerializerSettings);
                if (res == null)
                    throw new Exception("Failed to load file");

                res.FileName = file;
                // Files saved by older versions use a different position key
                res.RebuildPositions();
                return res;
            }
        } // Load

        /// <summary>
        /// Save the current game to a file in PGN format
        /// </summary>
        /// <param name="file">The file path</param>
        /// <returns></returns>
        public async Task<bool> SaveToPgn(string file)
        {
            var pgn = new PGN()
            {
                Event = Settings.Event,
                Site = "?",
                Date = Settings.Date == null ? "????.??.??" : Settings.Date.Value.ToString("yyyy.MM.dd"),
                Round = "?",
                White = Settings.WhitePlayerName,
                Black = Settings.BlackPlayerName,
                ECO = ECO
            };

            if (Settings.MaximumTime.HasValue) {
                pgn.TimeControl = $"{Settings.MaximumTime.Value.TotalSeconds}";
                if (Settings.TimeIncrement.HasValue)
                    pgn.TimeControl = $"{pgn.TimeControl}:+{Settings.TimeIncrement.Value.TotalSeconds}";
            }

            pgn.WhiteElo = GetPlayer(Colors.White)?.Elo;
            pgn.BlackElo = GetPlayer(Colors.Black)?.Elo;

            var result = "*";
            var termination = string.Empty;
            if (Ended) {
                termination = "normal";
                if (Result == Results.Draw) {
                    result = "1/2-1/2";
                } else if (Result == Results.Aborted) {
                    result = "*";
                } else {
                    if (Winner == Colors.White)
                        result = "1-0";
                    else
                        result = "0-1";

                    switch (Result) {
                        case Results.Resignation:
                            termination = "abandoned";
                            break;
                        case Results.Timeout:
                            termination = "time forfeit";
                            break;
                    }
                }
            } else {
                var player = GetPlayer(Colors.White);
                pgn.WhitePlayerType = player.GetType().ToString();
                if (pgn.WhitePlayerType == typeof(EnginePlayer).ToString())
                    pgn.WhiteEngine = JsonConvert.SerializeObject((player as EnginePlayer).Engine, m_SerializerSettings);
                pgn.WhiteTimeLeftMilliSecs = LastWhiteTimeLeftMilliSecs;

                player = GetPlayer(Colors.Black);
                pgn.BlackPlayerType = player.GetType().ToString();
                if (pgn.BlackPlayerType == typeof(EnginePlayer).ToString())
                    pgn.BlackEngine = JsonConvert.SerializeObject((player as EnginePlayer).Engine, m_SerializerSettings);
                pgn.BlackTimeLeftMilliSecs = LastBlackTimeLeftMilliSecs;
            }

            pgn.Result = result;
            pgn.Termination = termination;

            if (InitialFenPosition != StandardInitialFenPosition)
                pgn.FEN = InitialFenPosition;

            foreach (var m in Moves) {
                pgn.Moves.Add(new PGN.Move() { Notation = m.ShortAlgebraic, Comment = m.Comment });
            }

            return await pgn.Save(file);
        } // SaveToPgn

        /// <summary>
        /// Load a game from a file in PGN format
        /// </summary>
        /// <param name="pgn">The <see cref="PGN"/></param>
        /// <param name="starAsAborted">True if "*" must be interpreted as "aborted"</param>
        /// <returns></returns>
        public static async Task<Game> LoadFromPgn(PGN pgn, bool starAsAborted = true)
        {
            var res = new Game()
            {
                ECO = pgn.ECO
            };

            var settings = new GameSettings()
            {
                Event = pgn.Event,
                Date = pgn.GetDate(),
                InitialFenPosition = pgn.FEN
            };

            if (!string.IsNullOrEmpty(pgn.TimeControl) && pgn.TimeControl != "?") {
                var parts = pgn.TimeControl.Split(new char[] { ':' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && int.TryParse(parts[0], out var time))
                    settings.MaximumTime = TimeSpan.FromSeconds(time);

                if (parts.Length >= 2 && int.TryParse(parts[1], out time))
                    settings.TimeIncrement = TimeSpan.FromSeconds(time);
            }

            if (string.IsNullOrEmpty(pgn.WhitePlayerType) || pgn.WhitePlayerType == typeof(HumanPlayer).ToString())
                settings.Players.Add(new HumanPlayer(Colors.White, pgn.White, pgn.WhiteElo));
            else if (pgn.WhitePlayerType == typeof(EnginePlayer).ToString()) {
                var ep = new EnginePlayer(Colors.White, pgn.White, pgn.WhiteElo);
                if (!string.IsNullOrEmpty(pgn.WhiteEngine))
                    ep.Engine = JsonConvert.DeserializeObject(pgn.WhiteEngine, m_SerializerSettings) as EngineBase;
                settings.Players.Add(ep);
            }
            if (string.IsNullOrEmpty(pgn.BlackPlayerType) || pgn.BlackPlayerType == typeof(HumanPlayer).ToString())
                settings.Players.Add(new HumanPlayer(Colors.Black, pgn.Black, pgn.BlackElo));
            else if (pgn.BlackPlayerType == typeof(EnginePlayer).ToString()) {
                var ep = new EnginePlayer(Colors.Black, pgn.Black, pgn.BlackElo);
                if (!string.IsNullOrEmpty(pgn.BlackEngine))
                    ep.Engine = JsonConvert.DeserializeObject(pgn.BlackEngine, m_SerializerSettings) as EngineBase;
                settings.Players.Add(ep);
            }
            res.Init(settings);

            res.WhiteTimeLeftMilliSecs = pgn.WhiteTimeLeftMilliSecs;
            res.BlackTimeLeftMilliSecs = pgn.BlackTimeLeftMilliSecs;

            foreach (var m in pgn.Moves) {
                var an = res.GetCoordinateNotation(res.ToMove, m.Notation, out var promotion, out var annotation);
                // The promotion is part of the move, so FEN and notation use the right piece
                if (promotion != '\0')
                    an = $"{an}{char.ToLower(promotion)}";

                await res.DoMove(an, false, true);

                if (!string.IsNullOrEmpty(m.Comment))
                    res.Moves.Last().Comment = m.Comment;

                if (!string.IsNullOrEmpty(annotation))
                    res.Moves.Last().Annotation = annotation;
            }

            // PGN gives only the score: the reason comes from the final position
            if (pgn.Result == "1-0" || pgn.Result == "0-1") {
                res.Status = Statuses.Ended;
                res.Result = await res.IsCheckmate(res.ToMove) ? Results.Checkmate : Results.Resignation;
                res.Winner = pgn.Result == "1-0" ? Colors.White : Colors.Black;
            } else if (pgn.Result == "1/2-1/2") {
                res.Status = Statuses.Ended;
                res.Result = await res.IsStalemate(res.ToMove) ? Results.Stalemate : Results.Draw;
            } else if (pgn.Result == "*" && !starAsAborted) {
                res.Status = Statuses.Ended;
                res.Result = Results.Aborted;
            }

            if (!string.IsNullOrEmpty(pgn.Result))
                res.AppendResultToLastMove(pgn.Result);
            return res;
        } // LoadFromPgn

        public string GetCoordinateNotation(Colors color, string shortAlgebraicNotation, out char promotion, out string annotation)
        {
            promotion = '\0';
            annotation = string.Empty;

            var toSquareNotation = string.Empty;
            var allPieces = Board.GetPieces(color);
            List<Piece> movePieces = null;

            // Annotation
            var qIdx = shortAlgebraicNotation.IndexOf("?", StringComparison.Ordinal);
            var eIdx = shortAlgebraicNotation.IndexOf("!", StringComparison.Ordinal);
            if (qIdx >= 0 || eIdx >= 0) {
                int idx = qIdx >= 0 && eIdx >= 0 ? Math.Min(qIdx, eIdx) : qIdx >= 0 ? qIdx : eIdx;
                annotation = shortAlgebraicNotation.Substring(idx);
                shortAlgebraicNotation = shortAlgebraicNotation.Remove(idx);
            }

            // Castling
            if (shortAlgebraicNotation.StartsWith("0-0-0") || shortAlgebraicNotation.StartsWith("O-O-O")) {
                // Queen  castling
                return color == Colors.White ? WhiteQueenCastlingMove : BlackQueenCastlingMove;
            } else if (shortAlgebraicNotation.StartsWith("0-0") || shortAlgebraicNotation.StartsWith("O-O")) {
                // King castling
                return color == Colors.White ? WhiteKingCastlingMove : BlackKingCastlingMove;
            }

            // Remove the "x"
            var xIdx = shortAlgebraicNotation.IndexOf("x", StringComparison.Ordinal);
            if (xIdx >= 0)
                shortAlgebraicNotation = shortAlgebraicNotation.Remove(xIdx, 1);
            // Remove the "+"
            if (shortAlgebraicNotation.EndsWith("+"))
                shortAlgebraicNotation = shortAlgebraicNotation.Remove(shortAlgebraicNotation.Length - 1, 1);
            // Remove the "#"
            if (shortAlgebraicNotation.EndsWith("#"))
                shortAlgebraicNotation = shortAlgebraicNotation.Remove(shortAlgebraicNotation.Length - 1, 1);
            // Remove the "="
            xIdx = shortAlgebraicNotation.IndexOf("=", StringComparison.Ordinal);
            if (xIdx >= 0)
                shortAlgebraicNotation = shortAlgebraicNotation.Remove(xIdx, 1);

            // Promotion
            if (char.IsLetter(shortAlgebraicNotation[shortAlgebraicNotation.Length - 1])) {
                promotion = shortAlgebraicNotation[shortAlgebraicNotation.Length - 1];
                shortAlgebraicNotation = shortAlgebraicNotation.Remove(shortAlgebraicNotation.Length - 1);
            }

            if (shortAlgebraicNotation.Length == 2) {
                // Pawn (e4)
                movePieces = allPieces.Where(p => p.Type == Piece.Pieces.Pawn).ToList();
                // Also add other pieces after pawns (in some PGN you can find moves in this format when only one piece can do that move)
                movePieces.AddRange(allPieces.Where(p => p.Type != Piece.Pieces.Pawn));
                toSquareNotation = shortAlgebraicNotation;
            } else if (shortAlgebraicNotation.Length == 3 && char.IsLower(shortAlgebraicNotation[0])) {
                // Pawn capture (fe4)
                movePieces = allPieces.Where(p => p.Type == Piece.Pieces.Pawn && Board.GetSquare(p).File == char.ToUpper(shortAlgebraicNotation[0])).ToList();
                toSquareNotation = shortAlgebraicNotation.Remove(0, 1);
            } else if (char.IsUpper(shortAlgebraicNotation[0])) {
                // Piece (Nf3, Ngf3, N1f3, Ng1f3)
                var pieceType = Piece.GetTypeFromAcronym(shortAlgebraicNotation[0]);
                movePieces = allPieces.Where(p => p.Type == pieceType).ToList();

                if (shortAlgebraicNotation.Length == 3) {
                    // Normal (Nf3)
                    toSquareNotation = shortAlgebraicNotation.Substring(1);
                } else if (shortAlgebraicNotation.Length == 4) {
                    if (char.IsLetter(shortAlgebraicNotation[1])) {
                        // File disambiguation (Ngf3)
                        movePieces = movePieces.Where(p => Board.GetSquare(p).File == char.ToUpper(shortAlgebraicNotation[1])).ToList();
                    } else {
                        // Rank disambiguation (N1f3)
                        movePieces = movePieces.Where(p => Board.GetSquare(p).Rank == int.Parse(shortAlgebraicNotation[1].ToString())).ToList();
                    }
                    toSquareNotation = shortAlgebraicNotation.Substring(2);
                } else if (shortAlgebraicNotation.Length == 5) {
                    // Disambiguation (Ng1f3)
                    movePieces = movePieces.Where(p => Board.GetSquare(p).Notation == shortAlgebraicNotation.Substring(1, 2).ToUpper()).ToList();
                    toSquareNotation = shortAlgebraicNotation.Substring(3);
                }
            } else if (shortAlgebraicNotation.Length == 4) {
                return shortAlgebraicNotation;
            }

            if (movePieces != null) {
                shortAlgebraicNotation = toSquareNotation.ToUpper();
                foreach (var p in movePieces) {
                    var square = Board.GetSquare(p);
                    if (square != null) {
                        foreach (var to in GetAvailableSquares(square)) {
                            if (to.Notation == shortAlgebraicNotation)
                                return $"{square.Notation.ToLower()}{to.Notation.ToLower()}";
                        }
                    }
                }
            }
            return string.Empty;
        } // GetCoordinateNotation

        /// <summary>
        /// Analyze the game
        /// </summary>
        /// <param name="engine">The <see cref="EngineBase"/></param>
        /// <param name="depth">The depth</param>
        /// <param name="progress">The progress callback</param>
        /// <param name="token">The <see cref="CancellationToken"/></param>
        /// <returns></returns>
        public async Task<List<EngineBase.AnalyzeResult>> Analyze(EngineBase engine, int? depth, Action<int, int> progress, CancellationToken token)
        {
            if (engine == null)
                throw new ArgumentNullException(nameof(engine));

            var res = new List<EngineBase.AnalyzeResult>() {
                new EngineBase.AnalyzeResult(Colors.White, new EngineBase.Info.ScoreValue())
            };

            if (engine.SupportAnalyze()) {
                try {
                    await engine.Start();
                    await engine.ApplyOptions(true);
                    await engine.EnterAnalyzeMode();

                    var idx = 0;
                    var moves = new List<MoveNotation>(Moves);
                    if (Result == Results.Checkmate || Result == Results.Stalemate)
                        moves.RemoveAt(moves.Count - 1);

                    foreach (var move in moves) {
                        var a = await engine.Analyze(move.Fen, depth, null, token);
                        // A cancelled analysis returns a partial result
                        if (token.IsCancellationRequested)
                            break;

                        if (a != null) {
                            res.Add(a);
                            progress?.Invoke(++idx, moves.Count);
                        }
                    }

                    await engine.ExitAnalyzeMode();
                } finally {
                    // Never leave the engine process running
                    await engine.Stop();
                }
            }

            if (!token.IsCancellationRequested)
                AnalyzeResults = res;
            return res;
        } // Analyze

        public Player GetPlayer(Colors color)
        {
            if (Settings?.Players == null)
                return null;

            return (Settings?.Players)?
                .FirstOrDefault(p => p.Color == color);
        } // GetPlayer

        public async Task<bool> StopPondering()
        {
            await m_PonderDataSema.WaitAsync();
            try {
                foreach (var pd in m_PonderData) {
                    await pd.Player.Engine.StopCommand();
                    await pd.PonderTask;
                    pd.PonderTask.Dispose();
                }
                m_PonderData.Clear();
            } finally {
                m_PonderDataSema.Release();
            }
            return true;
        } // StopPondering

        public Game Copy()
        {
            var sSettings = new JsonSerializerSettings() { TypeNameHandling = TypeNameHandling.Objects };
            return JsonConvert.DeserializeObject<Game>(JsonConvert.SerializeObject(this, sSettings), sSettings);
        } // Copy

        #region private operations
        /// <summary>
        /// Sets the board and the game status from a FEN string
        /// </summary>
        private void SetStatusFromFen(string fen)
        {
            Board.InitFromFenString(fen);
            string[] parts = fen.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            ToMove = parts.Length > 1 && parts[1] == "b" ? Colors.Black : Colors.White;

            KingCastling = new List<Colors>();
            QueenCastling = new List<Colors>();
            if (parts.Length > 2) {
                if (parts[2].Contains("K"))
                    KingCastling.Add(Colors.White);
                if (parts[2].Contains("Q"))
                    QueenCastling.Add(Colors.White);
                if (parts[2].Contains("k"))
                    KingCastling.Add(Colors.Black);
                if (parts[2].Contains("q"))
                    QueenCastling.Add(Colors.Black);
            }

            EnPassant = parts.Length > 3 && parts[3] != "-" ? parts[3].ToUpper() : string.Empty;
            HalfMoveClock = parts.Length > 4 && int.TryParse(parts[4], out var halfMoves) ? halfMoves : 0;
            FullMoveNumber = parts.Length > 5 && int.TryParse(parts[5], out var fullMoves) && fullMoves > 0 ? fullMoves : 1;
        } // SetStatusFromFen

        /// <summary>
        /// Gets the key identifying a position for the repetition rule:
        /// pieces, side to move, castling rights and en passant square
        /// </summary>
        private static string GetPositionKey(string fen)
        {
            var parts = fen.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join(" ", parts.Take(4));
        } // GetPositionKey

        /// <summary>
        /// Rebuilds the position counters from the moves
        /// </summary>
        private void RebuildPositions()
        {
            Positions = new Dictionary<string, int>();
            foreach (var m in Moves)
                CountPosition(GetPositionKey(m.Fen));
        } // RebuildPositions

        private void CountPosition(string key)
        {
            Positions.TryGetValue(key, out var count);
            Positions[key] = count + 1;
        } // CountPosition

        private async Task<bool> InitEnginePlayers()
        {
            foreach (var p in Settings.Players) {
                if (p is EnginePlayer) {
                    var ep = p as EnginePlayer;
                    if (ep.Engine == null)
                        throw new Exception("Engine player has no engine");

                    // Start engine
                    ep.Engine.PlayAs = ep.Color;
                    await ep.Engine.Start();
                    // Subscribe once also when the game is started again
                    ep.Engine.Error -= OnEngineError;
                    ep.Engine.Error += OnEngineError;

                    // Chess960 option
                    var chess960Option = ep.Engine.GetChess960Option();
                    if (chess960Option != null)
                        chess960Option.Value = Settings.IsChess960 ? "true" : "false";

                    if (ep.Engine is Uci && !string.IsNullOrEmpty(ep.Personality)) {
                        var pOpt = ep.Engine.GetOption(Uci.PersonalityOptionNames);
                        if (pOpt != null) {
                            pOpt.Value = ep.Personality;
                        }
                    }
                    await ep.Engine.ApplyOptions(true);
                    await ep.Engine.NewGame(
                        Settings.MaximumTime.HasValue ? (int)Settings.MaximumTime.Value.TotalMinutes : 0,
                        Settings.TimeIncrement.HasValue ? (int)Settings.TimeIncrement.Value.TotalSeconds : 0);

                    // Set The King personality
                    if (ep.Engine is TheKing tk && ep.TheKingPersonality != null) {
                        await tk.ApplyPersonality(ep.TheKingPersonality);
                        var tkOpt = tk.GetOption(TheKing.OpeningBooksFolderOptionName)?.Value;
                        if (!string.IsNullOrEmpty(tkOpt) && !string.IsNullOrEmpty(ep.TheKingPersonality.OpeningBook))
                            ep.OpeningBookFileName = Path.Combine(tkOpt, ep.TheKingPersonality.OpeningBook);
                    }

                    if (ep.Engine is Cecp)
                        await ((Cecp)ep.Engine).SetBoard(GetFenString());

                    // Load opening book
                    if (!string.IsNullOrEmpty(ep.OpeningBookFileName))
                        ep.OpeningBook = Books.BookFactory.OpenBook(ep.OpeningBookFileName);
                }
            }
            return true;
        } // InitEnginePlayers

        private void OnEngineError(object sender, string error)
        {
            EngineError?.Invoke(this, error);
        } // OnEngineError

        private async Task<EngineBase.BestMove> PonderMove(EnginePlayer enginePlayer, string move, Action<EngineBase, string> outputCallback = null)
        {
            List<string> moves = new List<string>();
            foreach (var m in Moves)
                moves.Add(m.Coordinate);
            moves.Add(move);
            await enginePlayer.Engine.SetPosition(InitialFenPosition, moves);

            CancellationTokenSource cts = new CancellationTokenSource();
            var res = await enginePlayer.Engine.Ponder(WhiteTimeLeftMilliSecs ?? 0, WhiteIncrementMilliSecs, BlackTimeLeftMilliSecs ?? 0,
                BlackIncrementMilliSecs, Settings.EngineDepth, cts.Token,
                (output) => outputCallback?.Invoke(enginePlayer.Engine, output));
            cts.Dispose();

            return res;
        } // PonderMove

        /// <summary>
        /// Checks if the given color has at least one legal move
        /// </summary>
        private bool HasValidMoves(Colors color)
        {
            // GetAvailableSquares already removes the moves leaving the king in check
            return Board.Squares
                .Where(s => s.Piece?.Color == color)
                .ToList()
                .Any(s => GetAvailableSquares(s).Any(to => to.Notation != s.Notation));
        } // HasValidMoves

        private bool IsInCheck(Colors color)
        {
            var kingSquare = Board.GetKingSquare(color);
            return IsAttacked(kingSquare, color);
        } // IsInCheck

        #region clock
        /// <summary>
        /// Starts the clock of the given color
        /// </summary>
        private void StartClock(Colors color)
        {
            lock (m_ClockLock) {
                ChargeClock();
                m_RunningClock = color;
                m_ClockWatch.Restart();
            }
            m_ClockTimer.Start();
        } // StartClock

        /// <summary>
        /// Stops the running clock charging the elapsed time to its player
        /// </summary>
        private void StopClock()
        {
            m_ClockTimer.Stop();
            lock (m_ClockLock) {
                ChargeClock();
                m_RunningClock = null;
                m_ClockWatch.Reset();
            }
        } // StopClock

        /// <summary>
        /// Charges the time elapsed since the last update to the running clock.
        /// Must be called holding <see cref="m_ClockLock"/>
        /// </summary>
        private void ChargeClock()
        {
            if (m_RunningClock == null)
                return;

            var elapsed = (int)m_ClockWatch.ElapsedMilliseconds;
            m_ClockWatch.Restart();
            if (m_RunningClock == Colors.White) {
                WhiteTimeMilliSecs += elapsed;
                WhiteTimeLeftMilliSecs -= elapsed;
            } else {
                BlackTimeMilliSecs += elapsed;
                BlackTimeLeftMilliSecs -= elapsed;
            }
        } // ChargeClock

        private void RaiseClockEvent(Colors color)
        {
            if (color == Colors.White)
                WhiteTimer?.Invoke(this, EventArgs.Empty);
            else
                BlackTimer?.Invoke(this, EventArgs.Empty);
        } // RaiseClockEvent

        private async void OnClockTimerElapsed(object sender, System.Timers.ElapsedEventArgs e)
        {
            Colors color;
            bool timeout;
            lock (m_ClockLock) {
                // The timer can fire once more after being stopped
                if (m_RunningClock == null)
                    return;

                color = m_RunningClock.Value;
                ChargeClock();
                var timeLeft = color == Colors.White ? WhiteTimeLeftMilliSecs : BlackTimeLeftMilliSecs;
                // Sudden death (in training mode the human player has unlimited time)
                timeout = timeLeft <= 0 && (!Settings.TrainingMode || Settings.HumanPlayerColor != color);
                if (timeout) {
                    if (color == Colors.White)
                        WhiteTimeLeftMilliSecs = 0;
                    else
                        BlackTimeLeftMilliSecs = 0;
                }
            }

            if (timeout)
                await EndGame(Results.Timeout, color == Colors.White ? Colors.Black : Colors.White);
            RaiseClockEvent(color);
        } // OnClockTimerElapsed
        #endregion

        /// <summary>
        /// Ends the game (resignation or timeout) adding the result to the last move
        /// </summary>
        private async Task EndGame(Results result, Colors winner)
        {
            StopClock();
            Status = Statuses.Ended;
            Result = result;
            Winner = winner;
            AppendResultToLastMove(winner == Colors.White ? "1-0" : "0-1");
            await StopPondering();
        } // EndGame

        private void AppendResultToLastMove(string result)
        {
            var move = Moves.LastOrDefault();
            if (move != null) {
                move.ShortAlgebraic = $"{move.ShortAlgebraic} {result}";
                move.LongAlgebraic = $"{move.LongAlgebraic} {result}";
            }
        } // AppendResultToLastMove

        /// <summary>
        /// Return all the available squares for a piece.
        /// This method does not check for king check.
        /// </summary>
        /// <param name="startSquare">The <see cref="Piece"/> <see cref="Board.Square"/></param>
        /// <param name="avoidCastling"></param>
        /// <returns></returns>
        private List<Board.Square> GetAvailableSquaresPrimitive(Board.Square startSquare, bool avoidCastling)
        {
            var res = new List<Board.Square>();
            if (startSquare.Piece != null) {
                switch (startSquare.Piece.Type) {
                    // PAWNS
                    case Piece.Pieces.Pawn:
                        res.AddRange(GetAvailableSquaresPawn(startSquare));
                        break;
                    // KNIGHT
                    case Piece.Pieces.Knight:
                        res.AddRange(GetAvailableSquaresKnight(startSquare));
                        break;
                    // BISHOP
                    case Piece.Pieces.Bishop:
                        res.AddRange(GetAvailableSquaresBishop(startSquare));
                        break;
                    // ROOK
                    case Piece.Pieces.Rook:
                        res.AddRange(GetAvailableSquaresRook(startSquare));
                        break;
                    // QUEEN
                    case Piece.Pieces.Queen:
                        res.AddRange(GetAvailableSquaresBishop(startSquare));
                        res.AddRange(GetAvailableSquaresRook(startSquare));
                        break;
                    // KING
                    case Piece.Pieces.King:
                        res.AddRange(GetAvailableSquaresKing(startSquare, avoidCastling));
                        break;
                }
            }
            return res;
        } // GetAvailableSquaresPrimitive

        /// <summary>
        /// Check if it is possible to castle from a square to another
        /// Check that the squares are empty and not under attack of other pieces
        /// </summary>
        /// <param name="color">The King color</param>
        /// <param name="fromFile">The file from</param>
        /// <param name="toFile">The file to</param>
        /// <returns>True or false</returns>
        private bool CanCastle(Colors color, char fromFile, char toFile)
        {
            fromFile = char.ToUpper(fromFile);
            toFile = char.ToUpper(toFile);

            var rank = color == Colors.White ? 1 : 8;
            int idxFrom;
            int idxTo;
            char rookTargetFile;

            // If the king is in check it cannot castle
            if (IsAttacked(Board.GetSquare($"{fromFile}{rank}"), color))
                return false;

            if (fromFile < toFile) {
                idxFrom = Board.Files.IndexOf(char.ToUpper(fromFile)) + 1;
                idxTo = Board.Files.IndexOf(char.ToUpper(toFile)) + 1;
                rookTargetFile = Board.GetPreviousFile(toFile).Value;
            } else {
                idxFrom = Board.Files.IndexOf(char.ToUpper(toFile));
                idxTo = Board.Files.IndexOf(char.ToUpper(fromFile));
                rookTargetFile = Board.GetNextFile(toFile).Value;
            }

            // Check squares the king must travel
            for (int i = idxFrom; i < idxTo; i++) {
                var square = Board.GetSquare($"{Board.Files[i]}{rank}");
                if (square.Piece != null) {
                    if (Settings.IsChess960 && (square.Piece.Color != color || (square.Piece.Type != Piece.Pieces.King && square.Piece.Type != Piece.Pieces.Rook)))
                        return false;
                    else if (!Settings.IsChess960)
                        return false;
                }
                if (IsAttacked(square, color))
                    return false;
            }

            var targetRookSquare = Board.GetSquare($"{rookTargetFile}{rank}");
            if (targetRookSquare.Piece != null && targetRookSquare.Piece.Type != Piece.Pieces.King)
                return false;

            // Check squares the rook must travel
            if (fromFile < toFile) {
                var rookSquare = GetKingRook(color);
                if (rookSquare == null)
                    return false;
                idxFrom = Board.Files.IndexOf(rookSquare.File);
                idxTo = Board.Files.IndexOf(rookTargetFile);
            } else {
                var rookSquare = GetQueenRook(color);
                if (rookSquare == null)
                    return false;
                idxFrom = Board.Files.IndexOf(rookSquare.File) + 1;
                idxTo = Board.Files.IndexOf(rookTargetFile);
            }
            for (int i = idxFrom; i < idxTo; i++) {
                var square = Board.GetSquare($"{Board.Files[i]}{rank}");
                if (square.Piece != null) {
                    if (Settings.IsChess960 && (square.Piece.Color != color || (square.Piece.Type != Piece.Pieces.King && square.Piece.Type != Piece.Pieces.Rook)))
                        return false;
                    else if (!Settings.IsChess960)
                        return false;
                }
            }
            return true;
        } // CanCastle

        /// <summary>
        /// Return the square with the king rook for the given color
        /// </summary>
        /// <param name="color"></param>
        /// <returns></returns>
        private Board.Square GetKingRook(Colors color)
        {
            return GetCastlingRook(color, true);
        } // GetKingRook

        /// <summary>
        /// Return the square with the queen rook for the given color
        /// </summary>
        /// <param name="color"></param>
        /// <returns></returns>
        private Board.Square GetQueenRook(Colors color)
        {
            return GetCastlingRook(color, false);
        } // GetQueenRook

        /// <summary>
        /// Removes the castling right of a color if the square holds one of its castling rooks
        /// </summary>
        private void RemoveCastlingForRook(Board.Square square, Colors color)
        {
            if (square.Piece?.Type != Piece.Pieces.Rook || square.Piece.Color != color)
                return;

            if (KingCastling.Contains(color) && GetKingRook(color) == square)
                KingCastling.Remove(color);
            if (QueenCastling.Contains(color) && GetQueenRook(color) == square)
                QueenCastling.Remove(color);
        } // RemoveCastlingForRook

        /// <summary>
        /// Return the square of the unmoved rook on the back rank, on the given side of the king.
        /// Uses the king file and not a fixed file to support Chess960.
        /// </summary>
        private Board.Square GetCastlingRook(Colors color, bool kingSide)
        {
            var kingSquare = Board.GetKingSquare(color);
            if (kingSquare == null)
                return null;

            // The castling rook is the outermost one: after an undo or a FEN position
            // another rook on the same side is not marked as moved
            var rank = color == Colors.White ? 1 : 8;
            var rooks = Board.Squares.Where(s => s.Rank == rank && s.Piece != null && !s.Piece.Moved
                                                 && s.Piece.Type == Piece.Pieces.Rook && s.Piece.Color == color
                                                 && (kingSide ? s.File > kingSquare.File : s.File < kingSquare.File))
                .OrderBy(s => s.File);
            return kingSide ? rooks.LastOrDefault() : rooks.FirstOrDefault();
        } // GetCastlingRook

        private List<Board.Square> GetAvailableSquaresPawn(Board.Square startSquare)
        {
            var res = new List<Board.Square>();
            if (startSquare.Piece != null) {
                var piece = startSquare.Piece;
                Board.Square nextSquare = null;
                char? nextFile;
                char? prevFile;

                // Normal moves
                if (piece.Color == Colors.White && startSquare.Rank < 8)
                    nextSquare = Board.GetSquare($"{startSquare.File}{startSquare.Rank + 1}");
                else if (piece.Color == Colors.Black && startSquare.Rank > 1)
                    nextSquare = Board.GetSquare($"{startSquare.File}{startSquare.Rank - 1}");
                if (nextSquare != null && nextSquare.Piece == null)
                    res.Add(nextSquare);

                if (!piece.Moved) {
                    if (piece.Color == Colors.White && Board.GetSquare($"{startSquare.File}{startSquare.Rank + 1}").Piece == null && startSquare.Rank + 2 <= 8)
                        nextSquare = Board.GetSquare($"{startSquare.File}{startSquare.Rank + 2}");
                    else if (piece.Color == Colors.Black && Board.GetSquare($"{startSquare.File}{startSquare.Rank - 1}").Piece == null && startSquare.Rank - 2 >= 1)
                        nextSquare = Board.GetSquare($"{startSquare.File}{startSquare.Rank - 2}");

                    if (nextSquare?.Piece == null)
                        res.Add(nextSquare);
                }

                // Capture
                nextFile = Board.GetNextFile(startSquare.File);
                if (nextFile != null) {
                    if (piece.Color == Colors.White && startSquare.Rank < 8)
                        nextSquare = Board.GetSquare($"{nextFile}{startSquare.Rank + 1}");
                    else if (piece.Color == Colors.Black && startSquare.Rank > 1)
                        nextSquare = Board.GetSquare($"{nextFile}{startSquare.Rank - 1}");

                    if (nextSquare != null && nextSquare.Piece != null && nextSquare.Piece.Color != piece.Color)
                        res.Add(nextSquare);
                }

                prevFile = Board.GetPreviousFile(startSquare.File);
                if (prevFile != null) {
                    if (piece.Color == Colors.White && startSquare.Rank < 8)
                        nextSquare = Board.GetSquare($"{prevFile}{startSquare.Rank + 1}");
                    else if (piece.Color == Colors.Black && startSquare.Rank > 1)
                        nextSquare = Board.GetSquare($"{prevFile}{startSquare.Rank - 1}");

                    if (nextSquare != null && nextSquare.Piece != null && nextSquare.Piece.Color != piece.Color)
                        res.Add(nextSquare);
                }

                // En passant
                if (!string.IsNullOrEmpty(EnPassant)) {
                    var enPassantSquare = Board.GetSquare(EnPassant);
                    if (enPassantSquare.Piece == null && (enPassantSquare.File == prevFile || enPassantSquare.File == nextFile)) {
                        if (piece.Color == Colors.White && enPassantSquare.Rank == startSquare.Rank + 1)
                            res.Add(enPassantSquare);
                        else if (piece.Color == Colors.Black && enPassantSquare.Rank == startSquare.Rank - 1)
                            res.Add(enPassantSquare);
                    }
                }
            }
            return res;
        } // GetAvailableSquaresPawn

        private List<Board.Square> GetAvailableSquaresKnight(Board.Square startSquare)
        {
            var res = new List<Board.Square>();
            if (startSquare.Piece != null) {
                var piece = startSquare.Piece;
                Board.Square nextSquare;
                char? nextFile;
                char? prevFile;

                nextFile = Board.GetNextFile(startSquare.File);
                if (nextFile != null) {
                    nextSquare = startSquare.Rank > 2 ? Board.GetSquare($"{nextFile}{startSquare.Rank - 2}") : null;
                    if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                        res.Add(nextSquare);
                    nextSquare = startSquare.Rank < 7 ? Board.GetSquare($"{nextFile}{startSquare.Rank + 2}") : null;
                    if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                        res.Add(nextSquare);

                    nextFile = Board.GetNextFile(nextFile.Value);
                    if (nextFile != null) {
                        nextSquare = startSquare.Rank > 1 ? Board.GetSquare($"{nextFile}{startSquare.Rank - 1}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                            res.Add(nextSquare);
                        nextSquare = startSquare.Rank < 8 ? Board.GetSquare($"{nextFile}{startSquare.Rank + 1}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                            res.Add(nextSquare);
                    }
                }

                prevFile = Board.GetPreviousFile(startSquare.File);
                if (prevFile != null) {
                    nextSquare = startSquare.Rank > 2 ? Board.GetSquare($"{prevFile}{startSquare.Rank - 2}") : null;
                    if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                        res.Add(nextSquare);
                    nextSquare = startSquare.Rank < 7 ? Board.GetSquare($"{prevFile}{startSquare.Rank + 2}") : null;
                    if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                        res.Add(nextSquare);

                    prevFile = Board.GetPreviousFile(prevFile.Value);
                    if (prevFile != null) {
                        nextSquare = startSquare.Rank > 1 ? Board.GetSquare($"{prevFile}{startSquare.Rank - 1}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                            res.Add(nextSquare);
                        nextSquare = startSquare.Rank < 8 ? Board.GetSquare($"{prevFile}{startSquare.Rank + 1}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color))
                            res.Add(nextSquare);
                    }
                }
            }
            return res;
        } // GetAvailableSquaresKnight

        private List<Board.Square> GetAvailableSquaresKing(Board.Square startSquare, bool avoidCastling)
        {
            var res = new List<Board.Square>();
            if (startSquare.Piece != null) {
                var piece = startSquare.Piece;
                Board.Square nextSquare;
                char? nextFile;
                char? prevFile;

                // Normal moves
                nextFile = Board.GetNextFile(startSquare.File);
                if (nextFile != null) {
                    if (startSquare.Rank <= 7) {
                        nextSquare = Board.GetSquare($"{nextFile}{startSquare.Rank + 1}");
                        if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                            res.Add(nextSquare);
                    }
                    nextSquare = Board.GetSquare($"{nextFile}{startSquare.Rank}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                        res.Add(nextSquare);
                    if (startSquare.Rank > 1) {
                        nextSquare = Board.GetSquare($"{nextFile}{startSquare.Rank - 1}");
                        if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                            res.Add(nextSquare);
                    }
                }

                prevFile = Board.GetPreviousFile(startSquare.File);
                if (prevFile != null) {
                    if (startSquare.Rank <= 7) {
                        nextSquare = Board.GetSquare($"{prevFile}{startSquare.Rank + 1}");
                        if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                            res.Add(nextSquare);
                    }
                    nextSquare = Board.GetSquare($"{prevFile}{startSquare.Rank}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                        res.Add(nextSquare);
                    if (startSquare.Rank > 1) {
                        nextSquare = Board.GetSquare($"{prevFile}{startSquare.Rank - 1}");
                        if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                            res.Add(nextSquare);
                    }
                }

                if (startSquare.Rank <= 7) {
                    nextSquare = Board.GetSquare($"{startSquare.File}{startSquare.Rank + 1}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                        res.Add(nextSquare);
                }
                if (startSquare.Rank > 1) {
                    nextSquare = Board.GetSquare($"{startSquare.File}{startSquare.Rank - 1}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)
                        res.Add(nextSquare);
                }

                // Castling
                if (!avoidCastling) {
                    if (KingCastling.Contains(piece.Color)) {
                        if (CanCastle(piece.Color, startSquare.File, 'g'))
                            res.Add(Board.GetSquare($"g{startSquare.Rank}"));
                    }

                    if (QueenCastling.Contains(piece.Color)) {
                        if (CanCastle(piece.Color, startSquare.File, 'c'))
                            res.Add(Board.GetSquare($"c{startSquare.Rank}"));
                    }
                }
            }
            return res;
        } // GetAvailableSquaresKing

        private List<Board.Square> GetAvailableSquaresBishop(Board.Square startSquare)
        {
            var res = new List<Board.Square>();
            if (startSquare.Piece != null) {
                var piece = startSquare.Piece;
                Board.Square nextSquare;
                char? nextFile;
                char? prevFile;

                nextFile = Board.GetNextFile(startSquare.File);
                int? upperRank = startSquare.Rank;
                int? lowerRank = startSquare.Rank;
                while (nextFile != null) {
                    if (upperRank != null) {
                        upperRank++;
                        nextSquare = upperRank <= 8 ? Board.GetSquare($"{nextFile}{upperRank}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)) {
                            res.Add(nextSquare);
                            if (nextSquare.Piece != null)
                                upperRank = null;
                        } else
                            upperRank = null;
                    }

                    if (lowerRank != null) {
                        lowerRank--;
                        nextSquare = lowerRank >= 1 ? Board.GetSquare($"{nextFile}{lowerRank}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)) {
                            res.Add(nextSquare);
                            if (nextSquare.Piece != null)
                                lowerRank = null;
                        } else
                            lowerRank = null;
                    }

                    if (lowerRank == null && upperRank == null)
                        break;

                    nextFile = Board.GetNextFile(nextFile.Value);
                }

                prevFile = Board.GetPreviousFile(startSquare.File);
                upperRank = startSquare.Rank;
                lowerRank = startSquare.Rank;
                while (prevFile != null) {
                    if (upperRank != null) {
                        upperRank++;
                        nextSquare = upperRank <= 8 ? Board.GetSquare($"{prevFile}{upperRank}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)) {
                            res.Add(nextSquare);
                            if (nextSquare.Piece != null)
                                upperRank = null;
                        } else
                            upperRank = null;
                    }

                    if (lowerRank != null) {
                        lowerRank--;
                        nextSquare = lowerRank >= 1 ? Board.GetSquare($"{prevFile}{lowerRank}") : null;
                        if (nextSquare != null && (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color)) {
                            res.Add(nextSquare);
                            if (nextSquare.Piece != null)
                                lowerRank = null;
                        } else
                            lowerRank = null;
                    }
                    prevFile = Board.GetPreviousFile(prevFile.Value);
                }
            }
            return res;
        } // GetAvailableSquaresBishop

        private List<Board.Square> GetAvailableSquaresRook(Board.Square startSquare)
        {
            var res = new List<Board.Square>();
            if (startSquare.Piece != null) {
                var piece = startSquare.Piece;
                Board.Square nextSquare;
                var nextFile = Board.GetNextFile(startSquare.File);
                var prevFile = Board.GetPreviousFile(startSquare.File);

                while (nextFile != null) {
                    nextSquare = Board.GetSquare($"{nextFile}{startSquare.Rank}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color) {
                        res.Add(nextSquare);
                        if (nextSquare.Piece != null)
                            break;
                    } else
                        break;
                    nextFile = Board.GetNextFile(nextFile.Value);
                }

                while (prevFile != null) {
                    nextSquare = Board.GetSquare($"{prevFile}{startSquare.Rank}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color) {
                        res.Add(nextSquare);
                        if (nextSquare.Piece != null)
                            break;
                    } else
                        break;
                    prevFile = Board.GetPreviousFile(prevFile.Value);
                }

                for (int i = startSquare.Rank + 1; i <= 8; i++) {
                    nextSquare = Board.GetSquare($"{startSquare.File}{i}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color) {
                        res.Add(nextSquare);
                        if (nextSquare.Piece != null)
                            break;
                    } else
                        break;
                }

                for (int i = startSquare.Rank - 1; i >= 1; i--) {
                    nextSquare = Board.GetSquare($"{startSquare.File}{i}");
                    if (nextSquare.Piece == null || nextSquare.Piece.Color != piece.Color) {
                        res.Add(nextSquare);
                        if (nextSquare.Piece != null)
                            break;
                    } else
                        break;
                }
            }
            return res;
        } // GetAvailableSquaresRook

        /// <summary>
        /// Castles the king of the player to move
        /// </summary>
        /// <param name="move">The move (0-0 or 0-0-0)</param>
        /// <param name="kingSide">True for king side castling</param>
        private MoveResult DoMoveCastling(string move, bool kingSide)
        {
            var res = new MoveResult();

            if (!(kingSide ? KingCastling : QueenCastling).Contains(ToMove))
                throw new InvalidMoveException(move, "castling unavailable", GetFenString());

            string castlingMove;
            if (kingSide)
                castlingMove = ToMove == Colors.White ? WhiteKingCastlingMove : BlackKingCastlingMove;
            else
                castlingMove = ToMove == Colors.White ? WhiteQueenCastlingMove : BlackQueenCastlingMove;

            var kingSquare = Board.GetSquare(castlingMove.Substring(0, 2));
            var rookSquare = kingSide ? GetKingRook(ToMove) : GetQueenRook(ToMove);
            if (kingSquare.Piece?.Type != Piece.Pieces.King || rookSquare?.Piece?.Type != Piece.Pieces.Rook)
                throw new InvalidMoveException(move, "cannot castle", GetFenString());

            var rank = ToMove == Colors.White ? 1 : 8;
            var kingToSquare = Board.GetSquare($"{(kingSide ? 'g' : 'c')}{rank}");
            var rookToSquare = Board.GetSquare($"{(kingSide ? 'f' : 'd')}{rank}");
            if (!CanCastle(ToMove, kingSquare.File, kingToSquare.File))
                throw new InvalidMoveException(move, "cannot castle", GetFenString());

            // Lift both pieces before placing them:
            // in Chess960 the king or the rook can already be on the other piece target square
            var king = kingSquare.Piece;
            var rook = rookSquare.Piece;
            kingSquare.Piece = null;
            rookSquare.Piece = null;
            kingToSquare.Piece = king;
            rookToSquare.Piece = rook;
            king.Moved = true;
            rook.Moved = true;

            EnPassant = string.Empty;
            KingCastling.Remove(ToMove);
            QueenCastling.Remove(ToMove);

            res.Move = castlingMove;
            res.Moves.Add(new Move(king, kingSquare, kingToSquare) { CoordinateNotation = $"{kingSquare.Notation.ToLower()}{kingToSquare.Notation.ToLower()}" });
            res.Moves.Add(new Move(rook, rookSquare, rookToSquare) { CoordinateNotation = $"{rookSquare.Notation.ToLower()}{rookToSquare.Notation.ToLower()}" });

            return res;
        } // DoMoveCastling

        private async Task<MoveResult> DoMoveNormal(string move, bool skipAvailableSquaresCheck)
        {
            var res = new MoveResult();
            // A move is always 4 bytes or 5 bytes (promotion)
            if (move.Length != 4 && move.Length != 5)
                throw new InvalidMoveException(move, "invalid notation", GetFenString());

            Piece captured = null;
            var fromSquare = Board.GetSquare(move.Substring(0, 2));
            if (fromSquare.Piece == null || fromSquare.Piece.Color != ToMove)
                throw new InvalidMoveException(move, "invalid source square", GetFenString());
            var toSquare = Board.GetSquare(move.Substring(2, 2));
            if (toSquare.Piece != null && toSquare.Piece.Color == fromSquare.Piece.Color)
                throw new InvalidMoveException(move, "invalid destination square", GetFenString());

            // Check if the move is valid
            var validSquares = skipAvailableSquaresCheck ? null : GetAvailableSquares(fromSquare);
            if (validSquares != null && !validSquares.Contains(toSquare))
                throw new InvalidMoveException(move, "invalid move for piece", GetFenString());

            // Check promotion in move
            if (move.Length == 5) {
                string piece = move.Substring(4, 1);
                if (piece != "n" && piece != "b" && piece != "r" && piece != "q")
                    throw new InvalidMoveException(move, "invalid promotion", GetFenString());

                if (fromSquare.Piece.Type != Piece.Pieces.Pawn)
                    throw new InvalidMoveException(move, "only pawns can be promoted", GetFenString());

                if (fromSquare.Piece.Color == Colors.White && toSquare.Rank != 8)
                    throw new InvalidMoveException(move, "invalid promotion", GetFenString());
                if (fromSquare.Piece.Color == Colors.Black && toSquare.Rank != 1)
                    throw new InvalidMoveException(move, "invalid promotion", GetFenString());

                res.Promoted = true;
                fromSquare.Piece.Type = Piece.GetTypeFromAcronym(piece[0]);

                move = move.Remove(move.Length - 1, 1);
                move = $"{move}{fromSquare.Piece.Acronym}";
            }

            // En passant capture
            if (toSquare.Notation == EnPassant && fromSquare.Piece.Type == Piece.Pieces.Pawn) {
                Board.Square enPassantPawnSquare;
                if (ToMove == Colors.White)
                    enPassantPawnSquare = Board.GetSquare($"{toSquare.File}{toSquare.Rank - 1}");
                else
                    enPassantPawnSquare = Board.GetSquare($"{toSquare.File}{toSquare.Rank + 1}");
                captured = enPassantPawnSquare.Piece;
                enPassantPawnSquare.Piece = null;
            } else if (toSquare.Piece != null) {
                // Capture the piece
                captured = toSquare.Piece;
            }

            // Before moving the piece check for disambiguations for algebraic notation
            List<Board.Square> samePieces = this.Board.Squares
            .Where(f => f.Piece != null && f.Piece.Color == fromSquare.Piece.Color && f.Piece.Type == fromSquare.Piece.Type && f.Piece.Id != fromSquare.Piece.Id)
            .ToList();

            foreach (var f in samePieces) {
                if (GetAvailableSquaresPrimitive(f, false).Contains(toSquare))
                    res.Ambiguous.Add(f);
            }

            // Moving or capturing a castling rook removes that castling: find them before the move
            var opponent = ToMove == Colors.White ? Colors.Black : Colors.White;
            RemoveCastlingForRook(fromSquare, ToMove);
            RemoveCastlingForRook(toSquare, opponent);

            // From now on we must do the check with the move done
            toSquare.Piece = fromSquare.Piece;
            fromSquare.Piece = null;
            var tempMove = new Move(toSquare.Piece, fromSquare, toSquare) { CapturedPiece = captured };

            // If we moved the king we cannot castle anymore
            if (toSquare.Piece.Type == Piece.Pieces.King) {
                KingCastling.Remove(ToMove);
                QueenCastling.Remove(ToMove);
            }
            toSquare.Piece.Moved = true;

            // Record en passant position
            if (toSquare.Piece.Type == Piece.Pieces.Pawn && Math.Abs(fromSquare.Rank - toSquare.Rank) == 2) {
                if (fromSquare.Rank > toSquare.Rank)
                    EnPassant = $"{fromSquare.File}{toSquare.Rank + 1}";
                else
                    EnPassant = $"{fromSquare.File}{toSquare.Rank - 1}";
            } else {
                EnPassant = string.Empty;
            }

            // Check promotion
            if (!res.Promoted) {
                if (tempMove.Piece.Type == Piece.Pieces.Pawn) {
                    if ((tempMove.Piece.Color == Colors.White && tempMove.To.Rank == 8) ||
                        (tempMove.Piece.Color == Colors.Black && tempMove.To.Rank == 1)) {
                        if (PlayerPromotion == null || GetPlayer(tempMove.Piece.Color) is EnginePlayer)
                            tempMove.Piece.Type = Piece.Pieces.Queen;
                        else
                            tempMove.Piece.Type = await PlayerPromotion.Invoke(this, new PromotionArgs(tempMove, ToMovePlayer));

                        Promoted?.Invoke(this, new PromotionArgs(tempMove, ToMovePlayer));
                        res.Promoted = true;
                        move = $"{move}{tempMove.Piece.Acronym}";
                    }
                }
            }

            tempMove.CoordinateNotation = move;

            res.Move = move;
            res.Moves.Add(tempMove);
            res.CapturedPiece = captured;

            return res;
        } // DoMoveNormal

        private void SetAlgebraicNotation(MoveNotation moveNotation, string moveStr, List<Move> moves, bool promoted, List<Board.Square> ambiguous)
        {
            if (moves.Count > 1) {
                // Castling
                if (moveStr == WhiteKingCastlingMove || moveStr == BlackKingCastlingMove) {
                    moveNotation.ShortAlgebraic = "0-0";
                    moveNotation.LongAlgebraic = "0-0";
                } else {
                    moveNotation.ShortAlgebraic = "0-0-0";
                    moveNotation.LongAlgebraic = "0-0-0";
                }
            } else {
                var move = moves[0];
                string aMove;
                string laMove;

                if (move.Piece.Type == Piece.Pieces.Pawn || promoted) {
                    if (move.CapturedPiece != null) {
                        aMove = $"{char.ToLower(move.From.File)}x{move.To.Notation.ToLower()}";
                        laMove = $"{move.From.Notation.ToLower()}x{move.To.Notation.ToLower()}";
                    } else {
                        aMove = move.To.Notation.ToLower();
                        laMove = $"{move.From.Notation.ToLower()}{move.To.Notation.ToLower()}";
                    }

                    // Standard notation: e8=Q
                    if (promoted) {
                        aMove = $"{aMove}={move.Piece.Acronym}";
                        laMove = $"{laMove}={move.Piece.Acronym}";
                    }
                } else {
                    if (move.CapturedPiece != null) {
                        aMove = $"{move.Piece.Acronym}x{move.To.Notation.ToLower()}";
                        laMove = $"{move.Piece.Acronym}{move.From.Notation.ToLower()}x{move.To.Notation.ToLower()}";
                    } else {
                        aMove = $"{move.Piece.Acronym}{move.To.Notation.ToLower()}";
                        laMove = $"{move.Piece.Acronym}{move.From.Notation.ToLower()}{move.To.Notation.ToLower()}";
                    }

                    // Disambiguate moves
                    if (ambiguous?.Count > 0) {
                        bool aFile = true;
                        bool aRank = true;
                        foreach (var f in ambiguous) {
                            if (f.File == move.From.File)
                                aFile = false;
                            if (f.Rank == move.From.Rank)
                                aRank = false;
                        }

                        if (aFile && aRank)
                            aMove = aMove.Insert(1, move.From.Notation.ToLower());
                        else if (aFile)
                            aMove = aMove.Insert(1, char.ToLower(move.From.File).ToString());
                        else
                            aMove = aMove.Insert(1, move.From.Rank.ToString());
                    }
                }

                if (Result != null) {
                    if (Result == Results.Checkmate) {
                        aMove = $"{aMove}# {(Winner == Colors.White ? "1-0" : "0-1")}";
                        laMove = $"{laMove}# {(Winner == Colors.White ? "1-0" : "0-1")}";
                    } else if (Result == Results.Draw) {
                        aMove = $"{aMove} 1/2-1/2";
                        laMove = $"{laMove} 1/2-1/2";
                    }
                } else {
                    var kingSquare = Board.GetKingSquare(ToMove);
                    if (IsAttacked(kingSquare, kingSquare.Piece.Color)) {
                        aMove = $"{aMove}+";
                        laMove = $"{laMove}+";
                    }
                }
                moveNotation.ShortAlgebraic = aMove;
                moveNotation.LongAlgebraic = laMove;
            }
        } // SetAlgebraicNotation

        private List<Piece> GetCapturedPieces(List<Piece> pieces)
        {
            var res = new List<Piece>();
            if (pieces.Count == 0)
                return res;

            var color = pieces[0].Color;
            var tpc = pieces.Count(p => p.Type == Piece.Pieces.Pawn);
            for (int i = 0; i < 8 - tpc; i++)
                res.Add(new Piece(color, Piece.Pieces.Pawn));
            tpc = pieces.Count(p => p.Type == Piece.Pieces.Knight);
            for (int i = 0; i < 2 - tpc; i++)
                res.Add(new Piece(color, Piece.Pieces.Knight));
            tpc = pieces.Count(p => p.Type == Piece.Pieces.Bishop);
            for (int i = 0; i < 2 - tpc; i++)
                res.Add(new Piece(color, Piece.Pieces.Bishop));
            tpc = pieces.Count(p => p.Type == Piece.Pieces.Rook);
            for (int i = 0; i < 2 - tpc; i++)
                res.Add(new Piece(color, Piece.Pieces.Rook));
            tpc = pieces.Count(p => p.Type == Piece.Pieces.Queen);
            if (tpc == 0)
                res.Add(new Piece(color, Piece.Pieces.Queen));
            return res;
        } // GetCapturedPieces

        private static byte[] Zip(string str)
        {
            var bytes = Encoding.UTF8.GetBytes(str);
            using (var msi = new MemoryStream(bytes))
            using (var mso = new MemoryStream()) {
                using (var gs = new GZipStream(mso, CompressionMode.Compress)) {
                    msi.CopyTo(gs);
                }
                return mso.ToArray();
            }
        } // Zip

        private static string UnZip(byte[] bytes)
        {
            using (var msi = new MemoryStream(bytes))
            using (var mso = new MemoryStream()) {
                using (var gs = new GZipStream(msi, CompressionMode.Decompress)) {
                    gs.CopyTo(mso);
                }
                return Encoding.UTF8.GetString(mso.ToArray());
            }
        } // UnZip
        #endregion
    } // Game
}
