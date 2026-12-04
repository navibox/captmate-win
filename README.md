# CaptMate for Windows

Independent Windows desktop edition of CaptMate, built with C# 12, .NET 8 and WPF. Android source code is not part of this repository and must not be modified.

## Features

- ISO 8211 record and directory parsing.
- S-57 FRID/FOID, ATTF/NATF, VRID, SG2D/SG3D, FSPT and VRPT decoding.
- Feature/spatial geometry reconstruction and coordinate projection.
- Base ENC plus sequential update-cell loading.
- WPF chart rendering, layer visibility, pan/zoom, object selection and attribute search.
- S-63 permit/product parsing, DSA signature verification, Blowfish cell-key and cell decryption, and encrypted update loading.

## S-63 prerequisites

To load encrypted cells, provide the authentic matching `PERMIT.TXT`, `PRODUCTS.TXT`, cell signature file, independently obtained `IHO.CRT`, and the OEM-issued five-byte HW_ID. The HW_ID is requested for each load and is not saved. The application does not generate permits, certificates, or hardware IDs.

## Build and run

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln -c Release
dotnet test CaptMate.sln -c Release
dotnet run --project src/CaptMate.App/CaptMate.App.csproj
```

See [Coderule.md](Coderule.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for enduring project guidance.
