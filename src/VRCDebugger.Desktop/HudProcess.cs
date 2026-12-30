using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using VRCDebugger.Logic;

namespace VRCDebugger.Desktop;

/// <summary>
/// The main program's side of the HUD: this same program started again with --hud, fed through its standard
/// input. Closing that pipe, or this program ending in any way, closes the HUD.
/// </summary>
internal sealed class HudProcess : IDisposable
{
    public const string Argument = "--hud";

    private readonly Process _process;
    private Task _sending = Task.CompletedTask;

    /// <exception cref="Win32Exception">The program could not be started.</exception>
    public HudProcess()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
        };
        start.ArgumentList.Add(Argument);
        _process = Process.Start(start)!;
    }

    public bool IsRunning => !_process.HasExited;

    /// <summary>True once the HUD's window is open.</summary>
    public bool HasWindow
    {
        get
        {
            _process.Refresh();
            return IsRunning && _process.MainWindowHandle != 0;
        }
    }

    public void Send(HudData data)
    {
        // Never wait for the HUD: if it has not taken the last line yet, leave this one out.
        if (!_sending.IsCompleted || !IsRunning) return;
        _sending = Write(data.ToLine());
    }

    private async Task Write(string line)
    {
        try { await _process.StandardInput.WriteLineAsync(line); }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { } // the HUD was just closed
    }

    public void BringToFront()
    {
        if (!HasWindow) return;
        var window = _process.MainWindowHandle;
        if (IsIconic(window)) ShowWindow(window, 9); // SW_RESTORE
        SetForegroundWindow(window);
    }

    public void Dispose()
    {
        try { _process.StandardInput.Close(); }
        catch (IOException) { } // already gone
        _process.Dispose();
    }

    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
}
