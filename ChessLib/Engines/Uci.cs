using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ChessLib.Engines
{
    /// <summary>
    /// UCI chess engine
    /// http://wbec-ridderkerk.nl/html/UCIProtocol.html
    /// </summary>
    public class Uci : ProcessEngine
    {
        public const string Chess960OptionName = "UCI_Chess960";
        public const string AnalyzeModeOptionName = "UCI_AnalyseMode";
        public const string PonderOptionName = "Ponder";
        public const string OwnBookOptionName = "OwnBook";
        public const string EloOptionName = "UCI_Elo";
        public const string LimitStrengthOptionName = "UCI_LimitStrength";
        public static readonly string[] PersonalityOptionNames = new string[] { "Personality" };

        private const string ErrorPrefix = "info string ERROR: ";
        private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(10);
        private static readonly Regex OptionRegex = new Regex("^option name (.*?) type (\\S+)(?: (.*))?$");

        public Uci(string name, string command)
            : base(name, command)
        {
        }

        public string RegisterName { get; set; }
        public string RegisterCode { get; set; }

        protected override string ProtocolName => "UCI";

        public override async Task<bool> Start()
        {
            await StartProcess();

            // Empty command (gnuchess)
            await WriteCommand(string.Empty);

            var output = new List<string>();
            await WriteCommand("uci");
            if (await WaitForLine(l => l.Trim() == "uciok", StartTimeout, output.Add) == null) {
                await Stop();
                throw new Exception("Failed to start engine");
            }
            ParseInfo(output);

            // Registration messages are sent after uciok
            bool registrationError = false;
            await IsReadyCommand(l => registrationError |= l.StartsWith("registration error"));
            if (!string.IsNullOrEmpty(RegisterName) && !string.IsNullOrEmpty(RegisterCode))
                await Register();
            else if (registrationError)
                await WriteCommand("register later");

            return true;
        } // Start

        public async Task<bool> Register()
        {
            return await WriteCommand($"register name {RegisterName} code {RegisterCode}");
        } // Register

        public override bool SupportChess960()
        {
            return GetOption(Chess960OptionName) != null;
        } // SupportChess960

        public override Option GetChess960Option()
        {
            return GetOption(Chess960OptionName);
        } // GetChess960Option

        public override bool SupportAnalyze()
        {
            return GetOption(AnalyzeModeOptionName) != null;
        } // SupportAnalyze

        public override bool SupportPondering()
        {
            return GetOption(PonderOptionName) != null;
        } // SupportPondering

        public override bool IsPonderingEnabled()
        {
            return GetOption(PonderOptionName)?.Value == "true";
        } // IsPonderingEnabled

        public override void SetPondering(bool enabled)
        {
            SetCheckOption(PonderOptionName, enabled);
        } // SetPondering

        public override bool IsOwnBookEnabled()
        {
            return GetOption(OwnBookOptionName)?.Value == "true";
        } // IsOwnBookEnabled

        public override void SetOwnBook(bool enabled)
        {
            SetCheckOption(OwnBookOptionName, enabled);
        } // SetOwnBook

        public override int? GetElo()
        {
            if (GetOption(LimitStrengthOptionName)?.Value == "true")
                return ParseInt(GetOption(EloOptionName)?.Value);
            return null;
        } // GetElo

        public override bool CanSetElo()
        {
            return GetOption(LimitStrengthOptionName) != null && GetOption(EloOptionName) != null;
        } // CanSetElo

        public override bool SetElo(int elo)
        {
            var lsOpt = GetOption(LimitStrengthOptionName);
            var eloOpt = GetOption(EloOptionName);
            if (lsOpt == null || eloOpt == null)
                return false;

            int? min = ParseInt(eloOpt.Min);
            int? max = ParseInt(eloOpt.Max);
            if ((min.HasValue && elo < min.Value) || (max.HasValue && elo > max.Value))
                return false;

            eloOpt.Value = elo.ToString(CultureInfo.InvariantCulture);
            lsOpt.Value = "true";
            return true;
        } // SetElo

        public override int GetMinElo()
        {
            return ParseInt(GetOption(EloOptionName)?.Min) ?? 0;
        } // GetMinElo

        public override int GetMaxElo()
        {
            return ParseInt(GetOption(EloOptionName)?.Max) ?? 0;
        } // GetMaxElo

        public override async Task<bool> ApplyOptions(bool onlyModified)
        {
            // Set Threads option first
            // https://github.com/official-stockfish/Stockfish
            var thOpt = GetOption("Threads");
            var options = Options.Where(o => o != thOpt).ToList();
            if (thOpt != null)
                options.Insert(0, thOpt);

            foreach (var opt in options) {
                // Buttons are actions, not settings
                if (opt.Internal || opt.Type == "button")
                    continue;
                if (!onlyModified || opt.Value != opt.Default)
                    await SetOption(opt.Name, opt.Value);
            }
            return await IsReadyCommand();
        } // ApplyOptions

        public override async Task<bool> SetOption(string name, string value)
        {
            var opt = GetOption(name);
            if (opt == null)
                throw new Exception($"Invalid option {name}");

            if (!IsValidValue(opt, value))
                throw new Exception($"Invalid value for option {name}");

            opt.Value = value;
            return await WriteCommand($"setoption name {name} value {value}");
        } // SetOption

        public override async Task<bool> NewGame(int maxMinutes, int incrementSeconds)
        {
            return await WriteCommand("ucinewgame");
        } // NewGame

        public override Task<bool> ForceMove(string move)
        {
            return Task.FromResult(true);
        } // ForceMove

        public override async Task<bool> SetPosition(string fen, List<string> moves)
        {
            var position = string.IsNullOrEmpty(fen) ? "startpos" : $"fen {fen}";
            var cmd = $"position {position}";
            if (moves != null && moves.Count > 0)
                cmd = $"{cmd} moves {string.Join(" ", moves).ToLower()}";
            return await WriteCommand(cmd);
        } // SetPosition

        /// <summary>
        /// Start pondering the next move.
        /// You need to call <see cref="SetPosition(string, List{string})"/> with the pondered move returned by <see cref="GetBestMove"/>
        /// before calling this method.
        /// If the other player makes the pondered move you should call <see cref="Ponderhit"/>.
        /// If the other player makes a different move you should call <see cref="StopCommand"/>.
        /// </summary>
        /// <returns>The <see cref="EngineBase.BestMove"/> or null if cancelled</returns>
        public override Task<BestMove> Ponder(int whiteTimeLeft, int whiteIncrement,
            int blackTimeLeft, int blackIncrement, int? depth, CancellationToken token,
            Action<string> outputCallback = null)
        {
            return Search(true, whiteTimeLeft, whiteIncrement, blackTimeLeft, blackIncrement, depth, null, token, null, outputCallback);
        } // Ponder

        /// <summary>
        /// Get the engine best move
        /// </summary>
        /// <returns>The <see cref="EngineBase.BestMove"/> or null if cancelled</returns>
        public override Task<BestMove> GetBestMove(int whiteTimeLeft, int whiteIncrement,
            int blackTimeLeft, int blackIncrement,
            int? depth, TimeSpan? maxTimeSpan,
            CancellationToken token,
            List<string> searchMoves = null,
            Action<string> outputCallback = null)
        {
            return Search(false, whiteTimeLeft, whiteIncrement, blackTimeLeft, blackIncrement,
                depth, maxTimeSpan, token, searchMoves, outputCallback);
        } // GetBestMove

        public override int GetDefaultAnalyzeDepth()
        {
            return 10;
        } // GetDefaultAnalyzeDepth

        public override async Task<bool> EnterAnalyzeMode()
        {
            await SetOption(AnalyzeModeOptionName, "true");
            return await IsReadyCommand();
        } // EnterAnalyzeMode

        public override async Task<bool> ExitAnalyzeMode()
        {
            await SetOption(AnalyzeModeOptionName, "false");
            return await IsReadyCommand();
        } // ExitAnalyzeMode

        public override async Task<AnalyzeResult> Analyze(string fen, int? depth, TimeSpan? maxTimeSpan, CancellationToken token)
        {
            var color = GetSideToMove(fen);
            if (!color.HasValue)
                return null;

            var res = new AnalyzeResult(color.Value, new Info.ScoreValue());
            await SetPosition(fen, null);
            await Search(false, 0, 0, 0, 0, depth, maxTimeSpan, token, null,
                output =>
                {
                    var info = ParseThinkingInfo(output);
                    if (info != null)
                        res.Score = info.Score;
                });
            return res;
        } // Analyze

        public override async Task<bool> StopCommand()
        {
            return await WriteCommand("stop");
        } // StopCommand

        public override async Task<bool> Ponderhit()
        {
            return await WriteCommand("ponderhit");
        } // Ponderhit

        /// <summary>
        /// Get a <see cref="EngineBase.Info" /> from the engine output
        /// </summary>
        /// <param name="output">The engine output</param>
        /// <returns>A <see cref="EngineBase.Info" /> or null if the output does not contain any score</returns>
        public override Info ParseThinkingInfo(string output)
        {
            var parts = output.Replace("\t", " ").ToLower().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts[0] != "info")
                return null;

            var res = new Info();
            for (int i = 1; i < parts.Length; i++) {
                var next = i + 1 < parts.Length ? parts[i + 1] : null;
                switch (parts[i]) {
                    case "string":
                        // Free text until the end of the line
                        i = parts.Length;
                        break;
                    case "score":
                        var value = i + 2 < parts.Length ? ParseInt(parts[i + 2]) : null;
                        if (value.HasValue && next == "cp")
                            res.Score = new Info.ScoreValue() { CentiPawns = value.Value };
                        else if (value.HasValue && next == "mate")
                            res.Score = new Info.ScoreValue() { MateIn = value.Value };
                        i += 2;
                        break;
                    case "depth":
                        res.Depth = ParseInt(next);
                        i++;
                        break;
                    case "seldepth":
                        res.SelDepth = ParseInt(next);
                        i++;
                        break;
                    case "time":
                        res.Time = ParseInt(next);
                        i++;
                        break;
                    case "nodes":
                        res.Nodes = ParseLong(next);
                        i++;
                        break;
                    case "nps":
                        res.NodesPerSecond = ParseLong(next);
                        i++;
                        break;
                    case "multipv":
                        res.MultiPv = ParseInt(next);
                        i++;
                        break;
                    case "currmove":
                        res.CurrMove = next;
                        i++;
                        break;
                    case "pv":
                        res.Pv = parts.Skip(i + 1).ToList();
                        i = parts.Length;
                        break;
                }
            }

            return res.Score != null ? res : null;
        } // ParseThinkingInfo

        #region private operations
        /// <summary>
        /// Sends isready and waits for readyok
        /// </summary>
        /// <param name="onLine">Called for every line read while waiting</param>
        private async Task<bool> IsReadyCommand(Action<string> onLine = null)
        {
            if (!await WriteCommand("isready"))
                return false;
            return await WaitForLine(l => l.Trim() == "readyok", ReplyTimeout, onLine) != null;
        } // IsReadyCommand

        private async Task<BestMove> Search(bool ponder,
            int whiteTimeLeft, int whiteIncrement,
            int blackTimeLeft, int blackIncrement,
            int? depth, TimeSpan? maxTimeSpan,
            CancellationToken token,
            List<string> searchMoves,
            Action<string> outputCallback)
        {
            var cmd = "go";
            if (ponder)
                cmd = $"{cmd} ponder";
            if (whiteTimeLeft > 0)
                cmd = $"{cmd} wtime {whiteTimeLeft}";
            if (blackTimeLeft > 0)
                cmd = $"{cmd} btime {blackTimeLeft}";
            if (whiteIncrement > 0)
                cmd = $"{cmd} winc {whiteIncrement}";
            if (blackIncrement > 0)
                cmd = $"{cmd} binc {blackIncrement}";
            if (depth.HasValue)
                cmd = $"{cmd} depth {depth}";
            if (searchMoves != null && searchMoves.Count > 0)
                cmd = $"{cmd} searchmoves {string.Join(" ", searchMoves)}";

            // Discard the output of previous searches (e.g. a bestmove sent after a timeout)
            ClearOutput();
            await WriteCommand(cmd);

            var line = await WaitSearchResult(l => l.StartsWith("bestmove "), null,
                "stop", "stop", true, maxTimeSpan, token, outputCallback);
            if (line == null)
                return null;

            // bestmove <move> [ponder <move>]
            var parts = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var move = parts.Length > 1 ? parts[1] : string.Empty;
            var ponderMove = parts.Length > 3 && parts[2] == "ponder" ? parts[3] : string.Empty;
            return new BestMove(move, ponderMove);
        } // Search

        private void SetCheckOption(string name, bool value)
        {
            var opt = GetOption(name);
            if (opt != null)
                opt.Value = value ? "true" : "false";
        } // SetCheckOption

        private static bool IsValidValue(Option opt, string value)
        {
            switch (opt.Type) {
                case "check":
                    return value == "true" || value == "false";
                case "spin":
                    var iValue = ParseInt(value);
                    if (!iValue.HasValue)
                        return false;
                    var min = ParseInt(opt.Min);
                    var max = ParseInt(opt.Max);
                    return (!min.HasValue || iValue >= min) && (!max.HasValue || iValue <= max);
                case "combo":
                    return opt.ValidValues.Contains(value);
                default:
                    return true;
            }
        } // IsValidValue

        private void ParseInfo(List<string> lines)
        {
            foreach (var line in lines) {
                if (line.StartsWith("id name ")) {
                    if (string.IsNullOrEmpty(Name))
                        Name = line.Substring(8);
                } else if (line.StartsWith("id author ")) {
                    Author = line.Substring(10);
                } else {
                    var option = ParseOption(line);
                    if (option == null)
                        continue;

                    var exOpt = GetOption(option.Name);
                    if (exOpt == null)
                        Options.Add(option);
                    else
                        exOpt.Default = option.Default;
                }
            }
        } // ParseInfo

        private static Option ParseOption(string line)
        {
            var match = OptionRegex.Match(line);
            if (!match.Success)
                return null;

            var option = new Option()
            {
                Name = match.Groups[1].Value,
                Type = match.Groups[2].Value,
            };
            var details = match.Groups[3].Value;

            switch (option.Type) {
                case "check":
                case "string": {
                    var m = Regex.Match(details, "default (.*)");
                    if (m.Success)
                        option.Default = m.Groups[1].Value;
                    break;
                }
                case "spin": {
                    option.Default = Regex.Match(details, "default (\\S+)").Groups[1].Value;
                    option.Min = Regex.Match(details, "min (\\S+)").Groups[1].Value;
                    option.Max = Regex.Match(details, "max (\\S+)").Groups[1].Value;
                    break;
                }
                case "combo": {
                    var m = Regex.Match(details, "default (.*)");
                    if (m.Success) {
                        string[] parts = Regex.Split(m.Groups[1].Value, "(?:^| )var ");
                        option.Default = parts[0];
                        option.ValidValues.AddRange(parts.Skip(1).Where(p => !string.IsNullOrWhiteSpace(p)));
                    }
                    break;
                }
            }

            option.Value = option.Default;
            return option;
        } // ParseOption

        protected override bool FilterOutput(string line)
        {
            if (line.StartsWith(ErrorPrefix))
                RaiseError(line.Substring(ErrorPrefix.Length));
            return true;
        } // FilterOutput
        #endregion
    } // Uci
}
