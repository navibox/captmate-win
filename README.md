# CaptMate for Windows

Independent Windows desktop edition built with C# / .NET 8 / WPF. Android source code is separate and must never be modified by this project.

## Current capabilities

- NMEA 0183 TCP/UDP sources, navigation sentence decoding, AIS message types 1/2/3/4/5/9/11/18/19/21/24, diagnostics and recording/replay.
- GPX route import/export, chart-click route construction, saved waypoint rename/reorder/removal, route library, route navigation calculations and CPA/TCPA advisory with append-only alarm history and acknowledgement lifecycle.
- Operator-facing mooring workflow with saved vessel/berth profiles, durable phase history, hull-clearance and berth-relative motion advisory.
- AIS target chart markers and ten-minute course vectors from fresh AIS position/motion reports.
- Online XYZ/TMS raster tiles and read-only raster MBTiles.
- SQLite-backed chart settings and local application data.
- ISO 8211 record and directory parsing for ENC data.
- S-57 FRID/FOID, ATTF/NATF, VRID, SG2D/SG3D, FSPT and VRPT decoding.
- Feature and spatial object models, coordinate conversion, geometry reconstruction and sequential ENC update application.
- S-63 permit/product/catalogue/serial parsing, signature verification and encrypted cell decryption primitives.

## Build and test

Run on Windows with the .NET 8 SDK:

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln --configuration Release --no-restore
dotnet run --project tests/CaptMate.Core.Tests/CaptMate.Core.Tests.csproj --configuration Release
dotnet test tests/CaptMate.Enc.Tests/CaptMate.Enc.Tests.csproj --configuration Release
```

## Integration status and limitations

The ENC/S-57/S-63 engine, S-63 operator loading workflow and their xUnit test suite are integrated into the Windows desktop project. Full S-52 portrayal, broader ENC chart validation and end-to-end acceptance with genuine ENC/S-63 datasets remain release blockers. S-63 loading requires authentic distributor-issued permits, matching signature data, an independently obtained IHO trust anchor and OEM-provisioned credentials. This implementation is not IHO-certified and must not be used as the sole means of navigation.

User settings and data are stored under `%LocalAppData%\\CaptMate`.
