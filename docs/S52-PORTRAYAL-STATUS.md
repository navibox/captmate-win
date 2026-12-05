# ENC depth portrayal status

## Implemented baseline

CaptMate currently includes a deliberately limited S-52-oriented display baseline:

- Day, dusk and night colour palettes.
- Basic portrayal for selected common object classes and point markers.
- DEPARE depth-band classification using S-57 DRVAL1 (attribute code 87) and DRVAL2 (attribute code 88).
- User-configurable safety depth in metres in both ENC chart workspaces.
- Visual emphasis for DEPCNT contours whose VALDCO (attribute code 174) matches the configured safety depth.
- Missing, duplicate, malformed, non-finite, negative or reversed depth ranges remain unclassified and fall back to the generic depth-area style.
- Unit tests cover classification boundaries, invalid attribute values, palette differences and safety-contour matching.

The depth-band colours are a pragmatic visual aid. They are not an implementation of the official S-52 Presentation Library conditional symbology procedures. The configurable threshold is a display preference and must not be treated as a vessel's approved safety depth or under-keel-clearance policy.

## Not yet implemented

- Official IHO S-52 Presentation Library lookup tables and edition-specific portrayal rules.
- Conditional symbology procedures, including complete safety contour and safety depth logic.
- Official symbol, line-style and area-pattern libraries.
- Complete display-category filtering, SCAMIN/scale-dependent portrayal, text placement and decluttering.
- Full sounding selection and display rules, isolated danger detection and complete object-class coverage.
- Independent validation against the authoritative S-52 test suite and a reference ECDIS.

## Qualification

Do not describe this baseline as S-52 compliant, type-approved, or suitable for primary navigation. A passing automated test suite verifies only the implemented code paths. Official library licensing, edition matching, reference test data and independent verification remain release blockers.
