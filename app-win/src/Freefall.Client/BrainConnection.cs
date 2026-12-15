using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;
using Freefall.Core;

namespace Freefall.Client;

/// <summary>
/// WebSocket transport to the local or remote Freefall brain (/v1/session).
/// Serializes all outgoing frames via an unbounded Channel because ClientWebSocket
/// forbids concurrent SendAsync calls.
/// </summary>
public sealed class BrainConnection : IDisposable
{
    private readonly Uri _url;
    private readonly Channel<(WebSocketMessageType Type, byte[] Payload)> _sendQueue =
        Channel.CreateUnbounded<(WebSocketMessageType, byte[])>(new UnboundedChannelOptions { SingleReader = true });
    private readonly CancellationTokenSource _cts = new();
    private ClientWebSocket? _ws;
    private Task? _runTask;
    private volatile bool _closed;

    public bool IsOpen => !_closed && _ws?.State == WebSocketState.Open;

    public event Action? OnOpen;
    public event Action<Envelope>? OnEvent;
    public event Action<MediaFrame>? OnMedia;
    public event Action<string>? OnClose;

    public BrainConnection(Uri url)
    {
        _url = url;
    }

    public void Connect()
    {
        if (_runTask is not null) return;
        _runTask = Task.Run(() => RunAsync(_cts.Token));
    }

    public void Send(Envelope env)
    {
        if (_closed) return;
        var bytes = Encoding.UTF8.GetBytes(env.Encode());
        _sendQueue.Writer.TryWrite((WebSocketMessageType.Text, bytes));
    }

    public void Send(MediaFrame media)
    {
        if (_closed) return;
        _sendQueue.Writer.TryWrite((WebSocketMessageType.Binary, media.Encode()));
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        _sendQueue.Writer.TryComplete();
        _cts.Cancel();
        try
        {
            if (_ws is { State: WebSocketState.Open or WebSocketState.CloseReceived } ws)
            {
                ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None).Wait(500);
            }
        }
        catch { }
        _ws?.Dispose();
    }

    private async Task RunAsync(CancellationToken ct)
    {
        var closeReason = "closed";
        try
        {
            _ws = new ClientWebSocket();
            _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
            // Local/non-browser client: avoid inherited system HTTP proxies hijacking ws://127.0.0.1
            if (BrainLaunch.LocalEndpoint(_url.ToString()) is not null)
            {
                _ws.Options.Proxy = null;
            }
            await _ws.ConnectAsync(_url, ct);
            OnOpen?.Invoke();

            var sendTask = SendLoopAsync(_ws, ct);
            var recvTask = ReceiveLoopAsync(_ws, ct);
            await Task.WhenAny(sendTask, recvTask);
            if (!_closed)
            {
                if (recvTask.IsFaulted)
                {
                    closeReason = recvTask.Exception?.GetBaseException().Message ?? "connection lost";
                }
                else if (sendTask.IsFaulted)
                {
                    closeReason = sendTask.Exception?.GetBaseException().Message ?? "send error";
                }
            }
        }
        catch (OperationCanceledException)
        {
            closeReason = "cancelled";
        }
        catch (Exception ex)
        {
            closeReason = ex.Message;
        }
        finally
        {
            var wasClosed = _closed;
            _closed = true;
            _sendQueue.Writer.TryComplete();
            if (!wasClosed)
            {
                OnClose?.Invoke(closeReason);
            }
        }
    }

    private async Task SendLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        await foreach (var (type, payload) in _sendQueue.Reader.ReadAllAsync(ct))
        {
            if (ws.State != WebSocketState.Open) break;
            await ws.SendAsync(payload.AsMemory(), type, endOfMessage: true, ct);
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (!ct.IsCancellationRequested && ws.State == WebSocketState.Open)
        {
            ms.SetLength(0);
            ValueWebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer.AsMemory(), ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);

            var data = ms.ToArray();
            if (result.MessageType == WebSocketMessageType.Text)
            {
                try
                {
                    var text = Encoding.UTF8.GetString(data);
                    var env = Envelope.Decode(text);
                    OnEvent?.Invoke(env);
                }
                catch
                {
                    // ignore malformed JSON frames from peer
                }
            }
            else if (result.MessageType == WebSocketMessageType.Binary)
            {
                try
                {
                    var frame = MediaFrame.Decode(data);
                    OnMedia?.Invoke(frame);
                }
                catch
                {
                    // ignore malformed binary frames
                }
            }
        }
    }

    public void Dispose() => Close();
}
