using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using VRCDebugger.Logic;

namespace VRCDebugger.Desktop;

/// <summary>
/// A small always-on-top window with the live numbers, meant to be pinned as a window overlay in XSOverlay
/// or OVR Toolkit. Fixed dark colours so that it stays readable over a bright world.
/// </summary>
public sealed class HudWindow : Window
{
    private readonly TextBlock _speed = Line(64, Brushes.White), _unit = Line(16, Brushes.Silver),
        _now = Line(22, Brushes.White), _peak = Line(18, Brushes.Silver);

    public HudWindow()
    {
        Title = "VRC Debugger HUD";
        Width = 340;
        Height = 240;
        MinWidth = 200;
        MinHeight = 140;
        Topmost = true;
        ThemeMode = ThemeMode.None;
        Background = new SolidColorBrush(Color.FromRgb(20, 20, 24));
        _unit.Text = "km/h";
        var panel = new StackPanel { Width = 320, Margin = new Thickness(10) };
        foreach (var line in new[] { _speed, _unit, _now, _peak }) panel.Children.Add(line);
        // Scales with the window, so it can be made as large as is comfortable to read.
        Content = new Viewbox { Child = panel };
    }

    private static TextBlock Line(double size, Brush brush) => new()
    {
        Text = "–", FontSize = size, Foreground = brush, TextAlignment = TextAlignment.Center,
        FontFamily = new FontFamily("Segoe UI"),
    };

    public void Show(MotionMonitor motion)
    {
        var f = motion.Latest;
        _speed.Text = f == null ? "–" : $"{f.Kmh:0.0}";
        _now.Text = f == null ? "waiting for VRChat"
            : $"{f.G:0.0} G    ↕ {f.Vertical * Analysis.UnityToKmh:0} km/h    air {motion.Airtime:0.0} s";
        _peak.Text = $"top {motion.PeakKmh:0.0} km/h    {motion.PeakG:0.0} G";
    }
}
