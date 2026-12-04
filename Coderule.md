# CaptMate Windows — Development Rules

- **Scope:** This repository contains the independent Windows edition only. Do not modify the Android repository or import Android build artifacts.
- **Stack:** C# 12, .NET 8, WPF. Keep parsing and domain logic platform-independent in `CaptMate.Core`; keep desktop/UI code in `CaptMate.App`.
- **Structure:** `src/CaptMate.Core` holds ISO 8211 and S-57 decoding, domain models, chart services, and geometry. `src/CaptMate.App` holds WPF UI and desktop integration. `tests/CaptMate.Core.Tests` holds automated tests.
- **Build/test:** `dotnet restore CaptMate.sln`; `dotnet build CaptMate.sln -c Release`; `dotnet test CaptMate.sln -c Release`.
- **Quality:** Prefer small, immutable domain types; validate binary input bounds; preserve raw source values where useful; use async I/O for file operations; never swallow parse errors silently. Add tests for valid, malformed, and boundary inputs.
- **Git:** Develop on focused `feature/*` branches from `main`. Use imperative commit messages. Do not force-push shared branches. Submit changes through pull requests; keep unrelated work out of a commit.
- **Compatibility:** Target .NET 8. Avoid unnecessary dependencies and keep third-party packages explicit and minimal. Never commit secrets, local settings, build output, or chart data.
