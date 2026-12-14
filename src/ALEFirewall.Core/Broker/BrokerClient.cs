using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ALEFirewall.Core.Broker
{
    /// <summary>
    /// Window-side handle to the elevated worker.
    /// </summary>
    /// <remarks>
    /// The window owns the pipe (server side) so the un-elevated process creates the
    /// kernel object; the elevated worker connects upward. See <see cref="BrokerServer"/>
    /// for why the direction matters. All calls are asynchronous: blocking the UI
    /// thread on a pipe would freeze the window while the UAC prompt is up.
    /// </remarks>
    public sealed class BrokerClient : IDisposable
    {
        private static readonly Encoding PipeEncoding = new UTF8Encoding(false);

        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private NamedPipeServerStream? _pipe;
        private StreamReader? _reader;
        private StreamWriter? _writer;

        private BrokerClient(string pipeName) => PipeName = pipeName;

        public string PipeName { get; }

        public bool IsConnected => _pipe != null && _pipe.IsConnected;

        /// <summary>
        /// Creates the pipe, launches the elevated worker and completes the
        /// handshake. Returns null when elevation was declined or the worker never
        /// attached.
        /// </summary>
        public static async Task<BrokerClient?> StartAsync(
            int timeoutMs = 120_000,
            CancellationToken cancellationToken = default)
        {
            var pipeName = "ALEFirewall." + Guid.NewGuid().ToString("N");
            var token = Guid.NewGuid().ToString("N");

            var client = new BrokerClient(pipeName);
            return await client.TryStartAsync(token, timeoutMs, cancellationToken).ConfigureAwait(false)
                ? client
                : null;
        }

        private async Task<bool> TryStartAsync(string token, int timeoutMs, CancellationToken cancellationToken)
        {
            try
            {
                _pipe = CreateServerPipe(PipeName);

                using (var worker = LaunchWorker(PipeName, token))
                {
                    if (worker == null)
                    {
                        Dispose();
                        return false;
                    }
                }

                var connected = await WaitForConnectionAsync(timeoutMs, cancellationToken).ConfigureAwait(false);
                if (!connected)
                {
                    Dispose();
                    return false;
                }

                _reader = new StreamReader(_pipe, PipeEncoding);
                _writer = new StreamWriter(_pipe, PipeEncoding) { AutoFlush = true };

                var hello = await WaitForLineAsync(_reader, timeoutMs, cancellationToken).ConfigureAwait(false);
                if (!string.Equals(hello, token, StringComparison.Ordinal))
                {
                    // Someone other than the process we started attached.
                    Dispose();
                    return false;
                }

                return true;
            }
            catch (Exception)
            {
                Dispose();
                return false;
            }
        }

        /// <summary>
        /// Creates the pipe with an ACL that lets an elevated worker running as the
        /// same user (or, after over-the-shoulder elevation, a different admin
        /// account) connect. The random name plus the token handshake gate access.
        /// </summary>
        private static NamedPipeServerStream CreateServerPipe(string pipeName)
        {
            var security = new PipeSecurity();
            security.AddAccessRule(new PipeAccessRule(
                new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null),
                PipeAccessRights.FullControl,
                AccessControlType.Allow));

            return new NamedPipeServerStream(
                pipeName,
                PipeDirection.InOut,
                1,
                PipeTransmissionMode.Byte,
                PipeOptions.Asynchronous,
                0,
                0,
                security);
        }

        private async Task<bool> WaitForConnectionAsync(int timeoutMs, CancellationToken cancellationToken)
        {
            var connectTask = _pipe!.WaitForConnectionAsync(cancellationToken);
            var delayTask = Task.Delay(timeoutMs, cancellationToken);
            var completed = await Task.WhenAny(connectTask, delayTask).ConfigureAwait(false);

            if (completed != connectTask)
            {
                return false;
            }

            await connectTask.ConfigureAwait(false);
            return true;
        }

        private static async Task<string?> WaitForLineAsync(
            StreamReader reader,
            int timeoutMs,
            CancellationToken cancellationToken)
        {
            var readTask = reader.ReadLineAsync();
            var delayTask = Task.Delay(timeoutMs, cancellationToken);
            var completed = await Task.WhenAny(readTask, delayTask).ConfigureAwait(false);

            return completed == readTask ? await readTask.ConfigureAwait(false) : null;
        }

        private static Process? LaunchWorker(string pipeName, string token)
        {
            try
            {
                var self = Process.GetCurrentProcess().MainModule.FileName;
                var startInfo = new ProcessStartInfo
                {
                    FileName = self,
                    Arguments = "--worker " + pipeName + " " + token,
                    UseShellExecute = true,
                    Verb = "runas",
                    WindowStyle = ProcessWindowStyle.Hidden,
                };

                return Process.Start(startInfo);
            }
            catch
            {
                // UAC declined, or elevation is unavailable for this account.
                return null;
            }
        }

        public async Task<BrokerResponse> SendAsync(BrokerRequest request, CancellationToken cancellationToken = default)
        {
            if (_pipe == null || _reader == null || _writer == null)
            {
                return new BrokerResponse { Ok = false, Error = "尚未连接后台管理进程" };
            }

            try
            {
                await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ObjectDisposedException)
            {
                return new BrokerResponse { Ok = false, Error = "与后台管理员进程的连接已断开" };
            }

            try
            {
                await _writer.WriteLineAsync(BrokerJson.Serialize(request)).ConfigureAwait(false);

                var line = await _reader.ReadLineAsync().ConfigureAwait(false);
                if (line == null)
                {
                    return new BrokerResponse { Ok = false, Error = "与后台管理员进程的连接已断开" };
                }

                return BrokerJson.Deserialize<BrokerResponse>(line)
                       ?? new BrokerResponse { Ok = false, Error = "后台进程返回了空响应" };
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException)
            {
                // The worker died or the pipe broke: drop the dead client so the
                // next Refresh reconnects (and re-prompts for elevation).
                Dispose();
                return new BrokerResponse { Ok = false, Error = "与后台管理员进程的连接已断开" };
            }
            finally
            {
                try
                {
                    _gate.Release();
                }
                catch (ObjectDisposedException)
                {
                    // Disposed concurrently; nothing left to release.
                }
            }
        }

        /// <summary>
        /// Closes the pipe and releases the worker. Safe to call at any time,
        /// including after the worker already exited: disposing a StreamWriter over
        /// a closed pipe flushes and throws ObjectDisposedException, so each step
        /// is guarded independently.
        /// </summary>
        public void Dispose()
        {
            var pipe = _pipe;
            var reader = _reader;
            var writer = _writer;

            _pipe = null;
            _reader = null;
            _writer = null;

            try
            {
                if (writer != null && pipe != null && pipe.IsConnected)
                {
                    writer.WriteLine(BrokerJson.Serialize(
                        new BrokerRequest { Command = BrokerCommands.Shutdown }));
                }
            }
            catch
            {
                // The worker exits when the pipe closes anyway.
            }

            // Closing the pipe first makes the reader/writer dispose paths bail out
            // instead of flushing into a broken handle.
            if (pipe != null)
            {
                try
                {
                    pipe.Dispose();
                }
                catch
                {
                    // Already closed.
                }
            }

            if (writer != null)
            {
                try
                {
                    writer.Dispose();
                }
                catch
                {
                    // Flushing to a closed pipe throws ObjectDisposedException.
                }
            }

            if (reader != null)
            {
                try
                {
                    reader.Dispose();
                }
                catch
                {
                    // Already closed.
                }
            }
        }
    }
}
