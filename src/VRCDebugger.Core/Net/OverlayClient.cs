using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

namespace VRCDebugger.Net;

/// <summary>One pop-up. <paramref name="Notable"/> is false for an ordinary message.</summary>
public sealed record OverlayNotification(string Title, string Content, bool Notable = true);

/// <summary>
/// Sends pop-ups to an overlay program over its WebSocket API. Sending never blocks the caller: notifications
/// wait in a short queue, and the oldest are dropped if XSOverlay cannot keep up or is not running. <see cref="Overlays"/> says what each program understands.
/// </summary>
public sealed class OverlayClient : IAsyncDisposable
{
    private readonly Uri _address;
    private readonly string _name;
    private readonly Func<OverlayNotification, IEnumerable<byte[]>> _encode;
    private readonly Action<string> _log;
    private readonly Channel<(OverlayNotification Note, TaskCompletionSource<bool> Sent)> _queue;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private ClientWebSocket? _socket;
    private bool _failing;

    public OverlayClient(string name, string address, Func<OverlayNotification, IEnumerable<byte[]>> encode,
        Action<string>? log = null)
    {
        _name = name;
        _encode = encode;
        _log = log ?? (_ => { });
        _address = new Uri(address);
        _queue = Channel.CreateBounded<(OverlayNotification, TaskCompletionSource<bool>)>(
            new BoundedChannelOptions(5) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            dropped => dropped.Item2.TrySetResult(false));
        _worker = RunAsync();
    }

    /// <summary>The result is true once the program has been given the notification.</summary>
    public Task<bool> Send(OverlayNotification notification)
    {
        var sent = new TaskCompletionSource<bool>();
        if (!_queue.Writer.TryWrite((notification, sent))) sent.TrySetResult(false);
        return sent.Task;
    }

    // Continues on the caller's thread (the UI thread), like the rest of the app, so that logging is safe.
    private async Task RunAsync()
    {
        try
        {
            await foreach (var (note, sent) in _queue.Reader.ReadAllAsync(_stop.Token))
            {
                var ok = await TrySendAsync(note);
                sent.TrySetResult(ok);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task<bool> TrySendAsync(OverlayNotification note)
    {
        // A connection from before the program was restarted only shows that it is dead when used,
        // so a failed send is tried once more on a new one.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
                limit.CancelAfter(TimeSpan.FromSeconds(3));
                if (_socket?.State != WebSocketState.Open) await ConnectAsync(limit.Token);
                foreach (var message in _encode(note))
                    await _socket!.SendAsync(message, WebSocketMessageType.Text, true, limit.Token);
                _failing = false;
                return true;
            }
            catch (Exception e) when (e is WebSocketException or OperationCanceledException or IOException or InvalidOperationException)
            {
                _socket?.Dispose();
                _socket = null;
                if (_stop.IsCancellationRequested) return false;
            }
        }
        // Said once, not for every message.
        if (!_failing) _log($"Could not reach {_name}. Is it running?");
        _failing = true;
        return false;
    }

    private async Task ConnectAsync(CancellationToken ct)
    {
        _socket?.Dispose();
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("user-agent", "VRCDebugger");
        try { await socket.ConnectAsync(_address, ct); }
        catch { socket.Dispose(); throw; }
        _socket = socket;
        _ = DiscardIncomingAsync(socket);
    }

    /// <summary>The program may send messages back; reading them also notices when it closes.</summary>
    private async Task DiscardIncomingAsync(ClientWebSocket socket)
    {
        var buffer = new byte[4096];
        try
        {
            while (socket.State == WebSocketState.Open)
                if ((await socket.ReceiveAsync(buffer.AsMemory(), _stop.Token)).MessageType == WebSocketMessageType.Close) break;
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException) { }
        socket.Abort();
    }

    public async ValueTask DisposeAsync()
    {
        if (_stop.IsCancellationRequested) return;
        _queue.Writer.TryComplete();
        _stop.Cancel();
        await _worker;
        _socket?.Dispose();
        _socket = null;
    }
}
