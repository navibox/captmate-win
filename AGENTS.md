# CaptMate Windows — project rules

## Product
- Independent Windows desktop edition of CaptMate.
- Product name: **CaptMate**. Do not rename it to CaptainMate.
- Target: a complete Windows application for ship officers, not a thin wrapper around the Android app.
- UI language for the application: English by default. Discuss product decisions with the owner in Chinese.

## Working rules
- Work in small, reviewable stages. Explain the goal and acceptance checks before each substantial stage.
- Keep the Windows repository independent from the Android repository `navibox/CaptMate`. Do not edit the Android repository as part of Windows work.
- Develop on a feature branch. Do not push feature work directly to `main`, merge branches, or create a pull request unless the owner asks.
- Do not add third-party NuGet packages without explaining why and getting approval.
- Do not add credentials, API keys, certificates, private keys, personal data, or production secrets to the repository.
- Keep code readable and split responsibilities into focused files. Avoid giant code-behind files.
- UI changes should be designed and reviewed before implementing substantial visual changes.
- Every stage must include build/test verification where the environment permits. Report what was and was not verified; never claim a build passed without evidence.
- Commit messages must not contain AI attribution.

## Technical baseline
- C# / .NET 8 / WPF.
- Target framework: `net8.0-windows`.
- Prefer built-in .NET and WPF capabilities initially; keep dependencies small.
- Use nullable reference types and implicit usings.
- Preserve a clear separation between UI, navigation/domain models, data ingestion, chart rendering, and persistence.
- Treat all navigation data as potentially stale or invalid; show data quality and source status clearly.
- CaptMate is an assistive tool, not a replacement for certified ECDIS or primary navigation equipment.

## Safety and data integrity
- Do not silently invent vessel position, heading, speed, AIS, chart, or sensor data.
- Clearly distinguish live, delayed, stale, simulated, and unavailable data.
- Do not present unlicensed chart or hydrographic data as included.
- Never claim the application is suitable for primary navigation or collision avoidance.
