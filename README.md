# CaptMate for Windows

Independent Windows desktop edition of CaptMate, built with C# 12, .NET 8 and WPF. Android source code is not part of this repository and must not be modified.

## Features

- ISO 8211 record and directory parsing.
- S-57 FRID/FOID, ATTF/NATF, VRID, SG2D/SG3D, FSPT and VRPT decoding.
- Feature/spatial geometry reconstruction and coordinate projection.
- Base ENC plus sequential update-cell loading.
- WPF chart rendering, layer visibility, pan/zoom, object selection and attribute search.
- S-63 permit/product/serial/catalogue parsing, DSA signature verification, Blowfish cell-key and cell decryption, and sequential encrypted update loading.

## S-63 prerequisites

To load encrypted cells, provide the authentic matching `PERMIT.TXT`, `PRODUCTS.TXT`, cell signature file, independently obtained `IHO.CRT`, and an OEM-provisioned five-character hexadecimal HW_ID protected with Windows DPAPI machine scope at `%ProgramData%\\CaptMate\\Security\\hwid.bin`. The HW_ID is not displayed. The application does not generate permits, certificates, hardware IDs, or OEM user permits. This implementation is not IHO-certified; it must not be used as the sole source for primary navigation.

## Build and run

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln -c Release
dotnet test CaptMate.sln -c Release
dotnet run --project src/CaptMate.App/CaptMate.App.csproj
```

See [Coderule.md](Coderule.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for enduring project guidance.
