# CaptMate Windows — Coderule

## Architecture
- Independent Windows application; never modify the Android repository `navibox/CaptMate`.
- Stack: C# / .NET 8 / WPF. Solution: `CaptMate.sln`.
- `src/CaptMate.Core`: platform-independent navigation, networking, charts, ISO 8211, S-57 and S-63 domain logic.
- `src/CaptMate.Desktop`: WPF application and desktop integration.
- `tests/CaptMate.Core.Tests`: dependency-light Core checks.
- `tests/CaptMate.Enc.Tests`: xUnit tests for ISO 8211, ENC, S-57 and S-63.

## Build and test
Run on Windows with .NET 8:
```powershell
dotnet restore CaptMate.sln
dotnet build CaptMate.sln --configuration Release --no-restore
dotnet run --project tests/CaptMate.Core.Tests/CaptMate.Core.Tests.csproj --configuration Release
dotnet test tests/CaptMate.Enc.Tests/CaptMate.Enc.Tests.csproj --configuration Release
```

## Development rules
- Keep Core independent of WPF; validate binary boundaries and malformed input.
- Preserve source identity, timestamps, data quality and raw values where useful.
- Add tests for valid, malformed and boundary inputs. Never silently swallow parser errors.
- Prefer built-in .NET APIs; explain and approve new dependencies before adding them.
- Do not claim ENC/S-63 capability is certified or suitable as sole navigation equipment.
- Verify builds and tests; report unverified results honestly.

## Git workflow
- Use focused feature branches and descriptive imperative commit messages.
- Do not commit feature work directly to `main`.
- Do not force-push shared branches or merge into `main` without explicit project-owner approval.
- Keep all Windows work in `navibox/captmate-win`; Android sources are out of scope.

## Important
- Never commit credentials, certificates, private keys, OEM hardware identifiers, personal data or production secrets.
- Keep documentation aligned with implemented functionality; roadmap items are not proof of implementation.
