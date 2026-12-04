# Architecture

CaptMate for Windows is an independent C# / .NET 8 WPF application. It must not reference, modify, or share build outputs with the Android application.

## Projects

- `src/CaptMate.App`: WPF desktop shell, views, view models, and desktop integration.
- `src/CaptMate.Core`: platform-independent S-57 domain models, ISO 8211 decoding, chart loading, and geometry.
- `tests/CaptMate.Core.Tests`: automated tests for core parsing and domain behavior.

## Data flow

Chart files are decoded at the ISO 8211 layer, mapped into S-57 record models, then assembled into feature and spatial objects. Feature-to-spatial references are resolved into geographic geometry before the WPF renderer consumes the chart model. The application layer consumes core models through services and view models; UI code must not parse binary chart records directly.

S-63 PERMIT.TXT parsing and permit metadata validation are implemented separately from cryptographic decryption. The implementation target is IHO S-63 Edition 1.2.2 (September 2026). Production S-63 use requires an authorized implementation of `IS63CellDecryptor`; the application must never bypass permit checks or treat encrypted payloads as clear S-57 data.

## Build

Use a Windows machine with the .NET 8 SDK:

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln -c Release
dotnet test CaptMate.sln -c Release
dotnet run --project src/CaptMate.App/CaptMate.App.csproj
```
