using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VRCDebugger.Logic;
using VRCDebugger.Net;
using VRCDebugger.Storage;

namespace VRCDebugger.Desktop;

public partial class MainWindow : Window
{
    private static readonly IBrush SpeedBrush = Frozen(0, 153, 204), VerticalBrush = Frozen(39, 174, 96),
        GBrush = Frozen(230, 126, 0), GRawBrush = Frozen(230, 126, 0, 110), DeltaBrush = Frozen(155, 89, 182),
        ElpeBrush = Frozen(231, 76, 60), CurveBrush = Frozen(22, 160, 133);

    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly JsonFileStore<DebuggerConfig> _store;
    private readonly DebugSession _session;
    private readonly ObservableCollection<ParameterRow> _rows = new();
    private readonly ObservableCollection<ParameterRow> _shown = new();
    private long _listVersion = -1, _drawnVersion = -1;
    private int _ticks;
    private IReadOnlyList<MotionFrame>? _frozen;
    private CsvRecorder? _recorder;
    private string? _graphed;
    private NamePatterns _hidden = new("");
    private string _savedHidden = "";
    private readonly OverlayAlerts _alerts = new();
    private OverlayClient? _xsOverlay, _ovrToolkit;
    private HudProcess? _hud;
    private (ParameterSample[] Samples, double Now)? _paused;

    public MainWindow(string configPath)
    {
        InitializeComponent();
        _store = new JsonFileStore<DebuggerConfig>(configPath);
        DataPath.Text = configPath;
        var config = new DebuggerConfig();
        string? problem = null;
        try
        {
            config = _store.Load();
            if (config.Validate() is { Count: > 0 } errors) { problem = string.Join("\n", errors); config = new(); }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            problem = e.Message;
        }
        _session = new DebugSession(config);
        _session.Motion.FrameAdded += f => Notify(_alerts.ForFrame(_session.Config, f, _session.Motion.PeakKmh));
        _savedHidden = config.HiddenParameters ?? "";
        Parameters.ItemsSource = _shown;
        Activated += (_, _) => Classes.Set("inactive", false);
        Deactivated += (_, _) => Classes.Set("inactive", true);
        Hidden.Text = _savedHidden;
        _hidden = new NamePatterns(_savedHidden);
        FillSettings(config);
        VersionText.Text = $"VRC Debugger {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        Nav.SelectedIndex = 0;

        Loaded += (_, _) =>
        {
            _session.Start();
            _timer.Tick += (_, _) => Tick();
            _timer.Start();
            if (_session.Error != null) ShowError(_session.Error, retry: true);
            else if (problem != null) ShowError("The settings file was not used: " + problem, retry: false);
            if (App.SmokeTest) RunSmokeTest();
        };
        Closed += async (_, _) =>
        {
            _timer.Stop();
            SaveHidden();
            StopRecording();
            _hud?.Dispose();
            _session.Dispose();
            if (_xsOverlay != null) await _xsOverlay.DisposeAsync();
            if (_ovrToolkit != null) await _ovrToolkit.DisposeAsync();
        };
    }

    private void RunSmokeTest()
    {
        var failed = _session.Error != null;
        // Lay out every page once with some data in it, so that a broken style or binding shows up.
        _session.Handle(Osc.OscMessage.Create("/avatar/parameters/VelocityMagnitude", 5f));
        _session.Handle(Osc.OscMessage.Create("/avatar/parameters/VelocityY", 5f));
        for (var i = 0; i < Nav.Items.Count; i++)
        {
            Nav.SelectedIndex = i;
            Thread.Sleep(150);
            _session.Motion.Tick();
            _drawnVersion = -1;
            Tick();
            UpdateLayout();
        }
        OnShowHud(this, new RoutedEventArgs());
        // The HUD is a second process: wait for its window, feed it, and check that it survives that.
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (_hud is { IsRunning: true, HasWindow: false } && waited.Elapsed < TimeSpan.FromSeconds(30))
            Thread.Sleep(100);
        _hud?.Send(HudData.From(_session.Motion));
        Thread.Sleep(1000);
        if (_hud is not { HasWindow: true }) failed = true;
        Nav.SelectedIndex = 0;
        Tick();
        Parameters.SelectedItem = _shown.FirstOrDefault();
        UpdateLayout();
        if (!HistoryPanel.IsVisible) failed = true;
        Nav.SelectedIndex = 1;
        OnFreeze(this, new RoutedEventArgs());
        UpdateLayout();
        Dispatcher.UIThread.Post(() =>
        {
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                desktop.Shutdown(failed ? 1 : 0);
            // Without a desktop lifetime there is nothing to shut down, so fail rather than hang.
            else Environment.Exit(1);
        });
    }

    private static IBrush Frozen(byte r, byte g, byte b, byte a = 255) =>
        new Avalonia.Media.Immutable.ImmutableSolidColorBrush(Color.FromArgb(a, r, g, b));

    /// <summary>Makes the visible list match the filters, in name order, without losing the selection.</summary>
    private void RefreshList()
    {
        var wanted = _rows.Where(Matches).OrderBy(r => r.Name, StringComparer.CurrentCulture).ToList();
        var keep = wanted.ToHashSet();
        for (var i = _shown.Count - 1; i >= 0; i--)
            if (!keep.Contains(_shown[i])) _shown.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
            if (i >= _shown.Count || _shown[i] != wanted[i]) _shown.Insert(i, wanted[i]);
    }

    // ---- refreshing ----

    private void Tick()
    {
        _session.Motion.Tick();
        _ticks++;
        if (_ticks % 3 == 0)
        {
            if (_hud is { IsRunning: true }) _hud.Send(HudData.From(_session.Motion));
            Notify(_alerts.Readout(_session.Config, _session.Motion.Latest, _session.Now));
        }
        if (_ticks % 8 == 0 || _drawnVersion < 0) ShowStatus();
        switch (Nav.SelectedIndex)
        {
            case 0: ShowAvatar(); break;
            case 1 or 2:
                // Nothing to redraw while frozen, or while nothing is new.
                if (_frozen == null && _session.Motion.Version != _drawnVersion) ShowMotion();
                break;
        }
    }

    private void ShowStatus()
    {
        var age = _session.SecondsSinceMessage;
        Status.Text = _session.Error != null ? "Not listening"
            : (age == null ? "Waiting for VRChat" : age < 3 ? "Receiving" : $"Quiet for {age:0} s")
              + $"\nPort {_session.Config.ReceivePort}" + (_recorder == null ? "" : $"\nRecorded {_recorder.Rows} frames");
    }

    private void ShowAvatar()
    {
        var table = _session.Parameters;
        if (table.ListVersion != _listVersion)
        {
            _listVersion = table.ListVersion;
            _rows.Clear();
            foreach (var p in table.All) _rows.Add(new ParameterRow(p));
            RefreshList();
            Parameters.SelectedItem = _shown.FirstOrDefault(r => r.Name == _graphed);
        }
        else if (_ticks % 4 == 0)
        {
            var hidden = OnlyChanged.IsChecked == true && _rows.Any(r => r.Changes == 0 && r.Parameter.Changes > 0);
            foreach (var row in _rows) row.Update();
            if (hidden) RefreshList();
        }

        if (_graphed != null && _paused == null && _ticks % 3 == 0) ShowHistory();

        AvatarName.Text = table.AvatarName is { Length: > 0 } name ? name
            : table.AvatarId != null ? "Name not found" : "No avatar reported yet";
        AvatarId.Text = table.AvatarId ?? "Change avatar once, so that VRChat announces it.";
        CopyId.IsEnabled = table.AvatarId != null;

        static string Yes(double? v) => v is { } n ? n != 0 ? "Yes" : "No" : "–";
        EyeHeight.Text = table.Number("EyeHeightAsMeters") is { } h ? $"{h:0.00} m" : "–";
        Scale.Text = table.Number("ScaleFactor") is { } s ? $"×{s:0.##}" : "–";
        Mode.Text = table.Number("VRMode") is { } vr ? vr != 0 ? "VR" : "Desktop" : "–";
        Tracking.Text = table.Number("TrackingType") is { } t ? $"Type {t:0}" : "–";
        Grounded.Text = Yes(table.Number("Grounded"));
        Seated.Text = $"{Yes(table.Number("Seated"))} / {Yes(table.Number("InStation"))}";
        Upright.Text = table.Number("Upright") is { } u ? $"{u:P0}" : "–";
        Count.Text = _rows.Count.ToString();
        var left = _rows.Count(r => _hidden.Matches(r.Name));
        ListNote.Text = (left == 0 ? "" : $"{left} hidden by your list. ")
            + "Click a parameter to see how it changed over time; right-click to hide it.";
    }

    private bool Matches(ParameterRow row)
    {
        return !_hidden.Matches(row.Name)
            && (HideBuiltIn.IsChecked != true || !row.Parameter.BuiltIn)
            && (OnlyChanged.IsChecked != true || row.Changes > 0)
            && row.Name.Contains((Filter.Text ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private void OnFilter(object? sender, RoutedEventArgs e)
    {
        if (_session != null) RefreshList();
    }

    private void OnHiddenChanged(object? sender, TextChangedEventArgs e) => ApplyHidden();

    private void ApplyHidden()
    {
        if (_session == null) return;
        _session.Config.HiddenParameters = Hidden.Text ?? "";
        _hidden = new NamePatterns(Hidden.Text ?? "");
        RefreshList();
    }

    private void OnHiddenDone(object? sender, RoutedEventArgs e) => SaveHidden();

    private void OnHideSelected(object? sender, RoutedEventArgs e)
    {
        if (Parameters.SelectedItem is not ParameterRow row) return;
        if (row.Name == _graphed) OnCloseHistory(sender, e);
        Hidden.Text = NamePatterns.Add(Hidden.Text ?? "", row.Name);
        ApplyHidden(); // TextChanged arrives later
        SaveHidden();
    }

    private void SaveHidden()
    {
        if (Hidden.Text == _savedHidden) return;
        try
        {
            _store.Save(_session.Config);
            _savedHidden = Hidden.Text ?? "";
        }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not save the hide list: " + x.Message, retry: false);
        }
    }

    private async void OnCopyId(object? sender, RoutedEventArgs e)
    {
        try { await Clipboard!.SetTextAsync(_session.Parameters.AvatarId ?? ""); }
        catch (System.Runtime.InteropServices.COMException) { ShowError("The clipboard is busy. Try again.", retry: false); }
    }

    // ---- one parameter over time ----

    private void OnSelectParameter(object? sender, SelectionChangedEventArgs e)
    {
        // The list also loses its selection by filtering; the graph stays until it is closed.
        if (Parameters.SelectedItem is not ParameterRow row || row.Name == _graphed) return;
        _graphed = row.Name;
        _paused = null;
        PauseHistory.IsChecked = false;
        HistoryPanel.IsVisible = true;
        ShowHistory();
    }

    private void OnCloseHistory(object? sender, RoutedEventArgs e)
    {
        _graphed = null;
        _paused = null;
        Parameters.SelectedItem = null;
        HistoryPanel.IsVisible = false;
    }

    private void OnPauseHistory(object? sender, RoutedEventArgs e)
    {
        _paused = PauseHistory.IsChecked == true
            ? (_session.Parameters.Find(_graphed!)?.History.ToArray() ?? [], _session.Now)
            : null;
        ShowHistory();
    }

    private void OnRange(object? sender, SelectionChangedEventArgs e)
    {
        if (_session != null && _graphed != null) ShowHistory();
    }

    private void ShowHistory()
    {
        var parameter = _session.Parameters.Find(_graphed!);
        IReadOnlyCollection<ParameterSample> samples = _paused?.Samples ?? parameter?.History ?? [];
        var now = _paused?.Now ?? _session.Now;
        HistoryName.Text = _graphed;

        var seconds = double.Parse((string)((ComboBoxItem)Range.SelectedItem!).Tag!);
        if (seconds == 0) seconds = samples.Count == 0 ? 20 : Math.Max(1, now - samples.First().Time);

        // Text values cannot be drawn, so list the latest ones.
        var isText = samples.Count > 0 && samples.Last().Text != null;
        HistoryGraph.IsVisible = !isText;
        HistoryText.IsVisible = isText;
        if (isText)
        {
            HistoryStats.Text = "Text value: latest changes";
            HistoryText.Text = string.Join("\n",
                samples.TakeLast(6).Reverse().Select(s => $"{now - s.Time:0.0} s ago:  {s.Text}"));
            return;
        }

        var points = StepSeries.Build(samples, now, seconds);
        var values = points.Select(p => p.V).Where(double.IsFinite).ToArray();
        if (values.Length == 0)
        {
            HistoryStats.Text = "Nothing received yet. VRChat sends a value when it changes.";
            HistoryGraph.Show([], seconds);
            return;
        }
        double lowest = values.Min(), highest = values.Max();
        var bottom = Math.Min(0, lowest);
        var span = highest > bottom ? highest - bottom : 1;
        var received = samples.Count(s => s.Time >= now - seconds);
        HistoryStats.Text = $"Now {points[^1].V:0.####}   Lowest {lowest:0.####}   Highest {highest:0.####}   " +
                            $"{received} received in this time";
        HistoryGraph.Show([new GraphSeries(points, SpeedBrush)], seconds, null,
            bottom < 0 ? bottom - span * 0.08 : 0, bottom + span * 1.08);
    }

    /// <summary>Shows the newest frame, or while frozen the chosen one.</summary>
    private void ShowMotion()
    {
        var motion = _session.Motion;
        _drawnVersion = motion.Version;
        var frames = _frozen ?? motion.History;
        var index = _frozen != null ? (int)Math.Clamp(Scrub.Value, 0, Math.Max(0, frames.Count - 1)) : frames.Count - 1;
        var f = frames.Count > 0 ? frames[index] : null;
        var end = frames.Count > 0 ? frames[^1].Time : 0;
        double? cursor = _frozen != null && f != null ? f.Time - end : null;

        static string N(double? v, string format = "0.###") => v?.ToString(format) ?? "–";
        var units = _session.Config;
        var factor = SpeedUnits.Graph(units).Factor;
        string Kmh(double v) => SpeedUnits.Text(units, v / Analysis.UnityToKmh, separator: "\n");

        if (Nav.SelectedIndex == 1)
        {
            ShowNow(f);
            PeakSpeed.Text = Kmh(motion.PeakKmh);
            PeakG.Text = $"{motion.PeakG:0.#} G";
            PeakAcross.Text = Kmh(motion.PeakHorizontalKmh);
            PeakClimb.Text = Kmh(motion.PeakClimbKmh);
            PeakFall.Text = Kmh(motion.PeakFallKmh);
            Turn.Text = _session.Parameters.Number("AngularY") is { } a ? $"{a:0.##}" : "–";
            Air.Text = $"{motion.Airtime:0.0} s";
            LongestAir.Text = $"{motion.LongestAirtime:0.0} s";
            Xyz.Text = $"X {N(f?.X)}    Y {N(f?.Y)}    Z {N(f?.Z)}    (sideways, up, forward)";
            Graph(SpeedGraph, frames, end, cursor, null, null, null, (x => x.Speed * factor, SpeedBrush, 1.8));
            Graph(VerticalGraph, frames, end, cursor, null, VerticalFloor(frames, factor), null,
                (x => x.Vertical * factor, VerticalBrush, 1.8));
            Graph(GGraph, frames, end, cursor, [Analysis.HumanG, Analysis.SimulationG], null, null,
                (x => x.GRaw, GRawBrush, 1), (x => x.G, GBrush, 1.8));
            return;
        }

        var config = _session.Config;
        FrameBadge.Text = f == null ? "–" : Words(f.Class.ToString());
        Paint(FrameBadge, f?.Class switch
        {
            null => -1, FrameClass.Ok => 0, FrameClass.Warn => 1, _ => 2,
        });
        GBadge.Text = f == null ? "–" : Words(f.GClass.ToString());
        Paint(GBadge, f == null ? -1 : (int)f.GClass);
        CurveBadge.Text = f == null ? "–" : Words(f.CurveClass.ToString());
        Paint(CurveBadge, f?.CurveClass switch
        {
            null => -1, CurveClass.StraightOrGentle => 0, CurveClass.ModerateTurn or CurveClass.AggressiveTurn => 1, _ => 2,
        });
        Reported.Text = N(f?.Reported, "0.####");
        Calculated.Text = N(f?.Calculated, "0.####");
        Delta.Text = N(f?.DeltaAbs, "0.####");
        DeltaPct.Text = f?.DeltaPercent is { } p ? $"{p:0.##} %" : "–";
        var previous = _frozen == null ? motion.Previous : index > 0 ? frames[index - 1] : null;
        Trend.Text = f?.DeltaPercent is { } now && previous?.DeltaPercent is { } before
            ? now - before > 0.1 ? "↑ rising" : now - before < -0.1 ? "↓ falling" : "→ stable"
            : "–";
        Score.Text = f == null ? "–" : $"{f.Elpe.Score:0.000}  {Analysis.ElpeLabel(f.Elpe.Score)}";
        ScoreParts.Text = f == null ? "" :
            $"Speed {f.Elpe.Velocity:0.00}   Difference {f.Elpe.Delta:0.00}   G {f.Elpe.G:0.00}   " +
            $"Teleport {f.Elpe.Teleport:0.00}   Unit mismatch {f.Elpe.Unit:0.00}   Noise {f.Elpe.Noise:0.00}\n" +
            $"Highest speed assumed: {motion.InferredMaxSpeed:0} units per second";
        Graph(DeltaGraph, frames, end, cursor, [config.DeltaWarnPercent, config.DeltaErrorPercent], null, null,
            (x => x.DeltaPercent ?? 0, DeltaBrush, 1.6));
        Graph(ElpeGraph, frames, end, cursor, [0.3, 0.6, 0.85], 0, 1, (x => x.Elpe.Score, ElpeBrush, 1.6));
        Graph(CurveGraph, frames, end, cursor, [0.05, 0.15, 0.3, 0.6], null, null, (x => x.Curvature, CurveBrush, 1.6));
    }

    private void ShowNow(MotionFrame? f)
    {
        Kmh.Text = f == null ? "–" : $"{f.Kmh:0.0}";
        Mph.Text = f == null ? "–" : $"{f.Speed * SpeedUnits.UnityToMph:0.0}";
        Raw.Text = f == null ? "–" : $"{f.Speed:0.00}";
        GNow.Text = f == null ? "–" : $"{f.G:0.00}";
        Across.Text = f == null ? "–" : SpeedUnits.Text(_session.Config, f.Horizontal, separator: "\n");
        UpDown.Text = f == null ? "–" : SpeedUnits.Text(_session.Config, f.Vertical, separator: "\n");
    }

    private static double? VerticalFloor(IReadOnlyList<MotionFrame> frames, double factor) =>
        frames.Count == 0 ? null : Math.Min(0, frames.Min(f => f.Vertical) * factor * 1.08);

    private void Graph(GraphView graph, IReadOnlyList<MotionFrame> frames, double end, double? cursor, double[]? guides,
        double? min, double? max, params (Func<MotionFrame, double> Value, IBrush Brush, double Thickness)[] lines) =>
        graph.Show(lines.Select(l => new GraphSeries(
                frames.Select(f => (f.Time - end, l.Value(f))).ToArray(), l.Brush, l.Thickness)).ToArray(),
            _session.Config.HistorySeconds, guides, min, max, cursor);

    private static string Words(string name) =>
        string.Concat(name.Select((c, i) => i > 0 && char.IsUpper(c) ? " " + char.ToLower(c) : c.ToString()));

    private void Paint(TextBlock badge, int level)
    {
        if (level < 0) badge.ClearValue(TextBlock.ForegroundProperty);
        else badge.Foreground = level switch { 0 => VerticalBrush, 1 => GBrush, _ => ElpeBrush };
    }

    // ---- freeze, record, clear ----

    private void OnFreeze(object? sender, RoutedEventArgs e)
    {
        if (_frozen == null)
        {
            // A copy, so that new data cannot push the frames being looked at out of the history.
            var frames = _session.Motion.History;
            if (frames.Count == 0) return;
            Scrub.Maximum = frames.Count - 1;
            Scrub.Value = frames.Count - 1;
            _frozen = frames;
            FreezeButton.Content = "Resume";
            Scrub.IsEnabled = true;
            Inspect.IsVisible = true;
            ShowInspect();
            ShowMotion();
        }
        else Resume();
    }

    private void Resume()
    {
        _frozen = null;
        FreezeButton.Content = "Freeze";
        Scrub.IsEnabled = false;
        Inspect.IsVisible = false;
        _drawnVersion = -1;
    }

    private void OnScrub(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_frozen == null) return;
        ShowInspect();
        ShowMotion();
    }

    private void ShowInspect()
    {
        var i = (int)Math.Clamp(Scrub.Value, 0, _frozen!.Count - 1);
        Inspect.Text = $"Frame {i + 1} of {_frozen.Count}, {_frozen[^1].Time - _frozen[i].Time:0.000} s before the freeze" +
                       (_frozen[i].Held ? " (no change from VRChat)" : "") + ". Use the arrow keys to step.";
    }

    private async void OnRecord(object? sender, RoutedEventArgs e)
    {
        if (_recorder != null) { StopRecording(); return; }
        var picked = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = $"vrc-motion-{DateTime.Now:yyyyMMdd-HHmmss}.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType("CSV files") { Patterns = ["*.csv"] }],
        });
        if (picked?.TryGetLocalPath() is not { } fileName || _recorder != null) return;
        try { _recorder = new CsvRecorder(fileName); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not record: " + x.Message, retry: false);
            return;
        }
        _session.Motion.FrameAdded += WriteFrame;
        RecordButton.Content = "Stop recording";
    }

    private void WriteFrame(MotionFrame frame)
    {
        try { _recorder?.Write(frame); }
        catch (IOException x) { StopRecording(); ShowError("Recording stopped: " + x.Message, retry: false); }
    }

    private void StopRecording()
    {
        _session.Motion.FrameAdded -= WriteFrame;
        var recorder = _recorder;
        _recorder = null;
        try { recorder?.Dispose(); }
        catch (IOException x) { ShowError("The recording may be incomplete: " + x.Message, retry: false); }
        RecordButton.Content = "Record to CSV…";
    }

    private void OnResetPeaks(object? sender, RoutedEventArgs e) => _session.Motion.ResetPeaks();

    private void OnClear(object? sender, RoutedEventArgs e)
    {
        Resume();
        _paused = null;
        PauseHistory.IsChecked = false;
        _session.Clear();
        _listVersion = -1;
    }

    // ---- the headset ----

    private void Notify(OverlayNotification? note)
    {
        if (note == null) return;
        var config = _session.Config;
        if (config.XsOverlayEnabled)
            _ = (_xsOverlay ??= new OverlayClient("XSOverlay", Overlays.XsOverlayAddress,
                n => Overlays.XsOverlay(n, sound: false), Report)).Send(note);
        if (config.OvrToolkitEnabled)
            _ = (_ovrToolkit ??= new OverlayClient("OVR Toolkit", Overlays.OvrToolkitAddress,
                n => Overlays.OvrToolkit(n, _session.Config.OvrToolkitWrist), Report)).Send(note);
    }

    private void Report(string problem) => ShowError(problem, retry: false);

    /// <summary>Tries the programs ticked on the page, saved or not.</summary>
    private async void OnTestOverlay(object? sender, RoutedEventArgs e)
    {
        var note = new OverlayNotification("VRC Debugger", "This is a test pop-up.");
        var results = new List<string>();
        var allSent = true;
        async Task Try(string name, string address, Func<OverlayNotification, IEnumerable<byte[]>> encode)
        {
            await using var client = new OverlayClient(name, address, encode);
            var sent = await client.Send(note);
            allSent &= sent;
            results.Add(sent ? $"Sent to {name}." : $"Could not reach {name}. Is it running?");
        }
        var wrist = OvrWrist.IsChecked == true;
        if (XsOn.IsChecked == true)
            await Try("XSOverlay", Overlays.XsOverlayAddress, n => Overlays.XsOverlay(n, sound: false));
        if (OvrOn.IsChecked == true)
            await Try("OVR Toolkit", Overlays.OvrToolkitAddress, n => Overlays.OvrToolkit(n, wrist));
        if (results.Count == 0) ShowError("Tick XSOverlay or OVR Toolkit first.", retry: false);
        else ShowInfo(string.Join("\n", results),
            allSent ? "#3FA34D" : "#E5484D", retry: false);
    }

    private void OnShowHud(object? sender, RoutedEventArgs e)
    {
        if (_hud is { IsRunning: true })
        {
            _hud.BringToFront();
            return;
        }
        _hud?.Dispose();
        _hud = null;
        try
        {
            _hud = new HudProcess();
            _hud.Send(HudData.From(_session.Motion));
        }
        catch (System.ComponentModel.Win32Exception x) { ShowError("Could not open the HUD: " + x.Message, retry: false); }
    }

    // ---- settings, pages, messages ----

    private void FillSettings(DebuggerConfig c)
    {
        Address.Text = c.ReceiveAddress;
        Port.Text = c.ReceivePort.ToString();
        Seconds.Text = c.HistorySeconds.ToString();
        Warn.Text = c.DeltaWarnPercent.ToString();
        Error.Text = c.DeltaErrorPercent.ToString();
        Teleport.Text = c.TeleportThreshold.ToString();
        XsOn.IsChecked = c.XsOverlayEnabled;
        OvrOn.IsChecked = c.OvrToolkitEnabled;
        OvrWrist.IsChecked = c.OvrToolkitWrist;
        Peaks.IsChecked = c.OverlayPeaks;
        Anomalies.IsChecked = c.OverlayAnomalies;
        SpeedEvery.Text = c.OverlaySpeedSeconds.ToString();
        KmhOn.IsChecked = c.ShowKmh;
        MsOn.IsChecked = c.ShowMetresPerSecond;
        MphOn.IsChecked = c.ShowMph;
        ApplyUnits(c);
    }

    /// <summary>Titles and cards that depend on the chosen speed units.</summary>
    private void ApplyUnits(DebuggerConfig c)
    {
        var unit = SpeedUnits.Graph(c).Name;
        KmhCard.IsVisible = c.ShowKmh;
        MphCard.IsVisible = c.ShowMph;
        // One column for each card shown: the second speed card and G are always there.
        SpeedCards.Columns = 2 + (c.ShowKmh ? 1 : 0) + (c.ShowMph ? 1 : 0);
        RawTitle.Text = c.ShowMetresPerSecond ? "Speed (m/s)" : "Units per second";
        SpeedTitle.Text = $"Speed ({unit})";
        VerticalTitle.Text = $"Up and down ({unit})";
        Avalonia.Automation.AutomationProperties.SetName(SpeedGraph, SpeedTitle.Text);
        Avalonia.Automation.AutomationProperties.SetName(VerticalGraph, VerticalTitle.Text);
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        // Anything that is not a number becomes -1, which validation rejects with a readable message.
        static int Whole(TextBox box) => int.TryParse((box.Text ?? "").Trim(), out var n) ? n : -1;
        static double Number(TextBox box) => double.TryParse((box.Text ?? "").Trim(), out var n) ? n : -1;
        var config = new DebuggerConfig
        {
            ReceiveAddress = (Address.Text ?? "").Trim(), ReceivePort = Whole(Port), HistorySeconds = Whole(Seconds),
            DeltaWarnPercent = Number(Warn), DeltaErrorPercent = Number(Error), TeleportThreshold = Number(Teleport),
            HiddenParameters = Hidden.Text ?? "",
            XsOverlayEnabled = XsOn.IsChecked == true, OvrToolkitEnabled = OvrOn.IsChecked == true,
            OvrToolkitWrist = OvrWrist.IsChecked == true, OverlayPeaks = Peaks.IsChecked == true,
            OverlayAnomalies = Anomalies.IsChecked == true, OverlaySpeedSeconds = Whole(SpeedEvery),
            ShowKmh = KmhOn.IsChecked == true, ShowMetresPerSecond = MsOn.IsChecked == true,
            ShowMph = MphOn.IsChecked == true,
        };
        if (config.Validate() is { Count: > 0 } errors) { ShowError(string.Join("\n", errors), retry: false); return; }
        _session.Start(config);
        ApplyUnits(config);
        try { _store.Save(config); }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException)
        {
            ShowError("Could not save: " + x.Message, retry: false);
            return;
        }
        if (_session.Error != null) ShowError(_session.Error, retry: true);
        else ShowInfo("Settings saved.", "#3FA34D", retry: false);
    }

    private void OnNavigate(object? sender, SelectionChangedEventArgs e)
    {
        if (AboutPage == null) return; // XAML still loading
        Control[] pages = [AvatarPage, SpeedPage, DiagnosticsPage, SettingsPage, AboutPage];
        for (var i = 0; i < pages.Length; i++)
            pages[i].IsVisible = i == Nav.SelectedIndex;
        FreezeBar.IsVisible = Nav.SelectedIndex is 1 or 2;
        _drawnVersion = -1;
        // A frozen recording is not redrawn by the timer, so draw the page just opened.
        if (_frozen != null && Nav.SelectedIndex is 1 or 2) ShowMotion();
    }

    public void ShowError(string text, bool retry) => ShowInfo(text, "#E5484D", retry);

    private void ShowInfo(string text, string brush, bool retry)
    {
        InfoText.Text = text;
        InfoBar.Background = new SolidColorBrush(Color.Parse(brush), 0.18);
        RetryButton.IsVisible = retry;
        InfoBar.IsVisible = true;
    }

    private void OnDismiss(object? sender, RoutedEventArgs e) => InfoBar.IsVisible = false;

    private void OnRetry(object? sender, RoutedEventArgs e)
    {
        _session.Start();
        if (_session.Error != null) ShowError(_session.Error, retry: true);
        else InfoBar.IsVisible = false;
    }
}
