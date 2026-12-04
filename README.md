# CaptMate for Windows

Independent Windows desktop edition of CaptMate, built with C# and .NET 8 WPF.

## Projects

- `src/CaptMate.App` — WPF desktop application.
- `src/CaptMate.Core` — platform-independent S-57 chart domain and decoding.
- `tests/CaptMate.Core.Tests` — core unit tests.

## Build and run

```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln -c Release
dotnet test CaptMate.sln -c Release
dotnet run --project src/CaptMate.App/CaptMate.App.csproj
```

See [Coderule.md](Coderule.md) and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for enduring project guidance.
