using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ChessLib.Engines
{
    /// <summary>
    /// CECP chess engine
    /// https://www.gnu.org/software/xboard/engine-intf.html
    /// http://hgm.nubati.net/CECP.html
    /// </summary>
    public class Cecp : ProcessEngine
    {
        public const string PonderOptionName = "Ponder";

        /// <summary>
        /// Time to wait for features when the engine does not send done=0 (from the protocol specification)
        /// </summary>
        private static readonly TimeSpan FeaturesTimeout = TimeSpan.FromSeconds(2);
        /// <summary>
        /// Time to wait for features after done=0
        /// </summary>
        private static readonly TimeSpan FeaturesExtendedTimeout = TimeSpan.FromSeconds(60);
        private static readonly Regex FeatureRegex = new Regex("([^ =]+)=(\"[^\"]*\"|[^ ]+)");
        private static readonly Regex GameResultRegex = new Regex("^(1-0|0-1|1/2-1/2)( |$)");

        private readonly Random m_Rnd = new Random();

        public Cecp(string name, string command)
            : base(name, command)
        {
            Features = new List<Option>();
        }

        public int ProtocolVersion { get; set; }
        public List<Option> Features { get; set; }

        protected override string ProtocolName => "CECP";

        public Option GetFeature(string name)
        {
            return Features?.FirstOrDefault(f => f.Name == name);
        } // GetFeature

        public override int GetDefaultAnalyzeDepth()
        {
            return 10;
        } // GetDefaultAnalyzeDepth

        public override async Task<bool> EnterAnalyzeMode()
        {
            await WriteCommand("analyze");
            return await WaitPong();
        } // EnterAnalyzeMode

        public override async Task<bool> ExitAnalyzeMode()
        {
            await WriteCommand("exit");
            return await WaitPong();
        } // ExitAnalyzeMode

        public override async Task<AnalyzeResult> Analyze(string fen, int? depth, TimeSpan? maxTimeSpan, CancellationToken token)
        {
            var color = GetSideToMove(fen);
            if (!color.HasValue || !SupportSetBoard())
                return null;

            var res = new AnalyzeResult(color.Value, new Info.ScoreValue());

            // The engine is already analyzing: the new position restarts the analysis.
            // Discard the output of the previous position.
            ClearOutput();
            await WriteCommand($"setboard {fen}");
            await WaitPong();

            await WaitSearchResult(
                line =>
                {
                    var info = ParseThinkingInfo(line);
                    if (info == null)
                        return false;

                    res.Score = info.Score;
                    return depth.HasValue && info.Depth >= depth || Math.Abs(info.Score.CentiPawns) > 9000;
                },
                null, null, null, false, maxTimeSpan, token, null);

            return res;
        } // Analyze

        public override async Task<bool> ApplyOptions(bool onlyModified)
        {
            foreach (var opt in Options) {
                if (opt.Name == PonderOptionName)
                    await WriteCommand(opt.Value == "true" ? "hard" : "easy");
                else if (!opt.Internal)
                    await SetOption(opt.Name, opt.Value);
            }
            return await WaitPong();
        } // ApplyOptions

        public override async Task<BestMove> GetBestMove(int whiteTimeLeft, int whiteIncrement, int blackTimeLeft,
            int blackIncrement, int? depth, TimeSpan? maxTimeSpan,
            CancellationToken token,
            List<string> searchMoves = null, Action<string> outputCallback = null)
        {
            // Without a clock the engine uses its own time settings
            var timeLeft = PlayAs == Game.Colors.White ? whiteTimeLeft : blackTimeLeft;
            var otherTimeLeft = PlayAs == Game.Colors.White ? blackTimeLeft : whiteTimeLeft;
            if (timeLeft > 0)
                await WriteCommand($"time {timeLeft / 10}");
            if (otherTimeLeft > 0)
                await WriteCommand($"otim {otherTimeLeft / 10}");

            // Discard the output of previous searches
            ClearOutput();
            await WriteCommand("go");

            // On timeout "?" asks to move now, on cancel "force" stops the search without moving
            var line = await WaitSearchResult(l => l.StartsWith("move "), IsSearchFailure,
                "?", "force", false, maxTimeSpan, token, outputCallback);
            if (line == null)
                return null;
            return new BestMove(line.Substring(5).Trim(), string.Empty);
        } // GetBestMove

        public override Option GetChess960Option()
        {
            return null;
        }

        public override Info ParseThinkingInfo(string output)
        {
            // ply score time nodes pv
            var parts = output.Replace("\t", " ").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4)
                return null;

            var depth = ParseInt(parts[0]);
            if (!depth.HasValue)
                return null;

            return new Info()
            {
                Depth = depth,
                Score = new Info.ScoreValue() { CentiPawns = ParseInt(parts[1]) ?? 0 },
                Time = ParseInt(parts[2]),
                Nodes = ParseLong(parts[3]),
                Pv = parts.Skip(4).ToList()
            };
        } // ParseThinkingInfo

        public override async Task<bool> NewGame(int maxMinutes, int incrementSeconds)
        {
            await WriteCommand("new");
            if (maxMinutes > 0)
                await WriteCommand($"level 0 {maxMinutes} {incrementSeconds}");
            return await WriteCommand("post");
        }

        public override Task<BestMove> Ponder(int whiteTimeLeft, int whiteIncrement, int blackTimeLeft, int blackIncrement, int? depth,
            CancellationToken token, Action<string> outputCallback = null)
        {
            // CECP engines ponder by themselves in "hard" mode
            throw new NotSupportedException();
        }

        public override Task<bool> Ponderhit()
        {
            throw new NotSupportedException();
        }

        public override async Task<bool> SetOption(string name, string value)
        {
            return await WriteCommand($"{name.ToLower()} {value}");
        }

        public override Task<bool> SetPosition(string fen, List<string> moves)
        {
            return Task.FromResult(true);
        } // SetPosition

        public async Task<bool> SetBoard(string fen)
        {
            if (!SupportSetBoard())
                return false;

            await WriteCommand("force");
            return await WriteCommand($"setboard {fen}");
        } // SetBoard

        public override async Task<bool> ForceMove(string move)
        {
            await WriteCommand("force");
            return await WriteCommand(move);
        } // ForceMove

        public override async Task<bool> Start()
        {
            await StartProcess();

            await WriteCommand("xboard");
            await WriteCommand("protover 2");
            Features.Clear();
            await ReadFeatures();
            ProtocolVersion = Features.Count > 0 ? 2 : 1;
            ParseOptions();

            return true;
        }

        public override async Task<bool> StopCommand()
        {
            return await WriteCommand("force");
        } // StopCommand

        public override bool SupportAnalyze()
        {
            return ProtocolVersion != 2 || GetFeature("analyze")?.Value == "1";
        }

        public override bool SupportChess960()
        {
            return false;
        }

        public override bool SupportPondering()
        {
            return true;
        }

        public override bool IsPonderingEnabled()
        {
            return GetOption(PonderOptionName)?.Value == "true";
        } // IsPonderingEnabled

        public override void SetPondering(bool enabled)
        {
            var opt = GetOption(PonderOptionName);
            if (opt != null)
                opt.Value = enabled ? "true" : "false";
        } // SetPondering

        public override bool IsOwnBookEnabled()
        {
            return false;
        }

        public override void SetOwnBook(bool enabled)
        {
        } // SetOwnBook

        public override int? GetElo()
        {
            return null;
        } // GetElo

        public override bool CanSetElo()
        {
            return false;
        } // CanSetElo

        public override bool SetElo(int elo)
        {
            return false;
        }

        public override int GetMinElo()
        {
            return 0;
        }

        public override int GetMaxElo()
        {
            return 0;
        }

        public async Task<bool> Undo()
        {
            await WriteCommand("undo");
            return await WaitPong();
        }

        public async Task<bool> Remove()
        {
            await WriteCommand("remove");
            return await WaitPong();
        }

        #region protected operations
        protected override bool FilterOutput(string line)
        {
            // Messages for the user or the GUI chat, not protocol output
            return !line.StartsWith("tell") && !line.StartsWith("ask") && !line.StartsWith("#");
        } // FilterOutput

        protected virtual void ParseOptions()
        {
            if (Options.Count == 0) {
                Options.Add(new Option() { Name = PonderOptionName, Type = "check", Default = "true", Value = "true" });

                if (GetFeature("memory")?.Value == "1")
                    Options.Add(new Option() { Name = "Memory", Type = "spin", Min = "0", Max = "1024", Default = "1", Value = "1" });

                if (GetFeature("smp")?.Value == "1")
                    Options.Add(new Option() { Name = "Cores", Type = "spin", Min = "1", Max = "16", Default = "1", Value = "1" });
            }
        } // ParseOptions

        /// <summary>
        /// Waits until the engine has processed all the previous commands
        /// </summary>
        protected virtual async Task<bool> WaitPong()
        {
            // Without ping support there is no way to synchronize
            if (GetFeature("ping")?.Value != "1")
                return true;

            var number = m_Rnd.Next(0, 99999);
            await WriteCommand($"ping {number}");
            return await WaitForLine(l => l.Trim() == $"pong {number}", ReplyTimeout) != null;
        } // WaitPong
        #endregion

        #region private operations
        private bool SupportSetBoard()
        {
            return ProtocolVersion != 2 || GetFeature("setboard")?.Value == "1";
        } // SupportSetBoard

        private static bool IsSearchFailure(string line)
        {
            return line.StartsWith("resign") || line.StartsWith("Illegal move") || GameResultRegex.IsMatch(line);
        } // IsSearchFailure

        /// <summary>
        /// Reads the features sent after "protover 2"
        /// </summary>
        private async Task ReadFeatures()
        {
            var timeout = FeaturesTimeout;
            var started = DateTime.UtcNow;
            while (true) {
                var remaining = timeout - (DateTime.UtcNow - started);
                if (remaining <= TimeSpan.Zero)
                    return;

                var line = await ReadLine(remaining, CancellationToken.None);
                if (line == null || !line.StartsWith("feature "))
                    continue;

                for (var m = FeatureRegex.Match(line); m.Success; m = m.NextMatch()) {
                    var name = m.Groups[1].Value;
                    var value = m.Groups[2].Value.Trim('"');

                    if (name == "myname") {
                        if (string.IsNullOrEmpty(Name))
                            Name = value;
                    } else if (name == "done") {
                        if (value == "1")
                            return;
                        // done=0: the engine needs more time to send its features
                        timeout = FeaturesExtendedTimeout;
                    } else {
                        Features.Add(new Option() { Name = name, Value = value });
                    }
                }
            }
        } // ReadFeatures
        #endregion
    }
}
