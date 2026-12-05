# S-57 geodetic datum transformation status

CaptMate exposes an explicit seven-parameter position-vector Helmert transform from a caller-declared source ellipsoid to WGS 84, including forward and inverse operations. The inverse uses the algebraic inverse of the same small-angle rotation matrix, not a naive sign reversal of the parameters. A 3D geodetic coordinate type carries ellipsoidal height in metres so forward/inverse round trips do not discard height; the legacy 2D GeoPosition overloads remain available for chart geometry. The implementation converts geodetic coordinates to geocentric Cartesian coordinates, applies translations, rotations and scale, and converts the result to WGS 84 geodetic coordinates.

The geometry builder has an overload that applies this transform consistently to reconstructed point, line and polygon vertices. Ellipsoidal circular-arc interpolation can use the transform's source ellipsoid before the completed geometry is transformed.

## Required caller responsibilities

- Supply transformation parameters from an authoritative datum-operation definition appropriate to the ENC cell and intended area.
- Supply the source ellipsoid associated with that operation.
- Confirm that the selected operation is valid for the dataset's actual horizontal datum and epoch.
- Do not infer a transform from the numeric DSPM horizontal datum code alone.

## Limitations

- This is a mathematical Helmert operation, not an EPSG registry or datum-operation selector.
- Only the seven-parameter position-vector convention is implemented; coordinate-frame convention parameters must be converted by the caller.
- Grid-shift operations, time-dependent transformations, vertical datum conversions and coordinate epochs are not implemented.
- Projection integration and planar curve reconstruction in the geographic geometry pipeline remain outstanding.
- Ellipsoidal elliptical arcs and spline regeneration remain unsupported.
- No claim of official S-57/S-52 compliance, ENC type approval or suitability for primary navigation is made.

The transformation is opt-in and cannot silently replace source coordinates or automatically reinterpret unknown datum codes.
