# Architecture

CaptMate for Windows is an independent C# / .NET 8 WPF application. It must not reference, modify, or share build outputs with the Android application.

## Projects

- `src/CaptMate.App`: WPF desktop shell, chart canvas, view models, and Windows integration.
- `src/CaptMate.Core`: platform-independent ISO 8211/S-57 decoding, ENC models, geometry, validation, and S-63 security.
- `tests/CaptMate.Core.Tests`: automated parser, geometry, update, and S-63 cryptographic tests.

## Data flow

ISO 8211 records are decoded into S-57 feature and spatial records. FRID/FOID and ATTF/NATF build feature objects; VRID, SG2D/SG3D, FSPT and VRPT build spatial objects and feature geometry. ENC update cells are applied in sequence to the base cell. The WPF layer consumes the completed chart model and never parses binary records directly.

## S-63 security

The S-63 pipeline parses `PERMIT.TXT` and `PRODUCTS.TXT`, checks cell permit identity, expiry against product issue date, and Data Server ID against `SERIAL.ENC`, verifies the data-server DSA certificate against the independently supplied `IHO.CRT` after displaying its fingerprint for manual trust-anchor comparison, verifies each cell signature, validates the encrypted cell-key checksum, decrypts the cell keys and encrypted ZIP payload using Blowfish, and decompresses the ENC cell. Bouncy Castle supplies the Blowfish and DSA primitives.

S-63 loading requires genuine distributor-issued permits, matching signature files, the independently obtained IHO root certificate, and an OEM-provisioned five-character hexadecimal HW_ID (five ASCII bytes). The Windows client reads the HW_ID from `%ProgramData%\\CaptMate\\Security\\hwid.bin`, protected with Windows DPAPI machine scope; it is never shown in the UI. The provisioning package must contain exactly five ASCII hexadecimal HW_ID characters before DPAPI protection. Never bundle or fabricate trust anchors, permits, hardware IDs, or manufacturer credentials. User-permit creation and OEM M_ID/M_KEY provisioning require IHO manufacturer enrollment and are outside this repository.

## Build

Use a Windows machine with the .NET 8 SDK:

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln -c Release
dotnet test CaptMate.sln -c Release
dotnet run --project src/CaptMate.App/CaptMate.App.csproj
```
