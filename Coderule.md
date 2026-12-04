# CaptMate Windows — Coderule

## Project architecture
- Independent Windows desktop application; never modify the Android repository `navibox/CaptMate`.
- Stack: C# / .NET 8 / WPF. Solution: `CaptMate.sln`.
- Keep UI, domain logic and I/O separate. Core logic must not depend on WPF.
- Current projects:
  - `src/CaptMate.Desktop`: WPF application, views and UI composition.
  - `src/CaptMate.Core`: platform-independent models, geographic/navigation logic, NMEA parsing and networking.
  - `tests/CaptMate.Core.Tests`: dependency-free executable checks for Core.
- Keep future chart, ENC, storage and provider capabilities in focused modules/projects when implemented; do not create empty layers prematurely.

## Build and test
Run from the repository root in a .NET 8 SDK environment (WPF build requires Windows):
```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln --configuration Release --no-restore
dotnet run --project tests/CaptMate.Core.Tests/CaptMate.Core.Tests.csproj --configuration Release
```
The Core checks are a console test harness, not a `dotnet test` project. Confirm the GitHub Actions Windows build also passes.

## Development rules
- Make small, reviewable changes; keep files focused and code readable.
- Prefer built-in .NET/WPF APIs. Explain the need and obtain approval before adding NuGet dependencies.
- Use nullable reference types, async I/O and cancellation for long-running connections.
- Preserve source identity, timestamps, validity and freshness of navigation data. Never fabricate live vessel, sensor, AIS or chart values.
- Clearly distinguish valid, estimated, stale, invalid and unavailable data.
- Do not represent CaptMate as a certified ECDIS or replacement for primary navigation equipment.
- Verify builds/tests and report failures honestly; do not claim unverified work is complete.

## Git workflow
- Work on a dedicated feature branch; current working branch: `feature/windows-foundation`.
- Do not commit feature work directly to `main`.
- Do not merge, rebase shared branches, or create a pull request unless the project owner explicitly requests it.
- Keep commits focused and use clear, descriptive commit messages.
- All Windows work stays in `navibox/captmate-win`; Android repository files, branches and settings are out of scope.

## Important
- Do not commit credentials, API keys, certificates, private keys, personal data or production secrets.
- Check existing project guidance and architecture before introducing a new pattern or dependency.
- Treat roadmap items as plans, not proof that a feature exists.
