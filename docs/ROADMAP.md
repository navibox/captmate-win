# Windows development roadmap

## Stage 1 — Foundation (completed)
- Establish the WPF solution and project.
- Create the initial desktop shell and visual layout.
- Add repository working rules, architecture notes and a Windows CI build.
- Acceptance: GitHub Actions restores and builds the WPF project on Windows.

## Stage 2 — Core domain and test foundation (completed; CI verified)
- Add platform-independent core domain project.
- Define vessel state, data quality/freshness, NMEA sentence envelope and AIS target model.
- Add geographic coordinate validation and navigation calculations.
- Add deterministic, dependency-free core checks.
- No live device connection until the data contracts are reviewed.

## Stage 3 — NMEA/AIS connectivity (basic desktop data workspace complete; advanced monitoring remains planned)
- [x] NMEA 0183 sentence framing, identifier/field parsing and checksum status.
- [x] TCP client and UDP listener primitives with cancellation and source metadata.
- [x] Verify TCP/UDP loopback receive, stream framing and cancellation in automated checks.
- [x] AIS VDM/VDO assembly and decoding for message types 1/2/3/4/5/9/11/18/19/21/24, including Class A/Class B, base-station, SAR aircraft and aid-to-navigation reports; remaining AIS message types are explicitly unsupported.
- [x] TCP reconnect loop with backoff, connection-state callbacks and cancellation.
- [x] NMEA connection profile model and validation for TCP/UDP source settings.
- [x] Multi-source connection lifecycle and per-source NMEA diagnostics counters.
- [x] NMEA recording/replay core with JSONL storage, receive-time playback and cancellation.
- [x] Append-only JSONL history for timestamped per-source diagnostic snapshots, with strict corruption reporting.

## Stage 4 — Chart foundation (raster workspace core complete; coverage-aware ENC integration remains planned)
- [x] Chart viewport state, screen-to-position conversion and base chart-layer metadata.
- [x] Web Mercator projection and XYZ tile addressing (raster/vector tile foundation only; not an ENC geodetic projection).
- [x] HTTP(S) raster tile loading with bounded response size and explicit not-found/network/error states.
- [x] Atomic disk tile cache with source isolation and cache-hit reuse.
- [x] Tile source configuration model, HTTP(S) URL validation, XYZ/TMS addressing and required attribution metadata.
- [x] Read-only MBTiles offline database support with metadata validation, TMS/XYZ row handling and raster PNG/JPEG/WebP tile retrieval.
- [x] WPF raster tile rendering, provider URL/attribution configuration, pan/zoom controls and viewport navigation (raster basemap only; not ENC/S-57/S-52).
- [x] Persist chart source, attribution and viewport preferences in per-user JSON settings with validation and atomic writes.
- [x] Expose XYZ/TMS Y-origin selection in the WPF source editor and isolate persistent tile caches by provider URL, matrix origin and tile size.
- [x] Constrain zoom controls and mouse-wheel navigation to the active online/offline chart source's advertised zoom range.
- [x] Persist the selected offline MBTiles file path and restore it on startup; report missing or invalid files without silently substituting another chart source.
- [x] Persist independent chart layer visibility, opacity, Z-order and attribution metadata with duplicate-ID validation.
- [x] Load and composite multiple independent online XYZ/TMS and offline raster MBTiles layers in Z-order, with per-layer opacity and source zoom-range checks.
- [x] Add, remove and reconfigure raster overlay sources independently; restore offline overlay readers on startup and isolate individual tile-load failures.
- [x] Parse and validate optional MBTiles geographic bounds, including finite-number checks and antimeridian-crossing extents; exclude out-of-coverage raster tiles from rendering and report unknown, partial and outside-coverage states without treating unknown coverage as global.
- [x] Verify MBTiles coverage metadata, tile-footprint intersection, antimeridian behavior, and per-layer source-settings persistence/restore data in automated Core checks.

## Stage 5 — ENC and chart presentation (ISO 8211 and partial S-57 decoding implemented)
- [x] Strict ISO 8211 record framing, leader validation, directory entry parsing and field-boundary checks, with deterministic malformed/truncated-record tests.
- [x] Parse S-57 DDR field-control hierarchy and field descriptors (controls, names, array descriptors and format strings), with hierarchy/schema-reference validation.
- [x] Validate S-57 data-record leader constraints, required 0001 identifier field, DDR tag membership and preorder field sequence while preserving field bytes as raw data.
- [x] Decode fixed- and variable-width ASCII S-57 A/I/R subfields, including ISO 8211 unit terminators and nested/repeating groups, with strict value checks and explicit rejection of unsupported formats.
- [x] Apply the supported DDR formats to all fields in a schema-validated data record while preserving repeated field occurrences.
- [x] Expose the decoded 0001 record name and numeric record ID through a validated typed identity model.
- [x] Decode typed S-57 FRID feature-record identity (record name/ID, primitive, group, object class code, version and update instruction) with range validation.
- [x] Decode typed S-57 FOID global feature identity (agency, feature ID and subdivision) with range validation.
- [x] Decode ATTF/NATF attribute field occurrences (binary ATTL and terminated ASCII ATVL), preserving empty values and rejecting malformed/duplicate attribute codes.
- [x] Assemble a typed feature-object model linking 0001, FRID, FOID, ATTF and NATF with record-identity consistency checks.
- [x] Decode FSPT feature-to-spatial pointers in binary and ASCII forms, with typed orientation/usage/masking indicators and primitive-specific point/no-geometry constraints.
- [x] Decode binary and ASCII VRID/VRPT and binary SG2D/SG3D vector records; preserve signed raw coordinates and apply explicit binary DSPM coordinate/sounding multipliers without guessing coordinate units.
- [x] Decode binary and ASCII DSPM coordinate units, COMF/SOMF, compilation scale and datum/unit codes with strict length/range validation.
- [x] Reconstruct point features from node coordinates and line features from ordered edge/node topology, honoring edge orientation and validating connected endpoints.
- [x] Reconstruct edge-based and full-topology face area rings in pointer sequence, preserving exterior/interior/truncated boundary roles, requiring explicit closure, and validating S-57 clockwise exterior/counter-clockwise interior winding, non-zero area, self-intersection and interior-ring containment.
- [x] Decode ASCII variable-width SG2D/SG3D coordinate tuples; reconstruct point, sounding, line and polygon geometry from direct real values when DSPM COMF=1 and SOMF=1.
- [x] Import a binary S-57 base-cell stream from its DDR, decode DSPM/feature/vector records, preserve unknown record classes, reject update records in the base-cell path, validate feature-to-spatial references and enforce exchange-set-wide FOID uniqueness before returning the cell.
- [x] Interpret feature and national attributes through an immutable caller-supplied, edition-matched catalogue, including typed text/integer/real/enumeration values, object-class applicability, mandatory attributes and explicit domain diagnostics.
- [x] Implement the ASCII ISO 8211 IHO OCDD 3.1 reader for IHOOCDD.031 (ID/IO/IS, DDDF/DDDI/DDOM/DDSI/DDSC), including object categories, A/B/C attribute sets, feature/national/spatial attribute types, enumeration/list domains, numeric ranges and agency/definition metadata; validate with synthetic OCDD fixtures.
- [x] Decode binary ARCC/AR2D/EL2D/CT2D definitions only on edge records, validate type/surface/order/resolution metadata, and preserve arc, ellipse and polynomial control coordinates without assuming a spline implementation.
- [x] Densify planar three-point circular and elliptical arcs clockwise using S-57 chart-scale resolution and explicit caller-supplied projected coordinate units; preserve exact endpoints and reject invalid radii/axes or unsafe segment counts.
- [x] Densify ellipsoidal three-point circular arcs using an explicit caller-supplied reference ellipsoid and Vincenty inverse/direct geodesics; enforce chart-scale point spacing and preserve source-datum coordinates. Integrate into feature geometry only when the caller explicitly confirms WGS 84.
- [x] Add explicit caller-supplied forward/inverse seven-parameter position-vector Helmert transformation from a declared source ellipsoid to WGS 84; integrate it into point/line/area geometry output without guessing transformations from DSPM datum codes.
- [x] Add an explicit ellipsoidal Transverse Mercator forward/inverse projection primitive with caller-declared central meridian, latitude of origin, scale, false origins, ellipsoid and projected-units-per-metre; never infer projection parameters from DSPM.
- [x] Integrate projected COUN=EN point, line and area topology reconstruction with explicit Transverse Mercator inverse projection and caller-supplied Helmert conversion; preserve scaled third coordinates and densify planar circular/elliptical edge curves in projected space before inverse projection.
- [ ] Densify ellipsoidal elliptical arcs, add a curated authoritative datum-operation registry, implement or explicitly profile spline regeneration before geometry use; projected CT2D spline definitions remain unsupported.
- [x] Decode binary and ASCII FFPC/FSPC/VRPC/SGCC pointer and coordinate update controls with strict instruction/index/count validation.
- [x] Decode ATTF/NATF update values with lexical-level-specific delete markers, preserving empty values as distinct from deletions.
- [x] Apply FE insert/delete/modify updates transactionally with sequential RVER checks, FOID uniqueness, ATTF/NATF insert/replace/delete semantics and FSPC pointer insert/delete/modify operations.
- [x] Apply vector insert/delete/modify updates transactionally with sequential RVER checks, ATTV insert/replace/delete semantics, VRPC pointer operations, SGCC SG2D/SG3D coordinate operations and dangling VRPT validation.
- [x] Combine feature and vector updates in one copy-on-write cell transaction and validate final FSPT/VRPT cross-record references before returning the updated cell.
- [x] Read binary/ASCII S-57 update interchange files from DDR through FE/vector update records, reject duplicate target identities, and provide one-call atomic update application.
- [x] Parse binary DSID/DSSI dataset metadata for EN and ER files; validate dataset identity, edition, exchange purpose, application profile and DSSI topology/lexical-level constraints.
- [x] Validate update-set DSNM/EDTN/profile matching, strictly consecutive UPDN, non-regressing ISDT/UADT dates, and retain EN base-cell identity after applying ER updates.
- [x] Apply SGCC insert/delete/modify operations to binary AR2D/EL2D coordinate groups with global coordinate indexing, field-type checks and copy-on-write preservation; CT2D spline-control updates remain unsupported.
- [ ] Handle unclassified update record classes and expand ASCII curve-coordinate update support where permitted.
- [x] Decode binary/ASCII FFPT LNAM, RIND and COMT; apply FFPC feature-pointer insert/delete/modify updates and validate self-reference/explicit collection relationship constraints.
- [x] Resolve FFPT LNAM targets across loaded base cells; report missing external targets explicitly, reject cross-cell duplicate FOIDs, and use imported OCDD object categories to validate collection master/slave/peer relationships. Without a matching catalogue class, retain the feature as an unclassified collection candidate.
- [x] Preserve optional OCDD DDDR/DDRF reference type/value metadata for object, attribute and domain records without inventing external reference targets.
- [ ] Validate the OCDD reader against the actual official IHOOCDD.031 distribution and resolve external reference targets against authoritative files.
- [ ] Complete remaining S-57 binary format controls, remaining curved geometry and update-application edge cases.
- [x] Add a tested, explicitly non-official S-52-oriented baseline portrayal with day/dusk/night palettes and distinct point markers for lights, wrecks and soundings.
- [x] Decode DEPARE DRVAL1/DRVAL2 values for configurable shallow/safety/deep depth-band highlighting in both ENC chart canvases; emphasize a matching DEPCNT VALDCO safety contour and expose a user-entered safety-depth setting.
- [x] Validate and persist the main workspace safety-depth preference in per-user chart settings; restore it on startup and cover invalid values with automated tests.
- [ ] Replace baseline portrayal with the official, edition-matched IHO S-52 Presentation Library, including conditional symbology procedures, lookup tables, symbol/line/pattern libraries and complete display categories.
- [ ] Validate safety contour, safety depth, shallow contour, spot soundings, isolated dangers and under-keel-clearance behavior against authoritative S-52 test cases and vessel-specific settings.
- [ ] Scale-dependent rendering, decluttering and chart settings.
- [ ] ENC safety validation and independent test-cell verification before any navigation-use claim.

## Stage 6 — Navigation and AIS UI (route construction, AIS vectors and alarm history integrated; safety validation remains planned)
- [x] Decode RMC/GGA/VTG/HDT/ROT into quality-tagged own-ship state; reject invalid checksums and no-fix positions.
- [x] Route waypoint/leg models, great-circle distance, bearing, XTE, along-track distance and speed-qualified ETA.
- [x] Secure GPX 1.1 route import/export, WPF route overlay, active-leg selection, bearing/XTE/remaining-distance and freshness-qualified ETA.
- [x] Freshness-aware approximate AIS CPA/TCPA calculation; stale or missing motion data returns unavailable.
- [x] WPF TCP/UDP source profile controls, live source lifecycle, own-ship RMC/GGA/VTG/HDT/ROT status and AIS target count.
- [x] Persist validated TCP/UDP NMEA source profiles in per-user settings.
- [x] AIS target list with freshness-aware approximate CPA/TCPA advisory, configurable threshold and horizon, warning state and acknowledgement lifecycle.
- [x] Render fresh AIS target markers and course vectors; expire stale targets and close CPA alarm lifecycle when targets become unavailable.
- [x] Persist CPA alarm transitions in append-only JSONL history, restore history on startup and report corrupt/unreadable history without silently replacing it.
- [x] Persist imported GPX routes in a per-user route library and isolate malformed files during startup restore.
- [x] Basic chart-click route construction with draft polyline, waypoint undo, route naming and persistent route-library save.
- [x] Saved waypoint rename, reorder and removal with atomic GPX library updates.
- [x] Chart-drag waypoint repositioning, saved waypoint rename/reorder/removal, route-library deletion and catalogue refresh.
- [ ] Route safety validation, including chart coverage, hazards, depth constraints and operator-confirmed passage checks.

## Stage 7 — DOCK, mooring and vessel motion (operator advisory workflow in progress)
- [x] Short-horizon constant-speed/constant-ROT kinematic position prediction with explicit freshness requirements, quality note and WPF chart overlay.
- [x] Straight-berth definitions with local SQLite persistence and validation.
- [x] Validated, persisted vessel profiles including dimensions and GNSS antenna offsets; disable calculations until a saved profile is selected.
- [x] Persisted mooring limits for GNSS freshness, hull-clearance bands and maximum closing/along-berth speeds.
- [x] Operator-controlled mooring session phases with append-only SQLite event history, startup restoration and rollback when persistence fails.
- [x] Explicit NMEA source selection and checksum/freshness validation for mooring position, true heading, SOG and COG; reject missing or invalid inputs.
- [x] Live advisory calculations for hull/antenna clearance, along-berth position, closing/along-berth speed and estimated hull-contact time.
- [x] WPF berth-face and approximate vessel-footprint chart overlay with antenna-offset compensation.
- [ ] Curved/multi-face berth geometry, fenders/bollards, tide/current/wind effects and validated hull-clearance envelopes.
- [ ] Sensor fusion, independent GNSS/heading integrity monitoring and real-vessel acceptance testing.
- [ ] Audit export, multi-session browsing and sensor-trace recording.

## Stage 8 — Weather, tides, recording and packaging (recording and portable packaging core complete)
- [ ] Licensed weather/current/tide providers, timestamped forecasts and route overlays.
- [x] NMEA log recording/replay controls integrated with live source input and timestamp-ordered playback.
- [x] Persistent diagnostic snapshot history core service with corruption reporting and periodic desktop snapshot capture.
- [x] Self-contained Windows x64 portable ZIP packaging workflow.
- [ ] Settings migration, signed installer, automated release publishing and end-to-end release checks.

The order may be adjusted after each stage review. Do not treat roadmap entries as implemented features. Raster tiles, approximate CPA and kinematic predictions are not certified navigation systems; ENC/S-57/S-52 remains a hard release blocker for any claim of professional chart capability.
