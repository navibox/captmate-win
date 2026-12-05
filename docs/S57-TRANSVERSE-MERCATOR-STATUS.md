# S-57 Transverse Mercator projection status

CaptMate now contains an explicit ellipsoidal Transverse Mercator projection primitive with forward and inverse transformations. The caller supplies the reference ellipsoid, central meridian, latitude of origin, scale factor, false easting/northing and projected-units-per-metre conversion.

The projection uses the standard series through sixth order in the longitude-difference term and deliberately rejects inputs more than three degrees from the central meridian. This conservative domain guard prevents callers from relying on the truncated series outside the range covered by its tests. Tests cover the false origin, forward/inverse round trips, alternate projected units and invalid domain input.

## Important boundaries

- Projection parameters are never inferred from S-57 DSPM datum or coordinate-unit codes.
- Projected units are explicit; metres are not assumed.
- The current geometry builder still requires geographic DSPM coordinates. This projection primitive is not yet wired into COUN=EN feature reconstruction.
- No CRS registry, EPSG identifier resolver, datum-operation selector, grid-shift model, coordinate epoch or vertical-datum conversion is provided.
- The projection's useful accuracy domain depends on the selected Transverse Mercator definition and distance from its central meridian; callers must use authoritative CRS parameters and respect the intended area of use.
- This is not an official IHO validation, ENC certification or navigation-use approval.

The next integration step is to preserve projected coordinates through topology and curve reconstruction, then apply the explicitly selected projection and datum operation at the geometry boundary. Treating projected easting/northing values as latitude/longitude is prohibited.
