# Projected S-57 geometry pipeline status

CaptMate can now reconstruct point, line and area topology from S-57 COUN=EN projected coordinates when the caller supplies:

- The dataset's DSPM coordinate and sounding multipliers.
- An explicit Transverse Mercator definition, including source ellipsoid and projected unit conversion.
- An explicit seven-parameter Helmert operation from that same source ellipsoid to WGS 84.

Binary SG2D/SG3D and ASCII real-coordinate forms are converted to geographic coordinates before topology assembly. SG3D's scaled third coordinate is preserved. The geometry builder applies the explicit datum transform after inverse projection and topology reconstruction. Projected planar three-point circular and elliptical edges are densified in projected space using DSPM compilation scale, COMF and the projection's explicit projected-units-per-metre factor, then inverse-projected. Connected-node endpoints remain owned by the topology references; interpolated edge endpoints are removed where nodes provide the authoritative joins.

## Geographic ellipsoidal arcs

Ellipsoidal three-point circular ARCC arcs are interpolated on an explicitly supplied reference ellipsoid using Vincenty inverse/direct geodesics. The geometry builder accepts this path only when the caller explicitly confirms WGS 84, or when a caller-supplied datum operation provides the source ellipsoid. The interpolator preserves source-datum coordinates; it does not perform a datum conversion itself. Deterministic tests cover a WGS 84 quarter-arc, endpoint preservation, chart-scale segment spacing, unsupported curve definitions and invalid geographic coordinates.

Ellipsoidal elliptical ARCC arcs are a separate construction type and are not approximated as circular arcs. They remain explicitly unsupported pending a specification-backed implementation and authoritative validation vectors.

## Deliberate constraints

- Projection parameters and datum operations are never inferred from numeric DSPM codes.
- The projection ellipsoid and Helmert source ellipsoid must match.
- Projected planar circular and elliptical ARCC curves are supported. CT2D spline/Bezier definitions, ellipsoidal elliptical arcs and unsupported curve surfaces remain rejected; they are never silently treated as geographic.
- Chart-unit (COUN=UC) coordinates, arbitrary projected CRSs, grid-shift operations, vertical datum conversions and coordinate epochs remain unsupported.
- This does not constitute official IHO validation, ENC type approval or navigation-use certification.

The Transverse Mercator implementation currently enforces a three-degree central-meridian domain for its truncated series. Callers must provide authoritative CRS parameters and ensure the operation is appropriate for the cell's area of use.
