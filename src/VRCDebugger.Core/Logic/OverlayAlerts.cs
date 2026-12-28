using VRCDebugger.Net;
using VRCDebugger.Storage;

namespace VRCDebugger.Logic;

/// <summary>Decides when a pop-up in the headset is worth it, without flooding the wearer.</summary>
public sealed class OverlayAlerts
{
    private const double PeakGap = 5, AnomalyGap = 10;
    private double _announced, _lastPeak = double.NegativeInfinity, _lastAnomaly = double.NegativeInfinity,
        _lastReadout = double.NegativeInfinity;

    /// <summary>Call for every new frame: strange readings and new speed records.</summary>
    public OverlayNotification? ForFrame(DebuggerConfig config, MotionFrame frame, double peakKmh)
    {
        // Peaks were reset.
        if (peakKmh < _announced) _announced = peakKmh;

        var strange = frame.Class is FrameClass.Teleport or FrameClass.OutOfPhysics or FrameClass.Invalid
            || frame.GClass != GClass.Ok;
        if (config.OverlayAnomalies && strange && frame.Time - _lastAnomaly >= AnomalyGap)
        {
            _lastAnomaly = frame.Time;
            var what = frame.Class is FrameClass.Ok or FrameClass.Warn or FrameClass.Error
                ? "G spike" : frame.Class.ToString();
            return new OverlayNotification("Check: " + what, $"{SpeedUnits.Text(config, frame.Speed, "0")}   {frame.G:0.#} G");
        }

        // A record has to be clearly higher than the one last shown.
        if (config.OverlayPeaks && peakKmh >= Math.Max(10, _announced * 1.1) && frame.Time - _lastPeak >= PeakGap)
        {
            (_announced, _lastPeak) = (peakKmh, frame.Time);
            return new OverlayNotification("New top speed", SpeedUnits.Text(config, peakKmh / Analysis.UnityToKmh));
        }
        return null;
    }

    /// <summary>Call regularly with the newest frame: the periodic speed readout.</summary>
    public OverlayNotification? Readout(DebuggerConfig config, MotionFrame? frame, double now)
    {
        if (config.OverlaySpeedSeconds <= 0 || frame == null || frame.Kmh < 1) return null;
        if (now - _lastReadout < config.OverlaySpeedSeconds) return null;
        _lastReadout = now;
        return new OverlayNotification(SpeedUnits.Text(config, frame.Speed),
            $"{frame.G:0.##} G   up/down {SpeedUnits.Text(config, frame.Vertical, separator: " / ")}", Notable: false);
    }
}
