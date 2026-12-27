using System.Net;
using System.Net.Sockets;
using VRCDebugger.Logic;
using VRCDebugger.Osc;
using VRCDebugger.Storage;

namespace VRCDebugger;

/// <summary>
/// Listens for OSC and feeds the movement monitor and the parameter table. It only listens: nothing is
/// ever sent to VRChat. Use from one thread; receiving continues on that thread (the UI thread).
/// </summary>
public sealed class DebugSession : IDisposable
{
    private readonly string _avatarRoot;
    private readonly TimeProvider _time;
    private UdpClient? _socket;
    private readonly long _started;
    private long _lastMessage;

    public DebuggerConfig Config { get; private set; }
    public MotionMonitor Motion { get; }
    public ParameterTable Parameters { get; } = new();
    public long Messages { get; private set; }
    /// <summary>Why nothing can be received, or null.</summary>
    public string? Error { get; private set; }
    public double? SecondsSinceMessage => Messages == 0 ? null : _time.GetElapsedTime(_lastMessage).TotalSeconds;

    public DebugSession(DebuggerConfig config, string? avatarRoot = null, TimeProvider? time = null)
    {
        Config = config;
        _avatarRoot = avatarRoot ?? AvatarOscConfig.DefaultRoot;
        _time = time ?? TimeProvider.System;
        Motion = new MotionMonitor(config, _time);
        _started = _time.GetTimestamp();
    }

    /// <summary>Seconds since the session was created; the clock of the parameter histories.</summary>
    public double Now => _time.GetElapsedTime(_started).TotalSeconds;

    /// <summary>Starts, or restarts with new settings.</summary>
    public void Start(DebuggerConfig? config = null)
    {
        if (config != null) Config = Motion.Config = config;
        Stop();
        Error = null;
        try { _socket = new UdpClient(new IPEndPoint(IPAddress.Parse(Config.ReceiveAddress), Config.ReceivePort)); }
        catch (Exception e) when (e is SocketException or FormatException)
        {
            Error = e is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }
                ? $"Port {Config.ReceivePort} is already in use. Close the program using it, or choose another port."
                : $"Cannot listen on {Config.ReceiveAddress}:{Config.ReceivePort}: {e.Message}";
            return;
        }
        _ = ReceiveAsync(_socket);
    }

    public void Stop()
    {
        _socket?.Dispose();
        _socket = null;
    }

    private async Task ReceiveAsync(UdpClient socket)
    {
        while (_socket == socket)
        {
            UdpReceiveResult packet;
            try { packet = await socket.ReceiveAsync(); }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) when (_socket == socket) { continue; }
            catch (SocketException) { return; }
            foreach (var message in OscCodec.Decode(packet.Buffer)) Handle(message);
        }
    }

    public void Handle(OscMessage message)
    {
        Messages++;
        _lastMessage = _time.GetTimestamp();
        if (message.Arguments.Count == 0) return;
        var value = message.Arguments[0];
        if (message.Address == "/avatar/change" && value is string id)
        {
            Parameters.ChangeAvatar(id, AvatarOscConfig.Find(_avatarRoot, id));
            return;
        }
        if (!message.Address.StartsWith(ParameterTable.Prefix, StringComparison.Ordinal)) return;
        var name = message.Address[ParameterTable.Prefix.Length..];
        Parameters.Set(name, value, Now);
        Motion.Feed(name, value);
    }

    /// <summary>Forgets the recorded movement and parameters.</summary>
    public void Clear()
    {
        Motion.Clear();
        var id = Parameters.AvatarId;
        if (id == null) Parameters.Clear();
        else Parameters.ChangeAvatar(id, AvatarOscConfig.Find(_avatarRoot, id));
    }

    public void Dispose() => Stop();
}
