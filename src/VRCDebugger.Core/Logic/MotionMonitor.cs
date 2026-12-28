using VRCDebugger.Storage;

namespace VRCDebugger.Logic;

/// <summary>Everything worked out for one moment of movement.</summary>
public sealed record MotionFrame
{
    public double Time { get; init; }          // seconds since the monitor was created
    public double? X { get; init; }            // VRChat's velocity is relative to the way you face:
    public double? Y { get; init; }            // X sideways, Y up, Z forward
    public double? Z { get; init; }
    public double? Reported { get; init; }     // VelocityMagnitude
    public double? Calculated { get; init; }   // from X, Y and Z
    public double? DeltaAbs { get; init; }
    public double? DeltaPercent { get; init; }
    public FrameClass Class { get; init; }
    public double GRaw { get; init; }
    public double G { get; init; }             // smoothed
    public GClass GClass { get; init; }
    public ElpeParts Elpe { get; init; }
    public double Curvature { get; init; }     // smoothed
    public CurveClass CurveClass { get; init; }
    /// <summary>True for filler added while nothing changed, so that graphs keep moving.</summary>
    public bool Held { get; init; }

    public double Speed => Reported ?? Calculated ?? 0;
    public double Kmh => Speed * Analysis.UnityToKmh;
    public double Horizontal => Math.Sqrt((X ?? 0) * (X ?? 0) + (Z ?? 0) * (Z ?? 0));
    public double Vertical => Y ?? 0;
}

/// <summary>
/// Puts VRChat's velocity parameters together into frames and keeps their history and peaks.
/// VRChat sends a parameter only when it changes, each in its own message and in no fixed order, so
/// messages arriving within a few milliseconds are treated as one frame and unchanged values are kept.
/// Use from one thread.
/// </summary>
public sealed class MotionMonitor
{
    private const double GroupSeconds = 0.004, HoldAfter = 0.1, HoldEvery = 0.05;
    /// <summary>A change after a quiet spell happened within one animator frame, not over the whole spell.</summary>
    private const double LongestStep = 0.1;
    /// <summary>How long the magnitude and X, Y, Z must disagree before it counts.</summary>
    private const double SettleSeconds = 0.15;
    /// <summary>Differences in units per second too small to matter, however large as a percentage.</summary>
    private const double SmallestDifference = 0.1;

    private readonly TimeProvider _time;
    private readonly long _start;
    private readonly Queue<MotionFrame> _history = new();
    private readonly Queue<double> _gWindow = new(), _curveWindow = new();
    private double? _x, _y, _z, _reported;
    private readonly HashSet<char> _pending = new();
    private double _pendingSince;
    private double? _lastSpeed;
    private double _lastTime;
    private (double, double, double)? _lastVector;
    private double? _airSince, _disagreeSince;
    private bool _unsettled;

    public DebuggerConfig Config { get; set; }
    public MotionFrame? Latest { get; private set; }
    public MotionFrame? Previous { get; private set; }
    /// <summary>Goes up whenever the history changes.</summary>
    public long Version { get; private set; }
    public double PeakKmh { get; private set; }
    public double PeakG { get; private set; }
    public double PeakHorizontalKmh { get; private set; }
    public double PeakClimbKmh { get; private set; }
    public double PeakFallKmh { get; private set; }
    public double LongestAirtime { get; private set; }
    public double InferredMaxSpeed { get; private set; } = Analysis.MaxReasonableSpeed;
    /// <summary>Raised for every real frame, for recording.</summary>
    public event Action<MotionFrame>? FrameAdded;

    public MotionMonitor(DebuggerConfig config, TimeProvider? time = null)
    {
        Config = config;
        _time = time ?? TimeProvider.System;
        _start = _time.GetTimestamp();
    }

    private double Now => _time.GetElapsedTime(_start).TotalSeconds;

    /// <summary>Seconds in the air so far, or 0 on the ground.</summary>
    public double Airtime => _airSince is { } since ? Now - since : 0;

    public IReadOnlyList<MotionFrame> History => _history.ToArray();

    /// <summary>Takes a parameter by name. Others than the velocity and Grounded ones are ignored.</summary>
    public void Feed(string parameter, object value)
    {
        if (parameter == "Grounded" && value is bool grounded)
        {
            if (grounded) { LongestAirtime = Math.Max(LongestAirtime, Airtime); _airSince = null; }
            else _airSince ??= Now;
            return;
        }
        var part = parameter switch
        {
            "VelocityX" => 'x', "VelocityY" => 'y', "VelocityZ" => 'z', "VelocityMagnitude" => 'm', _ => ' ',
        };
        if (part == ' ' || value is not (float or int)) return;
        var number = Convert.ToDouble(value);

        // A second value for the same part, or one that comes late, belongs to the next frame.
        if (_pending.Contains(part) || (_pending.Count > 0 && Now - _pendingSince >= GroupSeconds)) Complete();
        if (_pending.Count == 0) _pendingSince = Now;
        _pending.Add(part);
        switch (part)
        {
            case 'x': _x = number; break;
            case 'y': _y = number; break;
            case 'z': _z = number; break;
            default: _reported = number; break;
        }
    }

    /// <summary>Call regularly: finishes frames and fills quiet spells.</summary>
    public void Tick()
    {
        if (_pending.Count > 0 && Now - _pendingSince >= GroupSeconds) Complete();
        if (_airSince != null) LongestAirtime = Math.Max(LongestAirtime, Airtime);
        // Nothing more arrived to explain a disagreement: judge the values as they stand.
        if (_unsettled && _pending.Count == 0 && Now - _disagreeSince >= SettleSeconds)
        {
            _pendingSince = Now;
            Complete();
        }
        if (Latest is { } last && _pending.Count == 0 && Now - last.Time >= (last.Held ? HoldEvery : HoldAfter))
            Add(last with { Time = Now, GRaw = 0, G = 0, GClass = GClass.Ok, Held = true });
    }

    private void Complete()
    {
        _pending.Clear();
        var now = _pendingSince;
        double? x = _x, y = _y, z = _z, reported = _reported;
        // Standing still: components that never changed have never been sent.
        if (reported == 0) { x ??= 0; y ??= 0; z ??= 0; }

        var finite = new[] { x, y, z, reported }.All(v => v is not { } n || double.IsFinite(n));
        double? calculated = finite && x is { } a && y is { } b && z is { } c ? Math.Sqrt(a * a + b * b + c * c) : null;
        double? deltaAbs = null, deltaPercent = null;
        if (calculated is { } m && reported is { } r)
        {
            deltaAbs = Math.Abs(r - m);
            // Percentages of almost nothing mean nothing.
            deltaPercent = deltaAbs < SmallestDifference ? 0 : deltaAbs / Math.Max(m, 1e-9) * 100;
        }

        var frame = new MotionFrame
        {
            Time = now, X = x, Y = y, Z = z, Reported = reported, Calculated = calculated,
            DeltaAbs = deltaAbs, DeltaPercent = deltaPercent,
        };
        _unsettled = false;
        if (!finite)
        {
            _disagreeSince = null;
            Add(frame with { Class = FrameClass.Invalid });
            return;
        }

        var speed = frame.Speed;
        var teleport = _lastSpeed is { } before && Math.Abs(speed - before) > Config.TeleportThreshold;
        // VRChat sends each value in its own message, so a frame can mix new values with old ones.
        // A disagreement is only judged once it has lasted; until then the percentage is unknown.
        if (deltaPercent >= Config.DeltaWarnPercent)
        {
            _disagreeSince ??= now;
            if (now - _disagreeSince < SettleSeconds && !(teleport && deltaPercent <= 50))
            {
                _unsettled = true;
                deltaPercent = null;
                frame = frame with { DeltaPercent = null };
            }
        }
        else _disagreeSince = null;
        var kind = Analysis.Classify(reported, calculated, deltaPercent, x, y, z, teleport,
            Config.DeltaWarnPercent, Config.DeltaErrorPercent);

        var seconds = Math.Min(now - _lastTime, LongestStep);
        var gRaw = 0.0;
        if (_lastSpeed is { } last && seconds > 1e-4 && kind != FrameClass.Teleport)
            gRaw = Math.Abs(speed - last) / seconds / Analysis.StandardGravity;
        var g = Smooth(_gWindow, gRaw, 8);

        double? k = null;
        (double, double, double)? vector = x is { } vx && y is { } vy && z is { } vz ? (vx, vy, vz) : null;
        if (_lastVector is { } previous && vector is { } current) k = Analysis.Curvature(previous, current, seconds);
        var curvature = k is { } value ? Smooth(_curveWindow, value, 6) : 0;
        if (k == null) _curveWindow.Clear();

        _lastSpeed = speed;
        _lastTime = now;
        _lastVector = vector;

        if (kind is not (FrameClass.Invalid or FrameClass.OutOfPhysics or FrameClass.UnitMismatch)
            && speed > InferredMaxSpeed * 0.9)
            InferredMaxSpeed = Math.Max(InferredMaxSpeed, speed * 1.1);

        frame = frame with
        {
            Class = kind, GRaw = gRaw, G = g, GClass = Analysis.ClassifyG(g),
            Elpe = Analysis.Elpe(calculated, deltaPercent, g, kind, gRaw * Analysis.StandardGravity,
                InferredMaxSpeed, Config.DeltaErrorPercent),
            Curvature = curvature, CurveClass = Analysis.ClassifyCurvature(curvature),
        };

        PeakKmh = Math.Max(PeakKmh, frame.Kmh);
        PeakG = Math.Max(PeakG, g);
        PeakHorizontalKmh = Math.Max(PeakHorizontalKmh, frame.Horizontal * Analysis.UnityToKmh);
        PeakClimbKmh = Math.Max(PeakClimbKmh, frame.Vertical * Analysis.UnityToKmh);
        PeakFallKmh = Math.Max(PeakFallKmh, -frame.Vertical * Analysis.UnityToKmh);
        Add(frame);
    }

    private static double Smooth(Queue<double> window, double value, int size)
    {
        window.Enqueue(value);
        while (window.Count > size) window.Dequeue();
        return window.Average();
    }

    private void Add(MotionFrame frame)
    {
        if (!frame.Held) Previous = Latest;
        Latest = frame;
        _history.Enqueue(frame);
        while (_history.Count > 1 && (_history.Peek().Time < frame.Time - Config.HistorySeconds || _history.Count > 60000))
            _history.Dequeue();
        Version++;
        if (!frame.Held) FrameAdded?.Invoke(frame);
    }

    public void ResetPeaks()
    {
        PeakKmh = PeakG = PeakHorizontalKmh = PeakClimbKmh = PeakFallKmh = LongestAirtime = 0;
        if (_airSince != null) _airSince = Now;
        Version++;
    }

    public void Clear()
    {
        ResetPeaks();
        _history.Clear(); _gWindow.Clear(); _curveWindow.Clear(); _pending.Clear();
        _x = _y = _z = _reported = _lastSpeed = _airSince = _disagreeSince = null;
        _unsettled = false;
        _lastVector = null;
        Latest = Previous = null;
        InferredMaxSpeed = Analysis.MaxReasonableSpeed;
    }
}
