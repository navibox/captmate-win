using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using CaptMate.Core.Geo;
using CaptMate.Core.Models;

namespace CaptMate.Core.Recording;

/// <summary>
/// Strict GPX 1.1 route import/export. XML DTDs and external resolvers are
/// disabled; only route elements are imported (tracks are not converted).
/// </summary>
public static class GpxRouteStore
{
    private static readonly XNamespace Gpx = "http://www.topografix.com/GPX/1/1";
    private const long MaximumDocumentCharacters = 10 * 1024 * 1024;

    public static async Task<IReadOnlyList<RoutePlan>> ReadRoutesAsync(
        string filePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = MaximumDocumentCharacters,
            Async = true
        };

        await using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read,
            FileShare.Read, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var reader = XmlReader.Create(stream, settings);
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken)
            .ConfigureAwait(false);
        var root = document.Root;
        if (root?.Name != Gpx + "gpx")
            throw new InvalidDataException("The document is not a GPX 1.1 document.");

        var routes = new List<RoutePlan>();
        var routeIndex = 0;
        foreach (var routeElement in root.Elements(Gpx + "rte"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            routeIndex++;
            var waypoints = new List<RouteWaypoint>();
            var waypointIndex = 0;
            foreach (var point in routeElement.Elements(Gpx + "rtept"))
            {
                waypointIndex++;
                if (!double.TryParse((string?)point.Attribute("lat"), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var latitude) ||
                    !double.TryParse((string?)point.Attribute("lon"), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var longitude))
                    throw new InvalidDataException($"Route {routeIndex}, waypoint {waypointIndex} has invalid coordinates.");

                try
                {
                    var position = new GeoPosition(latitude, longitude);
                    var name = (string?)point.Element(Gpx + "name");
                    waypoints.Add(new RouteWaypoint(
                        $"route-{routeIndex}-wp-{waypointIndex}",
                        string.IsNullOrWhiteSpace(name) ? $"Waypoint {waypointIndex}" : name.Trim(),
                        position));
                }
                catch (ArgumentOutOfRangeException exception)
                {
                    throw new InvalidDataException($"Route {routeIndex}, waypoint {waypointIndex} is outside geographic limits.", exception);
                }
            }

            if (waypoints.Count < 2)
                throw new InvalidDataException($"GPX route {routeIndex} contains fewer than two route points.");

            var routeName = (string?)routeElement.Element(Gpx + "name");
            routes.Add(new RoutePlan($"gpx-route-{routeIndex}",
                string.IsNullOrWhiteSpace(routeName) ? $"Imported route {routeIndex}" : routeName.Trim(),
                waypoints));
        }

        return routes;
    }

    public static async Task WriteRouteAsync(
        string filePath, RoutePlan route, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(route);
        var fullPath = Path.GetFullPath(filePath);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var temporaryPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        var root = new XElement(Gpx + "gpx",
            new XAttribute("version", "1.1"),
            new XAttribute("creator", "CaptMate Windows"),
            new XElement(Gpx + "rte",
                new XElement(Gpx + "name", route.Name),
                route.Waypoints.Select(waypoint =>
                    new XElement(Gpx + "rtept",
                        new XAttribute("lat", waypoint.Position.LatitudeDegrees.ToString("R", CultureInfo.InvariantCulture)),
                        new XAttribute("lon", waypoint.Position.LongitudeDegrees.ToString("R", CultureInfo.InvariantCulture)),
                        new XElement(Gpx + "name", waypoint.Name)))));
        var document = new XDocument(new XDeclaration("1.0", "utf-8", null), root);

        try
        {
            await using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 16 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var settings = new XmlWriterSettings { Async = true, Encoding = new System.Text.UTF8Encoding(false), Indent = true };
                using var writer = XmlWriter.Create(stream, settings);
                await document.SaveAsync(writer, SaveOptions.None, cancellationToken).ConfigureAwait(false);
                await writer.FlushAsync().ConfigureAwait(false);
            }
            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }
}
