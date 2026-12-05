# Projected S-57 geometry pipeline status

CaptMate can now reconstruct point, line and area topology from S-57 COUN=EN projected coordinates when the caller supplies:

- The dataset's DSPM coordinate and sounding multipliers.
- An explicit Transverse Mercator definition, including source ellipsoid and projected unit conversion.
- An explicit seven-parameter Helmert operation from that same source ellipsoid to WGS 84.

Binary SG2D/SG3D and ASCII real-coordinate forms are converted to geographic coordinates before topology assembly. SG3D's scaled third coordinate is preserved. The geometry builder applies the explicit datum transform after inverse projection and topology reconstruction.

## Deliberate constraints

- Projection parameters and datum operations are never inferred from numeric DSPM codes.
- The projection ellipsoid and Helmert source ellipsoid must match.
- Projected curved edges (ARCC/AR2D/EL2D/CT2D) are rejected by this integrated path until their planar controls are densified in projected space and then inverse-projected. They are not silently treated as geographic.
- Chart-unit (COUN=UC) coordinates, arbitrary projected CRSs, grid-shift operations, vertical datum conversions and coordinate epochs remain unsupported.
- This does not constitute official IHO validation, ENC type approval or navigation-use certification.

The Transverse Mercator implementation currently enforces a six-degree central-meridian domain for its truncated series. Callers must provide authoritative CRS parameters and ensure the operation is appropriate for the cell's area of use.
