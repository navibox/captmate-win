# CaptMate Windows Pilot Workspace

## Interaction model
The chart canvas is the primary workspace. The top instrument strip keeps chart-source state, own-ship data quality, motion prediction and NMEA source status visible while the operator changes side-panel sections.

The right workspace is organized into focused tabs:
- **Charts** — chart source configuration, raster/MBTiles overlays and unified chart-layer management, including ENC vector layers.
- **Routes** — GPX import/export, route selection, active-leg monitoring and route progress.
- **AIS / NMEA** — TCP/UDP source profiles, own-ship/AIS status, approximate CPA/TCPA advisories, alarm acknowledgement and recording/replay.
- **Settings** — chart view center, zoom and source status.

## Design principles
- Keep chart visibility and navigation status persistent; avoid hiding the chart behind full-screen dialogs.
- Put high-frequency operational information in the top strip and less frequently used configuration in the tabbed side panel.
- Keep route, AIS and chart controls grouped by task rather than one long scrolling settings form.
- Retain keyboard/mouse-friendly controls and support wide desktop displays.
- Do not present planned docking, tide, weather or pilot-logbook functions as implemented until their workflows exist and are tested.

## Safety and capability boundaries
- CPA/TCPA remain approximate situational-awareness advisories and are not certified collision-avoidance alarms.
- Raster tile layers are not ENC and do not provide authoritative navigation information.
- S-57/S-63 parsing and current portrayal work are not evidence of IHO certification or approval for sole-source primary navigation.
- Genuine licensed exchange sets and independent chart validation are required for end-to-end S-63 qualification.
