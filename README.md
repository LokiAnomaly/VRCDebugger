# VRC Debugger

A Windows app for looking at what your VRChat avatar is doing over OSC: avatar parameters, speed, G-force, and checks
for finding the limits of movement systems such as OpenFlight. It is a rebuild of an older Python "ORP OSC Debugger".

It never sends anything to VRChat.

## Pages

- **Avatar**: avatar name and ID, eye height, scale, VR or desktop, tracking type, and every parameter received, with
  type, value, number of changes and whether it is writable. Names and the parameter list come from the OSC files
  VRChat writes for each avatar. Click a parameter to graph how it changed over time.
  Hide ones you do not care about with patterns such as `VF_*; *Tracking*`, or by right-clicking them.
- **Speed**: km/h, units per second, estimated G-force, speed across and up/down, turn rate, airtime, peaks and graphs.
- **Diagnostics**: reported against calculated velocity magnitude, frame and G classification, curvature, the
  engine-limit proximity (ELPE) score with its parts, and graphs.
- **Settings**: address, port, history length and warning thresholds.

On Speed and Diagnostics you can **Freeze** and step through the recording frame by frame, **Record to CSV**,
reset the peaks or clear everything.

## In VR

- **HUD window** (Settings → Open the HUD window): live speed, G, climb rate, airtime and peaks. Pin it in XSOverlay or
  OVR Toolkit as a window overlay. It runs as its own
  process, so that it is listed separately from the main window.
- **Pop-ups** through XSOverlay or OVR Toolkit: new top speed, strange readings, and optionally your speed every few
  seconds.

## Connecting

1. Turn on OSC in VRChat (Action Menu → Options → OSC → Enabled).
2. The debugger listens on `127.0.0.1:9006`. VRChat itself sends to port **9001**, so either forward 9001 to 9006 with
   an OSC router such as [VRCRouter](https://github.com/LokiAnomaly/VRCRouter), or set the port to 9001 in Settings if
   nothing else uses it.
3. Change avatar once, so that VRChat announces which one you are wearing.

VRChat sends a parameter only when it changes, so a parameter you have not seen yet may simply not have changed.

## Reading the numbers

- One Unity unit is taken as one metre.
- Velocity is relative to the way you face: X sideways, Y up, Z forward. Turning your view changes X and Z, and so
  affects curvature.
- G-force is estimated from how fast the speed changes. A turn at constant speed does not count.
- ELPE is a heuristic score, not something VRChat reports.

## Building

Needs the .NET 10 or 11 SDK.

```
build.cmd          one standalone publish\VRCDebugger.exe
build.cmd small    small build that needs the .NET Desktop Runtime
dotnet run --project tests/VRCDebugger.Tests
```

On GitHub, the included workflow tests and builds every push. Pushing a tag such as `v1.0.0` makes a release.

## Licence

Copyright © 2026 Loki Δ∇∆ (LokiAnomaly). [GPL-3.0-or-later](LICENSE). Not affiliated with VRChat.
