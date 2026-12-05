# Architecture

CaptMate for Windows is an independent C# / .NET 8 WPF application. Android source code is outside this repository.

## Projects
- `src/CaptMate.Core`: navigation, NMEA/AIS, chart services, ISO 8211 decoding, S-57 feature/spatial models, ENC geometry and S-63 security primitives.
- `src/CaptMate.Desktop`: WPF desktop shell and Windows integration.
- `tests/CaptMate.Core.Tests`: existing foundation regression checks.
- `tests/CaptMate.Enc.Tests`: xUnit parser, geometry, ENC update and S-63 tests.

## ENC data flow
ISO 8211 records are decoded into S-57 feature and spatial records. FRID/FOID and ATTF/NATF build feature objects; VRID, SG2D/SG3D, FSPT and VRPT build spatial objects and geometry. ENC update cells are applied sequentially to a base cell. The WPF application consumes domain models; binary parsing remains in Core.

## S-63 security
S-63 processing uses genuine distributor-issued permits, matching signature files, an independently obtained IHO trust anchor and OEM-provisioned hardware identity. Never generate or bundle trust anchors, permits or OEM credentials. This software is not IHO-certified.
