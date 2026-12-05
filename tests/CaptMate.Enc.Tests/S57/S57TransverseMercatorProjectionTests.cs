using CaptMate.Core.Enc;
using CaptMate.Core.Geo;

namespace CaptMate.Enc.Tests.S57;

public sealed class S57TransverseMercatorProjectionTests
{
    private static S57TransverseMercatorProjection CreateProjection(double centralMeridian = 3) =>
        new(S57ReferenceEllipsoid.Wgs84,
            centralMeridianDegrees: centralMeridian,
            latitudeOfOriginDegrees: 0,
            scaleFactor: 0.9996,
            falseEasting: 500_000,
            falseNorthing: 0);

    [Fact]
    public void Project_CentralMeridianAtEquator_UsesFalseOrigin()
    {
        var projected = CreateProjection().Project(new GeoPosition(0, 3));

        Assert.Equal(500_000, projected.Easting, 6);
        Assert.Equal(0, projected.Northing, 6);
    }

    [Theory]
    [InlineData(0, 3, 3)]
    [InlineData(25.2, 55.3, 54)]
    [InlineData(-33.9, 18.4, 18)]
    [InlineData(60, -2, -1)]
    public void ProjectThenUnproject_RoundTripsGeographicCoordinates(
        double latitude, double longitude, double centralMeridian)
    {
        var projection = CreateProjection(centralMeridian);
        var original = new GeoPosition(latitude, longitude);

        var restored = projection.Unproject(projection.Project(original));

        Assert.Equal(original.LatitudeDegrees, restored.LatitudeDegrees, 7);
        Assert.Equal(original.LongitudeDegrees, restored.LongitudeDegrees, 7);
    }

    [Fact]
    public void Project_RespectsExplicitProjectedUnitScale()
    {
        var meters = CreateProjection();
        var feet = new S57TransverseMercatorProjection(
            S57ReferenceEllipsoid.Wgs84, 3, 0, 0.9996,
            500_000 * 3.280839895013123, 0,
            projectedUnitsPerMeter: 3.280839895013123);
        var position = new GeoPosition(10, 4);

        var meterPoint = meters.Project(position);
        var footPoint = feet.Project(position);

        Assert.Equal(meterPoint.Easting * 3.280839895013123, footPoint.Easting, 5);
        Assert.Equal(meterPoint.Northing * 3.280839895013123, footPoint.Northing, 5);
        Assert.Equal(position.LatitudeDegrees,
            feet.Unproject(footPoint).LatitudeDegrees, 7);
    }

    [Fact]
    public void Project_RejectsCoordinatesOutsideTransverseMercatorDomain()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CreateProjection().Project(new GeoPosition(0, 6.01)));
    }

    [Fact]
    public void Constructor_RejectsInvalidProjectionParameters()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new S57TransverseMercatorProjection(
                S57ReferenceEllipsoid.Wgs84, 0, 0, 0, 0, 0));
    }
}
