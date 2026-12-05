using CaptMate.Core.Enc;
using CaptMate.Core.Geo;

namespace CaptMate.Core.Tests.Enc;

public sealed class S57GeodeticDatumTransformTests
{
    [Fact]
    public void IdentityTransform_PreservesWgs84Position()
    {
        var transform = new S57GeodeticDatumTransform(
            S57ReferenceEllipsoid.Wgs84, 0, 0, 0, 0, 0, 0, 0);

        var result = transform.TransformToWgs84(new GeoPosition(25.2, 55.3));

        Assert.Equal(25.2, result.LatitudeDegrees, 9);
        Assert.Equal(55.3, result.LongitudeDegrees, 9);
    }

    [Fact]
    public void TranslationAlongEquatorialXAxis_ProducesExpectedLongitudeShift()
    {
        var transform = new S57GeodeticDatumTransform(
            S57ReferenceEllipsoid.Wgs84, 1, 0, 0, 0, 0, 0, 0);

        var result = transform.TransformToWgs84(new GeoPosition(0, 0));

        Assert.Equal(0, result.LatitudeDegrees, 9);
        Assert.InRange(result.LongitudeDegrees, 0.0000089, 0.0000091);
    }

    [Fact]
    public void Transform_NormalizesLongitudeAcrossAntimeridian()
    {
        var transform = new S57GeodeticDatumTransform(
            S57ReferenceEllipsoid.Wgs84, 0, 0, 0, 0, 0, 0, 0);

        var result = transform.TransformToWgs84(new GeoPosition(0, 180));

        Assert.Equal(-180, result.LongitudeDegrees, 9);
    }

    [Fact]
    public void Constructor_RejectsNonFiniteParameters()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new S57GeodeticDatumTransform(S57ReferenceEllipsoid.Wgs84,
                double.NaN, 0, 0, 0, 0, 0, 0));
    }
}
