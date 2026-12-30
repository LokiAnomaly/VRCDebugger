using System.Net.Sockets;
using VRCDebugger;
using VRCDebugger.Logic;
using VRCDebugger.Osc;
using VRCDebugger.Storage;

// Dependency-free test runner. Exit code 1 on any failure.
int passed = 0, failed = 0;
async Task Test(string name, Func<Task> body)
{
    try { await body(); passed++; Console.WriteLine($"PASS  {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL  {name}: {e.Message}"); }
}
Task Run(string name, Action body) => Test(name, () => { body(); return Task.CompletedTask; });
void Eq<T>(T expected, T actual, string what = "") { if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new Exception($"{what} expected <{expected}> but was <{actual}>"); }
void Near(double expected, double actual, string what = "") { if (Math.Abs(expected - actual) > 1e-6) throw new Exception($"{what} expected <{expected}> but was <{actual}>"); }
void True(bool cond, string what) { if (!cond) throw new Exception(what); }

await Run("Parts arriving together, in any order, make one frame", () =>
{
    var time = new ManualTime();
    var m = new MotionMonitor(new DebuggerConfig(), time);
    m.Feed("VelocityMagnitude", 13f); m.Feed("VelocityZ", 12f); m.Feed("VelocityX", 3f); m.Feed("VelocityY", 4f);
    time.Seconds += 0.01; m.Tick();
    Eq(1, m.History.Count);
    Near(13, m.Latest!.Calculated!.Value);
    Eq(FrameClass.Ok, m.Latest.Class);
    Near(Math.Sqrt(153), m.Latest.Horizontal, "horizontal");
    Near(13 * 3.6, m.PeakKmh);
    Near(4 * 3.6, m.PeakClimbKmh);
});

await Run("Unchanged values are kept; a turn at constant speed still makes a frame", () =>
{
    var time = new ManualTime();
    var m = new MotionMonitor(new DebuggerConfig(), time);
    m.Feed("VelocityMagnitude", 5f); m.Feed("VelocityX", 0f); m.Feed("VelocityY", 0f); m.Feed("VelocityZ", 5f);
    time.Seconds += 0.02;
    m.Feed("VelocityX", 3f); m.Feed("VelocityZ", 4f);
    time.Seconds += 0.02; m.Tick();
    var last = m.Latest!;
    Eq(FrameClass.Ok, last.Class); Near(5, last.Speed); Near(0, last.G, "speed did not change");
    True(last.Curvature > 0 && last.CurveClass == CurveClass.ExtremeManeuver || last.Curvature > 0, "turned");
});

await Run("G comes from the change in speed; a quiet spell does not dilute it", () =>
{
    var time = new ManualTime();
    var m = new MotionMonitor(new DebuggerConfig(), time);
    m.Feed("VelocityMagnitude", 0f);
    time.Seconds += 30; m.Feed("VelocityMagnitude", 9.80665f);
    time.Seconds += 0.01; m.Tick();
    True(Math.Abs(m.Latest!.GRaw - 10) < 1e-4, $"1 g.s over 0.1 s, was {m.Latest.GRaw}");
});

await Run("Quiet spells are filled so graphs keep moving; old frames drop off", () =>
{
    var time = new ManualTime();
    var m = new MotionMonitor(new DebuggerConfig { HistorySeconds = 5 }, time);
    var real = 0;
    m.FrameAdded += _ => real++;
    m.Feed("VelocityMagnitude", 2f);
    for (var i = 0; i < 1000; i++) { time.Seconds += 0.02; m.Tick(); }
    Eq(1, real, "only one real frame");
    True(m.Latest!.Held && m.Latest.Speed == 2, "held value");
    True(m.History[^1].Time - m.History[0].Time <= 5.001, "trimmed");
});

await Run("Checks: mismatch, teleport, out of physics, invalid", () =>
{
    Eq(FrameClass.Warn, Analysis.Classify(103, 100, 3, 0, 0, 100, false));
    Eq(FrameClass.Error, Analysis.Classify(120, 100, 20, 0, 0, 100, false));
    Eq(FrameClass.UnitMismatch, Analysis.Classify(200, 100, 100, 0, 0, 100, false));
    Eq(FrameClass.Teleport, Analysis.Classify(120, 100, 20, 0, 0, 100, true));
    Eq(FrameClass.OutOfPhysics, Analysis.Classify(3000, 3000, 0, 0, 0, 3000, false));
    Eq(FrameClass.Invalid, Analysis.Classify(double.NaN, null, null, 0, 0, 0, false));
    Eq(GClass.NonPhysical, Analysis.ClassifyG(1001));
    var m = new MotionMonitor(new DebuggerConfig(), new ManualTime());
    m.Feed("VelocityMagnitude", float.PositiveInfinity); m.Feed("VelocityMagnitude", 1f);
    Eq(FrameClass.Invalid, m.Latest!.Class);
});

await Run("A mismatch counts only when it lasts", () =>
{
    var time = new ManualTime();
    var m = new MotionMonitor(new DebuggerConfig(), time);
    void Step(double s) { time.Seconds += s; m.Tick(); }
    m.Feed("VelocityMagnitude", 0f); Step(0.02);
    m.Feed("VelocityX", 0f); m.Feed("VelocityY", 0f); m.Feed("VelocityZ", 0.9f); Step(0.02);
    Eq(FrameClass.Ok, m.Latest!.Class, "magnitude still to come");
    m.Feed("VelocityMagnitude", 0.9f); Step(0.02);
    Eq(FrameClass.Ok, m.Latest!.Class);
    Step(0.3);
    Eq(FrameClass.Ok, m.Latest!.Class, "settled");
    m.Feed("VelocityMagnitude", 5f); Step(0.02); Step(0.2);
    Eq(FrameClass.UnitMismatch, m.Latest!.Class, "lasting");
});

await Run("Airtime follows Grounded", () =>
{
    var time = new ManualTime();
    var m = new MotionMonitor(new DebuggerConfig(), time);
    m.Feed("Grounded", false); time.Seconds += 4; m.Tick();
    Near(4, m.Airtime);
    m.Feed("Grounded", true);
    Near(0, m.Airtime); Near(4, m.LongestAirtime);
});

await Run("Avatar file fills the parameter list; a new avatar starts afresh", () =>
{
    var root = Directory.CreateTempSubdirectory().FullName;
    var folder = Directory.CreateDirectory(Path.Combine(root, "usr_1", "Avatars")).FullName;
    File.WriteAllText(Path.Combine(folder, "avtr_a.json"), """
        {"name":"Flyer","parameters":[
          {"name":"Wings","input":{"address":"/avatar/parameters/Wings","type":"Bool"},"output":{"address":"/avatar/parameters/Wings","type":"Bool"}},
          {"name":"VelocityY","output":{"address":"/avatar/parameters/VelocityY","type":"Float"}}]}
        """);
    using var session = new DebugSession(new DebuggerConfig(), root);
    session.Handle(OscMessage.Create("/avatar/parameters/Old", true));
    session.Handle(OscMessage.Create("/avatar/change", "avtr_a"));
    Eq("Flyer", session.Parameters.AvatarName);
    Eq(2, session.Parameters.All.Count);
    True(session.Parameters.Find("Wings")!.Writable, "writable");
    True(session.Parameters.Find("VelocityY")!.BuiltIn, "built in");
    Eq("–", session.Parameters.Find("Wings")!.Text);
    session.Handle(OscMessage.Create("/avatar/parameters/Wings", true));
    Eq("true", session.Parameters.Find("Wings")!.Text);
    Eq(null, AvatarOscConfig.Find(root, "../usr_1"), "no paths as IDs");
});

await Test("Receives over UDP, and reports a port that is taken", async () =>
{
    var config = new DebuggerConfig { ReceivePort = 19206 };
    using var session = new DebugSession(config);
    session.Start();
    Eq(null, session.Error);
    using var sender = new UdpClient();
    var bytes = OscCodec.Encode(OscMessage.Create("/avatar/parameters/VelocityMagnitude", 7f));
    await sender.SendAsync(bytes, bytes.Length, "127.0.0.1", 19206);
    for (var i = 0; i < 200 && session.Messages == 0; i++) await Task.Delay(10);
    await Task.Delay(20); session.Motion.Tick();
    Near(7, session.Motion.Latest!.Speed);
    using var second = new DebugSession(config);
    second.Start();
    True(second.Error!.Contains("in use"), second.Error);
});

await Run("CSV uses dots for decimals whatever the Windows language", () =>
{
    var before = System.Globalization.CultureInfo.CurrentCulture;
    System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
    try
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".csv");
        using (var csv = new CsvRecorder(path)) csv.Write(new MotionFrame { Time = 3, Reported = 1.5 });
        var lines = File.ReadAllLines(path);
        Eq(CsvRecorder.Header.Split(',').Length, lines[1].Split(',').Length, "columns");
        True(lines[1].StartsWith("0,,,,1.5,"), lines[1]);
    }
    finally { System.Globalization.CultureInfo.CurrentCulture = before; }
});

await Run("Parameter history draws as steps and keeps spikes when thinned", () =>
{
    var table = new ParameterTable();
    table.Set("A", 1f, 1); table.Set("A", true, 5); table.Set("A", 3, 8);
    var steps = StepSeries.Build(table.Find("A")!.History, now: 10, seconds: 6);
    Eq("-6:1 -5:1 -5:1 -2:1 -2:3 0:3", string.Join(" ", steps.Select(p => $"{p.T}:{p.V}")));
    Eq(0, StepSeries.Build([], 10, 6).Count);

    for (var i = 0; i < Parameter.MaxSamples + 5; i++) table.Set("B", i == 20_000 ? 100f : 0f, i * 0.001);
    Eq(Parameter.MaxSamples, table.Find("B")!.History.Count);
    var thin = StepSeries.Build(table.Find("B")!.History, 31, 31, buckets: 100);
    True(thin.Count <= 404, $"{thin.Count} points");
    Eq(100.0, thin.Max(p => p.V));
});

await Run("Hide patterns take wildcards and are kept in the settings", () =>
{
    var hidden = new NamePatterns(" vf_* ; *Tracking*, Go/?oco;");
    True(hidden.Matches("VF_V7_TC/Misc/trackingLeftFoot"), "prefix");
    True(hidden.Matches("Left_tracking_on") && hidden.Matches("Go/Loco"), "middle and single");
    True(!hidden.Matches("MyVF_thing") && !hidden.Matches("Go/Locomotion"), "others stay");
    True(!new NamePatterns("").Matches("A"), "empty");
    Eq("VF_*; A?B", NamePatterns.Add("VF_*; ", "A,B"));
    Eq("Wings", NamePatterns.Add("", "Wings"));

    var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
    var store = new JsonFileStore<DebuggerConfig>(path);
    store.Save(new DebuggerConfig { HiddenParameters = "VF_*" });
    Eq("VF_*", store.Load().HiddenParameters);
    File.Delete(path);
});

await Run("Pop-ups are rate limited", () =>
{
    var config = new DebuggerConfig { OverlaySpeedSeconds = 5 };
    var alerts = new OverlayAlerts();
    MotionFrame At(double time, double speed, FrameClass kind = FrameClass.Ok) =>
        new() { Time = time, Reported = speed, Class = kind };

    Eq("New top speed", alerts.ForFrame(config, At(0, 10), 36)!.Title);
    True(alerts.ForFrame(config, At(1, 20), 72) == null, "too soon");
    Eq("New top speed", alerts.ForFrame(config, At(6, 20), 72)!.Title);
    True(alerts.ForFrame(config, At(20, 21), 75) == null, "not clearly higher");
    Eq("Check: Teleport", alerts.ForFrame(config, At(30, 0, FrameClass.Teleport), 75)!.Title);
    True(alerts.ForFrame(config, At(31, 0, FrameClass.Teleport), 75) == null, "warned just now");

    True(alerts.Readout(config, At(0, 10), 100) != null, "first readout");
    True(alerts.Readout(config, At(0, 10), 102) == null, "within 5 s");
    True(alerts.Readout(config, At(0, 0), 200) == null, "standing still");
    config.OverlaySpeedSeconds = 0;
    True(alerts.Readout(config, At(0, 10), 300) == null, "off");
});

await Run("Settings are checked", () =>
{
    Eq(0, new DebuggerConfig().Validate().Count);
    Eq(4, new DebuggerConfig { ReceivePort = 0, ReceiveAddress = "x", HistorySeconds = 1, DeltaWarnPercent = 20 }.Validate().Count);
});

await Run("HUD data survives the trip to the HUD process", () =>
{
    var sent = new HudData { Speed = double.NaN, G = 1.5, PeakKmh = double.PositiveInfinity, ShowMph = true };
    var line = sent.ToLine();
    True(!line.Contains('\n'), "one line");
    Eq(sent, HudData.Parse(line)!);
    True(HudData.Parse(new HudData().ToLine())!.Speed == null, "nothing received yet");
    True(HudData.Parse("not json") == null, "bad line");
});

Console.WriteLine($"\n{passed} passed, {failed} failed");
return failed == 0 ? 0 : 1;

sealed class ManualTime : TimeProvider
{
    public double Seconds;
    public override long TimestampFrequency => 1_000_000;
    public override long GetTimestamp() => (long)(Seconds * 1_000_000);
}
