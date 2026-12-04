# CaptMate for Windows

Independent Windows desktop edition of CaptMate, built with C# / .NET 8 / WPF. It does not modify or depend on the Android application at runtime.

## Requirements

- Windows 10/11 x64
- .NET 8 SDK for development and local builds

## Build and test

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln --configuration Release --no-restore
dotnet run --project tests/CaptMate.Core.Tests/CaptMate.Core.Tests.csproj --configuration Release
```

GitHub Actions runs the Windows build and dependency-free core checks on pushes and pull requests. The **Windows portable package** workflow produces a self-contained win-x64 ZIP.

## Current capabilities

- Multiple TCP client / UDP listener NMEA sources with reconnect handling and saved source profiles.
- NMEA 0183 RMC, GGA, VTG, HDT and ROT decoding with explicit data quality and checksum handling.
- AIS VDM/VDO assembly and decoding for message types 1, 2, 3, 5 and 18; unsupported message types remain unsupported.
- NMEA JSONL recording/replay and periodic per-source diagnostic history.
- Online XYZ/TMS raster tiles and read-only raster MBTiles, with independent layers, cache, attribution, zoom constraints and declared-coverage checks.
- GPX 1.1 route import/export, per-user route library, route overlay, active-leg bearing, XTE, remaining distance and freshness-qualified ETA.
- Approximate AIS CPA/TCPA advisory and short-horizon constant-speed/ROT motion projection.

## User data

User settings and data are stored under:

`%LocalAppData%\CaptMate`

This includes chart settings/cache, NMEA source profiles, diagnostic history and the GPX route library.

## Important limitations

- ENC / S-57 loading and S-52 portrayal are **not implemented**. Vector MBTiles (PBF/MVT) are not rendered.
- Weather, currents and tides provider integrations are not implemented.
- CPA/TCPA and vessel motion projections are approximate situational-awareness aids, not collision-avoidance or manoeuvring systems.
- Raster tile availability, licensing, accuracy and coverage depend on the configured provider. Always verify provider terms and attribution.
- This application is not a certified ECDIS and must never be used as the sole means of navigation.
