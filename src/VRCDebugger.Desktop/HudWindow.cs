using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VRCDebugger.Logic;

namespace VRCDebugger.Desktop;

/// <summary>
/// A small always-on-top window with the live numbers, meant to be pinned as a window overlay in XSOverlay
/// or OVR Toolkit. Fixed dark colours so that it stays readable over a bright world.
/// </summary>
public sealed class HudWindow : Window
{
    private readonly TextBlock _speed = Line(64, Brushes.White), _unit = Line(16, Brushes.Silver),
        _others = Line(22, Brushes.White), _now = Line(22, Brushes.White), _peak = Line(18, Brushes.Silver);

    /// <summary>How many clicks the big number is past the first chosen unit.</summary>
    private int _clicks;
    private MotionMonitor? _motion;

    public HudWindow()
    {
        Title = "VRC Debugger HUD";
        Width = 340;
        Height = 240;
        MinWidth = 200;
        MinHeight = 140;
        Topmost = true;
        // A click anywhere changes the unit of the big number.
        Cursor = new Cursor(StandardCursorType.Hand);
        PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || _motion == null) return;
            _clicks++;
            Show(_motion);
        };
        Background = new SolidColorBrush(Color.FromRgb(20, 20, 24));
        var panel = new StackPanel { Width = 320, Margin = new Thickness(10) };
        foreach (var line in new[] { _speed, _unit, _others, _now, _peak }) panel.Children.Add(line);
        // Scales with the window, so it can be made as large as is comfortable to read.
        Content = new Viewbox { Child = panel };
    }

    private static TextBlock Line(double size, IBrush brush) => new()
    {
        Text = "–", FontSize = size, Foreground = brush, TextAlignment = TextAlignment.Center,
        FontFamily = new FontFamily("Segoe UI"),
    };

    public void Show(MotionMonitor motion)
    {
        var config = motion.Config;
        _motion = motion;
        var units = new List<(double Factor, string Name)>(3);
        if (config.ShowKmh) units.Add((Analysis.UnityToKmh, "km/h"));
        if (config.ShowMetresPerSecond) units.Add((1, "m/s"));
        if (config.ShowMph) units.Add((SpeedUnits.UnityToMph, "mph"));
        var (factor, unit) = units[_clicks % units.Count];
        var f = motion.Latest;
        _speed.Text = f == null ? "–" : $"{f.Speed * factor:0.0}";
        // The big number's unit, then the same speed in any other chosen units.
        var others = config.Clone();
        if (unit == "km/h") others.ShowKmh = false;
        else if (unit == "m/s") others.ShowMetresPerSecond = false;
        else others.ShowMph = false;
        var rest = f == null ? "" : SpeedUnits.Text(others, f.Speed, "0.0", "    ");
        _unit.Text = unit;
        _others.Text = rest;
        _others.IsVisible = rest.Length > 0;
        _now.Text = f == null ? "waiting for VRChat"
            : $"{f.G:0.0} G    ↕ {f.Vertical * factor:0} {unit}    air {motion.Airtime:0.0} s";
        _peak.Text = $"top {motion.PeakKmh / Analysis.UnityToKmh * factor:0.0} {unit}    {motion.PeakG:0.0} G";
    }
}
