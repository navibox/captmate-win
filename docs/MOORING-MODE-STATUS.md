# Mooring mode status

The Windows pilot workspace now includes an operator-facing mooring panel backed by the platform-independent mooring calculation engine.

## Available workflow

- Store named straight berth faces locally in the user's CaptMate data directory using SQLite.
- Create, update and select a named vessel profile containing length, beam, and GNSS antenna offsets relative to the vessel centre. Live calculations are disabled until a validated saved profile is selected; no assumed vessel dimensions are applied.
- Configure and persist GNSS freshness, caution/warning/critical hull-clearance thresholds, and maximum closing/along-berth speeds. Threshold values are validated for finite numbers and consistent ordering before saving.
- Start an operator-controlled session and persist phase transitions in an append-only SQLite event log. The latest session is restored on startup; if an event cannot be committed, the in-memory workflow is rolled back to the last durable phase and live advisory stops.
- Select one explicit NMEA source for mooring calculations to prevent accidental mixing of position, heading and motion from different receivers; start or stop live advisory using only that source.
- Display hull-to-berth clearance, antenna-to-berth distance, along-berth position, closing speed, along-berth speed, estimated hull-contact time, and threshold alerts.
- Draw the selected straight berth face on the chart and, while live monitoring has fresh position/heading, draw an approximate rectangular vessel footprint with GNSS antenna-offset compensation.

Live calculation requires fresh, checksum-validated GNSS position, true heading, SOG and COG from the selected source. Sentences with missing checksums are treated as estimated and are not accepted for mooring calculations. Missing, stale, invalid or inconsistent inputs are rejected rather than filled with assumed values.

## Deliberate limitations

- This is advisory software, not a certified docking aid, dynamic positioning system, or replacement for lookout, bridge procedures, pilot/tug advice or approved sensors.
- Berth geometry is currently a single straight face in WGS-84 coordinates. Curved quays, multiple faces, fenders, bollards, tide/current, wind, squat, under-keel clearance and vessel-specific hull polygons are not modelled.
- Vessel geometry is a rectangular footprint. The local tangent-plane approximation is intended for local manoeuvring extents and requires further validation for large dimensions or high latitudes.
- GNSS antenna offsets and vessel dimensions are operator-entered, stored as local profiles and must be independently verified.
- Mooring phase events are persisted locally in an append-only SQLite event log and the latest session is restored on startup. The current session's phase-event history can be exported as CSV; multi-session browsing and sensor-trace recording are not yet implemented.
- The chart overlay is a visual aid; it uses a local geographic approximation for the hull outline and does not represent a surveyed berth polygon or certified clearance envelope.
- Caution/warning/critical clearance, maximum closing/along-berth speed and GNSS fix-age thresholds are editable in the WPF panel and persisted locally. Values are checked for finite numbers, valid ordering and non-negative limits.
- Live integration currently uses the application's NMEA-derived own-ship state. Sensor fusion, independent heading/GNSS integrity monitoring and real-vessel acceptance testing remain outstanding.

Do not use the advisory display as the sole basis for vessel manoeuvring or berthing decisions.
