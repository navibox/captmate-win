using CaptMate.Core.Iso8211;

namespace CaptMate.Core.S57;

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
                foreach (var field in record.GetFields("FOID"))
                    builder.WithFoid(FeatureRecordDecoder.DecodeFoid(field.Span));
                foreach (var field in record.GetFields("ATTF"))
                    builder.AddAttf(field.Span);
                foreach (var field in record.GetFields("NATF"))
                    builder.AddNatf(field.Span);

                var feature = builder.Build();
                foreach (var field in record.GetFields("FSPT"))
                    feature.AddSpatialReferences(SpatialRecordDecoder.DecodeFeatureSpatialReferences(field.Span));
                chart.AddFeature(feature);
                continue;
            }

            if (record.TryGetField("VRID", out var vridField))
            {
                var identifier = SpatialRecordDecoder.DecodeVrid(vridField.Span);
                var coordinates = new List<GeoCoordinate>();
                var nodes = new List<SpatialNodeReference>();
                foreach (var field in record.GetFields("SG2D"))
                    coordinates.AddRange(SpatialCoordinateDecoder.Decode2D(
                        field.Span, chart.DisplayParameters.CoordinateMultiplier));
                foreach (var field in record.GetFields("SG3D"))
                    coordinates.AddRange(SpatialCoordinateDecoder.Decode3D(
                        field.Span, chart.DisplayParameters.CoordinateMultiplier,
                        chart.DisplayParameters.SoundingMultiplier));
                foreach (var field in record.GetFields("VRPT"))
                    nodes.AddRange(SpatialRecordDecoder.DecodeConnectedNodeReferences(field.Span));
                chart.AddSpatialObject(new SpatialObject(identifier, coordinates, nodes));
            }
        }
        return chart;
    }
}
