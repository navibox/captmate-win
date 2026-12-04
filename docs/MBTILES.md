# MBTiles offline raster charts

CaptMate Windows can open MBTiles databases as a read-only raster tile source.

## Supported content

- Raster formats: PNG, JPEG/JPG and WebP.
- Required tables and columns are validated before a database is accepted:
  - `metadata(name, value)`
  - `tiles(zoom_level, tile_column, tile_row, tile_data)`
- The file is opened with SQLite read-only mode. CaptMate does not write to or modify the selected MBTiles file.
- The `name`, `format`, `description`, `attribution`, `scheme`, `minzoom`, `maxzoom`, `bounds` and `center` metadata fields are read and validated when present.
- A missing `scheme` defaults to TMS, as required by the MBTiles convention. Explicit `scheme=xyz` uses XYZ row numbering.
- Missing tiles and empty tile blobs are reported as unavailable; they are never replaced with fabricated imagery.
- The provider attribution is surfaced in the chart workspace.

## Current limitations

- Vector MBTiles (PBF/MVT) can be identified by metadata but are not rendered. The desktop viewer explicitly rejects them for now.
- MBTiles are raster basemaps only. They are not ENC/S-57/S-52 charts and are not certified navigation products.
- The viewer uses the MBTiles zoom range and optional center metadata. Bounds are retained as metadata but are not yet used to clip or constrain the viewport.
- This feature does not validate chart licensing or data currency. Users must have the right to use the file and verify its provenance and suitability independently.

## Open a file

In the Chart workspace, choose **Open offline MBTiles…** and select an `.mbtiles` file. The database is opened read-only and tiles are loaded locally without a network request.
