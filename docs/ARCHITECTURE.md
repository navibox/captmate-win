# CaptMate Windows architecture

## Baseline
- Runtime/UI: C# on .NET 8, WPF.
- Desktop project: `src/CaptMate.Desktop`.
- The Windows application is independent of the Android application and has its own release/build pipeline.
- Initial implementation uses only the .NET and WPF frameworks. Any additional package needs a clear reason and owner approval.

## Intended layers

```text
CaptMate.Desktop (WPF views, view models, application composition)
        |
        +-- Navigation.Core (vessel state, routes, units, calculations)
        +-- Data.Nmea (NMEA 0183 parsing, AIS decoding, source lifecycle)
        +-- Charts.Core (chart model, projections, layers, rendering contracts)
        +-- Charts.Enc (S-57/S-52 ENC import and presentation)
        +-- Weather (weather, currents and tides providers)
        +-- Storage (settings, chart catalogue, routes, recordings)
```

The first stage creates only the desktop shell. Additional projects are introduced when their first real implementation is ready, rather than creating empty projects prematurely.

## Implemented module boundaries
- `CaptMate.Core/Parsing`: NMEA 0183 framing/parsing, quality-aware own-ship decoding, AIS assembly/decoding and processing.
- `CaptMate.Core/Networking`: validated TCP/UDP source profiles, multi-source lifecycle and reconnect handling.
- `CaptMate.Core/Diagnostics`: per-source counters and append-only diagnostic history.
- `CaptMate.Core/Recording`: NMEA JSONL recording/replay and secure GPX route import/export/library.
- `CaptMate.Core/Charts`: Web Mercator raster tiles, source validation, cache, MBTiles read-only access, layer settings and geographic coverage.
- `CaptMate.Core/Enc`: strict ISO 8211 framing and S-57 DDR/schema validation; binary base-cell stream import with typed feature/vector/DSPM records and preservation of unclassified records; fixed- and variable-width ASCII A/I/R format decoding; typed 0001/FRID/FOID identities; binary/ASCII ATTF/NATF attributes and FSPT pointers; binary/ASCII VRID/VRPT/SG2D/SG3D and DSPM decoding; binary/ASCII FFPC/FSPC/VRPC/SGCC update-control decoding; lexical-level-aware ATTF/NATF delete-marker decoding; binary/ASCII FFPT long-name relationships with FFPC insert/delete/modify update support; atomic FE insert/delete/modify update parsing and application with RVER sequencing, attribute changes and FSPC pointer operations; atomic vector insert/delete/modify updates for ATTV, VRPC, SG2D and SG3D with version sequencing and reference validation; binary/ASCII update-interchange reader plus copy-on-write cell-level transaction that applies feature and vector updates together and validates final cross-record pointers; binary ARCC/AR2D/EL2D/CT2D curve-definition parsing with retained circle, ellipse and spline control data; scale-aware clockwise planar circular and elliptical arc interpolation with caller-supplied projection units; explicit-ellipsoid Vincenty interpolation and geometry integration for WGS 84 source data; caller-supplied, edition-matched attribute catalogue interpretation with typed values, enumeration labels and diagnostics; point, sounding multipoint, line, edge-based area rings and full-topology face-boundary reconstruction with topology/winding/self-intersection/hole checks. ASCII real coordinates currently require direct DSPM multipliers (COMF=1; SOMF=1 for SG3D). Ellipsoidal elliptical and spline interpolation, datum transformation, automatic projection integration, ASCII curve fields, vector AR2D/EL2D/CT2D coordinate updates, automatic collection-class classification and FFPT cross-cell target resolution, update metadata sequencing and unclassified update record handling, projected/chart-unit transformations, official catalogue import and S-52 portrayal remain unsupported.
- `CaptMate.Core/Models`: vessel/AIS state, route plans, XTE/ETA, approximate CPA advisories and short-horizon kinematic predictions.
- `CaptMate.Desktop`: WPF composition, chart rendering, source/recording controls, route and AIS overlays. Runtime network readers and SQLite connections remain outside persisted settings DTOs.

ENC/S-57/S-52, certified chart portrayal, weather/tide provider integrations and installer signing are not implemented. Raster tiles and kinematic/CPA outputs are advisory only and must not be presented as certified navigation or collision-avoidance functions.

## Design principles
1. Keep parsing and navigation calculations independent of WPF.
2. Use asynchronous I/O and cancellation for network and serial data sources.
3. Keep the UI responsive; parsing and chart preparation must not block the dispatcher.
4. Model data freshness, source identity and validity explicitly.
5. Keep chart rendering behind a well-defined interface so chart formats and rendering backends can evolve.
6. Store user settings and imported data in per-user application data, not beside the executable.
7. Never bundle or display chart data without checking its licence and attribution requirements.

## Android feature migration
The Android repository is a reference for product behavior and domain rules, not a source tree to copy wholesale. Port features in slices:
- NMEA/AIS domain models and parsing.
- Data-source management and reconnect lifecycle.
- Vessel state and navigation calculations.
- Chart source abstraction and raster/vector tile rendering.
- S-57 ENC parsing and S-52 presentation.
- Routes, DOCK mode, weather/current/tide layers, recording and replay.

Each slice needs independent tests and a review before the next one starts.
