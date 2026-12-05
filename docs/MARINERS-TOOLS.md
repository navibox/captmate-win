# Mariners Tools

## VRM / EBL measurement
The Windows chart workspace provides a two-point VRM/EBL chart cursor:
1. Open the **Tools** tab and choose **Start VRM / EBL measurement**.
2. Click the chart to place the reference origin.
3. Move the pointer to preview the range circle and bearing line, then click again to fix the endpoint.
4. The chart displays range in nautical miles and initial true bearing in degrees.
5. Use **Clear measurement** to remove the overlay.

The origin and endpoint are stored as geographic positions, so the overlay is redrawn against the current chart projection after pan, zoom and chart refresh.

## Scope and limitations
- The range value and true bearing label use the Core great-circle navigation calculations.
- The visual range ring is a chart-space cursor aid; Web Mercator scale distortion means it is not a geodesic safety boundary.
- The tool is not a surveyed measurement, collision-avoidance alarm or certified navigation instrument.
- Mariners notes, clearing lines, route meeting points and docking fender tools remain separate follow-on features and must not be presented as implemented yet.
