using System.Buffers;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TradeStation.Application.MarketData;

namespace TradeStation.Infrastructure.MarketData.GlobalDataFeeds;

/// <summary>
/// One WebSocket session with GlobalDataFeeds. Requests are matched to answers by the documented MessageType
/// (the protocol has no request ids), one outstanding request per answer type at a time. Plain-text diagnostics
/// (the vendor sends errors as text, not JSON) fail the oldest outstanding request, or end the session when they
/// mean the key can no longer be used. Realtime pushes go to a bounded queue: when the consumer falls behind, the
/// receive loop waits, which pushes back on the socket instead of dropping data silently (spec §11.1).
/// </summary>
public sealed class GdfClient : IAsyncDisposable
{
    private const int QueueCapacity = 10_000;
    private const int ReceiveChunkBytes = 64 * 1024;

    private readonly ClientWebSocket _socket;
    private readonly HttpMessageInvoker _invoker;
    private readonly GlobalDataFeedsOptions _options;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _gate = new();
    private readonly List<Pending> _pending = [];
    private readonly Channel<GdfInbound> _pushes = Channel.CreateBounded<GdfInbound>(
        new BoundedChannelOptions(QueueCapacity) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource _stop = new();
    private Task _receiveLoop = Task.CompletedTask;
    private long _sendSequence;
    private long _lastUnansweredSend;

    private GdfClient(ClientWebSocket socket, HttpMessageInvoker invoker, GlobalDataFeedsOptions options, ILogger logger)
    {
        _socket = socket;
        _invoker = invoker;
        _options = options;
        _logger = logger;
    }

    /// <summary>Opens the socket to the checked address and authenticates. Throws <see cref="ProviderException"/>.</summary>
    public static async Task<GdfClient> ConnectAsync(GdfEndpoint endpoint, string apiKey, GlobalDataFeedsOptions options, ILogger logger, CancellationToken ct)
    {
        var addresses = endpoint.Addresses;
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            UseCookies = false,
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(Math.Max(1, options.RequestTimeoutSeconds)),

            // Connect to exactly the addresses the guard checked, never to a fresh DNS answer.
            ConnectCallback = async (context, token) =>
            {
                Exception? last = null;
                foreach (var address in addresses)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), token);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (SocketException ex)
                    {
                        socket.Dispose();
                        last = ex;
                    }
                }

                throw new HttpRequestException("No address accepted the connection.", last);
            },
        };
        var invoker = new HttpMessageInvoker(handler, disposeHandler: true);
        var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        socket.Options.HttpVersion = HttpVersion.Version11;
        socket.Options.HttpVersionPolicy = HttpVersionPolicy.RequestVersionExact;
        var client = new GdfClient(socket, invoker, options, logger);
        try
        {
            try
            {
                await socket.ConnectAsync(endpoint.Uri, invoker, ct);
            }
            catch (Exception ex) when (ex is WebSocketException or HttpRequestException)
            {
                // The exception text can contain the address; report only that the connection failed.
                throw new ProviderException(ProviderErrorCodes.NetworkError, "Could not open a WebSocket connection to the GlobalDataFeeds address.", isRetryable: true);
            }

            client._receiveLoop = Task.Run(client.ReceiveLoopAsync, CancellationToken.None);
            var answer = await client.RequestAsync(GdfProtocol.Authenticate(apiKey), GdfProtocol.MessageTypes.AuthenticateResult, ct);
            if (!(answer.TryGetProperty("Complete", out var complete) && complete.ValueKind == JsonValueKind.True))
            {
                throw new ProviderException(ProviderErrorCodes.AuthFailed, "GlobalDataFeeds did not accept the API key.", isRetryable: false);
            }

            return client;
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    /// <summary>Sends a request and waits for the answer with the given MessageType.</summary>
    public Task<JsonElement> RequestAsync(Dictionary<string, object?> request, string answerType, CancellationToken ct) =>
        RequestAsync(request, answerType, TimeSpan.FromSeconds(Math.Max(1, _options.RequestTimeoutSeconds)), ct);

    public async Task<JsonElement> RequestAsync(Dictionary<string, object?> request, string answerType, TimeSpan timeout, CancellationToken ct)
    {
        var pending = new Pending(answerType);
        lock (_gate)
        {
            if (_pending.Any(p => p.AnswerType == answerType))
            {
                // Answers carry no request id: two requests of one kind in flight could not be told apart.
                throw new InvalidOperationException($"A {answerType} request is already outstanding.");
            }

            _pending.Add(pending);
        }

        try
        {
            pending.Sequence = await SendCoreAsync(request, ct);
            using var timeoutCts = new CancellationTokenSource(timeout);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, timeoutCts.Token);
            try
            {
                return await pending.Completion.Task.WaitAsync(linked.Token);
            }
            catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                throw new ProviderException(ProviderErrorCodes.Timeout, $"GlobalDataFeeds did not answer within {timeout.TotalSeconds:0} seconds.", isRetryable: true);
            }
        }
        finally
        {
            lock (_gate)
            {
                _pending.Remove(pending);
            }
        }
    }

    /// <summary>Sends a message that has no documented answer (subscriptions).</summary>
    public async Task SendAsync(Dictionary<string, object?> message, CancellationToken ct)
    {
        var sequence = await SendCoreAsync(message, ct);
        Interlocked.Exchange(ref _lastUnansweredSend, sequence);
    }

    private async Task<long> SendCoreAsync(Dictionary<string, object?> message, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(message);
        await _sendLock.WaitAsync(ct);
        try
        {
            if (_socket.State != WebSocketState.Open)
            {
                throw Closed();
            }

            var sequence = Interlocked.Increment(ref _sendSequence);
            await _socket.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
            return sequence;
        }
        catch (WebSocketException)
        {
            throw Closed();
        }
        finally
        {
            _sendLock.Release();
        }
    }

    /// <summary>Realtime pushes (RealtimeResult) and notices in arrival order. Ends by throwing when the session ends.</summary>
    public IAsyncEnumerable<GdfInbound> ReadPushesAsync(CancellationToken ct) => _pushes.Reader.ReadAllAsync(ct);

    public async Task CloseAsync(CancellationToken ct)
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "closing", timeout.Token);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException)
        {
            // Closing is best effort.
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _socket.Abort();
        try
        {
            await _receiveLoop;
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException)
        {
            // Ending anyway.
        }

        _socket.Dispose();
        _invoker.Dispose();
        _sendLock.Dispose();
        _stop.Dispose();
    }

    private async Task ReceiveLoopAsync()
    {
        ProviderException? ending = null;
        var buffer = ArrayPool<byte>.Shared.Rent(ReceiveChunkBytes);
        var message = new ArrayBufferWriter<byte>(ReceiveChunkBytes);
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                message.Clear();
                WebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer, _stop.Token);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        ending = new ProviderException(ProviderErrorCodes.SessionLost, "GlobalDataFeeds closed the connection.", isRetryable: true);
                        return;
                    }

                    if (message.WrittenCount + result.Count > _options.MaxMessageBytes)
                    {
                        ending = new ProviderException(ProviderErrorCodes.ProviderError, "GlobalDataFeeds sent a message larger than this installation accepts.", isRetryable: true);
                        return;
                    }

                    message.Write(buffer.AsSpan(0, result.Count));
                }
                while (!result.EndOfMessage);

                MarketDataMetrics.MessagesReceived.Add(1, new KeyValuePair<string, object?>("provider", GlobalDataFeedsProvider.Code));
                if (await DispatchAsync(message.WrittenSpan.ToArray()) is { } fatal)
                {
                    ending = fatal;
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            ending = Closed();
        }
        catch (WebSocketException)
        {
            ending = new ProviderException(ProviderErrorCodes.SessionLost, "The connection to GlobalDataFeeds was lost.", isRetryable: true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
            ending ??= Closed();
            FailAll(ending);
            _pushes.Writer.TryComplete(ending);
        }
    }

    /// <summary>Routes one message. Returns an exception when the session must end.</summary>
    private async Task<ProviderException?> DispatchAsync(byte[] bytes)
    {
        JsonElement json;
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            json = doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            // Not JSON: a plain-text diagnostic.
            return HandleDiagnostic(Encoding.UTF8.GetString(bytes));
        }

        if (json.ValueKind == JsonValueKind.String)
        {
            return HandleDiagnostic(json.GetString() ?? string.Empty);
        }

        var type = GdfProtocol.MessageTypeOf(json);
        if (type == GdfProtocol.MessageTypes.RealtimeResult)
        {
            await _pushes.Writer.WriteAsync(new GdfInbound(json, null), _stop.Token);
            return null;
        }

        if (type is not null && Complete(type, json))
        {
            return null;
        }

        if (type is null || !GdfProtocol.UnpromptedMessageTypes.Contains(type))
        {
            // Unknown or unexpected: counted as a dead letter, never logged with its content.
            MarketDataMetrics.ParseFailures.Add(1, new KeyValuePair<string, object?>("provider", GlobalDataFeedsProvider.Code));
            _logger.LogDebug("Ignored a GlobalDataFeeds message of type {MessageType} ({Bytes} bytes)", type is { Length: <= 64 } ? type : "(none)", bytes.Length);
        }

        return null;
    }

    private ProviderException? HandleDiagnostic(string text)
    {
        var diagnostic = GdfProtocol.Classify(text);
        switch (diagnostic.Kind)
        {
            case GdfDiagnosticKind.Fatal:
                return diagnostic.Error;
            case GdfDiagnosticKind.RequestRejected:
                if (!FailOldest(diagnostic.Error!))
                {
                    // About a subscription (or unattributable): shown on the feed status instead. If the queue is
                    // full the notice is skipped; the next one will get through.
                    _pushes.Writer.TryWrite(new GdfInbound(null, diagnostic.Message));
                }

                return null;
            case GdfDiagnosticKind.Unrecognised:
                MarketDataMetrics.ParseFailures.Add(1, new KeyValuePair<string, object?>("provider", GlobalDataFeedsProvider.Code));
                _logger.LogInformation("GlobalDataFeeds sent an unrecognised plain-text message ({Length} characters)", text.Length);
                return null;
            default:
                return null;
        }
    }

    private bool Complete(string answerType, JsonElement json)
    {
        Pending? match;
        lock (_gate)
        {
            match = _pending.FirstOrDefault(p => p.AnswerType == answerType);
        }

        return match?.Completion.TrySetResult(json) == true;
    }

    /// <summary>
    /// Fails the oldest outstanding request, unless a subscription was sent after it: the diagnostic may then be
    /// about the subscription, and failing the wrong request would be worse than letting it time out.
    /// </summary>
    private bool FailOldest(ProviderException error)
    {
        Pending? oldest;
        lock (_gate)
        {
            oldest = _pending.FirstOrDefault();
        }

        return oldest is not null && oldest.Sequence > Interlocked.Read(ref _lastUnansweredSend) && oldest.Completion.TrySetException(error);
    }

    private void FailAll(ProviderException error)
    {
        List<Pending> all;
        lock (_gate)
        {
            all = [.. _pending];
        }

        foreach (var p in all)
        {
            p.Completion.TrySetException(error);
        }
    }

    private static ProviderException Closed() =>
        new(ProviderErrorCodes.SessionLost, "The GlobalDataFeeds session is closed.", isRetryable: true);

    private sealed class Pending(string answerType)
    {
        public string AnswerType { get; } = answerType;

        /// <summary>Order in which the request was sent; 0 until sent.</summary>
        public long Sequence { get; set; } = long.MaxValue;

        public TaskCompletionSource<JsonElement> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}

/// <summary>One item from the session: a realtime push, or a notice in our own wording.</summary>
public readonly record struct GdfInbound(JsonElement? Push, string? Notice);
