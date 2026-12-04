using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ChessLib.Engines
{
    /// <summary>
    /// Thrown when the engine process exits while waiting for its output
    /// </summary>
    public class EngineExitedException : Exception
    {
        public EngineExitedException(EngineBase engine)
            : base($"Engine {(string.IsNullOrEmpty(engine.Name) ? Path.GetFileName(engine.Command) : engine.Name)} exited unexpectedly")
        {
        }
    } // EngineExitedException

    /// <summary>
    /// Base class for engines running as an external process and talking through stdin/stdout.
    /// Output is queued line by line, so protocol code can wait for a specific line without polling.
    /// </summary>
    public abstract class ProcessEngine : EngineBase
    {
        /// <summary>
        /// Output queue of a single process run.
        /// Each run gets its own queue, so late events of a stopped process cannot affect the next one.
        /// </summary>
        private class OutputQueue
        {
            private readonly ConcurrentQueue<string> m_Lines = new ConcurrentQueue<string>();
            private readonly SemaphoreSlim m_Available = new SemaphoreSlim(0);

            public void Add(string line)
            {
                m_Lines.Enqueue(line);
                m_Available.Release();
            } // Add

            /// <summary>
            /// Marks the end of the output (process exited)
            /// </summary>
            public void Close()
            {
                m_Available.Release();
            } // Close

            /// <summary>
            /// Waits for the next line
            /// </summary>
            /// <returns>The line or null on timeout</returns>
            /// <exception cref="EndOfStreamException">The output was closed</exception>
            public async Task<string> Next(TimeSpan? timeout, CancellationToken token)
            {
                if (!await m_Available.WaitAsync(timeout ?? Timeout.InfiniteTimeSpan, token))
                    return null;

                if (m_Lines.TryDequeue(out var line))
                    return line;

                // Woken up by Close: keep the signal for other readers
                m_Available.Release();
                throw new EndOfStreamException();
            } // Next

            public void Clear()
            {
                while (m_Available.CurrentCount > 0 && m_Lines.TryDequeue(out _))
                    m_Available.Wait(0);
            } // Clear
        } // OutputQueue

        /// <summary>
        /// Default timeout for the engine replies to synchronization commands
        /// </summary>
        protected static readonly TimeSpan ReplyTimeout = TimeSpan.FromSeconds(30);

        private readonly SemaphoreSlim m_InputLock = new SemaphoreSlim(1, 1);
        private Process m_Process;
        private OutputQueue m_Output;

        protected ProcessEngine(string name, string command)
            : base(name, command)
        {
        }

        /// <summary>
        /// Prefix used for debug output
        /// </summary>
        protected abstract string ProtocolName { get; }

        /// <summary>
        /// Called for every line of output before it is queued.
        /// Return false to discard the line.
        /// </summary>
        protected virtual bool FilterOutput(string line)
        {
            return true;
        } // FilterOutput

        public override async Task<bool> Stop()
        {
            var process = m_Process;
            if (process == null)
                return true;

            await WriteCommand("quit");
            m_Process = null;

            try {
                if (!await Task.Run(() => process.WaitForExit(1000)))
                    process.Kill();
            } catch (InvalidOperationException) {
                // Already exited
            } catch (System.ComponentModel.Win32Exception) {
                // Already exiting
            }
            process.Dispose();
            return true;
        } // Stop

        #region protected operations
        /// <summary>
        /// Starts the engine process
        /// </summary>
        protected async Task StartProcess()
        {
            await Stop();

            var si = new ProcessStartInfo
            {
                FileName = GetExePath(Command),
                Arguments = Arguments,
                WindowStyle = ProcessWindowStyle.Hidden,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            si.WorkingDirectory = string.IsNullOrEmpty(WorkingDir) ? Path.GetDirectoryName(si.FileName) : WorkingDir;

            // Handlers capture the queue of this run, not the field
            var output = new OutputQueue();
            var process = new Process { StartInfo = si };
            process.OutputDataReceived += (s, e) =>
            {
                if (e.Data == null) {
                    output.Close();
                    return;
                }

                Debug.WriteLine($"{ProtocolName} engine output: {e.Data}");
                if (FilterOutput(e.Data))
                    output.Add(e.Data);
            };
            process.ErrorDataReceived += (s, e) =>
            {
                if (e.Data != null)
                    Debug.WriteLine($"{ProtocolName} engine error: {e.Data}");
            };

            try {
                process.Start();
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();
            } catch {
                process.Dispose();
                throw;
            }

            m_Output = output;
            m_Process = process;
        } // StartProcess

        /// <summary>
        /// Writes a command to the engine
        /// </summary>
        /// <returns>False if the engine is not running</returns>
        protected async Task<bool> WriteCommand(string command)
        {
            await m_InputLock.WaitAsync();
            try {
                var process = m_Process;
                if (process == null || process.HasExited)
                    return false;

                Debug.WriteLine($"{ProtocolName} command: {command}");
                await process.StandardInput.WriteAsync($"{command}\n");
                await process.StandardInput.FlushAsync();
                return true;
            } catch (IOException) {
                // Engine closed its input
                return false;
            } catch (InvalidOperationException) {
                // Process disposed by a concurrent Stop
                return false;
            } finally {
                m_InputLock.Release();
            }
        } // WriteCommand

        /// <summary>
        /// Reads the next line of output
        /// </summary>
        /// <returns>The line or null on timeout</returns>
        /// <exception cref="EngineExitedException">The engine is not running</exception>
        protected async Task<string> ReadLine(TimeSpan? timeout, CancellationToken token)
        {
            // Cancellation wins over a stopped engine
            token.ThrowIfCancellationRequested();
            var output = m_Output;
            if (output == null || m_Process == null)
                throw new EngineExitedException(this);

            try {
                return await output.Next(timeout, token);
            } catch (EndOfStreamException) {
                throw new EngineExitedException(this);
            }
        } // ReadLine

        /// <summary>
        /// Reads output lines until one matches the predicate
        /// </summary>
        /// <param name="predicate">The predicate</param>
        /// <param name="timeout">Maximum time to wait</param>
        /// <param name="onLine">Called for every line read, including the matching one</param>
        /// <returns>The matching line or null on timeout</returns>
        protected async Task<string> WaitForLine(Func<string, bool> predicate, TimeSpan? timeout, Action<string> onLine = null)
        {
            var started = DateTime.UtcNow;
            while (true) {
                TimeSpan? remaining = null;
                if (timeout.HasValue) {
                    remaining = timeout.Value - (DateTime.UtcNow - started);
                    if (remaining <= TimeSpan.Zero)
                        return null;
                }

                var line = await ReadLine(remaining, CancellationToken.None);
                if (line == null)
                    return null;

                onLine?.Invoke(line);
                if (predicate(line))
                    return line;
            }
        } // WaitForLine

        /// <summary>
        /// Reads the output of a search until the result line
        /// </summary>
        /// <param name="isResult">Returns true for the line containing the search result</param>
        /// <param name="isFailure">Returns true for a line that ends the search without result (can be null)</param>
        /// <param name="timeoutCommand">Command asking the engine to move now when <paramref name="maxTimeSpan"/> elapses.
        /// If null the search ends without result.</param>
        /// <param name="cancelCommand">Command sent when <paramref name="token"/> is cancelled (can be null)</param>
        /// <param name="waitResultOnCancel">Wait for the result line after <paramref name="cancelCommand"/> to keep the output in sync</param>
        /// <param name="maxTimeSpan">Maximum search time</param>
        /// <param name="token">The cancellation token</param>
        /// <param name="onLine">Called for every line read</param>
        /// <returns>The result line or null if the search was cancelled or failed</returns>
        protected async Task<string> WaitSearchResult(Func<string, bool> isResult, Func<string, bool> isFailure,
            string timeoutCommand, string cancelCommand, bool waitResultOnCancel,
            TimeSpan? maxTimeSpan, CancellationToken token, Action<string> onLine)
        {
            var deadline = maxTimeSpan.HasValue ? DateTime.UtcNow + maxTimeSpan.Value : (DateTime?)null;
            while (true) {
                TimeSpan? remaining = null;
                if (deadline.HasValue) {
                    remaining = deadline.Value - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero) {
                        if (timeoutCommand == null)
                            return null;

                        // Ask the engine to move now and wait for the result without limits
                        await WriteCommand(timeoutCommand);
                        deadline = null;
                        remaining = null;
                    }
                }

                string line;
                try {
                    line = await ReadLine(remaining, token);
                } catch (OperationCanceledException) {
                    if (cancelCommand != null)
                        await WriteCommand(cancelCommand);
                    if (waitResultOnCancel) {
                        try {
                            await WaitForLine(isResult, ReplyTimeout, onLine);
                        } catch (EngineExitedException) {
                            // Cancelled because the engine is being stopped
                        }
                    }
                    return null;
                }

                if (line == null)
                    continue;

                onLine?.Invoke(line);
                if (isResult(line))
                    return line;
                if (isFailure != null && isFailure(line)) {
                    RaiseError(line);
                    return null;
                }
            }
        } // WaitSearchResult

        /// <summary>
        /// Discards the queued output (e.g. stale output of a previous search)
        /// </summary>
        protected void ClearOutput()
        {
            m_Output?.Clear();
        } // ClearOutput
        #endregion
    }
}
