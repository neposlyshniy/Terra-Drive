using System;
using System.Net.WebSockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TerraDrive.Hardware
{
    internal sealed class VestPlayer : IDisposable
    {
        internal enum State
        {
            Offline,
            Waiting,
            NoVest,
            Ready,
            Unsupported
        }

        private static readonly Regex Positions = new("\"ConnectedPositions\"\\s*:\\s*\\[([^\\]]*)\\]",
            RegexOptions.IgnoreCase);
        private static readonly Regex Vest = new("\"Vest(?:Front|Back)?\"", RegexOptions.IgnoreCase);
        private readonly CancellationTokenSource lifetime = new();
        private readonly SemaphoreSlim outbound = new(0, 1);
        private volatile State state;
        private string pending;
        internal State Status => state;

        internal VestPlayer(int port = 15881)
        {
            var uri = new Uri($"ws://127.0.0.1:{port}/v2/feedbacks?app_id=terra_drive&app_name=Terra%20Drive");
            var token = lifetime.Token;
            _ = Task.Run(() => Run(uri, token));
        }

        internal static State Parse(string message)
        {
            var match = Positions.Match(message);
            if (!match.Success)
            {
                return State.Unsupported;
            }
            return Vest.IsMatch(match.Groups[1].Value) ? State.Ready : State.NoVest;
        }

        internal void Send(string frame)
        {
            if (state != State.Ready || frame == null)
            {
                return;
            }
            if (Interlocked.Exchange(ref pending, frame) == null && outbound.CurrentCount == 0)
            {
                outbound.Release();
            }
        }

        private async Task Run(Uri uri, CancellationToken token)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        using var ws = new ClientWebSocket();
                        ws.Options.Proxy = null;
                        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                        {
                            timeout.CancelAfter(2500);
                            await ws.ConnectAsync(uri, timeout.Token);
                        }
                        state = State.Waiting;
                        await Pump(ws, token);
                    }
                    catch (Exception ex)when (ex is WebSocketException || ex is OperationCanceledException ||
                        ex is System.IO.IOException || ex is System.Net.Sockets.SocketException)
                    {
                    }
                    finally
                    {
                        state = State.Offline;
                        Interlocked.Exchange(ref pending, null);
                    }

                    await Task.Delay(3000, token);
                }
            }
            catch (OperationCanceledException)when (token.IsCancellationRequested)
            {
            }
            catch (Exception)
            {
                state = State.Unsupported;
            }
            finally
            {
                lifetime.Dispose();
            }
        }

        private async Task Pump(ClientWebSocket ws, CancellationToken token)
        {
            using var connection = CancellationTokenSource.CreateLinkedTokenSource(token);
            Task read = Receive(ws, connection.Token);
            try
            {
                while (!read.IsCompleted)
                {
                    var wake = outbound.WaitAsync(connection.Token);
                    if (await Task.WhenAny(read, wake) == read)
                    {
                        break;
                    }

                    await wake;
                    string frame = Interlocked.Exchange(ref pending, null);
                    if (frame != null && state == State.Ready)
                    {
                        var bytes = new ArraySegment<byte>(Encoding.UTF8.GetBytes(frame));
                        await ws.SendAsync(bytes, WebSocketMessageType.Text, true, connection.Token);
                    }
                }
            }
            finally
            {
                connection.Cancel();
                ws.Abort();
                await read;
            }
        }

        private async Task Receive(ClientWebSocket ws, CancellationToken token)
        {
            var bytes = new byte[32768];
            int used = 0;
            while (!token.IsCancellationRequested)
            {
                var chunk = await ws.ReceiveAsync(new ArraySegment<byte>(bytes, used, bytes.Length - used), token);
                if (chunk.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }

                used += chunk.Count;
                if (chunk.EndOfMessage)
                {
                    state = Parse(Encoding.UTF8.GetString(bytes, 0, used));
                    if (state != State.Ready)
                    {
                        Interlocked.Exchange(ref pending, null);
                    }
                    used = 0;
                }
                else if (used == bytes.Length)
                {
                    return;
                }
            }
        }

        public void Dispose()
        {
            try
            {
                lifetime.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
