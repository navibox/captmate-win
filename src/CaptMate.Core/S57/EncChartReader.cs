using CaptMate.Core.Iso8211;

namespace CaptMate.Core.S57;

/// <summary>Assembles S-57 feature and spatial records from an ISO 8211 data stream.</summary>
public sealed class EncChartReader
{
    private readonly Iso8211Reader _reader = new();

    public ChartDataset Read(Stream stream, string? datasetName = null, ChartDisplayParameters? inheritedParameters = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var chart = new ChartDataset { DatasetName = datasetName };
        if (inheritedParameters is not null)
            chart.DisplayParameters = inheritedParameters;
        foreach (var record in _reader.ReadRecords(stream))
        {
            if (record.LeaderIdentifier == 'L')
                continue;

            if (record.TryGetField("DSPM", out var dspm))
            {
                chart.DisplayParameters = ChartDisplayParameters.DecodeDspm(dspm.Span);
                continue;
            }

            if (record.TryGetField("FRID", out var fridField))
            {
                var builder = new FeatureObjectBuilder()
                    .WithFrid(FeatureRecordDecoder.DecodeFrid(fridField.Span));

                if (record.TryGetField("FOID", out var foidField))
                    builder.WithFoid(FeatureRecordDecoder.DecodeFoid(foidField.Span));
                if (record.TryGetField("ATTF", out var attf))
                    builder.AddAttf(attf.Span);
                if (record.TryGetField("NATF", out var natf))
                    builder.AddNatf(natf.Span);

                var feature = builder.Build();
                if (record.TryGetField("FSPT", out var fspt))
                    feature.AddSpatialReferences(SpatialRecordDecoder.DecodeFeatureSpatialReferences(fspt.Span));
                chart.AddFeature(feature);
                continue;
            }

            if (record.TryGetField("VRID", out var vridField))
            {
                var identifier = SpatialRecordDecoder.DecodeVrid(vridField.Span);
                var coordinates = new List<GeoCoordinate>();
                var nodes = new List<SpatialNodeReference>();
                if (record.TryGetField("SG2D", out var sg2d))
                    coordinates.AddRange(SpatialCoordinateDecoder.Decode2D(
                        sg2d.Span, chart.DisplayParameters.CoordinateMultiplier));
                if (record.TryGetField("SG3D", out var sg3d))
                    coordinates.AddRange(SpatialCoordinateDecoder.Decode3D(
                        sg3d.Span, chart.DisplayParameters.CoordinateMultiplier,
                        chart.DisplayParameters.SoundingMultiplier));
                if (record.TryGetField("VRPT", out var vrpt))
                    nodes.AddRange(SpatialRecordDecoder.DecodeConnectedNodeReferences(vrpt.Span));
                chart.AddSpatialObject(new SpatialObject(identifier, coordinates, nodes));
            }
        }
        return chart;
    }
}
