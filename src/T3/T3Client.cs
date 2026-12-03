namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Collections.Concurrent;
    using System.IO;
    using System.Net.WebSockets;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    // One short-lived RPC session with T3 Code: JSON frames over one WebSocket, the same protocol the
    // web and mobile clients use. Actions connect, do their work and disconnect, so a stale socket
    // never lingers in the Logi Plugin Service.
    public sealed class T3Client : IAsyncDisposable
    {
        private const Int32 RequestTimeoutSeconds = 30;
        private const Int32 StreamTimeoutSeconds = 15 * 60;

        private static readonly JsonSerializerOptions Wire = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        };

        private readonly ClientWebSocket _socket = new ClientWebSocket();
        private readonly ConcurrentDictionary<Int32, TaskCompletionSource<JsonNode>> _requests = new ConcurrentDictionary<Int32, TaskCompletionSource<JsonNode>>();
        private readonly ConcurrentDictionary<Int32, StreamSink> _streams = new ConcurrentDictionary<Int32, StreamSink>();
        private readonly CancellationTokenSource _closed = new CancellationTokenSource();
        private readonly SemaphoreSlim _sendLock = new SemaphoreSlim(1, 1);
        private Task _readLoop;
        private Task _keepAlive;
        private Int32 _nextId;
        private Int64 _lastFrameAt;
        private Int32 _disposed;

        private sealed class StreamSink
        {
            public Action<JsonNode> OnValue;
            public TaskCompletionSource<bool> Done;
        }

        public static async Task<T3Client> ConnectAsync(T3Settings settings, CancellationToken ct)
        {
            if (settings?.IsUsable != true)
            {
                throw new T3Exception(settings?.HasToken == true ? "The T3 Code session expired. Pair again in Settings." : "Not paired with T3 Code. Open Settings first.");
            }

            var url = await T3Pairing.SocketUrlAsync(settings, ct).ConfigureAwait(false);
            var client = new T3Client();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                await client._socket.ConnectAsync(new Uri(url), timeout.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await client.DisposeAsync().ConfigureAwait(false);
                throw new T3Exception("Couldn't open the T3 Code session. Check that T3 Code is running and pair again if it asks.");
            }

            client._readLoop = Task.Run(client.ReadLoopAsync);
            client._keepAlive = Task.Run(client.KeepAliveAsync);
            return client;
        }

        public async Task<JsonNode> RequestAsync(String tag, JsonNode payload, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref this._nextId);
            var pending = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
            this._requests[id] = pending;
            try
            {
                await this.SendAsync(new JsonObject
                {
                    ["_tag"] = "Request",
                    ["id"] = id,
                    ["tag"] = tag,
                    ["payload"] = payload ?? new JsonObject(),
                    ["headers"] = new JsonArray(),
                }, ct).ConfigureAwait(false);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, this._closed.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(RequestTimeoutSeconds));
                return await pending.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new T3Exception("T3 Code didn't answer in time.");
            }
            finally
            {
                this._requests.TryRemove(id, out _);
            }
        }

        // A streaming request, such as git.runStackedAction: values arrive as they happen and the task
        // completes on Exit. A dropped socket fails it, so a commit or push never runs twice.
        public async Task StreamAsync(String tag, JsonNode payload, Action<JsonNode> onValue, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref this._nextId);
            var sink = new StreamSink
            {
                OnValue = onValue,
                Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            };
            this._streams[id] = sink;
            try
            {
                await this.SendAsync(new JsonObject
                {
                    ["_tag"] = "Request",
                    ["id"] = id,
                    ["tag"] = tag,
                    ["payload"] = payload ?? new JsonObject(),
                    ["headers"] = new JsonArray(),
                }, ct).ConfigureAwait(false);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, this._closed.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(StreamTimeoutSeconds));
                await sink.Done.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new T3Exception("The action didn't finish in time. Check T3 Code for its state.", unknownOutcome: true);
            }
            finally
            {
                this._streams.TryRemove(id, out _);
            }
        }

        // The shell's first snapshot: projects and the threads the app lists. Used to find the thread
        // the user opened last, exactly as T3 Code's own shell reports it.
        public async Task<JsonNode> ReadShellSnapshotAsync(CancellationToken ct)
        {
            var found = new TaskCompletionSource<JsonNode>(TaskCreationOptions.RunContinuationsAsynchronously);
            var id = Interlocked.Increment(ref this._nextId);
            var sink = new StreamSink
            {
                OnValue = value =>
                {
                    var kind = value?["kind"]?.GetValue<String>();
                    if (kind == "snapshot")
                    {
                        found.TrySetResult(value["snapshot"]);
                    }
                    else if (kind == "snapshot-required")
                    {
                        found.TrySetException(new T3Exception("T3 Code asked for a fresh shell; try again."));
                    }
                },
                Done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously),
            };
            this._streams[id] = sink;
            try
            {
                await this.SendAsync(new JsonObject
                {
                    ["_tag"] = "Request",
                    ["id"] = id,
                    ["tag"] = "orchestration.subscribeShell",
                    ["payload"] = new JsonObject(),
                    ["headers"] = new JsonArray(),
                }, ct).ConfigureAwait(false);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct, this._closed.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                var winner = await Task.WhenAny(found.Task, sink.Done.Task).WaitAsync(timeout.Token).ConfigureAwait(false);
                if (winner == sink.Done.Task)
                {
                    // The subscription ended (socket drop, server exit) before a snapshot arrived.
                    await sink.Done.Task.ConfigureAwait(false);
                    throw new T3Exception("T3 Code ended the thread list early.");
                }

                return await found.Task.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new T3Exception("T3 Code didn't send its thread list in time.");
            }
            finally
            {
                this._streams.TryRemove(id, out _);
                await this.SendQuietlyAsync(new JsonObject { ["_tag"] = "Interrupt", ["requestId"] = id }).ConfigureAwait(false);
            }
        }

        private async Task SendQuietlyAsync(JsonObject frame)
        {
            try
            {
                await this.SendAsync(frame, this._closed.Token).ConfigureAwait(false);
            }
            catch
            {
                // The socket may already be gone; nothing else to do.
            }
        }

        private async Task SendAsync(JsonObject frame, CancellationToken ct)
        {
            var text = frame.ToJsonString(Wire);
            var bytes = Encoding.UTF8.GetBytes(text);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var acquired = false;
            try
            {
                await this._sendLock.WaitAsync(timeout.Token).ConfigureAwait(false);
                acquired = true;
                if (this._socket.State != WebSocketState.Open)
                {
                    throw new T3Exception("The T3 Code session closed. Try again.");
                }

                await this._socket.SendAsync(new ArraySegment<Byte>(bytes), WebSocketMessageType.Text, true, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new T3Exception("T3 Code stopped responding.");
            }
            finally
            {
                if (acquired)
                {
                    this._sendLock.Release();
                }
            }
        }

        private async Task ReadLoopAsync()
        {
            var buffer = new Byte[64 * 1024];
            using var message = new MemoryStream();
            try
            {
                while (this._socket.State == WebSocketState.Open)
                {
                    message.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await this._socket.ReceiveAsync(new ArraySegment<Byte>(buffer), this._closed.Token).ConfigureAwait(false);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            this.FailAll("The T3 Code session closed.");
                            return;
                        }

                        message.Write(buffer, 0, result.Count);
                        if (message.Length > 16 * 1024 * 1024)
                        {
                            this.FailAll("T3 Code sent a message that is too large.");
                            this._socket.Abort();
                            return;
                        }
                    }
                    while (!result.EndOfMessage);

                    this.HandleText(Encoding.UTF8.GetString(message.ToArray()));
                }
            }
            catch (OperationCanceledException)
            {
                // Disposed.
            }
            catch (Exception ex)
            {
                this.FailAll($"The T3 Code session dropped: {ex.Message}");
            }
        }

        private void HandleText(String text)
        {
            Interlocked.Exchange(ref this._lastFrameAt, Environment.TickCount64);
            JsonNode parsed;
            try
            {
                parsed = JsonNode.Parse(text);
            }
            catch
            {
                return;
            }

            if (parsed is JsonArray many)
            {
                foreach (var frame in many)
                {
                    this.HandleFrame(frame);
                }
            }
            else
            {
                this.HandleFrame(parsed);
            }
        }

        private void HandleFrame(JsonNode frame)
        {
            if (frame is not JsonObject obj)
            {
                return;
            }

            switch (obj["_tag"]?.GetValue<String>())
            {
                case "Chunk":
                {
                    if (obj["requestId"]?.GetValue<Int32>() is not Int32 id || !this._streams.TryGetValue(id, out var sink))
                    {
                        return;
                    }

                    foreach (var value in obj["values"] as JsonArray ?? new JsonArray())
                    {
                        try
                        {
                            sink.OnValue(value);
                        }
                        catch (Exception ex)
                        {
                            PluginLog.Warning(ex, "A T3 Code stream value couldn't be handled.");
                        }
                    }

                    _ = this.SendQuietlyAsync(new JsonObject { ["_tag"] = "Ack", ["requestId"] = id });
                    return;
                }

                case "Exit":
                {
                    var id = obj["requestId"]?.GetValue<Int32>() ?? -1;
                    var exit = obj["exit"];
                    var success = exit?["_tag"]?.GetValue<String>() == "Success";
                    if (this._requests.TryRemove(id, out var pending))
                    {
                        if (success)
                        {
                            pending.TrySetResult(exit?["value"]);
                        }
                        else
                        {
                            pending.TrySetException(new T3Exception(DescribeFailure(exit)));
                        }

                        return;
                    }

                    if (this._streams.TryRemove(id, out var sink))
                    {
                        if (success)
                        {
                            sink.Done.TrySetResult(true);
                        }
                        else
                        {
                            sink.Done.TrySetException(new T3Exception(DescribeFailure(exit)));
                        }
                    }

                    return;
                }

                case "Ping":
                    _ = this.SendQuietlyAsync(new JsonObject { ["_tag"] = "Pong" });
                    return;
            }
        }

        private static String DescribeFailure(JsonNode exit)
        {
            if (exit?["cause"] is JsonArray cause)
            {
                foreach (var reason in cause)
                {
                    switch (reason?["_tag"]?.GetValue<String>())
                    {
                        case "Fail":
                            var message = BestMessage(reason["error"]);
                            if (!String.IsNullOrWhiteSpace(message))
                            {
                                return message;
                            }

                            break;
                        case "Die":
                            var defect = reason["defect"];
                            var text = BestMessage(defect);
                            return String.IsNullOrWhiteSpace(text) ? "T3 Code failed the request." : text;
                        case "Interrupt":
                            return "The request was interrupted.";
                    }
                }
            }

            return "T3 Code rejected the request.";
        }

        // The most specific text in an Effect error: detail, then the innermost cause, then the message.
        private static String BestMessage(JsonNode node)
        {
            if (node is JsonValue value && value.TryGetValue<String>(out var text) && !String.IsNullOrWhiteSpace(text))
            {
                return text.Trim();
            }

            if (node is JsonArray array)
            {
                foreach (var item in array)
                {
                    var found = BestMessage(item);
                    if (found != null)
                    {
                        return found;
                    }
                }

                return null;
            }

            if (node is JsonObject obj)
            {
                foreach (var key in new[] { "detail", "reason" })
                {
                    var found = BestMessage(obj[key]);
                    if (found != null)
                    {
                        return found;
                    }
                }

                var cause = BestMessage(obj["cause"]);
                if (cause != null)
                {
                    return cause;
                }

                return BestMessage(obj["message"]);
            }

            return null;
        }

        private void FailAll(String message)
        {
            foreach (var pending in this._requests.Values)
            {
                pending.TrySetException(new T3Exception(message, unknownOutcome: true));
            }

            this._requests.Clear();

            foreach (var sink in this._streams.Values)
            {
                sink.Done.TrySetException(new T3Exception(message, unknownOutcome: true));
            }

            this._streams.Clear();
        }

        private async Task KeepAliveAsync()
        {
            try
            {
                while (!this._closed.IsCancellationRequested)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), this._closed.Token).ConfigureAwait(false);
                    if (this._socket.State != WebSocketState.Open)
                    {
                        return;
                    }

                    // A half-open socket never throws on send; silence past three pings means it is gone.
                    if (Environment.TickCount64 - Interlocked.Read(ref this._lastFrameAt) > 20_000)
                    {
                        this.FailAll("The T3 Code session went silent.");
                        this._socket.Abort();
                        return;
                    }

                    await this.SendAsync(new JsonObject { ["_tag"] = "Ping" }, this._closed.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Closed or disposed.
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) == 1)
            {
                return;
            }

            this._closed.Cancel();
            try
            {
                if (this._socket.State == WebSocketState.Open)
                {
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await this._socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token).ConfigureAwait(false);
                }
            }
            catch
            {
                // Already closed.
            }

            this._socket.Dispose();
            this.FailAll("The T3 Code session closed.");

            try
            {
                await Task.WhenAll(this._readLoop ?? Task.CompletedTask, this._keepAlive ?? Task.CompletedTask)
                    .WaitAsync(TimeSpan.FromSeconds(2))
                    .ConfigureAwait(false);
            }
            catch
            {
                // A loop that didn't finish in time is left to the process.
            }
        }
    }
}
