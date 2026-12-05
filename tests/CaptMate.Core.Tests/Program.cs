using Microsoft.Data.Sqlite;
using CaptMate.Core.Geo;
using CaptMate.Core.Charts;
using CaptMate.Core.Diagnostics;
using CaptMate.Core.Models;
using CaptMate.Core.Parsing;
using CaptMate.Core.Networking;
using CaptMate.Core.Recording;
using CaptMate.Core.Enc;
using System.Net;
using System.Net.Sockets;
using System.Text;

var tests = new (string Name, Action Run)[]
{
    ("Web Mercator projection and tile addressing", TestWebMercator),
    ("Chart viewport and layer models", TestChartModels),
    ("Geographic chart coverage and antimeridian", TestGeographicBounds),
    ("ISO 8211 record framing and directory validation", TestIso8211Reader),
    ("S-57 DDR field definition parsing", TestS57DataDescriptiveRecord),
    ("S-57 data-record DDR schema validation", TestS57DataRecord),
    ("S-57 fixed and variable-width ASCII format-control decoding", TestS57FormatControlDecoder),
    ("S-57 FRID and FOID feature identity decoding", TestS57FeatureIdentity),
    ("S-57 ATTF/NATF attributes and feature object assembly", TestS57FeatureObject),
    ("S-57 FFPT feature relationship decoding", TestS57FeatureFeaturePointers),
    ("S-57 attribute update and delete markers", TestS57AttributeUpdateReader),
    ("S-57 transactional feature update application", TestS57FeatureUpdateTransaction),
    ("S-57 transactional vector update application", TestS57VectorUpdateTransaction),
    ("S-57 atomic cell update transaction", TestS57UpdateTransaction),
    ("S-57 update interchange-set reader", TestS57UpdateSetReader),
    ("S-57 catalogue-driven attribute interpretation", TestS57AttributeCatalogue),
    ("S-57 IHO OCDD 3.1 catalogue import", TestS57ObjectCatalogueReader),
    ("S-57 cross-cell feature pointer resolution", TestS57ExchangeSetCollectionResolver),
    ("S-57 binary exchange-set import", TestS57ExchangeSetReader),
    ("S-57 FSPT spatial pointer decoding", TestS57SpatialPointers),
    ("S-57 vector record and coordinate decoding", TestS57VectorRecord),
    ("S-57 planar circular arc interpolation", TestS57PlanarArcInterpolator),
    ("S-57 ellipsoidal circular arc interpolation", TestS57EllipsoidalArcInterpolator),
    ("S-57 update control field decoding", TestS57UpdateControlReader),
    ("S-57 DSPM coordinate multiplier decoding", TestS57DataSetParameters),
    ("S-57 point, line and polygon topology reconstruction", TestS57GeometryBuilder),
    ("Chart zoom range validation", TestChartZoomRange),
    ("Chart layer settings persistence and validation", () => TestChartLayerSettingsAsync().GetAwaiter().GetResult()),
    ("Tile loading and disk cache", () => TestTileLoaderAsync().GetAwaiter().GetResult()),
    ("Chart settings persistence", () => TestChartSettingsStoreAsync().GetAwaiter().GetResult()),
    ("MBTiles offline reader", () => TestMbTilesReaderAsync().GetAwaiter().GetResult()),
    ("Bearing normalization", () =>
    {
        AssertNear(350, NavigationMath.NormalizeBearing(-10), 1e-9);
        AssertNear(0, NavigationMath.NormalizeBearing(720), 1e-9);
    }),
    ("Secure GPX route import and export", () => TestGpxRouteStoreAsync().GetAwaiter().GetResult()),
    ("Persistent GPX route library", () => TestRouteLibraryStoreAsync().GetAwaiter().GetResult()),
    ("Route planning and progress calculations", () =>
    {
        var route = new RoutePlan("route-1", "Northbound test",
        [
            new RouteWaypoint("wp-1", "Start", new GeoPosition(0, 0)),
            new RouteWaypoint("wp-2", "Turn", new GeoPosition(0, 1)),
            new RouteWaypoint("wp-3", "Finish", new GeoPosition(1, 1))
        ]);
        Assert(route.LegCount == 2 && route.TotalDistanceNauticalMiles > 119,
            "A route should calculate leg count and total great-circle distance.");

        var now = DateTimeOffset.Parse("2026-12-04T10:00:00Z");
        var speed = new DataValue<double>(10, now, "gps");
        var progress = RouteNavigation.Calculate(route, 0, new GeoPosition(0.1, 0.5), speed, now);
        AssertNear(90, progress.LegBearingTrueDegrees, 0.01);
        Assert(progress.CrossTrackErrorNauticalMiles < 0,
            "A position left of an eastbound leg should have negative signed XTE.");
        Assert(progress.DistanceToWaypointNauticalMiles > 29 &&
            progress.DistanceToWaypointNauticalMiles < 31,
            "Distance to the active waypoint should be computed from own-ship position.");
        Assert(progress.EstimatedArrivalAt is not null && progress.HasValidSpeed,
            "A positive usable speed should produce an ETA.");

        var invalidSpeed = new DataValue<double>(0, now, "gps", DataQuality.Invalid);
        var noEta = RouteNavigation.Calculate(route, 0, new GeoPosition(0, 0), invalidSpeed, now);
        Assert(!noEta.HasValidSpeed && noEta.EstimatedArrivalAt is null,
            "Invalid speed data must not be used to invent an ETA.");
        var staleSpeed = speed with { ReceivedAt = now.AddMinutes(-5) };
        var staleEta = RouteNavigation.Calculate(route, 0, new GeoPosition(0, 0),
            staleSpeed, now, TimeSpan.FromSeconds(30));
        Assert(!staleEta.HasValidSpeed && staleEta.EstimatedArrivalAt is null,
            "Stale speed data must not be used to calculate route ETA.");

        AssertThrows<ArgumentException>(() => new RoutePlan("bad", "Duplicate IDs",
        [
            new RouteWaypoint("same", "A", new GeoPosition(0, 0)),
            new RouteWaypoint("same", "B", new GeoPosition(0, 1))
        ]));
        AssertThrows<ArgumentException>(() => new RoutePlan("short", "Too short",
            [new RouteWaypoint("only", "Only", new GeoPosition(0, 0))]));
    }),
    ("Nautical mile distance", () =>
    {
        var start = new GeoPosition(0, 0);
        var oneNauticalMileEast = new GeoPosition(0, 1.0 / 60.0);
        AssertNear(1, NavigationMath.DistanceNauticalMiles(start, oneNauticalMileEast), 0.002);
    }),
    ("Initial bearing", () =>
    {
        AssertNear(90, NavigationMath.InitialBearingDegrees(
            new GeoPosition(0, 0), new GeoPosition(0, 1)), 1e-9);
        AssertNear(0, NavigationMath.InitialBearingDegrees(
            new GeoPosition(0, 0), new GeoPosition(1, 0)), 1e-9);
    }),
    ("Great-circle destination and antimeridian wrapping", () =>
    {
        var east = NavigationMath.Destination(new GeoPosition(0, 0), 90, 60);
        AssertNear(0, east.LatitudeDegrees, 1e-8);
        AssertNear(1, east.LongitudeDegrees, 0.002);

        var acrossDateLine = NavigationMath.Destination(new GeoPosition(0, 179.9), 90, 20);
        Assert(acrossDateLine.LongitudeDegrees is >= -180 and <= 180,
            "A great-circle destination crossing the antimeridian must remain in WGS-84 longitude bounds.");

        AssertThrows<ArgumentOutOfRangeException>(() =>
            NavigationMath.Destination(new GeoPosition(0, 0), double.NaN, 1));
        AssertThrows<ArgumentOutOfRangeException>(() =>
            NavigationMath.Destination(new GeoPosition(0, 0), 90, double.PositiveInfinity));
    }),
    ("Speed conversions", () =>
    {
        AssertNear(1, NavigationMath.KnotsToMetersPerSecond(1.943844492), 1e-6);
        AssertNear(10, NavigationMath.KilometersPerHourToKnots(18.52), 1e-9);
    }),
    ("Coordinate validation", () =>
    {
        AssertThrows<ArgumentOutOfRangeException>(() => _ = new GeoPosition(91, 0));
        AssertThrows<ArgumentOutOfRangeException>(() => _ = new GeoPosition(0, 181));
    }),
    ("Data freshness and quality", () =>
    {
        var received = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var value = new DataValue<double>(12.5, received, "test-source");
        Assert(value.IsUsable, "Valid data should be usable.");
        Assert(value.IsStale(received.AddMinutes(2), TimeSpan.FromMinutes(1)),
            "Old data should be stale.");
        var invalid = value with { Quality = DataQuality.Invalid };
        Assert(!invalid.IsUsable, "Invalid data must not be usable.");
    }),
    ("NMEA connection profile validation", () =>
    {
        var tcp = new NmeaConnectionProfile(
            "ais-wifi", "AIS Wi-Fi", NmeaTransportProtocol.TcpClient, 10110,
            Host: "192.168.4.1");
        Assert(tcp.IsValid, "A TCP source with a host and valid port should be accepted.");

        var missingHost = tcp with { Host = null };
        Assert(!missingHost.IsValid && missingHost.Validate().Any(error => error.Contains("host", StringComparison.OrdinalIgnoreCase)),
            "A TCP source without a host should be rejected with a useful message.");

        var invalidPort = tcp with { Port = 70000 };
        Assert(!invalidPort.IsValid, "Ports outside the TCP/UDP range should be rejected.");

        var udp = new NmeaConnectionProfile(
            "bridge-udp", "Bridge UDP", NmeaTransportProtocol.UdpListener, 10110,
            LocalAddress: "0.0.0.0", AutoReconnect: false);
        Assert(udp.IsValid, "A UDP listener with a valid local bind address should be accepted.");

        var invalidMulticast = udp with { MulticastGroup = "192.168.1.20" };
        Assert(!invalidMulticast.IsValid, "A unicast address must not be accepted as a multicast group.");
    }),
    ("NMEA navigation state decoding", TestNmeaNavigationProcessor),
    ("NMEA 0183 parsing and checksum", () =>
    {
        const string payload = "GPRMC,123519,A,4807.038,N,01131.000,E,022.4,084.4,230394,003.1,W";
        var checksum = Nmea0183Parser.ComputeChecksum(payload);
        var line = "$" + payload + "*" + checksum.ToString("X2");
        Assert(Nmea0183Parser.TryParse(line + "\r\n", out var parsed, out var error, "test-nmea"),
            error ?? "Valid NMEA sentence should parse.");
        Assert(parsed is not null, "Parsed sentence should be returned.");
        Assert(parsed!.TalkerId == "GP" && parsed.Formatter == "RMC", "Talker and formatter should be split.");
        Assert(parsed.Fields.Count == 11 && parsed.Fields[1] == "A", "Fields, including their positions, should be preserved.");
        Assert(parsed.ChecksumStatus == NmeaChecksumStatus.Valid, "Checksum should be valid.");
        Assert(parsed.SourceId == "test-nmea", "Source ID should be retained.");

        var badChecksum = line[..^2] + "00";
        Assert(Nmea0183Parser.TryParse(badChecksum, out var bad, out _), "Checksum mismatch should remain inspectable.");
        Assert(bad!.ChecksumStatus == NmeaChecksumStatus.Invalid, "Checksum mismatch must be marked invalid.");

        Assert(Nmea0183Parser.TryParse("$GPTST,one,,three", out var noChecksum, out _),
            "A sentence without checksum should parse.");
        Assert(noChecksum!.ChecksumStatus == NmeaChecksumStatus.NotPresent, "Missing checksum must be explicit.");
        Assert(noChecksum.Fields.Count == 3 && noChecksum.Fields[1] == "", "Empty fields must be preserved.");

        Assert(!Nmea0183Parser.TryParse("GPRMC,1,2", out _, out _), "Missing start marker should fail.");
        Assert(!Nmea0183Parser.TryParse("$GPRMC,1*GG", out _, out _), "Malformed checksum should fail.");
        Assert(Nmea0183Parser.TryParse("!AIVDM,1,1,,A,payload", out var ais, out _),
            "AIS VDM sentences should be accepted.");
        Assert(ais!.TalkerId == "AI" && ais.Formatter == "VDM", "AIS identifier should be split.");
    }),
    ("AIS multipart VDM/VDO assembly", () =>
    {
        var assembler = new AisMessageAssembler();
        var time = DateTimeOffset.Parse("2026-12-04T00:00:00Z");

        NmeaSentence Sentence(string formatter, string source, string total, string number,
            string sequence, string channel, string payload, string fill,
            NmeaChecksumStatus checksum = NmeaChecksumStatus.Valid) =>
            new("!" + formatter, "AI", formatter,
                new[] { total, number, sequence, channel, payload, fill },
                checksum, time, source);

        Assert(!assembler.TryAdd(Sentence("VDM", "ais-a", "2", "1", "3", "A", "55", "0"),
            out var partial, out var firstError), firstError ?? "First fragment should be buffered.");
        Assert(partial is null, "An incomplete AIS message must not be emitted.");

        Assert(assembler.TryAdd(Sentence("VDM", "ais-a", "2", "2", "3", "A", "66", "2"),
            out var complete, out var secondError), secondError ?? "Second fragment should complete the message.");
        Assert(complete is not null && complete.Payload == "5566" && complete.FillBits == 2,
            "Fragments must be concatenated in order and retain final fill bits.");
        Assert(complete!.SourceId == "ais-a" && complete.Channel == "A",
            "AIS source and radio channel must be retained.");

        Assert(assembler.TryAdd(Sentence("VDO", "own-ship", "1", "1", "", "B", "55", "0"),
            out var single, out var singleError), singleError ?? "Single-fragment VDO should pass through.");
        Assert(single!.Formatter == "VDO" && single.SourceId == "own-ship",
            "VDO own-vessel messages must remain distinguishable from VDM targets.");

        Assert(!assembler.TryAdd(Sentence("VDM", "ais-a", "1", "1", "", "A", "55", "0",
            NmeaChecksumStatus.Invalid), out _, out var checksumError) &&
            checksumError!.Contains("checksum", StringComparison.OrdinalIgnoreCase),
            "Invalid-checksum AIS data must not be assembled.");

        Assert(!assembler.TryAdd(Sentence("VDM", "ais-a", "2", "2", "missing", "A", "66", "0"),
            out _, out var missingError) &&
            missingError!.Contains("first fragment", StringComparison.OrdinalIgnoreCase),
            "An orphan continuation fragment must be rejected.");

        Assert(!assembler.TryAdd(Sentence("VDM", "ais-a", "2", "1", "expired", "A", "55", "0"),
            out _, out _), "An expired test assembly should start as pending.");
        var removed = assembler.ClearExpired(time.AddSeconds(11));
        Assert(removed == 1, "Incomplete AIS assemblies must expire instead of accumulating forever.");
    }),
    ("AIS payload decoding", TestAisPayloadDecoding),
    ("AIS NMEA processing pipeline", TestAisNmeaProcessing),
    ("AIS target aggregation and expiry", TestAisTargetStore),
    ("AIS CPA calculation and freshness", TestCpaCalculator),
    ("CPA alarm lifecycle and acknowledgement", TestCpaAlarmMonitor),
    ("Short-horizon vessel motion prediction", TestVesselMotionPredictor),
    ("NMEA per-source diagnostics", TestNmeaDiagnostics),
    ("Persistent NMEA diagnostic history", () => TestNmeaDiagnosticHistoryAsync().GetAwaiter().GetResult()),
    ("NMEA recording and replay", () => TestNmeaRecordingAsync().GetAwaiter().GetResult()),
    ("NMEA TCP stream line framing", () =>
    {
        var framer = new NmeaLineFramer();
        var first = System.Text.Encoding.ASCII.GetBytes("$GPRMC,one*00\r");
        var second = System.Text.Encoding.ASCII.GetBytes("\n$GPGGA,two*00\r\n$GP");
        var third = System.Text.Encoding.ASCII.GetBytes("VTG,three*00\n");

        Assert(framer.Feed(first).Count == 0, "A partial CRLF line must remain buffered.");
        var lines = framer.Feed(second);
        Assert(lines.Count == 2 && lines[0] == "$GPRMC,one*00" && lines[1] == "$GPGGA,two*00",
            "Multiple complete CRLF lines should be emitted.");
        var final = framer.Feed(third);
        Assert(final.Count == 1 && final[0] == "$GPVTG,three*00",
            "A sentence split across TCP reads should be reconstructed.");

        var datagramFramer = new NmeaLineFramer();
        Assert(datagramFramer.Feed(System.Text.Encoding.ASCII.GetBytes("$GPRMC,udp")).Count == 0,
            "An unterminated datagram line should remain pending until completed.");
        var pending = datagramFramer.CompletePendingLine();
        Assert(pending.Count == 1 && pending[0] == "$GPRMC,udp",
            "A final UDP datagram line without newline should be emitted.");

        AssertThrows<InvalidDataException>(() =>
            new NmeaLineFramer(16).Feed(System.Text.Encoding.ASCII.GetBytes("12345678901234567")));
        AssertThrows<InvalidDataException>(() =>
            new NmeaLineFramer().Feed(new byte[] { 0xFF }));
    }),
    ("TCP receiver loopback integration", () =>
        TestTcpReceiverAsync().GetAwaiter().GetResult()),
    ("TCP reconnect loopback integration", () =>
        TestTcpReconnectAsync().GetAwaiter().GetResult()),
    ("UDP receiver loopback integration", () =>
        TestUdpReceiverAsync().GetAwaiter().GetResult()),
    ("NMEA connection profile persistence", () => TestNmeaProfileStoreAsync().GetAwaiter().GetResult()),
    ("Multiple NMEA source lifecycle", () =>
        TestMultipleNmeaSourcesAsync().GetAwaiter().GetResult()),
    ("Vessel position availability", () =>
    {
        var state = new VesselState
        {
            LatitudeDegrees = new DataValue<double>(25, DateTimeOffset.UtcNow, "gps"),
            LongitudeDegrees = new DataValue<double>(55, DateTimeOffset.UtcNow, "gps")
        };
        Assert(state.HasUsablePosition, "Valid GPS coordinates should be available.");
    })
};

var failures = 0;
foreach (var test in tests)
{
    try
    {
        test.Run();
        Console.WriteLine($"PASS  {test.Name}");
    }
    catch (Exception exception)
    {
        failures++;
        Console.WriteLine($"FAIL  {test.Name}: {exception.Message}");
    }
}

Console.WriteLine($"\n{tests.Length - failures}/{tests.Length} checks passed.");
return failures == 0 ? 0 : 1;



static void TestWebMercator()
{
    var origin = WebMercatorProjection.Project(new GeoPosition(0, 0), 0);
    AssertNear(128, origin.X, 1e-9);
    AssertNear(128, origin.Y, 1e-9);

    var position = new GeoPosition(25, 55);
    var projected = WebMercatorProjection.Project(position, 8);
    var restored = WebMercatorProjection.Unproject(projected, 8);
    AssertNear(position.LatitudeDegrees, restored.LatitudeDegrees, 1e-9);
    AssertNear(position.LongitudeDegrees, restored.LongitudeDegrees, 1e-9);

    var centerTile = WebMercatorProjection.GetTile(new GeoPosition(0, 0), 2);
    Assert(centerTile == new TileCoordinate(2, 2, 2),
        "The equator and prime meridian should resolve to the expected XYZ tile.");

    var eastEdge = WebMercatorProjection.GetTile(new GeoPosition(0, 180), 2);
    Assert(eastEdge.X == 0 && eastEdge.Y == 2,
        "The antimeridian must wrap to the first tile column.");

    var polar = WebMercatorProjection.Project(new GeoPosition(90, 0), 4);
    var maxY = 256 * Math.Pow(2, 4);
    Assert(polar.Y >= 0 && polar.Y < maxY / 2,
        "Polar input must be clamped to the Web Mercator latitude limit.");

    AssertThrows<ArgumentOutOfRangeException>(() =>
        WebMercatorProjection.Project(new GeoPosition(0, 0), 23));
}


static async Task TestTileLoaderAsync()
{
    var cache = Path.Combine(Path.GetTempPath(), $"captmate-tiles-{Guid.NewGuid():N}");
    var payload = Encoding.UTF8.GetBytes("fake-tile-payload");
    var handler = new StubHttpMessageHandler(_ =>
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(payload)
        };
        response.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");
        return response;
    });
    using var client = new HttpClient(handler);
    using var loader = new TileLoader(cache, client);
    var source = new TileSourceDefinition("test-source", "Test source",
        "https://tiles.example.test/{z}/{x}/{y}.png", "Test attribution",
        minimumZoom: 0, maximumZoom: 4);
    var tile = new TileCoordinate(2, 1, 1);

    try
    {
        var downloaded = await loader.LoadAsync(source, tile);
        Assert(downloaded.Status == TileLoadStatus.Downloaded &&
            downloaded.Content!.SequenceEqual(payload),
            "The first tile request must download and return the original bytes.");
        Assert(downloaded.Attribution == "Test attribution" &&
            downloaded.ContentType == "image/png",
            "Tile result must preserve provider attribution and media type.");

        var cached = await loader.LoadAsync(source, tile);
        Assert(cached.Status == TileLoadStatus.LoadedFromCache &&
            cached.Content!.SequenceEqual(payload),
            "The second tile request must return the disk-cached bytes.");
        Assert(handler.RequestCount == 1,
            "A cache hit must not issue another HTTP request.");

        var notFoundHandler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound));
        using var notFoundClient = new HttpClient(notFoundHandler);
        using var notFoundLoader = new TileLoader(httpClient: notFoundClient);
        var missing = await notFoundLoader.LoadAsync(source, new TileCoordinate(2, 2, 1));
        Assert(missing.Status == TileLoadStatus.NotFound && missing.Content is null,
            "HTTP 404 must be reported as a missing tile, not as valid chart data.");

        var largeHandler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[2048])
            });
        using var largeClient = new HttpClient(largeHandler);
        using var smallLimitLoader = new TileLoader(httpClient: largeClient, maximumTileBytes: 1024);
        var tooLarge = await smallLimitLoader.LoadAsync(source, new TileCoordinate(2, 3, 1));
        Assert(tooLarge.Status == TileLoadStatus.TooLarge && tooLarge.Content is null,
            "Oversized tile responses must be rejected.");

        var badSource = new TileSourceDefinition("bad", "Bad source",
            "file:///tmp/{z}/{x}/{y}", "Attribution");
        var invalid = await loader.LoadAsync(badSource, tile);
        Assert(invalid.Status == TileLoadStatus.InvalidSource,
            "Invalid tile source definitions must fail before network access.");
    }
    finally
    {
        if (Directory.Exists(cache))
            Directory.Delete(cache, recursive: true);
    }
}


static void TestChartZoomRange()
{
    var online = new ChartZoomRange(2, 18);
    Assert(online.Clamp(0) == 2 && online.Clamp(22) == 18,
        "A chart source zoom range should clamp lower and upper requests.");
    Assert(online.Contains(10) && !online.Contains(19),
        "Zoom range containment should be explicit.");

    var offline = new ChartZoomRange(5, 12);
    Assert(offline.Clamp(3) == 5 && offline.Clamp(20) == 12,
        "An offline chart should constrain zoom to its available coverage.");
    AssertThrows<ArgumentOutOfRangeException>(() => _ = new ChartZoomRange(13, 12));
}

static void TestChartModels()
{
    var viewport = new ChartViewport(new GeoPosition(0, 0), 3, 800, 600);
    var center = viewport.ScreenToPosition(400, 300);
    AssertNear(0, center.LatitudeDegrees, 1e-9);
    AssertNear(0, center.LongitudeDegrees, 1e-9);

    var xyz = new TileSourceDefinition("nautical-base", "Nautical base",
        "https://tiles.example.com/{z}/{x}/{y}.png", "© Example Chart Provider",
        minimumZoom: 2, maximumZoom: 12);
    Assert(xyz.Validate().Count == 0, "A complete HTTPS XYZ source should validate.");
    Assert(xyz.TryBuildTileUri(new TileCoordinate(2, 2, 2), out var xyzUri, out var xyzError),
        xyzError ?? "A valid XYZ tile URL should be generated.");
    Assert(xyzUri!.AbsoluteUri == "https://tiles.example.com/2/2/2.png",
        "XYZ tile coordinates must be substituted without changing their values.");

    var tms = new TileSourceDefinition("tms", "TMS source",
        "https://tiles.example.com/{z}/{x}/{y}.png", "Provider attribution",
        minimumZoom: 0, maximumZoom: 10, yOrigin: TileYOrigin.BottomLeft);
    Assert(tms.TryBuildTileUri(new TileCoordinate(2, 2, 2), out var tmsUri, out var tmsError),
        tmsError ?? "A valid TMS tile URL should be generated.");
    Assert(tmsUri!.AbsoluteUri == "https://tiles.example.com/2/2/1.png",
        "TMS tile Y must be inverted within its zoom level.");

    Assert(!xyz.TryBuildTileUri(new TileCoordinate(1, 0, 0), out _, out _),
        "A tile outside the source zoom range must be rejected.");
    var unsafeSource = new TileSourceDefinition("unsafe", "Unsafe",
        "file:///tiles/{z}/{x}/{y}.png", "Provider");
    Assert(unsafeSource.Validate().Count > 0,
        "Non-HTTP tile URLs must be rejected.");
    var incompleteSource = new TileSourceDefinition("incomplete", "Incomplete",
        "https://tiles.example.com/{z}/{x}.png", "");
    Assert(incompleteSource.Validate().Count >= 2,
        "Missing URL tokens and attribution must be reported.");

    var layer = new ChartLayer("base-map", "Base map", ChartLayerKind.RasterTiles,
        isVisible: true, opacity: 0.75, zIndex: 10, attribution: "Chart provider");
    Assert(layer.Id == "base-map" && layer.IsVisible && layer.Opacity == 0.75 &&
        layer.ZIndex == 10 && layer.Attribution == "Chart provider",
        "Chart layers must retain visibility, opacity, order and attribution metadata.");

    AssertThrows<ArgumentOutOfRangeException>(() =>
        _ = new ChartLayer("bad", "Bad opacity", ChartLayerKind.Overlay, opacity: 1.5));
    AssertThrows<ArgumentOutOfRangeException>(() =>
        _ = new ChartViewport(new GeoPosition(0, 0), 3, 0, 600));
}

static async Task TestRouteLibraryStoreAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateRouteLibraryTests", Guid.NewGuid().ToString("N"));
    try
    {
        var store = new RouteLibraryStore(directory);
        Assert((await store.LoadAllAsync()).Count == 0,
            "A missing route library should load as an empty catalogue.");
        var route = new RoutePlan("route-1", "Saved approach",
        [
            new RouteWaypoint("wp-1", "Start", new GeoPosition(25, 55)),
            new RouteWaypoint("wp-2", "Berth", new GeoPosition(25.1, 55.1))
        ]);
        var savedPath = await store.AddAsync(route);
        Assert(File.Exists(savedPath), "Adding a route should create a GPX file in the route library.");
        var loaded = await store.LoadAllAsync();
        Assert(loaded.Count == 1 && loaded[0].IsValid &&
            loaded[0].Route!.Name == "Saved approach",
            "The route library should restore a persisted GPX route.");
        var editedRoute = new RoutePlan("route-1", "Saved approach",
        [
            new RouteWaypoint("wp-2", "Berth", new GeoPosition(25.1, 55.1)),
            new RouteWaypoint("wp-1", "Start renamed", new GeoPosition(25, 55))
        ]);
        await store.UpdateAsync(savedPath, editedRoute);
        var edited = await store.LoadAllAsync();
        Assert(edited.Count == 1 && edited[0].Route!.Waypoints[0].Name == "Berth" &&
            edited[0].Route.Waypoints[1].Name == "Start renamed",
            "Updating a saved route should atomically persist waypoint order and names.");
        await AssertThrowsAsync<ArgumentException>(() =>
            store.UpdateAsync(Path.Combine(directory, "..", "outside.gpx"), editedRoute));
        await AssertThrowsAsync<ArgumentException>(() =>
            store.DeleteAsync(Path.Combine(directory, "..", "outside.gpx")));
        await store.DeleteAsync(savedPath);
        Assert((await store.LoadAllAsync()).Count == 0 && !File.Exists(savedPath),
            "Deleting a saved route should remove its GPX file from the catalogue.");

        await File.WriteAllTextAsync(Path.Combine(directory, "damaged.gpx"), "not XML");
        var withDamage = await store.LoadAllAsync();
        Assert(withDamage.Count == 1 && withDamage.Count(item => !item.IsValid) == 1,
            "One damaged route file should be reported without preventing other routes from loading.");
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}

static async Task TestGpxRouteStoreAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateGpxTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "route.gpx");
    try
    {
        var route = new RoutePlan("route-1", "Harbour approach",
        [
            new RouteWaypoint("wp-1", "Pilot station", new GeoPosition(25.1, 55.2)),
            new RouteWaypoint("wp-2", "Fairway", new GeoPosition(25.2, 55.3)),
            new RouteWaypoint("wp-3", "Berth", new GeoPosition(25.25, 55.35))
        ]);
        await GpxRouteStore.WriteRouteAsync(path, route);
        var imported = await GpxRouteStore.ReadRoutesAsync(path);
        Assert(imported.Count == 1 && imported[0].Name == route.Name &&
            imported[0].Waypoints.Count == 3,
            "GPX export/import should preserve route name and waypoint count.");
        AssertNear(route.Waypoints[1].Position.LatitudeDegrees,
            imported[0].Waypoints[1].Position.LatitudeDegrees, 1e-9);
        Assert(imported[0].Waypoints[2].Name == "Berth",
            "GPX export/import should preserve waypoint names.");

        var invalid = Path.Combine(directory, "invalid.gpx");
        await File.WriteAllTextAsync(invalid, """
            <!DOCTYPE gpx [<!ENTITY xxe SYSTEM "file:///etc/passwd">]>
            <gpx xmlns="http://www.topografix.com/GPX/1/1" version="1.1"><rte><name>&xxe;</name></rte></gpx>
            """);
        await AssertThrowsAsync<System.Xml.XmlException>(() => GpxRouteStore.ReadRoutesAsync(invalid));

        var shortRoute = Path.Combine(directory, "short.gpx");
        await File.WriteAllTextAsync(shortRoute, """
            <gpx xmlns="http://www.topografix.com/GPX/1/1" version="1.1">
              <rte><name>Too short</name><rtept lat="25" lon="55"/></rte>
            </gpx>
            """);
        await AssertThrowsAsync<InvalidDataException>(() => GpxRouteStore.ReadRoutesAsync(shortRoute));
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}

static void TestVesselMotionPredictor()
{
    var now = DateTimeOffset.Parse("2026-12-04T10:00:00Z");
    var course = new DataValue<double>(90, now, "gps");
    var speed = new DataValue<double>(10, now, "gps");
    var straight = VesselMotionPredictor.Predict(new GeoPosition(0, 0),
        course, speed, null, now, TimeSpan.FromSeconds(30),
        TimeSpan.FromHours(1), TimeSpan.FromMinutes(30));
    Assert(straight.Points.Count == 2 && !straight.TurnRateApplied,
        "Straight-line prediction should produce the requested time samples.");
    AssertNear(0.1666667, straight.Points[^1].Position.LongitudeDegrees, 0.002);
    AssertNear(0, straight.Points[^1].Position.LatitudeDegrees, 0.002);

    var turning = VesselMotionPredictor.Predict(new GeoPosition(0, 0),
        new DataValue<double>(0, now, "gps"),
        speed,
        new DataValue<double>(1, now, "gyro"),
        now, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), TimeSpan.FromMinutes(30));
    Assert(turning.TurnRateApplied && turning.Points[^1].Position.LongitudeDegrees > 0 &&
        turning.Points[^1].Position.LatitudeDegrees > 0,
        "A positive ROT while initially northbound should produce a curved eastward prediction.");

    AssertThrows<InvalidOperationException>(() => VesselMotionPredictor.Predict(
        new GeoPosition(0, 0), course with { Quality = DataQuality.Stale }, speed, null,
        now, TimeSpan.FromSeconds(30), TimeSpan.FromHours(1), TimeSpan.FromMinutes(10)));
}

static void TestCpaAlarmMonitor()
{
    var now = DateTimeOffset.Parse("2026-12-04T10:00:00Z");
    var ownShip = new VesselState
    {
        LatitudeDegrees = new DataValue<double>(0, now, "gps"),
        LongitudeDegrees = new DataValue<double>(0, now, "gps"),
        CourseOverGroundDegrees = new DataValue<double>(90, now, "gps"),
        SpeedOverGroundKnots = new DataValue<double>(10, now, "gps")
    };
    var target = new AisTarget
    {
        Mmsi = 123456789,
        LatitudeDegrees = new DataValue<double>(0, now, "ais"),
        LongitudeDegrees = new DataValue<double>(1, now, "ais"),
        CourseOverGroundDegrees = new DataValue<double>(270, now, "ais"),
        SpeedOverGroundKnots = new DataValue<double>(10, now, "ais"),
        LastReceivedAt = now
    };
    var monitor = new CpaAlarmMonitor(new CpaAlarmThresholds(
        MinimumCpaNauticalMiles: 1,
        WarningHorizon: TimeSpan.FromHours(4),
        MaximumDataAge: TimeSpan.FromMinutes(2)));

    var raised = monitor.Evaluate(ownShip, [target], now).Single();
    Assert(raised.State == CpaAlarmState.Warning,
        "A converging target inside CPA threshold should raise an advisory warning.");
    Assert(monitor.Acknowledge(target.Mmsi, now.AddSeconds(1)),
        "An active warning should be acknowledgeable.");
    var acknowledged = monitor.Evaluate(ownShip, [target], now.AddSeconds(2)).Single();
    Assert(acknowledged.State == CpaAlarmState.Acknowledged &&
        acknowledged.AcknowledgedAt is not null,
        "Acknowledgement should persist while the risk condition remains.");

    var staleTarget = target with
    {
        LastReceivedAt = now.AddMinutes(-10),
        CourseOverGroundDegrees = target.CourseOverGroundDegrees! with { ReceivedAt = now.AddMinutes(-10) },
        SpeedOverGroundKnots = target.SpeedOverGroundKnots! with { ReceivedAt = now.AddMinutes(-10) }
    };
    var unavailable = new CpaAlarmMonitor(new CpaAlarmThresholds(1,
        TimeSpan.FromHours(4), TimeSpan.FromMinutes(2)));
    unavailable.Evaluate(ownShip, [target], now);
    var staleState = unavailable.Evaluate(ownShip, [staleTarget], now.AddMinutes(10)).Single();
    Assert(staleState.State == CpaAlarmState.DataUnavailable,
        "A previously active CPA warning must become explicitly data-unavailable when AIS reports go stale.");
    var removedTargetMonitor = new CpaAlarmMonitor(new CpaAlarmThresholds(
        MinimumCpaNauticalMiles: 1,
        WarningHorizon: TimeSpan.FromHours(4),
        MaximumDataAge: TimeSpan.FromMinutes(2)));
    removedTargetMonitor.Evaluate(ownShip, [target], now);
    var expiredState = removedTargetMonitor.Evaluate(
        ownShip, Array.Empty<AisTarget>(), now.AddSeconds(1)).Single();
    Assert(expiredState.State == CpaAlarmState.DataUnavailable,
        "A previously active warning must become data-unavailable when the target is removed from the live AIS store.");

    var ownShipLossMonitor = new CpaAlarmMonitor(new CpaAlarmThresholds(
        MinimumCpaNauticalMiles: 1,
        WarningHorizon: TimeSpan.FromHours(4),
        MaximumDataAge: TimeSpan.FromMinutes(2)));
    Assert(ownShipLossMonitor.Evaluate(ownShip, [target], now).Single().State == CpaAlarmState.Warning,
        "A converging target should raise a warning before own-ship data is lost.");
    var ownShipLost = ownShipLossMonitor.Evaluate(new VesselState(), [target], now.AddSeconds(1)).Single();
    Assert(ownShipLost.State == CpaAlarmState.DataUnavailable,
        "An active CPA warning must move to data unavailable when own-ship state disappears.");

    var clearedTarget = target with
    {
        SpeedOverGroundKnots = new DataValue<double>(0, now.AddSeconds(3), "ais"),
        LastReceivedAt = now.AddSeconds(3)
    };
    var cleared = monitor.Evaluate(ownShip, [clearedTarget], now.AddSeconds(3)).Single();
    Assert(cleared.State == CpaAlarmState.Cleared,
        "An advisory warning should clear when the target no longer meets the warning horizon.");
    var reRaised = monitor.Evaluate(ownShip, [target with
    {
        LastReceivedAt = now.AddSeconds(4),
        LatitudeDegrees = target.LatitudeDegrees! with { ReceivedAt = now.AddSeconds(4) },
        LongitudeDegrees = target.LongitudeDegrees! with { ReceivedAt = now.AddSeconds(4) },
        CourseOverGroundDegrees = target.CourseOverGroundDegrees! with { ReceivedAt = now.AddSeconds(4) },
        SpeedOverGroundKnots = target.SpeedOverGroundKnots! with { ReceivedAt = now.AddSeconds(4) }
    }], now.AddSeconds(4)).Single();
    Assert(reRaised.State == CpaAlarmState.Warning && reRaised.RaisedAt == now.AddSeconds(4),
        "A renewed risk after a cleared event must begin a new warning timestamp.");
}

static void TestCpaCalculator()
{
    var now = DateTimeOffset.Parse("2026-12-04T10:00:00Z");
    var ownShip = new VesselState
    {
        LatitudeDegrees = new DataValue<double>(0, now, "gps"),
        LongitudeDegrees = new DataValue<double>(0, now, "gps"),
        CourseOverGroundDegrees = new DataValue<double>(90, now, "gps"),
        SpeedOverGroundKnots = new DataValue<double>(10, now, "gps")
    };
    var target = new AisTarget
    {
        Mmsi = 123456789,
        LatitudeDegrees = new DataValue<double>(0, now, "ais"),
        LongitudeDegrees = new DataValue<double>(1, now, "ais"),
        CourseOverGroundDegrees = new DataValue<double>(270, now, "ais"),
        SpeedOverGroundKnots = new DataValue<double>(10, now, "ais"),
        LastReceivedAt = now
    };

    var result = CpaCalculator.Calculate(ownShip, target, now, TimeSpan.FromSeconds(30));
    Assert(result.IsAvailable && result.IsClosing,
        "Fresh converging own-ship and AIS motion data should produce an available closing CPA.");
    AssertNear(180, result.TimeToCpaMinutes!.Value, 0.2);
    Assert(result.ClosestPointOfApproachNauticalMiles!.Value < 0.01,
        "Reciprocal courses on the same latitude should calculate near-zero CPA.");

    var stale = CpaCalculator.Calculate(ownShip, target with
    {
        LastReceivedAt = now.AddMinutes(-5),
        CourseOverGroundDegrees = target.CourseOverGroundDegrees! with { ReceivedAt = now.AddMinutes(-5) },
        SpeedOverGroundKnots = target.SpeedOverGroundKnots! with { ReceivedAt = now.AddMinutes(-5) }
    }, now, TimeSpan.FromSeconds(30));
    Assert(!stale.IsAvailable && stale.UnavailableReason is not null,
        "Stale AIS reports must not produce a trusted CPA result.");

    var missing = CpaCalculator.Calculate(new VesselState(), target, now, TimeSpan.FromSeconds(30));
    Assert(!missing.IsAvailable, "CPA must remain unavailable without own-ship position.");
    var staleOwnShip = ownShip with
    {
        LatitudeDegrees = ownShip.LatitudeDegrees! with { ReceivedAt = now.AddMinutes(-5) },
        LongitudeDegrees = ownShip.LongitudeDegrees! with { ReceivedAt = now.AddMinutes(-5) }
    };
    var stalePosition = CpaCalculator.Calculate(staleOwnShip, target, now, TimeSpan.FromSeconds(30));
    Assert(!stalePosition.IsAvailable,
        "CPA must not use stale own-ship position even when course and speed are fresh.");
}

static void TestNmeaNavigationProcessor()
{
    var processor = new NmeaNavigationProcessor();
    var time = DateTimeOffset.Parse("2026-12-04T10:00:00Z");
    static NmeaSentence Parse(string payload, DateTimeOffset receivedAt, string source = "gps")
    {
        var checksum = Nmea0183Parser.ComputeChecksum(payload).ToString("X2");
        var line = "$" + payload + "*" + checksum;
        if (!Nmea0183Parser.TryParse(line, out var sentence, out var error, source, receivedAt))
            throw new InvalidOperationException(error);
        return sentence!;
    }

    var rmc = processor.Process(Parse(
        "GPRMC,123519,A,4807.038,N,01131.000,E,022.4,084.4,230394,,,", time));
    Assert(rmc.Accepted && rmc.State.HasUsablePosition,
        "A valid active RMC should populate usable own-ship position.");
    AssertNear(48.1173, rmc.State.LatitudeDegrees!.Value, 1e-5);
    AssertNear(11.5166667, rmc.State.LongitudeDegrees!.Value, 1e-5);
    AssertNear(22.4, rmc.State.SpeedOverGroundKnots!.Value, 1e-9);
    AssertNear(84.4, rmc.State.CourseOverGroundDegrees!.Value, 1e-9);

    var hdt = processor.Process(Parse("GPHDT,271.2,T", time.AddSeconds(1)));
    Assert(hdt.Accepted, "HDT should update true heading.");
    AssertNear(271.2, hdt.State.HeadingTrueDegrees!.Value, 1e-9);
    var rot = processor.Process(Parse("TIROT,-12.5,A", time.AddSeconds(2)));
    Assert(rot.Accepted, "ROT should accept signed degrees-per-minute values.");
    AssertNear(-12.5, rot.State.RateOfTurnDegreesPerMinute!.Value, 1e-9);

    var invalidHdt = processor.Process(Parse("GPHDT,12.0,M", time.AddSeconds(3)));
    Assert(!invalidHdt.Accepted, "HDT must explicitly identify a true heading reference.");
    var invalidRot = processor.Process(Parse("TIROT,12.5,V", time.AddSeconds(3)));
    Assert(!invalidRot.Accepted && invalidRot.State.RateOfTurnDegreesPerMinute!.Value == -12.5,
        "Invalid ROT status must not overwrite the last valid rate of turn.");

    var bad = Parse("GPRMC,123520,A,4900.000,N,01200.000,E,5.0,90.0,230394,,,", time.AddSeconds(3));
    var rejected = processor.Process(bad with { ChecksumStatus = NmeaChecksumStatus.Invalid });
    Assert(!rejected.Accepted && rejected.State.LatitudeDegrees!.Value == rmc.State.LatitudeDegrees!.Value,
        "Invalid-checksum data must not overwrite vessel navigation state.");

    var noFix = processor.Process(Parse("GPGGA,123521,4807.038,N,01131.000,E,0,00,9.9,0.0,M,0.0,M,,", time.AddSeconds(4)));
    Assert(!noFix.Accepted && noFix.State.LatitudeDegrees!.Value == rmc.State.LatitudeDegrees!.Value,
        "GGA no-fix reports must not overwrite the last usable position.");

    var noChecksum = new NmeaSentence("$GPHDT", "GP", "HDT", new[] { "90.0", "T" },
        NmeaChecksumStatus.NotPresent, time.AddSeconds(5), "backup-compass");
    var estimated = processor.Process(noChecksum);
    Assert(estimated.Accepted && estimated.State.HeadingTrueDegrees!.Quality == DataQuality.Estimated,
        "Sentences without checksums should be retained with Estimated quality.");

    var unverifiedProcessor = new NmeaNavigationProcessor();
    static NmeaSentence WithoutChecksum(string payload, DateTimeOffset receivedAt) =>
        new("$" + payload, "GP", payload[2..payload.IndexOf(',')], payload.Split(',').Skip(1).ToArray(),
            NmeaChecksumStatus.NotPresent, receivedAt, "unverified-gps");
    var estimatedRmc = unverifiedProcessor.Process(WithoutChecksum(
        "GPRMC,123519,A,4807.038,N,01131.000,E,2.0,90.0,230394,,,", time.AddSeconds(6)));
    var estimatedHdt = unverifiedProcessor.Process(WithoutChecksum(
        "GPHDT,90.0,T", time.AddSeconds(7)));
    Assert(estimatedRmc.Accepted && estimatedHdt.Accepted &&
        estimatedRmc.State.LatitudeDegrees!.Quality == DataQuality.Estimated &&
        estimatedRmc.State.LongitudeDegrees!.Quality == DataQuality.Estimated &&
        estimatedRmc.State.SpeedOverGroundKnots!.Quality == DataQuality.Estimated &&
        estimatedRmc.State.CourseOverGroundDegrees!.Quality == DataQuality.Estimated &&
        estimatedHdt.State.HeadingTrueDegrees!.Quality == DataQuality.Estimated,
        "Every navigation field sourced from a sentence without a valid checksum must remain Estimated.");
}

static void TestIso8211Reader()
{
    var bytes = CreateIso8211TestRecord();
    using (var stream = new MemoryStream(bytes))
    using (var reader = new Iso8211Reader(stream, leaveOpen: true))
    {
        var record = reader.ReadNext();
        Assert(record is not null && record.RecordLength == bytes.Length &&
            record.InterchangeLevel == '3' && record.LeaderIdentifier == 'D',
            "ISO 8211 leader metadata should be parsed.");
        Assert(record!.Fields.Count == 1 && record.Fields[0].Tag == "TEST" &&
            record.Fields[0].ReadAscii() == "HELLO",
            "ISO 8211 directory offsets and field terminators should be respected.");
        Assert(reader.ReadNext() is null, "End of stream should return null.");
        Assert(stream.CanRead, "leaveOpen should preserve the underlying stream.");
    }

    var invalidLeader = CreateIso8211TestRecord();
    invalidLeader[6] = (byte)'X';
    using (var stream = new MemoryStream(invalidLeader))
    using (var reader = new Iso8211Reader(stream))
        AssertThrows<Iso8211Exception>(() => reader.ReadNext());

    var invalidLevel = CreateIso8211TestRecord();
    invalidLevel[5] = (byte)'9';
    using (var stream = new MemoryStream(invalidLevel))
    using (var reader = new Iso8211Reader(stream))
        AssertThrows<Iso8211Exception>(() => reader.ReadNext());

    var dataRecord = CreateIso8211TestRecord();
    dataRecord[5] = (byte)' ';
    dataRecord[10] = (byte)' ';
    dataRecord[11] = (byte)' ';
    using (var stream = new MemoryStream(dataRecord))
    using (var reader = new Iso8211Reader(stream))
    {
        var parsedDataRecord = reader.ReadNext();
        Assert(parsedDataRecord is { InterchangeLevel: ' ', FieldControlLength: 0 },
            "ISO 8211 data records use blank interchange level and field-control length.");
    }

    var overlapping = CreateIso8211TestRecord(overlapping: true);
    using (var stream = new MemoryStream(overlapping))
    using (var reader = new Iso8211Reader(stream))
        AssertThrows<Iso8211Exception>(() => reader.ReadNext());

    var truncated = bytes[..^2];
    using (var stream = new MemoryStream(truncated))
    using (var reader = new Iso8211Reader(stream))
        AssertThrows<Iso8211Exception>(() => reader.ReadNext());

    var invalidTerminator = CreateIso8211TestRecord();
    invalidTerminator[^2] = (byte)'X';
    using (var stream = new MemoryStream(invalidTerminator))
    using (var reader = new Iso8211Reader(stream))
        AssertThrows<Iso8211Exception>(() => reader.ReadNext());
}

static byte[] CreateIso8211TestRecord(bool overlapping = false)
{
    var baseAddress = overlapping ? 47 : 36;
    var recordLength = overlapping ? 54 : 43;
    var leader = Enumerable.Repeat((byte)'0', 24).ToArray();
    Encoding.ASCII.GetBytes(recordLength.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 0);
    leader[5] = (byte)'3';
    leader[6] = (byte)'D';
    Encoding.ASCII.GetBytes(baseAddress.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 12);
    leader[20] = (byte)'3';
    leader[21] = (byte)'4';
    leader[23] = (byte)'4';
    var directory = Encoding.ASCII.GetBytes(overlapping
        ? "TEST00600000NEXT00600000"
        : "TEST00600000");
    var field = Encoding.ASCII.GetBytes("HELLO");
    var record = new byte[recordLength];
    leader.CopyTo(record, 0);
    directory.CopyTo(record, 24);
    record[baseAddress - 1] = 0x1E;
    field.CopyTo(record, baseAddress);
    record[baseAddress + 5] = 0x1E;
    record[^1] = 0x1D;
    return record;
}

static void TestS57DataDescriptiveRecord()
{
    static byte[] Field(string controls, string name, string array, string format) =>
        Encoding.ASCII.GetBytes(controls + name + "\u001F" + array + "\u001F" + format);

    var controlField = Encoding.ASCII.GetBytes("0000;&   " + "\u001F" + "0001FRID");
    var record = new Iso8211Record(300, '3', 'L', 9, 100,
    [
        new Iso8211Field("0000", controlField),
        new Iso8211Field("0001", Field("0100;&   ", "ISO 8211 Record Identifier", "RCNM!RCID", "(A(2),I(10))")),
        new Iso8211Field("FRID", Field("1600;&   ", "Feature record identifier field", "RCNM!RCID!PRIM", "(A(2),I(10),A(1))"))
    ]);

    var ddr = S57DataDescriptiveRecordReader.Read(record);
    Assert(ddr.FieldTagPairs.Count == 1 &&
        ddr.FieldTagPairs[0] == new S57FieldTagPair("0001", "FRID"),
        "S-57 0000 field should expose the parent/child tag hierarchy.");
    Assert(ddr.FindField("FRID") is { DataStructureCode: '1', DataTypeCode: '6' } definition &&
        definition.Name == "Feature record identifier field" &&
        definition.ArrayDescriptor == "RCNM!RCID!PRIM" &&
        definition.FormatControls == "(A(2),I(10),A(1))",
        "S-57 DDR should retain field controls, name, array descriptor and format controls.");

    var wrongRecord = record with { LeaderIdentifier = 'D' };
    AssertThrows<Iso8211Exception>(() => S57DataDescriptiveRecordReader.Read(wrongRecord));

    var brokenHierarchy = record with
    {
        Fields = new[]
        {
            new Iso8211Field("0000", Encoding.ASCII.GetBytes("0000;&   " + "\u001F" + "0001XXXX")),
            record.Fields[1],
            record.Fields[2]
        }
    };
    AssertThrows<Iso8211Exception>(() => S57DataDescriptiveRecordReader.Read(brokenHierarchy));
}

static void TestS57DataRecord()
{
    static byte[] Field(string controls, string name, string array, string format) =>
        Encoding.ASCII.GetBytes(controls + name + "\u001F" + array + "\u001F" + format);
    var ddr = S57DataDescriptiveRecordReader.Read(new Iso8211Record(300, '3', 'L', 9, 100,
    [
        new Iso8211Field("0000", Encoding.ASCII.GetBytes("0000;&   " + "\u001F" + "0001FRID")),
        new Iso8211Field("0001", Field("0100;&   ", "ISO 8211 Record Identifier", "RCNM!RCID", "(A(2),I(10))")),
        new Iso8211Field("FRID", Field("1600;&   ", "Feature record identifier field", "RCNM!RCID!PRIM", "(A(2),I(10),A(1))"))
    ]));

    var valid = new Iso8211Record(80, ' ', 'D', 0, 40,
    [
        new Iso8211Field("0001", Encoding.ASCII.GetBytes("FE0000000001")),
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("feature-record"))
    ]);
    var parsed = S57DataRecordReader.Read(valid, ddr);
    Assert(parsed.RecordIdentifier.Tag == "0001" && parsed.FindFields("FRID").Count == 1,
        "S-57 data records should retain fields validated against their DDR.");

    var unknownField = valid with
    {
        Fields = new[] { valid.Fields[0], new Iso8211Field("XXXX", Array.Empty<byte>()) }
    };
    AssertThrows<Iso8211Exception>(() => S57DataRecordReader.Read(unknownField, ddr));

    var outOfOrder = valid with
    {
        Fields = new[] { valid.Fields[1], valid.Fields[0] }
    };
    AssertThrows<Iso8211Exception>(() => S57DataRecordReader.Read(outOfOrder, ddr));

    var wrongControlLength = valid with { FieldControlLength = 9 };
    AssertThrows<Iso8211Exception>(() => S57DataRecordReader.Read(wrongControlLength, ddr));
}

static void TestS57FormatControlDecoder()
{
    static byte[] Field(string controls, string name, string array, string format) =>
        Encoding.ASCII.GetBytes(controls + name + "\u001F" + array + "\u001F" + format);
    var ddr = S57DataDescriptiveRecordReader.Read(new Iso8211Record(300, '3', 'L', 9, 100,
    [
        new Iso8211Field("0000", Encoding.ASCII.GetBytes("0000;&   " + "\u001F" + "0001FRID")),
        new Iso8211Field("0001", Field("0100;&   ", "Record identifier", "RCNM!RCID", "(A(2),I(4))")),
        new Iso8211Field("FRID", Field("1600;&   ", "Feature identifier", "RCNM!RCID!PRIM", "(A(2),I(4),I(1),R(6.2))"))
    ]));
    var definition = ddr.FindField("FRID")!;
    var decoded = S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("FE00121 12.5 ")), definition);
    Assert(decoded.Count == 4 &&
        decoded[0] == new S57DecodedValue(S57DecodedValueKind.Text, "FE") &&
        decoded[1] == new S57DecodedValue(S57DecodedValueKind.Integer, 12L) &&
        decoded[2] == new S57DecodedValue(S57DecodedValueKind.Integer, 1L) &&
        decoded[3] == new S57DecodedValue(S57DecodedValueKind.Real, 12.5m),
        "S-57 fixed-width ASCII A/I/R values should decode with invariant numeric parsing.");

    var dataRecord = S57DataRecordReader.Read(new Iso8211Record(80, ' ', 'D', 0, 40,
    [
        new Iso8211Field("0001", Encoding.ASCII.GetBytes("FE0012")),
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("FE00121 12.5 "))
    ]), ddr);
    var decodedRecord = S57DataRecordDecoder.Decode(dataRecord, ddr);
    Assert(decodedRecord.Fields.Count == 2 &&
        decodedRecord.FindFields("FRID").Single().Values.SequenceEqual(decoded),
        "The record decoder should apply DDR formats to each schema-validated field.");

    var identity = S57RecordIdentityReader.Read(decodedRecord);
    Assert(identity == new S57RecordIdentity("FE", 12),
        "The decoded 0001 field should expose its record name and numeric ID.");

    var repeated = definition with { FormatControls = "(2(A(1),I(2)))" };
    var repeatedValues = S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("A01B02")), repeated);
    Assert(repeatedValues.Count == 4 &&
        repeatedValues[0].Value as string == "A" &&
        Equals(repeatedValues[1].Value, 1L) &&
        repeatedValues[2].Value as string == "B" &&
        Equals(repeatedValues[3].Value, 2L),
        "Nested repetition groups should expand in declared order.");

    AssertThrows<Iso8211Exception>(() => S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("FE00X1 12.5 ")), definition));
    AssertThrows<Iso8211Exception>(() => S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("FE00121 12.5extra")), definition));
    AssertThrows<Iso8211Exception>(() => S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("FE00121 12.5 ")),
        definition with { FormatControls = "(A(*))" }));

    var coordinateDefinition = definition with { FormatControls = "(2R)" };
    var coordinates = S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("25.123456\u001F-80.654321")),
        coordinateDefinition);
    Assert(coordinates.Count == 2 &&
        coordinates[0] == new S57DecodedValue(S57DecodedValueKind.Real, 25.123456m) &&
        coordinates[1] == new S57DecodedValue(S57DecodedValueKind.Real, -80.654321m),
        "Variable-width R subfields must use ISO 8211 unit terminators and preserve decimal precision.");

    var repeatedCoordinates = S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("1.25\u001F2.5\u001F3.75\u001F4.0")),
        coordinateDefinition);
    Assert(repeatedCoordinates.Count == 4 &&
        Equals(repeatedCoordinates[2].Value, 3.75m) &&
        Equals(repeatedCoordinates[3].Value, 4.0m),
        "Variable-width coordinate pairs should repeat until the field terminator.");

    AssertThrows<Iso8211Exception>(() => S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("25.1-80.2")),
        coordinateDefinition));
    AssertThrows<Iso8211Exception>(() => S57FormatControlDecoder.Decode(
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("25.1\u001F")),
        coordinateDefinition));
}

static void TestS57FeatureIdentity()
{
    static S57DecodedValue Text(string value) => new(S57DecodedValueKind.Text, value);
    static S57DecodedValue Integer(long value) => new(S57DecodedValueKind.Integer, value);

    var record = new S57DecodedDataRecord(
    [
        new S57DecodedField("FRID",
        [
            Text("FE"), Integer(1234), Text("A"), Integer(1),
            Integer(42), Integer(2), Text("I")
        ]),
        new S57DecodedField("FOID",
        [
            Text("US"), Integer(987654), Integer(12)
        ])
    ]);

    var frid = S57FeatureIdentityReader.ReadFrid(record);
    Assert(frid == new S57FeatureRecordIdentifier("FE", 1234,
        S57FeaturePrimitive.Area, 1, 42, 2, S57RecordUpdateInstruction.Insert),
        "FRID should map record identity, primitive, grouping, object class, version and update instruction.");
    var foid = S57FeatureIdentityReader.ReadFoid(record);
    Assert(foid == new S57FeatureObjectIdentifier("US", 987654, 12),
        "FOID should expose agency, feature ID and subdivision.");

    var binaryDomainRecord = new S57DecodedDataRecord(
    [
        new S57DecodedField("FRID",
        [
            Integer(100), Integer(1234), Integer(255), Integer(255),
            Integer(42), Integer(2), Integer(3)
        ]),
        new S57DecodedField("FOID", [Integer(840), Integer(987654), Integer(12)])
    ]);
    Assert(S57FeatureIdentityReader.ReadFrid(binaryDomainRecord).Primitive == S57FeaturePrimitive.NoGeometry &&
        S57FeatureIdentityReader.ReadFrid(binaryDomainRecord).UpdateInstruction == S57RecordUpdateInstruction.Modify,
        "FRID should accept binary-domain record-name, primitive and update codes.");
    Assert(S57FeatureIdentityReader.ReadFoid(binaryDomainRecord).AgencyCode == "840",
        "FOID should accept a binary producing-agency code as well as the ASCII acronym form.");
    Assert(S57RecordIdentityReader.Read(new S57DecodedDataRecord(
        [new S57DecodedField("0001", [Integer(100), Integer(1234)])])) ==
        new S57RecordIdentity("FE", 1234),
        "The 0001 reader should normalize the binary FE record-name code.");

    AssertThrows<Iso8211Exception>(() => S57FeatureIdentityReader.ReadFrid(
        record with { Fields = [record.Fields[0] with { Values = [Text("FE"), Integer(1)] }] }));
    AssertThrows<Iso8211Exception>(() => S57FeatureIdentityReader.ReadFrid(
        record with { Fields = [record.Fields[0] with { Values =
        [Text("FE"), Integer(1), Text("X"), Integer(1), Integer(42), Integer(1), Text("I")] }] }));
    AssertThrows<Iso8211Exception>(() => S57FeatureIdentityReader.ReadFoid(
        record with { Fields = [record.Fields[1] with { Values =
        [Text("USA"), Integer(1), Integer(1)] }] }));
    AssertThrows<Iso8211Exception>(() => S57FeatureIdentityReader.ReadFoid(
        new S57DecodedDataRecord([record.Fields[0]])));
}

static void TestS57FeatureObject()
{
    static S57DecodedValue Text(string value) => new(S57DecodedValueKind.Text, value);
    static S57DecodedValue Integer(long value) => new(S57DecodedValueKind.Integer, value);
    static byte[] Attribute(ushort code, string value)
    {
        var bytes = new List<byte> { (byte)(code & 0xFF), (byte)(code >> 8) };
        bytes.AddRange(Encoding.ASCII.GetBytes(value));
        bytes.Add(0x1F);
        return bytes.ToArray();
    }

    var decoded = new S57DecodedDataRecord(
    [
        new S57DecodedField("0001", [Text("FE"), Integer(1234)]),
        new S57DecodedField("FRID",
        [
            Text("FE"), Integer(1234), Text("A"), Integer(1),
            Integer(42), Integer(2), Text("I")
        ]),
        new S57DecodedField("FOID", [Text("US"), Integer(987654), Integer(12)])
    ]);
    var raw = new S57DataRecord(
    [
        new Iso8211Field("0001", Encoding.ASCII.GetBytes("FE0000001234")),
        new Iso8211Field("FRID", Array.Empty<byte>()),
        new Iso8211Field("FOID", Array.Empty<byte>()),
        new Iso8211Field("ATTF", Attribute(42, "DEPARE")),
        new Iso8211Field("ATTF", Attribute(43, "")),
        new Iso8211Field("NATF", Attribute(100, "LOCAL-NAME")),
        new Iso8211Field("FSPT", new byte[] { 130, 1, 0, 0, 0, 1, 1, 2 })
    ]);

    var feature = S57FeatureObjectReader.Read(decoded, raw);
    Assert(feature.RecordIdentifier.RecordId == 1234 &&
        feature.FeatureIdentifier == new S57FeatureObjectIdentifier("US", 987654, 12),
        "Feature object should link the record identity, FRID and FOID.");
    Assert(feature.Primitive == S57FeaturePrimitive.Area && feature.ObjectClassCode == 42,
        "Feature object should expose geometry primitive and object class from FRID.");
    Assert(feature.Attributes.Count == 2 &&
        feature.Attributes[0] == new S57FeatureAttribute(S57AttributeSet.Feature, 42, "DEPARE") &&
        feature.Attributes[1] == new S57FeatureAttribute(S57AttributeSet.Feature, 43, null),
        "ATTF should decode little-endian binary attribute codes and preserve unknown empty values.");
    Assert(feature.NationalAttributes.Single() ==
        new S57FeatureAttribute(S57AttributeSet.National, 100, "LOCAL-NAME"),
        "NATF should remain separate from ordinary feature attributes.");
    Assert(feature.SpatialPointers.Single().Target == new S57SpatialRecordReference(130, 1),
        "Feature object assembly should attach FSPT spatial references.");

    static void AddUInt16(List<byte> bytes, ushort value)
    {
        var buffer = new byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
        bytes.AddRange(buffer);
    }
    static void AddUInt32(List<byte> bytes, uint value)
    {
        var buffer = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer);
    }

    var recordIdentifier = new List<byte> { 100 };
    AddUInt32(recordIdentifier, 1234);
    var fridBytes = new List<byte> { 100 };
    AddUInt32(fridBytes, 1234);
    fridBytes.AddRange([3, 1]);
    AddUInt16(fridBytes, 42);
    AddUInt16(fridBytes, 2);
    fridBytes.Add(1);
    var foidBytes = new List<byte>();
    AddUInt16(foidBytes, 840);
    AddUInt32(foidBytes, 987654);
    AddUInt16(foidBytes, 12);
    var rawBinaryFeature = S57FeatureObjectReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", recordIdentifier.ToArray()),
        new Iso8211Field("FRID", fridBytes.ToArray()),
        new Iso8211Field("FOID", foidBytes.ToArray()),
        new Iso8211Field("ATTF", Attribute(42, "DEPARE")),
        new Iso8211Field("FSPT", new byte[] { 130, 1, 0, 0, 0, 1, 1, 2 })
    ]));
    Assert(rawBinaryFeature.FeatureIdentifier.AgencyCode == "840" &&
        rawBinaryFeature.FeatureRecordIdentifier.Primitive == S57FeaturePrimitive.Area &&
        rawBinaryFeature.Attributes.Single().Value == "DEPARE",
        "Raw binary 0001/FRID/FOID and attributes should assemble into one typed feature object.");

    var rawAsciiFeature = S57FeatureObjectReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", Encoding.ASCII.GetBytes("FE0000001234")),
        new Iso8211Field("FRID", Encoding.ASCII.GetBytes("FE0000001234A00100042002I")),
        new Iso8211Field("FOID", Encoding.ASCII.GetBytes("US000098765400012")),
        new Iso8211Field("ATTF", Encoding.ASCII.GetBytes("00042DEPARE\u001F")),
        new Iso8211Field("FSPT", Encoding.ASCII.GetBytes("VE0000000001FES"))
    ]), S57IdentityEncoding.Ascii, S57AttributeEncoding.Ascii, S57PointerEncoding.Ascii);
    Assert(rawAsciiFeature.FeatureIdentifier.AgencyCode == "US" &&
        rawAsciiFeature.Attributes.Single().Code == 42 &&
        rawAsciiFeature.SpatialPointers.Single().Orientation == S57PointerOrientation.Forward,
        "Raw ASCII feature identity, attribute and spatial-pointer fields should assemble consistently.");

    var asciiAttribute = S57AttributeFieldReader.Read(
        new Iso8211Field("ATTF", Encoding.ASCII.GetBytes("00042DEPARE\u001F")),
        S57AttributeSet.Feature, S57AttributeEncoding.Ascii);
    Assert(asciiAttribute == new S57FeatureAttribute(S57AttributeSet.Feature, 42, "DEPARE"),
        "ASCII S-57 ATTL should decode as five decimal digits without confusing it with binary ATTL.");

    AssertThrows<Iso8211Exception>(() => S57FeatureObjectReader.Read(decoded,
        raw with { Fields = raw.Fields.Concat([new Iso8211Field("ATTF", Attribute(42, "DUP"))]).ToArray() }));
    AssertThrows<Iso8211Exception>(() => S57FeatureObjectReader.Read(decoded,
        raw with { Fields = raw.Fields.Append(new Iso8211Field("ATTF", new byte[] { 42 })).ToArray() }));
    AssertThrows<Iso8211Exception>(() => S57FeatureObjectReader.Read(decoded,
        raw with { Fields = raw.Fields.Where(field => field.Tag != "0001").ToArray() }));
}

static void TestS57FeatureFeaturePointers()
{
    static byte[] BinaryPointer(ushort agency, uint featureId, ushort subdivision,
        byte relationship, string comment)
    {
        var bytes = new List<byte>();
        var agencyBytes = new byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(agencyBytes, agency);
        bytes.AddRange(agencyBytes);
        var featureBytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(featureBytes, featureId);
        bytes.AddRange(featureBytes);
        var subdivisionBytes = new byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(subdivisionBytes, subdivision);
        bytes.AddRange(subdivisionBytes);
        bytes.Add(relationship);
        bytes.AddRange(Encoding.ASCII.GetBytes(comment));
        return bytes.ToArray();
    }

    var binary = S57FeatureFeaturePointerReader.Read(
        new Iso8211Field("FFPT", BinaryPointer(840, 987654, 12, 1, "master")),
        S57PointerEncoding.Binary);
    Assert(binary.Target.AgencyCode == "840" &&
        binary.Target.FeatureId == 987654 &&
        binary.Target.SubdivisionCode == 12 &&
        binary.RelationshipCode == 1 && binary.Comment == "master",
        "Binary FFPT should decode LNAM, relationship code and comment.");

    var ascii = S57FeatureFeaturePointerReader.Read(
        new Iso8211Field("FFPT", Encoding.ASCII.GetBytes("US000098765400012Mpeer")),
        S57PointerEncoding.Ascii);
    Assert(ascii.Target == new S57FeatureObjectIdentifier("US", 987654, 12) &&
        ascii.RelationshipCode == 1 && ascii.Comment == "peer",
        "ASCII FFPT should normalize M/S/P relationship indicators and decode LNAM.");

    var fridBytes = new byte[12];
    fridBytes[0] = 100;
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(fridBytes.AsSpan(1, 4), 100);
    fridBytes[5] = 255;
    fridBytes[6] = 1;
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(fridBytes.AsSpan(7, 2), 900);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(fridBytes.AsSpan(9, 2), 1);
    fridBytes[11] = 1;
    var foidBytes = new byte[8];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(foidBytes.AsSpan(0, 2), 840);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(foidBytes.AsSpan(2, 4), 100);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(foidBytes.AsSpan(6, 2), 1);
    var featureRecord = S57FeatureObjectReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", new byte[] { 100, 100, 0, 0, 0 }),
        new Iso8211Field("FRID", fridBytes),
        new Iso8211Field("FOID", foidBytes),
        new Iso8211Field("FFPT", BinaryPointer(840, 987654, 12, 2, "linked"))
    ]));
    Assert(featureRecord.FeaturePointers.Single().Target.FeatureId == 987654 &&
        featureRecord.FeaturePointers.Single().Comment == "linked",
        "Feature-object assembly should attach decoded FFPT relationships.");

    var collection = new S57FeatureObject(
        new S57RecordIdentity("FE", 100),
        new S57FeatureRecordIdentifier("FE", 100, S57FeaturePrimitive.NoGeometry,
            1, 900, 1, S57RecordUpdateInstruction.Insert),
        new S57FeatureObjectIdentifier("US", 100, 1),
        Array.Empty<S57FeatureAttribute>(), Array.Empty<S57FeatureAttribute>(),
        Array.Empty<S57FeatureSpatialPointer>())
    {
        FeaturePointers =
        [
            new S57FeatureFeaturePointer(new S57FeatureObjectIdentifier("US", 101, 1), 1, ""),
            new S57FeatureFeaturePointer(new S57FeatureObjectIdentifier("US", 102, 1), 2, "")
        ]
    };
    S57FeatureRelationshipValidator.Validate(collection);
    S57FeatureRelationshipValidator.ValidateCollectionFeature(collection);
    var peers = collection with
    {
        FeaturePointers = collection.FeaturePointers
            .Select(pointer => pointer with { RelationshipCode = 3 }).ToArray()
    };
    S57FeatureRelationshipValidator.ValidateCollectionFeature(peers);
    AssertThrows<Iso8211Exception>(() =>
        S57FeatureRelationshipValidator.ValidateCollectionFeature(collection with
        {
            FeaturePointers =
            [
                collection.FeaturePointers[0],
                collection.FeaturePointers[1] with { RelationshipCode = 3 }
            ]
        }));
    AssertThrows<Iso8211Exception>(() =>
        S57FeatureRelationshipValidator.Validate(collection with
        {
            FeaturePointers =
            [
                new S57FeatureFeaturePointer(collection.FeatureIdentifier, 1, "")
            ]
        }));
}

static void TestS57AttributeUpdateReader()
{
    var binaryDelete = S57AttributeUpdateReader.Read(
        new Iso8211Field("ATTF", new byte[] { 5, 0, 0x7F, 0x1F }),
        S57AttributeSet.Feature, S57AttributeEncoding.Binary, S57LexicalLevel.Level0);
    Assert(binaryDelete.Delete && binaryDelete.Attribute.Code == 5 &&
        binaryDelete.Attribute.Value is null,
        "Lexical-level 0/1 S-57 delete character must be recognized as an attribute deletion.");

    var emptyValue = S57AttributeUpdateReader.Read(
        new Iso8211Field("ATTF", new byte[] { 5, 0, 0x1F }),
        S57AttributeSet.Feature, S57AttributeEncoding.Binary, S57LexicalLevel.Level1);
    Assert(!emptyValue.Delete && emptyValue.Attribute.Value is null,
        "An empty S-57 attribute value must not be mistaken for a delete instruction.");

    var level2Delete = S57AttributeUpdateReader.Read(
        new Iso8211Field("NATF", new byte[] { 9, 0, 0, 0x7F, 0x1F }),
        S57AttributeSet.National, S57AttributeEncoding.Binary, S57LexicalLevel.Level2);
    Assert(level2Delete.Delete && level2Delete.Attribute.Code == 9,
        "Lexical-level 2 deletion must recognize the NUL plus delete-character sequence.");

    var asciiDeleteBytes = Encoding.ASCII.GetBytes("00005");
    var asciiDelete = asciiDeleteBytes.Concat(new byte[] { 0x7F, 0x1F }).ToArray();
    var asciiResult = S57AttributeUpdateReader.Read(
        new Iso8211Field("ATTF", asciiDelete),
        S57AttributeSet.Feature, S57AttributeEncoding.Ascii, S57LexicalLevel.Level0);
    Assert(asciiResult.Delete && asciiResult.Attribute.Code == 5,
        "ASCII ATTL updates must preserve the same lexical-level delete semantics.");

    AssertThrows<Iso8211Exception>(() => S57AttributeUpdateReader.Read(
        new Iso8211Field("ATTF", new byte[] { 5, 0, 0x7F }),
        S57AttributeSet.Feature, S57AttributeEncoding.Binary, S57LexicalLevel.Level0));
}

static void TestS57FeatureUpdateTransaction()
{
    var recordIdentity = new S57RecordIdentity("FE", 1234);
    var featureIdentity = new S57FeatureObjectIdentifier("US", 987654, 12);
    var frid = new S57FeatureRecordIdentifier(
        "FE", 1234, S57FeaturePrimitive.Line, 1, 42, 1,
        S57RecordUpdateInstruction.Insert);
    var original = new S57FeatureObject(
        recordIdentity, frid, featureIdentity,
        [
            new S57FeatureAttribute(S57AttributeSet.Feature, 10, "OLD"),
            new S57FeatureAttribute(S57AttributeSet.Feature, 11, "REMOVE")
        ],
        [new S57FeatureAttribute(S57AttributeSet.National, 20, "LOCAL")],
        [
            new S57FeatureSpatialPointer(
                new S57SpatialRecordReference(130, 1),
                S57PointerOrientation.Forward, S57PointerUsage.Exterior,
                S57PointerMasking.Show)
        ]);

    var updateFrid = frid with
    {
        RecordVersion = 2,
        UpdateInstruction = S57RecordUpdateInstruction.Modify
    };
    var replacementPointer = new S57FeatureSpatialPointer(
        new S57SpatialRecordReference(130, 2),
        S57PointerOrientation.Reverse, S57PointerUsage.Interior,
        S57PointerMasking.Mask);
    var update = new S57FeatureUpdate(
        recordIdentity, updateFrid, null,
        [
            new S57AttributeUpdate(
                new S57FeatureAttribute(S57AttributeSet.Feature, 10, "NEW"), false),
            new S57AttributeUpdate(
                new S57FeatureAttribute(S57AttributeSet.Feature, 11, null), true),
            new S57AttributeUpdate(
                new S57FeatureAttribute(S57AttributeSet.National, 21, "ADDED"), false)
        ],
        new S57IndexedUpdateControl(S57RecordUpdateInstruction.Insert, 1, 1),
        [replacementPointer])
    {
        FeaturePointerControl = new S57IndexedUpdateControl(
            S57RecordUpdateInstruction.Insert, 1, 1),
        FeaturePointerUpdates =
        [
            new S57FeatureFeaturePointer(
                new S57FeatureObjectIdentifier("US", 123456, 1), 3, "peer")
        ]
    };

    static byte[] RawFrid(uint id, ushort version, byte instruction)
    {
        var bytes = new byte[12];
        bytes[0] = 100;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1, 4), id);
        bytes[5] = 2;
        bytes[6] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(7, 2), 42);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(9, 2), version);
        bytes[11] = instruction;
        return bytes;
    }
    static byte[] RawRecordId(uint id)
    {
        var bytes = new byte[5];
        bytes[0] = 100;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), id);
        return bytes;
    }
    var ddr = new S57DataDescriptiveRecord(
        Array.Empty<S57FieldTagPair>(), Array.Empty<S57FieldDefinition>());
    var ffptBytes = new byte[9];
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(ffptBytes.AsSpan(0, 2), 840);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(ffptBytes.AsSpan(2, 4), 987654);
    System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(ffptBytes.AsSpan(6, 2), 1);
    ffptBytes[8] = 3;
    var parsedModify = S57FeatureUpdateReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", RawRecordId(1234)),
        new Iso8211Field("FRID", RawFrid(1234, 2, 3)),
        new Iso8211Field("ATTF", new byte[] { 10, 0, (byte)'P', (byte)'A', (byte)'R', (byte)'T', 0x1F }),
        new Iso8211Field("FSPC", new byte[] { 1, 1, 0, 0, 0, 1, 0, 0, 0 }),
        new Iso8211Field("FSPT", new byte[] { 130, 3, 0, 0, 0, 1, 1, 2 }),
        new Iso8211Field("FFPC", new byte[] { 1, 1, 0, 0, 0, 1, 0, 0, 0 }),
        new Iso8211Field("FFPT", ffptBytes)
    ]), ddr);
    Assert(parsedModify.FeatureRecordIdentifier.UpdateInstruction == S57RecordUpdateInstruction.Modify &&
        parsedModify.AttributeUpdates.Single().Attribute.Value == "PART" &&
        parsedModify.SpatialPointerControl?.Count == 1 &&
        parsedModify.SpatialPointerUpdates.Single().Target.RecordId == 3 &&
        parsedModify.FeaturePointerControl?.Count == 1 &&
        parsedModify.FeaturePointerUpdates.Single().Target.FeatureId == 987654,
        "The feature update reader should decode FRID, attributes, FSPT and FFPT pointer controls together.");

    var parsedDelete = S57FeatureUpdateReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", RawRecordId(1234)),
        new Iso8211Field("FRID", RawFrid(1234, 2, 2))
    ]), ddr);
    Assert(parsedDelete.FeatureRecordIdentifier.UpdateInstruction == S57RecordUpdateInstruction.Delete &&
        parsedDelete.AttributeUpdates.Count == 0,
        "Feature delete update records should be parsed from 0001 and FRID only.");
    AssertThrows<Iso8211Exception>(() => S57FeatureUpdateReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", RawRecordId(1234)),
        new Iso8211Field("FRID", RawFrid(1234, 2, 2)),
        new Iso8211Field("ATTF", new byte[] { 10, 0, 0x1F })
    ]), ddr));

    var updated = S57FeatureUpdateTransaction.Apply([original], [update]).Single();
    Assert(updated.FeatureRecordIdentifier.RecordVersion == 2 &&
        updated.FeatureRecordIdentifier.UpdateInstruction == S57RecordUpdateInstruction.Insert,
        "Applying an S-57 feature modify must advance RVER and normalize the stored RUIN to insert.");
    Assert(updated.Attributes.Single(item => item.Code == 10).Value == "NEW" &&
        updated.Attributes.All(item => item.Code != 11) &&
        updated.NationalAttributes.Any(item => item.Code == 21 && item.Value == "ADDED"),
        "S-57 feature updates must replace, delete and insert ATTF/NATF attributes.");
    Assert(updated.SpatialPointers.Count == 2 &&
        updated.SpatialPointers[0] == replacementPointer,
        "S-57 FSPC insert must insert replacement pointers at its one-based index.");
    Assert(updated.FeaturePointers.Single().Target.FeatureId == 123456 &&
        updated.FeaturePointers.Single().RelationshipCode == 3,
        "S-57 FFPC insert must add feature-to-feature relationships at the addressed index.");

    Assert(original.FeatureRecordIdentifier.RecordVersion == 1 &&
        original.Attributes.Any(item => item.Code == 11),
        "S-57 update transactions must leave the input base-cell objects unchanged.");

    var delete = new S57FeatureUpdate(
        recordIdentity,
        updateFrid with
        {
            RecordVersion = 3,
            UpdateInstruction = S57RecordUpdateInstruction.Delete
        },
        null, Array.Empty<S57AttributeUpdate>(), null,
        Array.Empty<S57FeatureSpatialPointer>());
    Assert(S57FeatureUpdateTransaction.Apply([updated], [delete]).Count == 0,
        "A correctly versioned S-57 feature delete must remove the target record.");

    AssertThrows<Iso8211Exception>(() =>
        S57FeatureUpdateTransaction.Apply([original],
        [update with { FeatureRecordIdentifier = updateFrid with { RecordVersion = 3 } }]));
    AssertThrows<Iso8211Exception>(() =>
        S57FeatureUpdateTransaction.Apply([original],
        [update with
        {
            SpatialPointerControl = new S57IndexedUpdateControl(
                S57RecordUpdateInstruction.Delete, 3, 1),
            SpatialPointerUpdates = Array.Empty<S57FeatureSpatialPointer>()
        }]));
    AssertThrows<Iso8211Exception>(() =>
        S57FeatureUpdateTransaction.Apply([original],
        [update with
        {
            SpatialPointerControl = new S57IndexedUpdateControl(
                S57RecordUpdateInstruction.Insert, 0, 1)
        }]));
    AssertThrows<Iso8211Exception>(() =>
        S57FeatureUpdateTransaction.Apply([original],
        [update with
        {
            InsertedFeature = original,
            FeatureRecordIdentifier = frid with { RecordVersion = 1 }
        }]));
}

static void TestS57VectorUpdateTransaction()
{
    static byte[] RecordId(byte name, uint id)
    {
        var bytes = new byte[5];
        bytes[0] = name;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), id);
        return bytes;
    }
    static byte[] VectorId(byte name, uint id, ushort version, byte instruction)
    {
        var bytes = new byte[8];
        bytes[0] = name;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), id);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(5), version);
        bytes[7] = instruction;
        return bytes;
    }
    static byte[] Control(byte instruction, uint index, uint count)
    {
        var bytes = new byte[9];
        bytes[0] = instruction;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), index);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(5), count);
        return bytes;
    }
    static byte[] Coordinate(int y, int x)
    {
        var bytes = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(0, 4), y);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4, 4), x);
        return bytes;
    }

    var node1 = new S57VectorRecord(
        new S57VectorRecordIdentifier(110, 1, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(),
        Array.Empty<S57Coordinate3D>());
    var node2 = node1 with
    {
        Identifier = node1.Identifier with { RecordId = 2 }
    };
    var beginning = new S57VectorPointer(
        new S57SpatialRecordReference(110, 1), S57PointerOrientation.Forward,
        S57PointerUsage.Null, S57TopologyIndicator.BeginningNode, S57PointerMasking.Null);
    var ending = new S57VectorPointer(
        new S57SpatialRecordReference(110, 2), S57PointerOrientation.Forward,
        S57PointerUsage.Null, S57TopologyIndicator.EndNode, S57PointerMasking.Null);
    var edge = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 3, 1, S57RecordUpdateInstruction.Insert),
        [beginning, ending],
        [new S57Coordinate2D(0, 0), new S57Coordinate2D(10, 10)],
        Array.Empty<S57Coordinate3D>())
    {
        Attributes =
        [
            new S57VectorAttribute(5, "OLD"),
            new S57VectorAttribute(6, "REMOVE")
        ]
    };

    var rawUpdate = new S57DataRecord(
    [
        new Iso8211Field("0001", RecordId(130, 3)),
        new Iso8211Field("VRID", VectorId(130, 3, 2, 3)),
        new Iso8211Field("ATTV", new byte[] { 5, 0, (byte)'N', (byte)'E', (byte)'W', 0x1F }),
        new Iso8211Field("ATTV", new byte[] { 6, 0, 0x7F, 0x1F }),
        new Iso8211Field("VRPC", Control(1, 2, 1)),
        new Iso8211Field("VRPT", new byte[] { 110, 1, 0, 0, 0, 1, 255, 255, 255 }),
        new Iso8211Field("SGCC", Control(3, 1, 1)),
        new Iso8211Field("SG2D", Coordinate(100, 200))
    ]);
    var ddr = new S57DataDescriptiveRecord(
        Array.Empty<S57FieldTagPair>(), Array.Empty<S57FieldDefinition>());
    var update = S57VectorUpdateReader.Read(rawUpdate, ddr);
    var updated = S57VectorUpdateTransaction.Apply([node1, node2, edge], [update]);
    var updatedEdge = updated.Single(record => record.Identifier.RecordNameCode == 130);
    Assert(updatedEdge.Identifier.RecordVersion == 2 &&
        updatedEdge.Identifier.UpdateInstruction == S57RecordUpdateInstruction.Insert,
        "S-57 vector modify must advance the record version and normalize the stored update instruction.");
    Assert(updatedEdge.Attributes.Single().Code == 5 &&
        updatedEdge.Attributes.Single().Value == "NEW",
        "ATTV update should replace an existing value and remove attributes using the delete marker.");
    Assert(updatedEdge.Pointers.Count == 3 &&
        updatedEdge.Pointers[1].Target.RecordId == 1,
        "VRPC insert should place the new VRPT at its one-based index.");
    Assert(updatedEdge.Coordinates2D[0] == new S57Coordinate2D(100, 200) &&
        updatedEdge.Coordinates2D[1] == new S57Coordinate2D(10, 10),
        "SGCC modify should replace only the addressed coordinate tuple.");
    Assert(edge.Identifier.RecordVersion == 1 &&
        edge.Coordinates2D[0] == new S57Coordinate2D(0, 0) &&
        edge.Attributes.Single(item => item.Code == 5).Value == "OLD",
        "S-57 vector update transactions must not mutate the original base record.");

    var delete = S57VectorUpdateReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", RecordId(130, 3)),
        new Iso8211Field("VRID", VectorId(130, 3, 3, 2))
    ]), ddr);
    Assert(S57VectorUpdateTransaction.Apply(updated, [delete]).Count == 2,
        "A correctly versioned vector delete must remove its record.");

    AssertThrows<Iso8211Exception>(() =>
        S57VectorUpdateTransaction.Apply([node1, node2, edge],
            [update with { Identifier = update.Identifier with { RecordVersion = 3 } }]));
    AssertThrows<Iso8211Exception>(() =>
        S57VectorUpdateTransaction.Apply([node1, node2, edge],
            [update with
            {
                PointerControl = new S57IndexedUpdateControl(
                    S57RecordUpdateInstruction.Delete, 3, 1),
                PointerUpdates = Array.Empty<S57VectorPointer>()
            }]));

    var curveEdge = edge with
    {
        Coordinates2D = Array.Empty<S57Coordinate2D>(),
        ArcCurves =
        [
            new S57ArcCurveDefinition(S57ArcCurveType.ArcThreePointCentre,
                S57ConstructionSurface.Planar, 1, 1m, 1,
                [new S57Arc(new S57Coordinate2D(0, 0),
                    new S57Coordinate2D(5, 5), new S57Coordinate2D(10, 10))],
                Array.Empty<S57EllipticalArc>(), Array.Empty<S57Coordinate2D>())
        ]
    };
    var curveUpdate = S57VectorUpdateReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", RecordId(130, 3)),
        new Iso8211Field("VRID", VectorId(130, 3, 2, 3)),
        new Iso8211Field("SGCC", Control(3, 1, 3)),
        new Iso8211Field("AR2D", Coordinate(1, 2).Concat(
            Coordinate(6, 7)).Concat(Coordinate(8, 9)).ToArray())
    ]), ddr);
    var curveUpdated = S57VectorUpdateTransaction.Apply(
        [node1, node2, curveEdge], [curveUpdate]);
    var updatedCurve = curveUpdated.Single(item => item.Identifier.RecordNameCode == 130);
    Assert(updatedCurve.ArcCurves.Single().Arcs.Single() ==
        new S57Arc(new S57Coordinate2D(1, 2), new S57Coordinate2D(6, 7),
            new S57Coordinate2D(8, 9)),
        "SGCC modify must update AR2D coordinates while preserving the arc definition.");
    Assert(curveEdge.ArcCurves.Single().Arcs.Single().Centre == new S57Coordinate2D(5, 5),
        "Curve coordinate updates must not mutate the original vector record.");

    var ellipseEdge = edge with
    {
        Coordinates2D = Array.Empty<S57Coordinate2D>(),
        ArcCurves =
        [
            new S57ArcCurveDefinition(S57ArcCurveType.EllipticalArc,
                S57ConstructionSurface.Planar, 2, 1m, 1,
                Array.Empty<S57Arc>(),
                [new S57EllipticalArc(new S57Coordinate2D(0, 0),
                    new S57Coordinate2D(5, 5), new S57Coordinate2D(10, 10),
                    new S57Coordinate2D(4, 8), new S57Coordinate2D(8, 4))],
                Array.Empty<S57Coordinate2D>())
        ]
    };
    var ellipseUpdate = S57VectorUpdateReader.Read(new S57DataRecord(
    [
        new Iso8211Field("0001", RecordId(130, 3)),
        new Iso8211Field("VRID", VectorId(130, 3, 2, 3)),
        new Iso8211Field("SGCC", Control(3, 1, 5)),
        new Iso8211Field("EL2D", Coordinate(1, 2).Concat(
            Coordinate(3, 4)).Concat(Coordinate(5, 6)).Concat(
            Coordinate(7, 8)).Concat(Coordinate(9, 10)).ToArray())
    ]), ddr);
    var ellipseUpdated = S57VectorUpdateTransaction.Apply(
        [node1, node2, ellipseEdge], [ellipseUpdate]);
    var updatedEllipse = ellipseUpdated.Single(item => item.Identifier.RecordNameCode == 130);
    Assert(updatedEllipse.ArcCurves.Single().EllipticalArcs.Single() ==
        new S57EllipticalArc(new S57Coordinate2D(1, 2), new S57Coordinate2D(3, 4),
            new S57Coordinate2D(5, 6), new S57Coordinate2D(7, 8),
            new S57Coordinate2D(9, 10)),
        "SGCC modify must update EL2D coordinates while preserving the ellipse definition.");

    var curveDelete = curveUpdate with
    {
        Identifier = curveUpdate.Identifier with
        {
            RecordVersion = 3,
            UpdateInstruction = S57RecordUpdateInstruction.Modify
        },
        CoordinateControl = new S57IndexedUpdateControl(
            S57RecordUpdateInstruction.Delete, 1, 3),
        CurveCoordinateUpdates = Array.Empty<S57CurveCoordinateUpdate>()
    };
    var curveDeleted = S57VectorUpdateTransaction.Apply(curveUpdated, [curveDelete]);
    Assert(curveDeleted.Single(item => item.Identifier.RecordNameCode == 130).ArcCurves.Count == 0,
        "SGCC delete must remove a complete AR2D coordinate group.");
}

static void TestS57UpdateTransaction()
{
    var node1 = new S57VectorRecord(
        new S57VectorRecordIdentifier(110, 1, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(),
        Array.Empty<S57Coordinate3D>());
    var node2 = node1 with
    {
        Identifier = node1.Identifier with { RecordId = 2 }
    };
    var nodePointer1 = new S57VectorPointer(
        new S57SpatialRecordReference(110, 1), S57PointerOrientation.Forward,
        S57PointerUsage.Null, S57TopologyIndicator.BeginningNode, S57PointerMasking.Null);
    var nodePointer2 = new S57VectorPointer(
        new S57SpatialRecordReference(110, 2), S57PointerOrientation.Forward,
        S57PointerUsage.Null, S57TopologyIndicator.EndNode, S57PointerMasking.Null);
    var edge3 = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 3, 1, S57RecordUpdateInstruction.Insert),
        [nodePointer1, nodePointer2],
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>());
    var featureIdentity = new S57RecordIdentity("FE", 1234);
    var featureFrid = new S57FeatureRecordIdentifier(
        "FE", 1234, S57FeaturePrimitive.Line, 1, 42, 1,
        S57RecordUpdateInstruction.Insert);
    var feature = new S57FeatureObject(
        featureIdentity, featureFrid,
        new S57FeatureObjectIdentifier("US", 987654, 12),
        Array.Empty<S57FeatureAttribute>(), Array.Empty<S57FeatureAttribute>(),
        [
            new S57FeatureSpatialPointer(
                new S57SpatialRecordReference(130, 3),
                S57PointerOrientation.Forward, S57PointerUsage.Null, S57PointerMasking.Null)
        ]);
    var ddr = new S57DataDescriptiveRecord(
        Array.Empty<S57FieldTagPair>(), Array.Empty<S57FieldDefinition>());
    var parameters = new S57DataSetParameters(
        1, 0, 0, 0, 50_000, 0, 0, 0,
        S57CoordinateUnits.Geographic, 10_000_000, 10);
    var identification = new S57DataSetIdentification(1,
        S57ExchangePurpose.NewDataset, 4, "TEST.000", "1", 0, null,
        new DateOnly(2026, 12, 4), "03.1", 1, "", "2.0", 1, 840, "");
    var structure = new S57DataSetStructureInformation(2, 0, 0,
        0, 0, 0, 0, 0, 0, 0, 0);
    var baseCell = new S57ExchangeSet(ddr, identification, structure, parameters,
        [feature], [node1, node2, edge3], Array.Empty<S57UnclassifiedRecord>(), 5);

    var featureUpdate = new S57FeatureUpdate(
        featureIdentity,
        featureFrid with
        {
            RecordVersion = 2,
            UpdateInstruction = S57RecordUpdateInstruction.Modify
        },
        null, Array.Empty<S57AttributeUpdate>(),
        new S57IndexedUpdateControl(S57RecordUpdateInstruction.Modify, 1, 1),
        [
            new S57FeatureSpatialPointer(
                new S57SpatialRecordReference(130, 4),
                S57PointerOrientation.Forward, S57PointerUsage.Null, S57PointerMasking.Null)
        ]);
    var deleteEdge = new S57VectorUpdate(
        edge3.Identifier with
        {
            RecordVersion = 2,
            UpdateInstruction = S57RecordUpdateInstruction.Delete
        },
        null, Array.Empty<S57AttributeUpdate>(), null,
        Array.Empty<S57VectorPointer>(), null,
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>(),
        Array.Empty<S57RealCoordinate2D>(), Array.Empty<S57RealCoordinate3D>());
    var edge4 = edge3 with
    {
        Identifier = edge3.Identifier with { RecordId = 4 }
    };
    var insertEdge = new S57VectorUpdate(
        edge4.Identifier, edge4,
        Array.Empty<S57AttributeUpdate>(), null,
        Array.Empty<S57VectorPointer>(), null,
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>(),
        Array.Empty<S57RealCoordinate2D>(), Array.Empty<S57RealCoordinate3D>());

    var updated = S57UpdateTransaction.Apply(
        baseCell, [featureUpdate], [deleteEdge, insertEdge]);
    Assert(updated.Features.Single().SpatialPointers.Single().Target.RecordId == 4 &&
        updated.SpatialRecords.All(item => item.Identifier.RecordId != 3) &&
        updated.SpatialRecords.Any(item => item.Identifier.RecordId == 4) &&
        updated.DataRecordCount == 5,
        "Cell transaction should atomically retarget features while replacing referenced spatial records.");
    Assert(baseCell.Features.Single().SpatialPointers.Single().Target.RecordId == 3 &&
        baseCell.SpatialRecords.Any(item => item.Identifier.RecordId == 3),
        "Cell update must not mutate the original exchange set.");

    AssertThrows<Iso8211Exception>(() =>
        S57UpdateTransaction.Apply(baseCell, [featureUpdate], [deleteEdge]));
}

static void TestS57UpdateSetReader()
{
    static byte[] BuildRecord(char level, char identifier, int fieldControlLength,
        params (string Tag, byte[] Data)[] fields)
    {
        var directory = new List<byte>();
        var payload = new List<byte>();
        var position = 0;
        foreach (var field in fields)
        {
            var length = field.Data.Length + 1;
            directory.AddRange(Encoding.ASCII.GetBytes(field.Tag));
            directory.AddRange(Encoding.ASCII.GetBytes(length.ToString("D3",
                System.Globalization.CultureInfo.InvariantCulture)));
            directory.AddRange(Encoding.ASCII.GetBytes(position.ToString("D4",
                System.Globalization.CultureInfo.InvariantCulture)));
            payload.AddRange(field.Data);
            payload.Add(0x1E);
            position += length;
        }
        var baseAddress = 24 + directory.Count + 1;
        var recordLength = baseAddress + payload.Count + 1;
        var leader = Enumerable.Repeat((byte)'0', 24).ToArray();
        Encoding.ASCII.GetBytes(recordLength.ToString("D5",
            System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 0);
        leader[5] = (byte)level;
        leader[6] = (byte)identifier;
        Encoding.ASCII.GetBytes(fieldControlLength.ToString("D2",
            System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 10);
        Encoding.ASCII.GetBytes(baseAddress.ToString("D5",
            System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 12);
        leader[20] = (byte)'3';
        leader[21] = (byte)'4';
        leader[23] = (byte)'4';
        var bytes = new List<byte>(recordLength);
        bytes.AddRange(leader);
        bytes.AddRange(directory);
        bytes.Add(0x1E);
        bytes.AddRange(payload);
        bytes.Add(0x1D);
        return bytes.ToArray();
    }

    static byte[] UInt16(ushort value)
    {
        var bytes = new byte[2];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }
    static byte[] UInt32(uint value)
    {
        var bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
    static byte[] RecordId(byte name, uint id) =>
        new[] { name }.Concat(UInt32(id)).ToArray();
    static byte[] FeatureFrid(uint id, ushort version, byte instruction)
    {
        var bytes = new List<byte> { 100 };
        bytes.AddRange(UInt32(id));
        bytes.AddRange([2, 1]);
        bytes.AddRange(UInt16(42));
        bytes.AddRange(UInt16(version));
        bytes.Add(instruction);
        return bytes.ToArray();
    }
    static byte[] VectorId(uint id, ushort version, byte instruction)
    {
        var bytes = new List<byte> { 130 };
        bytes.AddRange(UInt32(id));
        bytes.AddRange(UInt16(version));
        bytes.Add(instruction);
        return bytes.ToArray();
    }
    static byte[] Field(string controls, string name, string array, string format) =>
        Encoding.ASCII.GetBytes(controls + name + "\u001F" + array + "\u001F" + format);

    static byte[] Dsid(byte exchangePurpose, byte profile, string updateNumber)
    {
        var bytes = new List<byte> { 10, 1, 0, 0, 0, exchangePurpose, 4 };
        void Variable(string value) { bytes.AddRange(Encoding.ASCII.GetBytes(value)); bytes.Add(0x1F); }
        Variable("TEST.000"); Variable("1"); Variable(updateNumber);
        bytes.AddRange(Encoding.ASCII.GetBytes("20261204"));
        bytes.AddRange(Encoding.ASCII.GetBytes("20261204"));
        bytes.AddRange(Encoding.ASCII.GetBytes("03.1"));
        bytes.Add(1);
        Variable("");
        Variable("2.0");
        bytes.Add(profile);
        bytes.AddRange(UInt16(840));
        return bytes.ToArray();
    }
    static byte[] Dssi()
    {
        var bytes = new List<byte> { 2, 0, 0 };
        for (var i = 0; i < 8; i++) bytes.AddRange(UInt32(0));
        return bytes.ToArray();
    }

    var hierarchy = "0001DSID0001DSSI0001FRID0001VRID";
    var ddr = BuildRecord('3', 'L', 9,
        ("0000", Encoding.ASCII.GetBytes("0000;&   \u001F" + hierarchy)),
        ("0001", Field("0100;&   ", "Record identifier", "RCNM!RCID", "(A(2),I(10))")),
        ("DSID", Field("1600;&   ", "Dataset identification", "RCNM!RCID!EXPP!INTU!DSNM!EDTN!UPDN!UADT!ISDT!STED!PRSP!PSDN!PRED!PROF!AGEN!COMT", "(b11,b14)")),
        ("DSSI", Field("1600;&   ", "Dataset structure information", "DSTR!AALL!NALL!NOMR!NOCR!NOGR!NOLR!NOIN!NOCN!NOED!NOFA", "(b11,b11,b11,b14)")),
        ("FRID", Field("1600;&   ", "Feature record identifier", "RCNM!RCID!PRIM!GRUP!OBJL!RVER!RUIN", "(b11,b14)")),
        ("VRID", Field("1600;&   ", "Vector record identifier", "RCNM!RCID!RVER!RUIN", "(b11,b14)")));
    var generalRecord = BuildRecord(' ', 'D', 0,
        ("0001", RecordId(10, 1)),
        ("DSID", Dsid(2, 2, "1")),
        ("DSSI", Dssi()));
    var featureDelete = BuildRecord(' ', 'D', 0,
        ("0001", RecordId(100, 1234)),
        ("FRID", FeatureFrid(1234, 2, 2)));
    var vectorDelete = BuildRecord(' ', 'D', 0,
        ("0001", RecordId(130, 3)),
        ("VRID", VectorId(3, 2, 2)));
    var updateBytes = ddr.Concat(generalRecord).Concat(featureDelete).Concat(vectorDelete).ToArray();
    using var stream = new MemoryStream(updateBytes);
    var updateSet = S57UpdateSetReader.Read(stream, leaveOpen: true);
    Assert(updateSet.DataRecordCount == 2 &&
        updateSet.FeatureUpdates.Single().FeatureRecordIdentifier.UpdateInstruction == S57RecordUpdateInstruction.Delete &&
        updateSet.VectorUpdates.Single().Identifier.UpdateInstruction == S57RecordUpdateInstruction.Delete &&
        stream.CanRead,
        "S-57 update-set reader should decode feature/vector records and honor leaveOpen.");

    var node1 = new S57VectorRecord(
        new S57VectorRecordIdentifier(110, 1, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>());
    var node2 = node1 with { Identifier = node1.Identifier with { RecordId = 2 } };
    var edge = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 3, 1, S57RecordUpdateInstruction.Insert),
        [
            new S57VectorPointer(new S57SpatialRecordReference(110, 1),
                S57PointerOrientation.Forward, S57PointerUsage.Null,
                S57TopologyIndicator.BeginningNode, S57PointerMasking.Null),
            new S57VectorPointer(new S57SpatialRecordReference(110, 2),
                S57PointerOrientation.Forward, S57PointerUsage.Null,
                S57TopologyIndicator.EndNode, S57PointerMasking.Null)
        ],
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>());
    var featureIdentity = new S57RecordIdentity("FE", 1234);
    var feature = new S57FeatureObject(
        featureIdentity,
        new S57FeatureRecordIdentifier("FE", 1234, S57FeaturePrimitive.Line, 1, 42, 1,
            S57RecordUpdateInstruction.Insert),
        new S57FeatureObjectIdentifier("US", 987654, 1),
        Array.Empty<S57FeatureAttribute>(), Array.Empty<S57FeatureAttribute>(),
        [
            new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 3),
                S57PointerOrientation.Forward, S57PointerUsage.Null, S57PointerMasking.Null)
        ]);
    var parameters = new S57DataSetParameters(1, 0, 0, 0, 50_000, 0, 0, 0,
        S57CoordinateUnits.Geographic, 10_000_000, 10);
    var baseIdentification = updateSet.DataSetIdentification with
    {
        ExchangePurpose = S57ExchangePurpose.NewDataset,
        ApplicationProfile = 1,
        UpdateNumber = 0,
        UpdateApplicationDate = null
    };
    var baseCell = new S57ExchangeSet(updateSet.DataDescriptiveRecord,
        baseIdentification, updateSet.DataSetStructureInformation, parameters,
        [feature], [node1, node2, edge], Array.Empty<S57UnclassifiedRecord>(), 5);
    var updated = S57UpdateSetReader.Apply(
        new MemoryStream(updateBytes), baseCell);
    Assert(updated.Features.Count == 0 && updated.SpatialRecords.Count == 2 &&
        updated.DataRecordCount == 3 && updated.DataSetIdentification.UpdateNumber == 1 &&
        updated.DataSetIdentification.ExchangePurpose == S57ExchangePurpose.NewDataset &&
        updated.DataSetIdentification.ApplicationProfile == 1,
        "S-57 update-set application should apply feature and vector deletes as one cell transaction.");

    AssertThrows<Iso8211Exception>(() =>
        S57UpdateSetReader.Read(new MemoryStream(ddr.Concat(generalRecord).Concat(featureDelete)
            .Concat(featureDelete).ToArray())));
}

static void TestS57ExchangeSetCollectionResolver()
{
    static S57FeatureObject Feature(long recordId, S57FeatureObjectIdentifier id, int objectClass,
        S57FeaturePrimitive primitive, IReadOnlyList<S57FeatureFeaturePointer>? pointers = null) =>
        new S57FeatureObject(new S57RecordIdentity("FE", recordId),
            new S57FeatureRecordIdentifier("FE", recordId, primitive, 2, objectClass, 1,
                S57RecordUpdateInstruction.Insert), id, Array.Empty<S57FeatureAttribute>(),
            Array.Empty<S57FeatureAttribute>(), Array.Empty<S57FeatureSpatialPointer>())
        { FeaturePointers = pointers ?? Array.Empty<S57FeatureFeaturePointer>() };

    static S57ExchangeSet Cell(string name, IReadOnlyList<S57FeatureObject> features)
    {
        var identification = new S57DataSetIdentification(1, S57ExchangePurpose.NewDataset,
            4, name, "1", 0, null, new DateOnly(2026, 12, 4), "03.1", 1, "", "2.0", 1, 840, "");
        var structure = new S57DataSetStructureInformation(2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        var parameters = new S57DataSetParameters(1, 1, 1, 1, 50000, 1, 1, 1,
            S57CoordinateUnits.Geographic, 10_000_000, 10);
        return new S57ExchangeSet(new S57DataDescriptiveRecord(Array.Empty<S57FieldTagPair>(),
            Array.Empty<S57FieldDefinition>()), identification, structure, parameters,
            features, Array.Empty<S57VectorRecord>(), Array.Empty<S57UnclassifiedRecord>(), features.Count);
    }

    var firstTargetId = new S57FeatureObjectIdentifier("US", 100, 1);
    var secondTargetId = new S57FeatureObjectIdentifier("US", 200, 1);
    var missingTargetId = new S57FeatureObjectIdentifier("US", 300, 1);
    var firstTarget = Feature(1, firstTargetId, 100, S57FeaturePrimitive.Point);
    var secondTarget = Feature(2, secondTargetId, 100, S57FeaturePrimitive.Point);
    var collectionFeature = Feature(3, new S57FeatureObjectIdentifier("US", 400, 1),
        200, S57FeaturePrimitive.NoGeometry,
        [new S57FeatureFeaturePointer(firstTargetId, 3, "peer one"),
         new S57FeatureFeaturePointer(secondTargetId, 3, "peer two"),
         new S57FeatureFeaturePointer(missingTargetId, 3, "external peer")]);
    var firstCell = Cell("CELL_A.000", [firstTarget, collectionFeature]);
    var secondCell = Cell("CELL_B.000", [secondTarget]);
    var catalogue = new S57AttributeCatalogue(
        [new S57ObjectClassDefinition(200, "COLLECT", Array.Empty<S57ObjectClassAttributeReference>(),
            Category: S57ObjectClassCategory.Collection)],
        Array.Empty<S57AttributeDefinition>());

    var resolved = S57ExchangeSetCollectionResolver.Resolve([firstCell, secondCell], catalogue);
    Assert(resolved.Cells.Count == 2 && resolved.ResolvedFeaturePointers.Count == 2 &&
        resolved.UnresolvedFeaturePointers.Count == 1 && resolved.UnclassifiedCollectionFeatures.Count == 0,
        "Cross-cell FFPT targets must resolve globally while missing targets remain explicitly unresolved.");
    Assert(resolved.ResolvedFeaturePointers.Any(pointer => pointer.TargetDataSetName == "CELL_B.000") &&
        resolved.UnresolvedFeaturePointers.Single().Pointer.Target == missingTargetId,
        "Resolved pointers must retain the target cell, and unresolved pointers must retain their LNAM.");

    var withoutCatalogue = S57ExchangeSetCollectionResolver.Resolve([firstCell, secondCell]);
    Assert(withoutCatalogue.UnclassifiedCollectionFeatures.Count == 1,
        "No catalogue must leave no-geometry FFPT features explicitly unclassified.");

    var duplicateCell = Cell("CELL_C.000", [Feature(4, firstTargetId, 100, S57FeaturePrimitive.Point)]);
    AssertThrows<Iso8211Exception>(() =>
        S57ExchangeSetCollectionResolver.Resolve([firstCell, secondCell, duplicateCell], catalogue));

    var invalidCollection = collectionFeature with
    {
        FeaturePointers = [new S57FeatureFeaturePointer(firstTargetId, 1, "master"),
            new S57FeatureFeaturePointer(secondTargetId, 1, "second master")]
    };
    AssertThrows<Iso8211Exception>(() =>
        S57ExchangeSetCollectionResolver.Resolve([Cell("CELL_A.000", [firstTarget, invalidCollection]), secondCell], catalogue));
}

static void TestS57ObjectCatalogueReader()
{
    static byte[] BuildRecord(char level, char identifier, int fieldControlLength, params (string Tag, byte[] Data)[] fields)
    {
        var directory = new List<byte>();
        var payload = new List<byte>();
        var position = 0;
        foreach (var field in fields)
        {
            var length = field.Data.Length + 1;
            directory.AddRange(Encoding.ASCII.GetBytes(field.Tag));
            directory.AddRange(Encoding.ASCII.GetBytes(length.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)));
            directory.AddRange(Encoding.ASCII.GetBytes(position.ToString("D4", System.Globalization.CultureInfo.InvariantCulture)));
            payload.AddRange(field.Data); payload.Add(0x1E); position += length;
        }
        var baseAddress = 24 + directory.Count + 1;
        var recordLength = baseAddress + payload.Count + 1;
        var leader = Enumerable.Repeat((byte)'0', 24).ToArray();
        Encoding.ASCII.GetBytes(recordLength.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 0);
        leader[5] = (byte)level; leader[6] = (byte)identifier;
        Encoding.ASCII.GetBytes(fieldControlLength.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 10);
        Encoding.ASCII.GetBytes(baseAddress.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 12);
        leader[20] = (byte)'3'; leader[21] = (byte)'4'; leader[23] = (byte)'4';
        var result = new List<byte>(recordLength);
        result.AddRange(leader); result.AddRange(directory); result.Add(0x1E);
        result.AddRange(payload); result.Add(0x1D);
        return result.ToArray();
    }
    static byte[] Field(string name, string array, string format, bool recordIdentifier = false) =>
        Encoding.ASCII.GetBytes((recordIdentifier ? "0100;&   " : "1000;&   ") + name + "\u001F" + array + "\u001F" + format);
    static byte[] Identity(string name, int id) => Encoding.ASCII.GetBytes(name + id.ToString("D10", System.Globalization.CultureInfo.InvariantCulture));
    static byte[] Definition(int id, string objectOrAttribute, string acronym, int code, string label, string type, string definition)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("ID" + id.ToString("D10") + objectOrAttribute +
            acronym.PadRight(6) + code.ToString("D5") + label));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes(type + definition));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes("US"));
        bytes.AddRange(Encoding.ASCII.GetBytes("definition comment"));
        return bytes.ToArray();
    }
    static byte[] DomainIdentifier(int id, int code, string type, string unit = "", string format = "")
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("IO" + id.ToString("D10") + code.ToString("D5") + type + unit));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes(format));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes("US"));
        bytes.AddRange(Encoding.ASCII.GetBytes("domain comment"));
        return bytes.ToArray();
    }
    static byte[] DomainValue(string kind, string value, string description)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes(kind + value));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes(description));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes(description + " domain definition"));
        bytes.Add(0x1F);
        bytes.AddRange(Encoding.ASCII.GetBytes("US"));
        return bytes.ToArray();
    }
    static byte[] Reference(string type, string value) => Encoding.ASCII.GetBytes(type + value);
    static byte[] SchemaIdentifier(int id, int objectCode) =>
        Encoding.ASCII.GetBytes("IS" + id.ToString("D10") + objectCode.ToString("D5"));
    static byte[] SchemaAttribute(int code, string group) =>
        Encoding.ASCII.GetBytes(code.ToString("D5") + group + "US");

    var hierarchy = "0001DDDF0001DDDR0001DDDI" + "DDDI" + "DDOM" + "DDDI" + "DDRF" + "0001DDSI" + "DDSI" + "DDSC";
    var ddr = BuildRecord('3', 'L', 9,
        ("0000", Encoding.ASCII.GetBytes("0000;&   \u001F" + hierarchy)),
        ("0001", Field("Record identifier", "RCNM!RCID", "(A(2),I(10))", true)),
        ("DDDF", Field("Data dictionary definition", "RCNM!RCID!OORA!OAAC!OACO!OALL!OATY!DEFN!AUTH!COMT", "(A(2),I(10),A(1),A(6),I(5),A(),A(1),A(),A(2),A())")),
        ("DDDR", Field("Definition reference", "RFTP!RFVL", "(A(2),A())")),
        ("DDDI", Field("Domain identifier", "RCNM!RCID!ATLB!ATDO!ADMU!ADFT!AUTH!COMT", "(A(2),I(10),I(5),A(1),A(),A(),A(2),A())")),
        ("DDOM", Field("Domain value", "RAVA!DVAL!DVSD!DEFN!AUTH", "(A(1),A(),A(),A(),A(2))")),
        ("DDRF", Field("Domain reference", "RFTP!RFVL", "(A(2),A())")),
        ("DDSI", Field("Schema identifier", "RCNM!RCID!OBLB", "(A(2),I(10),I(5))")),
        ("DDSC", Field("Schema field", "ATLB!ASET!AUTH", "(I(5),A(1),A(2))")));
    var records = new List<byte[]>();
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("ID", 1)),
        ("DDDF", Definition(1, "O", "DEPARE", 42, "Depth area", "G", "An area of depth.")),
        ("DDDR", Reference("EX", "Object definition reference"))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("ID", 2)),
        ("DDDF", Definition(2, "A", "CATDEP", 42, "Category of depth", "F", "Depth category."))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("ID", 3)),
        ("DDDF", Definition(3, "A", "DRVAL1", 43, "Minimum depth", "F", "Minimum depth value."))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("ID", 4)),
        ("DDDF", Definition(4, "A", "COLOUR", 44, "Colour", "F", "Colour list."))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("IO", 1)),
        ("DDDI", DomainIdentifier(1, 42, "E")),
        ("DDOM", DomainValue("V", "1", "Very shallow")),
        ("DDOM", DomainValue("V", "2", "Deep area")),
        ("DDRF", Reference("EX", "Domain definition reference"))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("IO", 2)),
        ("DDDI", DomainIdentifier(2, 43, "F", "m", "F(5.1)")),
        ("DDOM", DomainValue("N", "0", "Minimum")),
        ("DDOM", DomainValue("M", "1000", "Maximum"))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("IO", 3)),
        ("DDDI", DomainIdentifier(3, 44, "L")),
        ("DDOM", DomainValue("V", "1", "Red")),
        ("DDOM", DomainValue("V", "2", "Green"))));
    records.Add(BuildRecord(' ', 'D', 0, ("0001", Identity("IS", 1)),
        ("DDSI", SchemaIdentifier(1, 42)),
        ("DDSC", SchemaAttribute(42, "A")),
        ("DDSC", SchemaAttribute(43, "B")),
        ("DDSC", SchemaAttribute(44, "C"))));
    using var stream = new MemoryStream(ddr.Concat(records.SelectMany(record => record)).ToArray());
    var imported = S57ObjectCatalogueReader.Read(stream, "IHOOCDD.031");
    Assert(imported.Edition == "3.1" && imported.ObjectClassCount == 1 && imported.AttributeCount == 3,
        "OCDD importer must return edition-matched object and attribute counts.");
    var feature = new S57FeatureObject(
        new S57RecordIdentity("FE", 1),
        new S57FeatureRecordIdentifier("FE", 1, S57FeaturePrimitive.Area, 1, 42, 1, S57RecordUpdateInstruction.Insert),
        new S57FeatureObjectIdentifier("US", 1, 1),
        [new S57FeatureAttribute(S57AttributeSet.Feature, 42, "2"), new S57FeatureAttribute(S57AttributeSet.Feature, 43, "12.5"), new S57FeatureAttribute(S57AttributeSet.Feature, 44, "1,2")],
        Array.Empty<S57FeatureAttribute>(), Array.Empty<S57FeatureSpatialPointer>());
    var interpretation = S57FeatureAttributeInterpreter.Interpret(feature, imported.Catalogue);
    var importedObject = imported.Catalogue.FindObjectClass(42)!;
    var importedAttribute = imported.Catalogue.FindAttribute(S57AttributeSet.Feature, 42)!;
    Assert(importedObject.References!.Single().Value == "Object definition reference" &&
        importedAttribute.DomainReferences!.Single().Value == "Domain definition reference",
        "OCDD DDDR/DDRF references must be preserved as catalogue metadata.");
    Assert(interpretation.ObjectClassAcronym == "DEPARE" &&
        interpretation.Attributes.Single(item => item.Code == 42).DisplayValue == "Deep area" &&
        interpretation.Attributes.Single(item => item.Code == 43).Value is decimal depth && depth == 12.5m &&
        interpretation.Attributes.Single(item => item.Code == 44).Value is IReadOnlyList<string> colours &&
        colours.SequenceEqual(new[] { "1", "2" }) &&
        interpretation.Attributes.Single(item => item.Code == 44).DisplayValue == "Red, Green",
        "Imported OCDD schemas, enumerations and numeric ranges must feed the existing feature interpreter.");
    AssertThrows<ArgumentException>(() => S57ObjectCatalogueReader.Read(new MemoryStream(), "IHOOCDD.032"));
}

static void TestS57AttributeCatalogue()
{
    var catalogue = new S57AttributeCatalogue(
    [
        new S57ObjectClassDefinition(42, "DEPARE",
        [
            new S57ObjectClassAttributeReference(S57AttributeSet.Feature, 42),
            new S57ObjectClassAttributeReference(S57AttributeSet.Feature, 43, IsMandatory: true),
            new S57ObjectClassAttributeReference(S57AttributeSet.National, 100)
        ])
    ],
    [
        new S57AttributeDefinition(S57AttributeSet.Feature, 42, "CATDEP",
            S57AttributeValueType.Enumeration,
            new Dictionary<string, string> { ["1"] = "Very shallow", ["2"] = "Deep area" }),
        new S57AttributeDefinition(S57AttributeSet.Feature, 43, "DRVAL1",
            S57AttributeValueType.Real),
        new S57AttributeDefinition(S57AttributeSet.Feature, 44, "UNRELATED",
            S57AttributeValueType.Text),
        new S57AttributeDefinition(S57AttributeSet.National, 100, "LOCAL",
            S57AttributeValueType.Text)
    ]);
    var feature = new S57FeatureObject(
        new S57RecordIdentity("FE", 10),
        new S57FeatureRecordIdentifier("FE", 10, S57FeaturePrimitive.Area, 1, 42, 1,
            S57RecordUpdateInstruction.Insert),
        new S57FeatureObjectIdentifier("US", 123, 1),
        [
            new S57FeatureAttribute(S57AttributeSet.Feature, 42, "2"),
            new S57FeatureAttribute(S57AttributeSet.Feature, 43, "12.5"),
            new S57FeatureAttribute(S57AttributeSet.Feature, 44, "not-allowed"),
            new S57FeatureAttribute(S57AttributeSet.Feature, 999, "unknown"),
            new S57FeatureAttribute(S57AttributeSet.National, 100, "local value")
        ],
        Array.Empty<S57FeatureAttribute>(),
        Array.Empty<S57FeatureSpatialPointer>());
    var interpreted = S57FeatureAttributeInterpreter.Interpret(feature, catalogue);
    Assert(interpreted.ObjectClassAcronym == "DEPARE" &&
        interpreted.Attributes.Single(item => item.Code == 42).DisplayValue == "Deep area",
        "Catalogue enumeration values should resolve to their trusted display labels.");
    Assert(interpreted.Attributes.Single(item => item.Code == 43).Value is decimal depth && depth == 12.5m,
        "Catalogue real attributes should be parsed as invariant decimal values.");
    Assert(interpreted.Attributes.Single(item => item.Code == 44).Status ==
        S57AttributeInterpretationStatus.NotAllowedForObjectClass,
        "Known attributes not declared for the feature object class should be diagnosed.");
    Assert(interpreted.Attributes.Single(item => item.Code == 999).Status ==
        S57AttributeInterpretationStatus.UnknownAttribute,
        "Unknown attribute codes should remain visible as catalogue diagnostics.");
    Assert(interpreted.Attributes.Single(item => item.Code == 100).Status ==
        S57AttributeInterpretationStatus.Recognized,
        "National attributes should be interpreted in their separate namespace.");

    var missingMandatory = feature with
    {
        Attributes = [new S57FeatureAttribute(S57AttributeSet.Feature, 42, "1")]
    };
    var missing = S57FeatureAttributeInterpreter.Interpret(missingMandatory, catalogue);
    Assert(missing.Diagnostics.Any(item =>
        item.Code == 43 && item.Status == S57AttributeInterpretationStatus.MissingRequiredAttribute),
        "Missing mandatory object-class attributes should be reported explicitly.");

    var invalidDomain = feature with
    {
        Attributes = [
            new S57FeatureAttribute(S57AttributeSet.Feature, 42, "99"),
            new S57FeatureAttribute(S57AttributeSet.Feature, 43, "not-a-number")
        ]
    };
    var invalid = S57FeatureAttributeInterpreter.Interpret(invalidDomain, catalogue);
    Assert(invalid.Diagnostics.Count(item => item.Status == S57AttributeInterpretationStatus.InvalidValue) == 2,
        "Out-of-domain enumerations and malformed numeric values should be rejected.");
    var unknownObjectClass = S57FeatureAttributeInterpreter.Interpret(
        feature with { FeatureRecordIdentifier = feature.FeatureRecordIdentifier with { ObjectClassCode = 999 } },
        catalogue);
    Assert(unknownObjectClass.Diagnostics.Any(item =>
        item.Status == S57AttributeInterpretationStatus.UnknownObjectClass),
        "Unknown object-class codes must not be reported as valid merely because no catalogue attributes were supplied.");

    AssertThrows<ArgumentException>(() => new S57AttributeCatalogue(
        [new S57ObjectClassDefinition(1, "BAD", [new S57ObjectClassAttributeReference(S57AttributeSet.Feature, 9)])],
        Array.Empty<S57AttributeDefinition>()));
}

static void TestS57ExchangeSetReader()
{
    static byte[] BuildRecord(char level, char identifier, int fieldControlLength,
        params (string Tag, byte[] Data)[] fields)
    {
        const int tagWidth = 4, lengthWidth = 3, positionWidth = 4;
        var directory = new List<byte>();
        var payload = new List<byte>();
        var position = 0;
        foreach (var field in fields)
        {
            var length = field.Data.Length + 1;
            directory.AddRange(Encoding.ASCII.GetBytes(field.Tag));
            directory.AddRange(Encoding.ASCII.GetBytes(length.ToString("D3",
                System.Globalization.CultureInfo.InvariantCulture)));
            directory.AddRange(Encoding.ASCII.GetBytes(position.ToString("D4",
                System.Globalization.CultureInfo.InvariantCulture)));
            payload.AddRange(field.Data);
            payload.Add(0x1E);
            position += length;
        }
        var baseAddress = 24 + directory.Count + 1;
        var recordLength = baseAddress + payload.Count + 1;
        var leader = Enumerable.Repeat((byte)'0', 24).ToArray();
        Encoding.ASCII.GetBytes(recordLength.ToString("D5",
            System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 0);
        leader[5] = (byte)level;
        leader[6] = (byte)identifier;
        Encoding.ASCII.GetBytes(fieldControlLength.ToString("D2",
            System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 10);
        Encoding.ASCII.GetBytes(baseAddress.ToString("D5",
            System.Globalization.CultureInfo.InvariantCulture)).CopyTo(leader, 12);
        leader[20] = (byte)'3';
        leader[21] = (byte)'4';
        leader[23] = (byte)'4';
        var result = new List<byte>(recordLength);
        result.AddRange(leader);
        result.AddRange(directory);
        result.Add(0x1E);
        result.AddRange(payload);
        result.Add(0x1D);
        return result.ToArray();
    }

    static byte[] RecordNameAndId(byte name, uint id)
    {
        var bytes = new byte[5];
        bytes[0] = name;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), id);
        return bytes;
    }


    static byte[] Dsid(byte exchangePurpose, byte profile, string updateNumber)
    {
        var bytes = new List<byte> { 10, 1, 0, 0, 0, exchangePurpose, 4 };
        void Variable(string value) { bytes.AddRange(Encoding.ASCII.GetBytes(value)); bytes.Add(0x1F); }
        Variable("TEST.000"); Variable("1"); Variable(updateNumber);
        bytes.AddRange(Encoding.ASCII.GetBytes(exchangePurpose == 1 ? "        " : "20261204"));
        bytes.AddRange(Encoding.ASCII.GetBytes("20261204"));
        bytes.AddRange(Encoding.ASCII.GetBytes("03.1"));
        bytes.Add(1);
        Variable("");
        Variable("2.0");
        bytes.Add(profile);
        bytes.AddRange(UInt16(840));
        return bytes.ToArray();
    }
    static byte[] Dssi()
    {
        var bytes = new List<byte> { 2, 0, 0 };
        for (var i = 0; i < 8; i++) bytes.AddRange(UInt32(0));
        return bytes.ToArray();
    }

    static byte[] Dspm()
    {
        var bytes = new byte[24];
        bytes[0] = 20;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(1), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), 50_000);
        bytes[15] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(16), 10_000_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), 10);
        return bytes;
    }

    static byte[] Field(string controls, string name, string array, string format) =>
        Encoding.ASCII.GetBytes(controls + name + "\u001F" + array + "\u001F" + format);
    var hierarchy = "0001DSID0001DSSI0001DSPM0001FRID0001FOID0001FSPT0001VRID0001SG2D";
    var ddr = BuildRecord('3', 'L', 9,
        ("0000", Encoding.ASCII.GetBytes("0000;&   \u001F" + hierarchy)),
        ("0001", Field("0100;&   ", "Record identifier", "RCNM!RCID", "(A(2),I(10))")),
        ("DSID", Field("1600;&   ", "Dataset identification", "RCNM!RCID!EXPP!INTU!DSNM!EDTN!UPDN!UADT!ISDT!STED!PRSP!PSDN!PRED!PROF!AGEN!COMT", "(b11,b14)")),
        ("DSSI", Field("1600;&   ", "Dataset structure information", "DSTR!AALL!NALL!NOMR!NOCR!NOGR!NOLR!NOIN!NOCN!NOED!NOFA", "(b11,b11,b11,b14)")),
        ("DSPM", Field("1600;&   ", "Dataset parameters", "RCNM!RCID!HDAT!VDAT!SDAT!CSCL!DUNI!HUNI!PUNI!COUN!COMF!SOMF", "(b11,b14)")),
        ("FRID", Field("1600;&   ", "Feature record identifier", "RCNM!RCID!PRIM!GRUP!OBJL!RVER!RUIN", "(b11,b14)")),
        ("FOID", Field("1600;&   ", "Feature object identifier", "AGEN!FIDN!FIDS", "(b12,b14)")),
        ("FSPT", Field("2600;&   ", "Feature spatial pointer", "NAME!ORNT!USAG!MASK", "(b40,b11,b11,b11)")),
        ("VRID", Field("1600;&   ", "Vector record identifier", "RCNM!RCID!RVER!RUIN", "(b11,b14)")),
        ("SG2D", Field("2600;&   ", "2-D coordinate", "YCOO!XCOO", "(b24,b24)")));
    var generalRecord = BuildRecord(' ', 'D', 0,
        ("0001", RecordNameAndId(10, 1)),
        ("DSID", Dsid(1, 1, "0")),
        ("DSSI", Dssi()));
    var dspmRecord = BuildRecord(' ', 'D', 0,
        ("0001", RecordNameAndId(20, 1)),
        ("DSPM", Dspm()));

    static byte[] UInt16(params ushort[] values)
    {
        var bytes = new List<byte>();
        foreach (var value in values)
        {
            var buffer = new byte[2];
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(buffer, value);
            bytes.AddRange(buffer);
        }
        return bytes.ToArray();
    }
    static byte[] UInt32(uint value)
    {
        var bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }
    var featureFrid = new List<byte> { 100 };
    featureFrid.AddRange(UInt32(1));
    featureFrid.AddRange([1, 1]);
    featureFrid.AddRange(UInt16(42, 1));
    featureFrid.Add(1);
    var featureFoid = new List<byte>();
    featureFoid.AddRange(UInt16(840));
    featureFoid.AddRange(UInt32(987654));
    featureFoid.AddRange(UInt16(1));
    var featureRecord = BuildRecord(' ', 'D', 0,
        ("0001", RecordNameAndId(100, 1)),
        ("FRID", featureFrid.ToArray()),
        ("FOID", featureFoid.ToArray()),
        ("FSPT", new byte[] { 110, 2, 0, 0, 0, 255, 255, 255 }));
    var nodeCoordinates = new List<byte>();
    var yBytes = new byte[4];
    var xBytes = new byte[4];
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(yBytes, 251_234_567);
    System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(xBytes, 552_345_678);
    nodeCoordinates.AddRange(yBytes);
    nodeCoordinates.AddRange(xBytes);
    var nodeRecord = BuildRecord(' ', 'D', 0,
        ("0001", RecordNameAndId(110, 2)),
        ("VRID", new byte[] { 110, 2, 0, 0, 0, 1, 0, 1 }),
        ("SG2D", nodeCoordinates.ToArray()));
    var metadataRecord = BuildRecord(' ', 'D', 0,
        ("0001", RecordNameAndId(200, 3)));

    var exchangeBytes = ddr.Concat(generalRecord).Concat(dspmRecord).Concat(featureRecord)
        .Concat(nodeRecord).Concat(metadataRecord).ToArray();
    using var stream = new MemoryStream(exchangeBytes);
    var exchange = S57ExchangeSetReader.Read(stream, leaveOpen: true);
    Assert(exchange.DataRecordCount == 5 &&
        exchange.DataSetParameters.RecordId == 1 &&
        exchange.DataSetParameters.CompilationScale == 50_000 &&
        exchange.DataSetParameters.CoordinateMultiplier == 10_000_000 &&
        exchange.DataSetIdentification.UpdateNumber == 0 &&
        exchange.DataSetIdentification.EditionNumber == "1" &&
        exchange.DataSetIdentification.DataSetName == "TEST.000" &&
        exchange.DataSetStructureInformation.DataStructure == 2,
        "Binary exchange-set import should parse its DDR, DSPM and dataset parameters.");
    Assert(exchange.Features.Single().FeatureIdentifier.FeatureId == 987654 &&
        exchange.SpatialRecords.Single().Identifier.RecordName == "VI",
        "Binary base-cell import should assemble feature and spatial records.");
    var geometry = S57FeatureGeometryBuilder.Build(exchange.Features.Single(),
        new S57VectorRecordStore(exchange.SpatialRecords),
        exchange.DataSetParameters.CoordinateMultipliers);
    AssertNear(25.1234567, geometry.Coordinates.Single().LatitudeDegrees, 1e-9);
    AssertNear(55.2345678, geometry.Coordinates.Single().LongitudeDegrees, 1e-9);
    Assert(exchange.UnclassifiedRecords.Single().RecordNameCode == 200 &&
        exchange.UnclassifiedRecords.Single().RecordId == 3 && stream.CanRead,
        "Unclassified metadata records should be preserved and leaveOpen should be honored.");
    AssertThrows<Iso8211Exception>(() =>
        S57ExchangeSetReader.Read(new MemoryStream(ddr.Concat(metadataRecord).ToArray())));
    AssertThrows<Iso8211Exception>(() =>
        S57ExchangeSetReader.Read(new MemoryStream(ddr.Concat(generalRecord).ToArray())));
    var duplicateFrid = featureFrid.ToArray();
    UInt32(4).CopyTo(duplicateFrid, 1);
    var duplicateFeature = BuildRecord(' ', 'D', 0,
        ("0001", RecordNameAndId(100, 4)),
        ("FRID", duplicateFrid),
        ("FOID", featureFoid.ToArray()));
    AssertThrows<Iso8211Exception>(() =>
        S57ExchangeSetReader.Read(new MemoryStream(ddr.Concat(dspmRecord)
            .Concat(featureRecord).Concat(duplicateFeature).ToArray())));
}

static void TestS57SpatialPointers()
{
    var binary = new Iso8211Field("FSPT", new byte[]
    {
        130, 1, 0, 0, 0, 1, 1, 2
    });
    var decoded = S57FeatureSpatialPointerReader.Read(binary);
    Assert(decoded.Target == new S57SpatialRecordReference(130, 1) &&
        decoded.Target.RecordName == "VE" &&
        decoded.Orientation == S57PointerOrientation.Forward &&
        decoded.Usage == S57PointerUsage.Exterior &&
        decoded.Masking == S57PointerMasking.Show,
        "Binary FSPT should decode the target NAME and all three indicators.");

    var ascii = new Iso8211Field("FSPT", Encoding.ASCII.GetBytes("VE0000000001FES"));
    var asciiDecoded = S57FeatureSpatialPointerReader.Read(ascii, S57PointerEncoding.Ascii);
    Assert(asciiDecoded == decoded,
        "ASCII FSPT should decode to the same typed pointer as its binary representation.");

    AssertThrows<Iso8211Exception>(() => S57FeatureSpatialPointerReader.Read(
        new Iso8211Field("FSPT", new byte[] { 130, 1, 0 })));
    AssertThrows<Iso8211Exception>(() => S57FeatureSpatialPointerReader.Read(
        new Iso8211Field("FSPT", new byte[] { 130, 1, 0, 0, 0, 9, 1, 2 })));
    AssertThrows<Iso8211Exception>(() => S57FeatureSpatialPointerReader.Read(
        new Iso8211Field("FSPT", Encoding.ASCII.GetBytes("XX0000000001FES")),
        S57PointerEncoding.Ascii));
}

static void TestS57VectorRecord()
{
    static void AddInt32(List<byte> bytes, int value)
    {
        var buffer = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(buffer, value);
        bytes.AddRange(buffer);
    }

    var coordinates = new List<byte>();
    AddInt32(coordinates, 251_234_567);
    AddInt32(coordinates, 552_345_678);
    var binaryRecord = new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 7, 0, 0, 0, 2, 0, 1 }),
        new Iso8211Field("VRPT", new byte[] { 120, 2, 0, 0, 0, 1, 1, 1, 2 }),
        new Iso8211Field("SG2D", coordinates.ToArray())
    ]);
    var vector = S57VectorRecordReader.Read(binaryRecord);
    Assert(vector.Identifier.RecordName == "VE" && vector.Identifier.RecordId == 7 &&
        vector.Identifier.RecordVersion == 2 &&
        vector.Identifier.UpdateInstruction == S57RecordUpdateInstruction.Insert,
        "Binary VRID should decode vector record name, ID, version and update instruction.");
    Assert(vector.Pointers.Single().Target == new S57SpatialRecordReference(120, 2) &&
        vector.Pointers.Single().Topology == S57TopologyIndicator.BeginningNode,
        "Binary VRPT should preserve the target and topology indicator.");
    Assert(vector.Coordinates2D.Single() == new S57Coordinate2D(251_234_567, 552_345_678),
        "Binary SG2D should preserve signed integer Y/X coordinate values.");
    var geographic = vector.Coordinates2D.Single().ToGeographicPosition(
        new S57CoordinateMultipliers(10_000_000, 10, S57CoordinateUnits.Geographic));
    AssertNear(25.1234567, geographic.LatitudeDegrees, 1e-9);
    AssertNear(55.2345678, geographic.LongitudeDegrees, 1e-9);
    AssertThrows<InvalidOperationException>(() =>
        vector.Coordinates2D.Single().ToGeographicPosition(
            new S57CoordinateMultipliers(10_000_000, 10, S57CoordinateUnits.Projected)));

    var sounding = new List<byte>();
    AddInt32(sounding, 250_000_000);
    AddInt32(sounding, 550_000_000);
    AddInt32(sounding, -123);
    var soundingRecord = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 110, 8, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("SG3D", sounding.ToArray())
    ]));
    var scaled = soundingRecord.Coordinates3D.Single().Scale(
        new S57CoordinateMultipliers(10_000_000, 10, S57CoordinateUnits.Geographic));
    AssertNear(25, scaled.Y, 1e-9);
    AssertNear(55, scaled.X, 1e-9);
    Assert(scaled.ThirdCoordinate == -12.3m,
        "SG3D should retain the signed third coordinate and apply SOMF without inventing its physical unit.");

    static byte[] ArcDefinition(byte type, byte surface, byte order,
        uint resolution, uint multiplier)
    {
        var bytes = new byte[11];
        bytes[0] = type;
        bytes[1] = surface;
        bytes[2] = order;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(3), resolution);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(7), multiplier);
        return bytes;
    }
    static void AddCoordinate(List<byte> bytes, int y, int x)
    {
        AddInt32(bytes, y);
        AddInt32(bytes, x);
    }
    var arcCoordinates = new List<byte>();
    AddCoordinate(arcCoordinates, 0, 10);
    AddCoordinate(arcCoordinates, 0, 0);
    AddCoordinate(arcCoordinates, 10, 0);
    var arcVector = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 9, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", ArcDefinition(1, 2, 1, 1, 1000)),
        new Iso8211Field("AR2D", arcCoordinates.ToArray())
    ]));
    Assert(arcVector.ArcCurves.Single() is
        { Type: S57ArcCurveType.ArcThreePointCentre, Surface: S57ConstructionSurface.Planar,
          Resolution: 0.001m, Arcs.Count: 1 } arcDefinition &&
        arcDefinition.Arcs[0] == new S57Arc(
            new S57Coordinate2D(0, 10), new S57Coordinate2D(0, 0), new S57Coordinate2D(10, 0)),
        "Binary ARCC/AR2D should preserve a three-point arc and its resolution metadata.");
    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 110, 9, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", ArcDefinition(1, 2, 1, 1, 1000)),
        new Iso8211Field("AR2D", arcCoordinates.ToArray())
    ])));

    var ellipseCoordinates = new List<byte>();
    AddCoordinate(ellipseCoordinates, 0, 10);
    AddCoordinate(ellipseCoordinates, 0, 0);
    AddCoordinate(ellipseCoordinates, 10, 0);
    AddCoordinate(ellipseCoordinates, 0, 20);
    AddCoordinate(ellipseCoordinates, 0, 5);
    var ellipseVector = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 10, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", ArcDefinition(2, 1, 1, 2, 1000)),
        new Iso8211Field("EL2D", ellipseCoordinates.ToArray())
    ]));
    Assert(ellipseVector.ArcCurves.Single().EllipticalArcs.Single().MinorAxisPoint ==
        new S57Coordinate2D(0, 5),
        "Binary EL2D should preserve all five defining coordinates of an elliptical arc.");

    var controlPoints = new List<byte>();
    AddCoordinate(controlPoints, 0, 0);
    AddCoordinate(controlPoints, 1, 1);
    AddCoordinate(controlPoints, 2, 1);
    var splineVector = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 11, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", ArcDefinition(3, 1, 3, 1, 1000)),
        new Iso8211Field("CT2D", controlPoints.ToArray())
    ]));
    Assert(splineVector.ArcCurves.Single().ControlPoints.Count == 3 &&
        splineVector.ArcCurves.Single().Type == S57ArcCurveType.UniformBSpline,
        "Binary CT2D should retain polynomial curve control points without guessing a vendor interpolation.");

    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 12, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", ArcDefinition(1, 2, 1, 1, 1000)),
        new Iso8211Field("AR2D", arcCoordinates.ToArray()[..^1])
    ])));
    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 13, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", ArcDefinition(1, 2, 1, 1, 1000)),
        new Iso8211Field("SG2D", coordinates.ToArray())
    ])));

    var asciiRecord = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", Encoding.ASCII.GetBytes("VE0000000007002M")),
        new Iso8211Field("VRPT", Encoding.ASCII.GetBytes("VC0000000002FEBS"))
    ]), S57PointerEncoding.Ascii);
    Assert(asciiRecord.Identifier.RecordId == 7 &&
        asciiRecord.Identifier.UpdateInstruction == S57RecordUpdateInstruction.Modify &&
        asciiRecord.Pointers.Single().Topology == S57TopologyIndicator.BeginningNode,
        "ASCII VRID/VRPT should decode the same typed record and topology data.");

    var asciiVectorDdr = new S57DataDescriptiveRecord(
        Array.Empty<S57FieldTagPair>(),
        [
            new S57FieldDefinition("SG2D", '2', '1', "00", ";&", "   ",
                "2-D Coordinate", "*YCOO!XCOO", "(2R)"),
            new S57FieldDefinition("SG3D", '2', '1', "00", ";&", "   ",
                "3-D Coordinate", "*YCOO!XCOO!VE3D", "(3R)")
        ]);
    var asciiPointRecord = new S57DataRecord(
    [
        new Iso8211Field("VRID", Encoding.ASCII.GetBytes("VI0000000001001I")),
        new Iso8211Field("SG2D", Encoding.ASCII.GetBytes("25.123456\u001F55.654321"))
    ]);
    var asciiPointVector = S57VectorRecordReader.Read(asciiPointRecord, asciiVectorDdr);
    Assert(asciiPointVector.RealCoordinates2D.Single() ==
        new S57RealCoordinate2D(25.123456m, 55.654321m),
        "ASCII SG2D should decode variable-width decimal latitude/longitude values.");

    var asciiSoundingRecord = new S57DataRecord(
    [
        new Iso8211Field("VRID", Encoding.ASCII.GetBytes("VI0000000002001I")),
        new Iso8211Field("SG3D", Encoding.ASCII.GetBytes(
            "25.1\u001F55.2\u001F-12.3\u001F25.2\u001F55.3\u001F-15.4"))
    ]);
    var asciiSoundingVector = S57VectorRecordReader.Read(asciiSoundingRecord, asciiVectorDdr);
    Assert(asciiSoundingVector.RealCoordinates3D.Count == 2 &&
        asciiSoundingVector.RealCoordinates3D[1] == new S57RealCoordinate3D(25.2m, 55.3m, -15.4m),
        "ASCII SG3D should decode repeated Y/X/sounding triples without applying binary multipliers.");
    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(
        new S57DataRecord(
        [
            new Iso8211Field("VRID", Encoding.ASCII.GetBytes("VI0000000003001I")),
            new Iso8211Field("SG2D", Encoding.ASCII.GetBytes("25.1\u001F55.2\u001F3.4"))
        ]), asciiVectorDdr));

    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 1, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("ARCC", new byte[] { (byte)'C', (byte)'E', (byte)'1' })
    ])));
    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
        [new Iso8211Field("VRID", new byte[] { 130, 1 })])));
    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 1, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("SG2D", coordinates.ToArray()),
        new Iso8211Field("SG3D", sounding.ToArray())
    ])));
    AssertThrows<Iso8211Exception>(() => S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", new byte[] { 130, 1, 0, 0, 0, 1, 0, 1 }),
        new Iso8211Field("SG2D", new byte[] { 1, 2, 3 })
    ])));
}

static void TestS57GeometryBuilder()
{
    static S57VectorRecord Node(int name, long id, int y, int x) =>
        new(new S57VectorRecordIdentifier(name, id, 1, S57RecordUpdateInstruction.Insert),
            Array.Empty<S57VectorPointer>(), [new S57Coordinate2D(y, x)], Array.Empty<S57Coordinate3D>());
    static S57VectorPointer NodePointer(long id, S57TopologyIndicator topology) =>
        new(new S57SpatialRecordReference(120, id), S57PointerOrientation.Null,
            S57PointerUsage.Null, topology, S57PointerMasking.Null);
    static S57FeatureObject Feature(
        S57FeaturePrimitive primitive, IReadOnlyList<S57FeatureSpatialPointer> pointers) =>
        new(new S57RecordIdentity("FE", 1),
            new S57FeatureRecordIdentifier("FE", 1, primitive, 1, 42, 1, S57RecordUpdateInstruction.Insert),
            new S57FeatureObjectIdentifier("US", 1, 1),
            Array.Empty<S57FeatureAttribute>(), Array.Empty<S57FeatureAttribute>(), pointers);

    var multipliers = new S57CoordinateMultipliers(1_000_000, 10, S57CoordinateUnits.Geographic);
    var pointFeature = Feature(S57FeaturePrimitive.Point,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(110, 1),
            S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var pointStore = new S57VectorRecordStore([Node(110, 1, 25_000_000, 55_000_000)]);
    var point = S57FeatureGeometryBuilder.Build(pointFeature, pointStore, multipliers);
    Assert(point.Kind == S57FeatureGeometryKind.Point && point.Coordinates.Count == 1,
        "Point feature geometry should resolve its isolated-node coordinate.");
    AssertNear(25, point.Coordinates[0].LatitudeDegrees, 1e-9);
    AssertNear(55, point.Coordinates[0].LongitudeDegrees, 1e-9);

    var soundingFeature = Feature(S57FeaturePrimitive.Point,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(110, 4),
            S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var soundingNode = new S57VectorRecord(
        new S57VectorRecordIdentifier(110, 4, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(),
        [
            new S57Coordinate3D(25_000_000, 55_000_000, -123),
            new S57Coordinate3D(25_100_000, 55_100_000, -154)
        ]);
    var sounding = S57FeatureGeometryBuilder.Build(soundingFeature,
        new S57VectorRecordStore([soundingNode]), multipliers);
    Assert(sounding.Kind == S57FeatureGeometryKind.MultiPoint &&
        sounding.Coordinates.Count == 2 &&
        sounding.ScaledThirdCoordinates[0] == -12.3m &&
        sounding.ScaledThirdCoordinates[1] == -15.4m,
        "Grouped SG3D soundings should preserve all positions and SOMF-scaled values without assigning an unverified physical unit.");

    var asciiGeometryDdr = new S57DataDescriptiveRecord(
        Array.Empty<S57FieldTagPair>(),
        [
            new S57FieldDefinition("SG2D", '2', '1', "00", ";&", "   ",
                "2-D Coordinate", "*YCOO!XCOO", "(2R)"),
            new S57FieldDefinition("SG3D", '2', '1', "00", ";&", "   ",
                "3-D Coordinate", "*YCOO!XCOO!VE3D", "(3R)")
        ]);
    var asciiPointVector = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", Encoding.ASCII.GetBytes("VI0000000001001I")),
        new Iso8211Field("SG2D", Encoding.ASCII.GetBytes("25.123456\u001F55.654321"))
    ]), asciiGeometryDdr);
    var asciiSoundingVector = S57VectorRecordReader.Read(new S57DataRecord(
    [
        new Iso8211Field("VRID", Encoding.ASCII.GetBytes("VI0000000002001I")),
        new Iso8211Field("SG3D", Encoding.ASCII.GetBytes(
            "25.1\u001F55.2\u001F-12.3\u001F25.2\u001F55.3\u001F-15.4"))
    ]), asciiGeometryDdr);

    var asciiPointFeature = Feature(S57FeaturePrimitive.Point,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(110, 1),
            S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var asciiMultipliers = new S57CoordinateMultipliers(1, 1, S57CoordinateUnits.Geographic);
    var asciiPointGeometry = S57FeatureGeometryBuilder.Build(
        asciiPointFeature, new S57VectorRecordStore([asciiPointVector]), asciiMultipliers);
    Assert(asciiPointGeometry.Kind == S57FeatureGeometryKind.Point,
        "ASCII SG2D coordinates should participate in feature point reconstruction.");
    AssertNear(25.123456, asciiPointGeometry.Coordinates.Single().LatitudeDegrees, 1e-9);
    AssertNear(55.654321, asciiPointGeometry.Coordinates.Single().LongitudeDegrees, 1e-9);

    var asciiSoundingFeature = Feature(S57FeaturePrimitive.Point,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(110, 2),
            S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var asciiSoundingGeometry = S57FeatureGeometryBuilder.Build(
        asciiSoundingFeature, new S57VectorRecordStore([asciiSoundingVector]), asciiMultipliers);
    Assert(asciiSoundingGeometry.Kind == S57FeatureGeometryKind.MultiPoint &&
        asciiSoundingGeometry.ScaledThirdCoordinates.SequenceEqual(new[] { -12.3m, -15.4m }),
        "ASCII SG3D sounding arrays should reconstruct multipoints while retaining direct real values.");

    AssertThrows<NotSupportedException>(() => S57FeatureGeometryBuilder.Build(
        asciiPointFeature, new S57VectorRecordStore([asciiPointVector]), multipliers));

    var asciiStartNode = new S57VectorRecord(
        new S57VectorRecordIdentifier(120, 51, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>())
    { RealCoordinates2D = [new S57RealCoordinate2D(10m, 20m)] };
    var asciiEndNode = new S57VectorRecord(
        new S57VectorRecordIdentifier(120, 52, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>())
    { RealCoordinates2D = [new S57RealCoordinate2D(11m, 21m)] };
    var asciiEdge = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 50, 1, S57RecordUpdateInstruction.Insert),
        [NodePointer(51, S57TopologyIndicator.BeginningNode),
         NodePointer(52, S57TopologyIndicator.EndNode)],
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>())
    { RealCoordinates2D = [new S57RealCoordinate2D(10.5m, 20.5m)] };
    var asciiLineFeature = Feature(S57FeaturePrimitive.Line,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 50),
            S57PointerOrientation.Forward, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var asciiLine = S57FeatureGeometryBuilder.Build(asciiLineFeature,
        new S57VectorRecordStore([asciiStartNode, asciiEndNode, asciiEdge]), asciiMultipliers);
    Assert(asciiLine.Kind == S57FeatureGeometryKind.LineString &&
        asciiLine.Coordinates.Count == 3,
        "ASCII SG2D coordinates should reconstruct connected-node line geometry.");

    S57VectorRecord RealSpaghettiEdge(long id, decimal startLat, decimal startLon,
        decimal endLat, decimal endLon) => new(
        new S57VectorRecordIdentifier(130, id, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>())
    { RealCoordinates2D = [new S57RealCoordinate2D(startLat, startLon),
        new S57RealCoordinate2D(endLat, endLon)] };
    var asciiAreaEdges = new[]
    {
        RealSpaghettiEdge(60, 0, 0, 1, 0),
        RealSpaghettiEdge(61, 1, 0, 1, 1),
        RealSpaghettiEdge(62, 1, 1, 0, 1),
        RealSpaghettiEdge(63, 0, 1, 0, 0)
    };
    var asciiAreaFeature = Feature(S57FeaturePrimitive.Area, asciiAreaEdges.Select(edge =>
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, edge.Identifier.RecordId),
            S57PointerOrientation.Forward, S57PointerUsage.Exterior, S57PointerMasking.Show)).ToArray());
    var asciiArea = S57FeatureGeometryBuilder.Build(asciiAreaFeature,
        new S57VectorRecordStore(asciiAreaEdges), asciiMultipliers);
    Assert(asciiArea.Kind == S57FeatureGeometryKind.Polygon &&
        asciiArea.Rings.Count == 1 && asciiArea.Rings[0].Coordinates.Count == 5,
        "ASCII SG2D coordinates should reconstruct closed polygon boundaries.");

    var node1 = Node(120, 1, 10_000_000, 20_000_000);
    var node2 = Node(120, 2, 11_000_000, 21_000_000);
    var node3 = Node(120, 3, 12_000_000, 22_000_000);
    var edge1 = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 10, 1, S57RecordUpdateInstruction.Insert),
        [NodePointer(1, S57TopologyIndicator.BeginningNode), NodePointer(2, S57TopologyIndicator.EndNode)],
        [new S57Coordinate2D(10_500_000, 20_500_000)], Array.Empty<S57Coordinate3D>());
    var edge2 = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 11, 1, S57RecordUpdateInstruction.Insert),
        [NodePointer(2, S57TopologyIndicator.BeginningNode), NodePointer(3, S57TopologyIndicator.EndNode)],
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>());
    var lineFeature = Feature(S57FeaturePrimitive.Line,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 10),
            S57PointerOrientation.Forward, S57PointerUsage.Null, S57PointerMasking.Null),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 11),
            S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var lineStore = new S57VectorRecordStore([node1, node2, node3, edge1, edge2]);
    var line = S57FeatureGeometryBuilder.Build(lineFeature, lineStore, multipliers);
    Assert(line.Kind == S57FeatureGeometryKind.LineString && line.Coordinates.Count == 4,
        "Line geometry should stitch edge endpoints and intermediate coordinates without duplicate joins.");
    AssertNear(10, line.Coordinates[0].LatitudeDegrees, 1e-9);
    AssertNear(10.5, line.Coordinates[1].LatitudeDegrees, 1e-9);
    AssertNear(11, line.Coordinates[2].LatitudeDegrees, 1e-9);
    AssertNear(12, line.Coordinates[3].LatitudeDegrees, 1e-9);

    var areaNodes = new[]
    {
        Node(120, 10, 0, 0),
        Node(120, 11, 0, 1_000_000),
        Node(120, 12, 1_000_000, 1_000_000),
        Node(120, 13, 1_000_000, 0),
        Node(120, 14, 200_000, 200_000),
        Node(120, 15, 200_000, 800_000),
        Node(120, 16, 800_000, 800_000),
        Node(120, 17, 800_000, 200_000)
    };
    S57VectorRecord Edge(long id, long startId, long endId) => new(
        new S57VectorRecordIdentifier(130, id, 1, S57RecordUpdateInstruction.Insert),
        [NodePointer(startId, S57TopologyIndicator.BeginningNode),
         NodePointer(endId, S57TopologyIndicator.EndNode)],
        Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>());
    var areaEdges = new[]
    {
        Edge(20, 10, 13), Edge(21, 13, 12), Edge(22, 12, 11), Edge(23, 11, 10),
        Edge(24, 14, 15), Edge(25, 15, 16), Edge(26, 16, 17), Edge(27, 17, 14)
    };
    var areaFeature = Feature(S57FeaturePrimitive.Area,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 20), S57PointerOrientation.Forward, S57PointerUsage.Exterior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 21), S57PointerOrientation.Forward, S57PointerUsage.Exterior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 22), S57PointerOrientation.Forward, S57PointerUsage.Exterior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 23), S57PointerOrientation.Forward, S57PointerUsage.Exterior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 24), S57PointerOrientation.Forward, S57PointerUsage.Interior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 25), S57PointerOrientation.Forward, S57PointerUsage.Interior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 26), S57PointerOrientation.Forward, S57PointerUsage.Interior, S57PointerMasking.Show),
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 27), S57PointerOrientation.Forward, S57PointerUsage.Interior, S57PointerMasking.Show)
    ]);
    var areaStore = new S57VectorRecordStore(areaNodes.Concat(areaEdges));
    var polygon = S57FeatureGeometryBuilder.Build(areaFeature, areaStore, multipliers);
    Assert(polygon.Kind == S57FeatureGeometryKind.Polygon &&
        polygon.Rings.Count == 2 &&
        polygon.Rings[0].Usage == S57PointerUsage.Exterior &&
        polygon.Rings[1].Usage == S57PointerUsage.Interior &&
        polygon.Rings.All(ring => ring.Coordinates.Count == 5 &&
            ring.Coordinates[0] == ring.Coordinates[^1]),
        "Area geometry should reconstruct explicitly closed exterior and interior rings from ordered edge records.");

    var reversedExterior = Feature(S57FeaturePrimitive.Area,
        areaFeature.SpatialPointers.Take(4).Reverse()
            .Select(pointer => pointer with { Orientation = S57PointerOrientation.Reverse }).ToArray());
    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        reversedExterior, areaStore, multipliers));

    var facePointers = areaEdges.Select((edge, index) => new S57VectorPointer(
        new S57SpatialRecordReference(130, edge.Identifier.RecordId),
        S57PointerOrientation.Forward,
        index < 4 ? S57PointerUsage.Exterior : S57PointerUsage.Interior,
        S57TopologyIndicator.Null,
        S57PointerMasking.Show)).ToArray();
    var face = new S57VectorRecord(
        new S57VectorRecordIdentifier(140, 1, 1, S57RecordUpdateInstruction.Insert),
        facePointers, Array.Empty<S57Coordinate2D>(), Array.Empty<S57Coordinate3D>());
    var fullTopologyFeature = Feature(S57FeaturePrimitive.Area,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(140, 1),
            S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var fullTopologyStore = new S57VectorRecordStore(areaNodes.Concat(areaEdges).Append(face));
    var fullTopologyPolygon = S57FeatureGeometryBuilder.Build(
        fullTopologyFeature, fullTopologyStore, multipliers);
    Assert(fullTopologyPolygon.Rings.Count == 2 &&
        fullTopologyPolygon.Rings[0].Usage == S57PointerUsage.Exterior &&
        fullTopologyPolygon.Rings[1].Usage == S57PointerUsage.Interior,
        "Full-topology face records should resolve their ordered edge pointers into exterior and interior rings.");

    var outsideHoleNodes = new[]
    {
        Node(120, 30, 2_000_000, 2_000_000),
        Node(120, 31, 2_000_000, 3_000_000),
        Node(120, 32, 3_000_000, 3_000_000),
        Node(120, 33, 3_000_000, 2_000_000)
    };
    var outsideHoleEdges = new[]
    {
        Edge(30, 30, 31), Edge(31, 31, 32), Edge(32, 32, 33), Edge(33, 33, 30)
    };
    var outsideHoleFeature = Feature(S57FeaturePrimitive.Area,
        areaFeature.SpatialPointers.Take(4).Concat(outsideHoleEdges.Select((edge, index) =>
            new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, edge.Identifier.RecordId),
                S57PointerOrientation.Forward, S57PointerUsage.Interior, S57PointerMasking.Show))).ToArray());
    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        outsideHoleFeature,
        new S57VectorRecordStore(areaNodes.Concat(areaEdges.Take(4)).Concat(outsideHoleNodes).Concat(outsideHoleEdges)),
        multipliers));

    var crossingNodes = new[]
    {
        Node(120, 40, 0, 0),
        Node(120, 41, 3_000_000, 2_000_000),
        Node(120, 42, 0, 4_000_000),
        Node(120, 43, 2_000_000, 0),
        Node(120, 44, 2_000_000, 4_000_000)
    };
    var crossingEdges = new[]
    {
        Edge(40, 40, 41), Edge(41, 41, 42), Edge(42, 42, 43),
        Edge(43, 43, 44), Edge(44, 44, 40)
    };
    var crossingFeature = Feature(S57FeaturePrimitive.Area, crossingEdges.Select(edge =>
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, edge.Identifier.RecordId),
            S57PointerOrientation.Forward, S57PointerUsage.Exterior, S57PointerMasking.Show)).ToArray());
    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        crossingFeature,
        new S57VectorRecordStore(crossingNodes.Concat(crossingEdges)),
        multipliers));

    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        Feature(S57FeaturePrimitive.Area, areaFeature.SpatialPointers.Take(3).ToArray()),
        areaStore, multipliers));
    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        Feature(S57FeaturePrimitive.Area,
        [
            new S57FeatureSpatialPointer(new S57SpatialRecordReference(140, 1),
                S57PointerOrientation.Null, S57PointerUsage.Null, S57PointerMasking.Null)
        ]), areaStore, multipliers));

    var noGeometry = S57FeatureGeometryBuilder.Build(
        Feature(S57FeaturePrimitive.NoGeometry, Array.Empty<S57FeatureSpatialPointer>()),
        new S57VectorRecordStore(Array.Empty<S57VectorRecord>()), multipliers);
    Assert(noGeometry.Kind == S57FeatureGeometryKind.None && noGeometry.Coordinates.Count == 0,
        "PRIM=N features should produce an explicit no-geometry result.");

    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        lineFeature, new S57VectorRecordStore([node1, node2, edge1]), multipliers));
    AssertThrows<Iso8211Exception>(() => S57FeatureGeometryBuilder.Build(
        Feature(S57FeaturePrimitive.Area, Array.Empty<S57FeatureSpatialPointer>()),
        lineStore, multipliers));
    AssertThrows<NotSupportedException>(() => S57FeatureGeometryBuilder.Build(
        pointFeature, pointStore,
        new S57CoordinateMultipliers(1_000_000, 10, S57CoordinateUnits.Projected)));
    AssertThrows<Iso8211Exception>(() => _ = new S57VectorRecordStore([node1, node1]));

    var ellipsoidalCurve = new S57ArcCurveDefinition(
        S57ArcCurveType.ArcThreePointCentre, S57ConstructionSurface.Ellipsoidal,
        1, 1m, 1,
        [new S57Arc(new S57Coordinate2D(0, 100_000),
            new S57Coordinate2D(0, 0), new S57Coordinate2D(0, -100_000))],
        Array.Empty<S57EllipticalArc>(), Array.Empty<S57Coordinate2D>());
    var curvedEdge = new S57VectorRecord(
        new S57VectorRecordIdentifier(130, 99, 1, S57RecordUpdateInstruction.Insert),
        Array.Empty<S57VectorPointer>(), Array.Empty<S57Coordinate2D>(),
        Array.Empty<S57Coordinate3D>())
    {
        ArcCurves = [ellipsoidalCurve]
    };
    var curvedFeature = Feature(S57FeaturePrimitive.Line,
    [
        new S57FeatureSpatialPointer(new S57SpatialRecordReference(130, 99),
            S57PointerOrientation.Forward, S57PointerUsage.Null, S57PointerMasking.Null)
    ]);
    var curveParameters = new S57DataSetParameters(
        1, 0, 0, 0, 10_000, 0, 0, 0,
        S57CoordinateUnits.Geographic, 1_000_000, 10);
    var curvedGeometry = S57FeatureGeometryBuilder.Build(
        curvedFeature, new S57VectorRecordStore([curvedEdge]),
        curveParameters, S57ReferenceEllipsoid.Wgs84, sourceDatumIsWgs84: true);
    Assert(curvedGeometry.Kind == S57FeatureGeometryKind.LineString &&
        curvedGeometry.Coordinates.Count > 3000 &&
        curvedGeometry.Coordinates[0].LongitudeDegrees == 0.1 &&
        curvedGeometry.Coordinates[^1].LongitudeDegrees == -0.1,
        "Explicit WGS 84 DSPM parameters should integrate ellipsoidal ARCC curves into feature geometry.");
    AssertThrows<NotSupportedException>(() => S57FeatureGeometryBuilder.Build(
        curvedFeature, new S57VectorRecordStore([curvedEdge]), multipliers));
    AssertThrows<NotSupportedException>(() => S57FeatureGeometryBuilder.Build(
        curvedFeature, new S57VectorRecordStore([curvedEdge]),
        curveParameters, S57ReferenceEllipsoid.Wgs84, sourceDatumIsWgs84: false));
}

static void TestS57PlanarArcInterpolator()
{
    var definition = new S57ArcCurveDefinition(
        S57ArcCurveType.ArcThreePointCentre,
        S57ConstructionSurface.Planar,
        1,
        0.001m,
        1000,
        [
            new S57Arc(
                new S57Coordinate2D(0, 10),
                new S57Coordinate2D(0, 0),
                new S57Coordinate2D(10, 0))
        ],
        Array.Empty<S57EllipticalArc>(),
        Array.Empty<S57Coordinate2D>());
    var paths = S57PlanarArcInterpolator.Interpolate(
        definition, compilationScale: 50_000,
        coordinateMultiplier: 1, coordinateUnitsPerMeter: 1);
    var points = paths.Single();
    Assert(points.Count > 900 && points.Count < 1000 &&
        points[0] == new S57PlanarCoordinate(0, 10) &&
        points[^1] == new S57PlanarCoordinate(10, 0),
        "Planar arc interpolation should use chart-scale resolution and preserve exact endpoints.");
    Assert(points[1].Y < 0 && points[1].X < 10,
        "S-57 three-point arcs must be interpolated clockwise from start to end.");

    AssertThrows<NotSupportedException>(() =>
        S57PlanarArcInterpolator.Interpolate(
            definition with { Surface = S57ConstructionSurface.Ellipsoidal },
            50_000, 1, 1));
    var ellipseDefinition = definition with
    {
        Type = S57ArcCurveType.EllipticalArc,
        Arcs = Array.Empty<S57Arc>(),
        EllipticalArcs =
        [
            new S57EllipticalArc(
                new S57Coordinate2D(0, 20),
                new S57Coordinate2D(0, 0),
                new S57Coordinate2D(0, -20),
                new S57Coordinate2D(0, 20),
                new S57Coordinate2D(5, 0))
        ]
    };
    var ellipsePoints = S57PlanarArcInterpolator.Interpolate(
        ellipseDefinition, 50_000, 1, 1).Single();
    Assert(ellipsePoints.Count > 1200 &&
        ellipsePoints[0] == new S57PlanarCoordinate(0, 20) &&
        ellipsePoints[^1] == new S57PlanarCoordinate(0, -20) &&
        ellipsePoints[1].Y < 0,
        "Planar elliptical arc interpolation should preserve endpoints and follow the clockwise half-ellipse.");

    AssertThrows<Iso8211Exception>(() =>
        S57PlanarArcInterpolator.Interpolate(
            ellipseDefinition with
            {
                EllipticalArcs =
                [
                    ellipseDefinition.EllipticalArcs[0] with
                    {
                        MinorAxisPoint = new S57Coordinate2D(5, 1)
                    }
                ]
            },
            50_000, 1, 1));
    AssertThrows<Iso8211Exception>(() =>
        S57PlanarArcInterpolator.Interpolate(
            ellipseDefinition with
            {
                EllipticalArcs =
                [
                    ellipseDefinition.EllipticalArcs[0] with
                    {
                        End = new S57Coordinate2D(5, -20)
                    }
                ]
            },
            50_000, 1, 1));
    AssertThrows<Iso8211Exception>(() =>
        S57PlanarArcInterpolator.Interpolate(
            definition with
            {
                Arcs =
                [
                    new S57Arc(
                        new S57Coordinate2D(0, 10),
                        new S57Coordinate2D(0, 0),
                        new S57Coordinate2D(10, 1))
                ]
            },
            50_000, 1, 1));
    AssertThrows<Iso8211Exception>(() =>
        S57PlanarArcInterpolator.Interpolate(
            definition with { Resolution = 0 },
            50_000, 1, 1));
}

static void TestS57EllipsoidalArcInterpolator()
{
    var definition = new S57ArcCurveDefinition(
        S57ArcCurveType.ArcThreePointCentre,
        S57ConstructionSurface.Ellipsoidal,
        1,
        1m,
        1,
        [
            new S57Arc(
                new S57Coordinate2D(0, 100_000),
                new S57Coordinate2D(0, 0),
                new S57Coordinate2D(0, -100_000))
        ],
        Array.Empty<S57EllipticalArc>(),
        Array.Empty<S57Coordinate2D>());
    var paths = S57EllipsoidalArcInterpolator.Interpolate(
        definition, compilationScale: 10_000,
        coordinateMultiplier: 1_000_000, ellipsoid: S57ReferenceEllipsoid.Wgs84);
    var points = paths.Single();
    Assert(points.Count > 3000 && points.Count < 4000 &&
        points[0] == new S57GeographicCoordinate(0, 0.1) &&
        points[^1] == new S57GeographicCoordinate(0, -0.1),
        "Ellipsoidal arc interpolation should preserve endpoints and use chart-scale resolution.");
    Assert(points[points.Count / 2].LatitudeDegrees < 0,
        "Ellipsoidal circular arcs must progress clockwise from east through the southern hemisphere.");

    AssertThrows<Iso8211Exception>(() =>
        S57EllipsoidalArcInterpolator.Interpolate(
            definition with
            {
                Arcs =
                [
                    definition.Arcs[0] with
                    {
                        End = new S57Coordinate2D(0, -110_000)
                    }
                ]
            },
            10_000, 1_000_000, S57ReferenceEllipsoid.Wgs84));
    AssertThrows<NotSupportedException>(() =>
        S57EllipsoidalArcInterpolator.Interpolate(
            definition with { Type = S57ArcCurveType.UniformBSpline },
            10_000, 1_000_000, S57ReferenceEllipsoid.Wgs84));
}

static void TestS57UpdateControlReader()
{
    static byte[] Control(uint index, uint count, byte instruction)
    {
        var data = new byte[9];
        data[0] = instruction;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(1, 4), index);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(5, 4), count);
        return data;
    }

    var pointerControl = S57UpdateControlReader.ReadBinary(
        new Iso8211Field("FSPC", Control(2, 3, 1)));
    Assert(pointerControl == new S57IndexedUpdateControl(
        S57RecordUpdateInstruction.Insert, 2, 3),
        "Binary S-57 pointer controls should preserve insert instruction, one-based index and count.");

    var coordinateControl = S57UpdateControlReader.ReadBinary(
        new Iso8211Field("SGCC", Control(4, 1, 3)));
    Assert(coordinateControl == new S57IndexedUpdateControl(
        S57RecordUpdateInstruction.Modify, 4, 1),
        "Binary S-57 coordinate controls should decode modification ranges.");

    var controls = S57UpdateControlReader.ReadBinaryControls(new S57DataRecord(
    [
        new Iso8211Field("0001", new byte[5]),
        new Iso8211Field("VRPC", Control(1, 2, 2)),
        new Iso8211Field("SGCC", Control(4, 1, 3))
    ]));
    Assert(controls.Count == 2 &&
        controls["VRPC"].Instruction == S57RecordUpdateInstruction.Delete &&
        controls["SGCC"].Index == 4,
        "Update-control collection should decode distinct controls without losing their tags.");

    var asciiDefinition = new S57FieldDefinition(
        "SGCC", '0', '0', string.Empty, string.Empty, string.Empty,
        "Coordinate control", "CCUI!CCIX!CCNC", "(A(1),I(),I())");
    var ascii = S57UpdateControlReader.ReadAscii(
        new Iso8211Field("SGCC", Encoding.ASCII.GetBytes("M2\u001F3")),
        asciiDefinition);
    Assert(ascii == new S57IndexedUpdateControl(
        S57RecordUpdateInstruction.Modify, 2, 3),
        "ASCII S-57 update controls should use their DDR format controls.");

    AssertThrows<Iso8211Exception>(() =>
        S57UpdateControlReader.ReadBinary(new Iso8211Field("FSPC", Control(0, 1, 1))));
    AssertThrows<Iso8211Exception>(() =>
        S57UpdateControlReader.ReadBinary(new Iso8211Field("SGCC", Control(1, 0, 1))));
    AssertThrows<Iso8211Exception>(() =>
        S57UpdateControlReader.ReadBinary(new Iso8211Field("VRPC", Control(1, 1, 9))));
    AssertThrows<Iso8211Exception>(() =>
        S57UpdateControlReader.ReadBinaryControls(new S57DataRecord(
        [
            new Iso8211Field("0001", new byte[5]),
            new Iso8211Field("FSPC", Control(1, 1, 1)),
            new Iso8211Field("FSPC", Control(2, 1, 1))
        ])));
}

static void TestS57DataSetParameters()
{
    static byte[] CreateDspm(uint coordinateMultiplier = 10_000_000, uint soundingMultiplier = 10, byte units = 1)
    {
        var data = new byte[24];
        data[0] = 20;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(1, 4), 1);
        data[5] = 2;
        data[6] = 1;
        data[7] = 1;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8, 4), 25_000);
        data[12] = 1;
        data[13] = 1;
        data[14] = 1;
        data[15] = units;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(16, 4), coordinateMultiplier);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(20, 4), soundingMultiplier);
        return data;
    }

    var parameters = S57DataSetParametersReader.Read(
        new Iso8211Field("DSPM", CreateDspm()));
    Assert(parameters.RecordId == 1 && parameters.CompilationScale == 25_000 &&
        parameters.CoordinateUnits == S57CoordinateUnits.Geographic &&
        parameters.CoordinateMultiplier == 10_000_000 &&
        parameters.SoundingMultiplier == 10,
        "Binary DSPM should expose coordinate units and COMF/SOMF multipliers.");
    Assert(parameters.CoordinateMultipliers == new S57CoordinateMultipliers(
        10_000_000, 10, S57CoordinateUnits.Geographic),
        "DSPM should produce the validated coordinate multiplier object.");

    AssertThrows<Iso8211Exception>(() => S57DataSetParametersReader.Read(
        new Iso8211Field("DSPM", new byte[23])));
    AssertThrows<Iso8211Exception>(() => S57DataSetParametersReader.Read(
        new Iso8211Field("DSPM", CreateDspm(units: 9))));
    AssertThrows<Iso8211Exception>(() => S57DataSetParametersReader.Read(
        new Iso8211Field("DSPM", CreateDspm(coordinateMultiplier: 0))));

    var asciiDefinition = new S57FieldDefinition("DSPM", '1', '0', "00", ";&", "   ",
        "Data Set Parameter",
        "RCNM!RCID!HDAT!VDAT!SDAT!CSCL!DUNI!HUNI!PUNI!COUN!COMF!SOMF!COMT",
        "(A(2),I(10),I(3),I(2),I(2),I,I(2),I(2),I(2),A(2),I,I,A)");
    var asciiData = "DP" + "0000000001" + "002" + "01" + "01" +
        "25000\u001F" + "01" + "01" + "01" + "LL" +
        "100000\u001F" + "10\u001F" + "ENC test";
    var asciiParameters = S57DataSetParametersReader.ReadAscii(
        new Iso8211Field("DSPM", Encoding.ASCII.GetBytes(asciiData)), asciiDefinition);
    Assert(asciiParameters.RecordId == 1 &&
        asciiParameters.CompilationScale == 25_000 &&
        asciiParameters.CoordinateUnits == S57CoordinateUnits.Geographic &&
        asciiParameters.CoordinateMultiplier == 100_000 &&
        asciiParameters.SoundingMultiplier == 10,
        "ASCII DSPM should decode variable-width integers and geographic coordinate units.");

    var emptyCommentData = asciiData[..asciiData.LastIndexOf("ENC test", StringComparison.Ordinal)];
    var emptyComment = S57DataSetParametersReader.ReadAscii(
        new Iso8211Field("DSPM", Encoding.ASCII.GetBytes(emptyCommentData)), asciiDefinition);
    Assert(emptyComment == asciiParameters,
        "An empty optional ASCII DSPM comment should not alter decoded parameters.");

    AssertThrows<Iso8211Exception>(() => S57DataSetParametersReader.ReadAscii(
        new Iso8211Field("DSPM", Encoding.ASCII.GetBytes(asciiData.Replace("LL", "XX", StringComparison.Ordinal))),
        asciiDefinition));
}

static void TestGeographicBounds()
{
    var local = new GeographicBounds(-10, -5, 10, 5);
    Assert(local.Contains(new GeoPosition(0, 0)), "A point inside chart bounds should be covered.");
    Assert(!local.Contains(new GeoPosition(6, 0)), "A point north of chart bounds should be outside coverage.");
    Assert(local.Intersects(new GeographicBounds(9, 0, 20, 4)),
        "Overlapping geographic coverage rectangles should intersect.");
    Assert(!local.Intersects(new GeographicBounds(11, 0, 20, 4)),
        "Disjoint geographic coverage rectangles should not intersect.");

    var dateline = new GeographicBounds(170, -10, -170, 10);
    Assert(dateline.CrossesAntimeridian, "West greater than east should represent antimeridian crossing.");
    Assert(dateline.Contains(new GeoPosition(0, 179)) &&
        dateline.Contains(new GeoPosition(0, -179)),
        "Antimeridian coverage should contain points on both sides of the date line.");
    Assert(!dateline.Contains(new GeoPosition(0, 0)),
        "Antimeridian coverage should not contain points on the opposite side of the world.");
    Assert(dateline.Intersects(new GeographicBounds(175, -2, 180, 2)),
        "Antimeridian bounds should intersect eastern date-line coverage.");
    Assert(dateline.Intersects(new GeographicBounds(-180, -2, -175, 2)),
        "Antimeridian bounds should intersect western date-line coverage.");
    Assert(!dateline.Intersects(local),
        "Antimeridian bounds should not intersect unrelated central-longitude bounds.");
    Assert(dateline.IntersectsTile(new TileCoordinate(2, 3, 1)) &&
        dateline.IntersectsTile(new TileCoordinate(2, 0, 1)),
        "Antimeridian coverage should intersect tiles on both sides of the date line.");
    Assert(!dateline.IntersectsTile(new TileCoordinate(2, 1, 1)),
        "Antimeridian coverage should not intersect tiles on the opposite side of the world.");
    Assert(local.IntersectsTile(new TileCoordinate(2, 1, 1)),
        "A local coverage rectangle should intersect its containing tile.");
    Assert(!local.IntersectsTile(new TileCoordinate(2, 0, 1)),
        "A local coverage rectangle should exclude unrelated tiles.");

    AssertThrows<ArgumentOutOfRangeException>(() => _ = new GeographicBounds(0, 10, 1, -10));
    AssertThrows<ArgumentOutOfRangeException>(() => dateline.IntersectsTile(new TileCoordinate(23, 0, 0)));
}

static async Task TestNmeaDiagnosticHistoryAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateDiagnosticHistoryTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "nmea-diagnostics.jsonl");
    try
    {
        var store = new NmeaDiagnosticHistoryStore(path);
        var diagnostics = new NmeaDiagnostics();
        var now = DateTimeOffset.Parse("2026-12-04T10:00:00Z");
        const string payload = "GPRMC,123519,A,4807.038,N,01131.000,E,022.4,084.4,230394,003.1,W";
        var valid = "$" + payload + "*" + Nmea0183Parser.ComputeChecksum(payload).ToString("X2");
        diagnostics.Observe(new NmeaReceivedLine(valid, "gps-a", now, "127.0.0.1:10110"));
        diagnostics.Observe(new NmeaReceivedLine("$GPGGA,one,,three", "gps-a", now.AddSeconds(1), "127.0.0.1:10110"));
        var snapshot = diagnostics.GetSnapshot(now.AddSeconds(2), TimeSpan.FromMinutes(1));

        await store.AppendAsync(snapshot, now.AddSeconds(2));
        await store.AppendAsync(snapshot, now.AddMinutes(1));
        var history = await store.ReadAllAsync();
        Assert(history.Count == 2, "Diagnostic history should append each snapshot as a separate record.");
        Assert(history[0].RecordedAt == now.AddSeconds(2) &&
            history[1].RecordedAt == now.AddMinutes(1),
            "Diagnostic history should preserve snapshot recording timestamps.");
        Assert(history[0].Snapshot.SourceId == "gps-a" &&
            history[0].Snapshot.TotalLines == 2 &&
            history[0].Snapshot.ValidChecksums == 1 &&
            history[0].Snapshot.MissingChecksums == 1,
            "Diagnostic history should preserve per-source counters and checksum categories.");

        var missingStore = new NmeaDiagnosticHistoryStore(Path.Combine(directory, "missing.jsonl"));
        Assert((await missingStore.ReadAllAsync()).Count == 0,
            "A missing diagnostic history file should produce an empty history.");

        await File.WriteAllTextAsync(path, "{broken json");
        await AssertThrowsAsync<InvalidDataException>(() => store.ReadAllAsync());
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}

static void TestNmeaDiagnostics()
{
    var diagnostics = new NmeaDiagnostics();
    var start = DateTimeOffset.Parse("2026-12-04T00:00:00Z");
    const string payload = "GPRMC,123519,A,4807.038,N,01131.000,E,022.4,084.4,230394,003.1,W";
    var checksum = Nmea0183Parser.ComputeChecksum(payload).ToString("X2");
    var validLine = "$" + payload + "*" + checksum;
    var invalidLine = validLine[..^2] + "00";

    var valid = diagnostics.Observe(new NmeaReceivedLine(validLine, "gps-a", start, "192.168.1.10:10110"));
    Assert(valid.Parsed && valid.ChecksumStatus == NmeaChecksumStatus.Valid &&
        valid.Formatter == "RMC", "Valid NMEA lines should be classified and counted.");

    var invalid = diagnostics.Observe(new NmeaReceivedLine(invalidLine, "gps-a", start.AddSeconds(1), "192.168.1.10:10110"));
    Assert(invalid.Parsed && invalid.ChecksumStatus == NmeaChecksumStatus.Invalid,
        "Checksum failures should remain parsed but be counted separately.");

    var missing = diagnostics.Observe(new NmeaReceivedLine("$GPGGA,one,,three", "gps-a", start.AddSeconds(2), "192.168.1.10:10110"));
    Assert(missing.Parsed && missing.ChecksumStatus == NmeaChecksumStatus.NotPresent,
        "Missing checksums should be counted separately.");

    var malformed = diagnostics.Observe(new NmeaReceivedLine("not-nmea", "gps-a", start.AddSeconds(3), "192.168.1.10:10110"));
    Assert(!malformed.Parsed && malformed.Error is not null,
        "Malformed lines should return a useful diagnostic without throwing.");

    diagnostics.Observe(new NmeaReceivedLine(validLine, "ais-b", start.AddSeconds(4), "192.168.1.11:10110"));
    Assert(diagnostics.TryGetSnapshot("gps-a", start.AddSeconds(4), TimeSpan.FromSeconds(10), out var gps),
        "A source snapshot should be queryable.");
    Assert(gps!.TotalLines == 4 && gps.ParsedLines == 3 && gps.MalformedLines == 1 &&
        gps.ValidChecksums == 1 && gps.InvalidChecksums == 1 && gps.MissingChecksums == 1,
        "Per-source counters should distinguish parse and checksum outcomes.");
    Assert(gps.FormatterCounts["RMC"] == 2 && gps.FormatterCounts["GGA"] == 1,
        "Formatter totals should be tracked per source.");
    Assert(!gps.IsStale && diagnostics.GetSnapshot(start.AddMinutes(1), TimeSpan.FromSeconds(10))
        .Single(item => item.SourceId == "gps-a").IsStale,
        "Source freshness should be calculated from its last received line.");

    Parallel.For(0, 100, i =>
        diagnostics.Observe(new NmeaReceivedLine(validLine, "parallel", start.AddSeconds(5 + i), "loopback")));
    Assert(diagnostics.TryGetSnapshot("parallel", start.AddMinutes(1), TimeSpan.FromMinutes(2), out var parallel) &&
        parallel!.TotalLines == 100 && parallel.ValidChecksums == 100,
        "Concurrent observations must not lose diagnostic counts.");
}


static async Task TestNmeaRecordingAsync()
{
    var path = Path.Combine(Path.GetTempPath(), $"captmate-nmea-{Guid.NewGuid():N}.jsonl");
    var start = DateTimeOffset.Parse("2026-12-04T00:00:00Z");
    var expected = new[]
    {
        new NmeaReceivedLine("$GPRMC,one*00", "gps-a", start, "192.168.1.10:10110"),
        new NmeaReceivedLine("!AIVDM,two*00", "ais-b", start.AddSeconds(2), "192.168.1.11:10110"),
        new NmeaReceivedLine("$GPGGA,three*00", "gps-a", start.AddSeconds(5), "192.168.1.10:10110")
    };

    try
    {
        await using (var writer = new NmeaRecordingWriter(path))
        {
            foreach (var line in expected)
                await writer.WriteAsync(line);
            await writer.FlushAsync();
        }

        var read = new List<NmeaReceivedLine>();
        await foreach (var line in NmeaRecording.ReadAllAsync(path))
            read.Add(line);
        Assert(read.SequenceEqual(expected),
            "Recording round-trip must preserve raw lines, source IDs, timestamps and remote endpoints.");

        var replayed = new List<NmeaReceivedLine>();
        var delays = new List<TimeSpan>();
        var player = new NmeaReplayPlayer((delay, _) =>
        {
            delays.Add(delay);
            return Task.CompletedTask;
        });
        var count = await player.PlayAsync(path, line =>
        {
            replayed.Add(line);
            return ValueTask.CompletedTask;
        });
        Assert(count == 3 && replayed.SequenceEqual(expected),
            "Replay must deliver every original line in recorded order.");
        Assert(delays.SequenceEqual(new[] { TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(3) }),
            "Replay timing must follow receive-time gaps at 1x speed.");

        delays.Clear();
        await player.PlayAsync(path, _ => ValueTask.CompletedTask, speed: 2.0);
        Assert(delays.SequenceEqual(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromMilliseconds(1500) }),
            "A 2x replay must halve the original receive-time gaps.");

        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            var wasCancelled = false;
            try
            {
                await player.PlayAsync(path, _ => ValueTask.CompletedTask, cancellationToken: cancelled.Token);
            }
            catch (OperationCanceledException) { wasCancelled = true; }
            Assert(wasCancelled, "Replay must honor cancellation before delivering recorded data.");
        }

        await File.WriteAllTextAsync(path, "{not valid json}");
        var rejected = false;
        try
        {
            await foreach (var _ in NmeaRecording.ReadAllAsync(path)) { }
        }
        catch (InvalidDataException exception)
        {
            rejected = exception.Message.Contains("line 1", StringComparison.OrdinalIgnoreCase);
        }
        Assert(rejected, "Corrupt recording lines must fail with a useful line-numbered error.");

        await File.WriteAllTextAsync(path, string.Join(Environment.NewLine, new[]
        {
            System.Text.Json.JsonSerializer.Serialize(expected[1], new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web)),
            System.Text.Json.JsonSerializer.Serialize(expected[0], new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))
        }));
        var orderRejected = false;
        try
        {
            await player.PlayAsync(path, _ => ValueTask.CompletedTask);
        }
        catch (InvalidDataException exception)
        {
            orderRejected = exception.Message.Contains("backwards", StringComparison.OrdinalIgnoreCase);
        }
        Assert(orderRejected, "Replay must reject records whose timestamps move backwards.");
    }
    finally
    {
        if (File.Exists(path))
            File.Delete(path);
    }
}

static void TestAisPayloadDecoding()
{
    var time = DateTimeOffset.Parse("2026-12-04T00:00:00Z");
    var classA = BuildAisPayload(168,
        (0, 6, 1UL), (8, 30, 123456789UL), (38, 4, 0UL),
        (42, 8, 0UL), (50, 10, 125UL), (60, 1, 1UL),
        (61, 28, 6000000UL), (89, 27, 12000000UL),
        (116, 12, 900UL), (128, 9, 90UL));
    var messageA = new AisAssembledMessage("VDM", classA, 0, "ais-source", "A", time);
    Assert(AisPayloadDecoder.TryDecode(messageA, out var decodedA, out var errorA),
        errorA ?? "Class A position report should decode.");
    Assert(decodedA!.MessageType == 1 && decodedA.Mmsi == 123456789,
        "Class A message type and MMSI should decode.");
    AssertNear(10, decodedA.LongitudeDegrees!.Value, 1e-9);
    AssertNear(20, decodedA.LatitudeDegrees!.Value, 1e-9);
    AssertNear(12.5, decodedA.SpeedOverGroundKnots!.Value, 1e-9);
    AssertNear(90, decodedA.CourseOverGroundDegrees!.Value, 1e-9);
    AssertNear(90, decodedA.HeadingDegrees!.Value, 1e-9);
    Assert(decodedA.PositionAccuracy == true && decodedA.SourceId == "ais-source",
        "Position accuracy and source identity should be retained.");

    var classB = BuildAisPayload(168,
        (0, 6, 18UL), (8, 30, 987654321UL), (46, 10, 80UL),
        (56, 1, 0UL), (57, 28, 12000000UL), (85, 27, 6000000UL),
        (112, 12, 1800UL), (124, 9, 180UL));
    var messageB = new AisAssembledMessage("VDM", classB, 0, "ais-source-b", "B", time);
    Assert(AisPayloadDecoder.TryDecode(messageB, out var decodedB, out var errorB),
        errorB ?? "Class B position report should decode.");
    Assert(decodedB!.MessageType == 18 && decodedB.Mmsi == 987654321,
        "Class B message type and MMSI should decode.");
    AssertNear(20, decodedB.LongitudeDegrees!.Value, 1e-9);
    AssertNear(10, decodedB.LatitudeDegrees!.Value, 1e-9);
    AssertNear(8, decodedB.SpeedOverGroundKnots!.Value, 1e-9);

    var staticPayload = BuildAisPayload(426,
        (0, 6, 5UL), (8, 30, 246810121UL),
        (70, 6, (ulong)AisTextCode('C')),
        (76, 6, (ulong)AisTextCode('A')),
        (82, 6, (ulong)AisTextCode('L')),
        (88, 6, (ulong)AisTextCode('L')),
        (94, 6, (ulong)AisTextCode('1')),
        (100, 6, (ulong)AisTextCode('2')),
        (106, 6, (ulong)AisTextCode('3')),
        (112, 6, (ulong)AisTextCode('T')),
        (118, 6, (ulong)AisTextCode('E')),
        (124, 6, (ulong)AisTextCode('S')),
        (130, 6, (ulong)AisTextCode('T')),
        (136, 6, (ulong)AisTextCode(' ')),
        (142, 6, (ulong)AisTextCode('V')),
        (148, 6, (ulong)AisTextCode('E')),
        (154, 6, (ulong)AisTextCode('S')),
        (160, 6, (ulong)AisTextCode('S')),
        (166, 6, (ulong)AisTextCode('E')),
        (172, 6, (ulong)AisTextCode('L')),
        (232, 8, 70UL));
    var message5 = new AisAssembledMessage("VDM", staticPayload, 2, "ais-static", "A", time);
    Assert(AisPayloadDecoder.TryDecode(message5, out var decoded5, out var error5),
        error5 ?? "AIS static data message should decode.");
    Assert(decoded5!.CallSign == "CALL123" && decoded5.Name == "TEST VESSEL",
        "AIS six-bit vessel name and call sign should decode.");
    Assert(decoded5.ShipType == 70, "AIS ship type should decode.");

    var baseStationPayload = BuildAisPayload(168,
        (0, 6, 4UL), (8, 30, 111222333UL), (78, 1, 1UL),
        (79, 28, 6000000UL), (107, 27, 12000000UL));
    var baseStation = new AisAssembledMessage("VDM", baseStationPayload, 0, "ais-base", "A", time);
    Assert(AisPayloadDecoder.TryDecode(baseStation, out var decodedBase, out var baseError),
        baseError ?? "AIS base-station position report should decode.");
    Assert(decodedBase!.MessageType == 4 && decodedBase.PositionAccuracy == true,
        "AIS base-station report type and position accuracy should be retained.");
    AssertNear(10, decodedBase.LongitudeDegrees!.Value, 1e-9);
    AssertNear(20, decodedBase.LatitudeDegrees!.Value, 1e-9);

    var sarPayload = BuildAisPayload(168,
        (0, 6, 9UL), (8, 30, 222333444UL), (50, 10, 85UL),
        (60, 1, 1UL), (61, 28, 12000000UL), (89, 27, 6000000UL),
        (116, 12, 1800UL));
    var sar = new AisAssembledMessage("VDM", sarPayload, 0, "ais-sar", "B", time);
    Assert(AisPayloadDecoder.TryDecode(sar, out var decodedSar, out var sarError),
        sarError ?? "AIS SAR aircraft position report should decode.");
    Assert(decodedSar!.MessageType == 9 && decodedSar.SpeedOverGroundKnots == 8.5 &&
        decodedSar.PositionAccuracy == true,
        "SAR aircraft type, speed and position accuracy should decode.");
    AssertNear(20, decodedSar.LongitudeDegrees!.Value, 1e-9);
    AssertNear(10, decodedSar.LatitudeDegrees!.Value, 1e-9);
    AssertNear(180, decodedSar.CourseOverGroundDegrees!.Value, 1e-9);

    var aidPayload = BuildAisPayload(272,
        (0, 6, 21UL), (8, 30, 999888777UL), (38, 5, 5UL),
        (43, 6, (ulong)AisTextCode('L')),
        (49, 6, (ulong)AisTextCode('I')),
        (55, 6, (ulong)AisTextCode('G')),
        (61, 6, (ulong)AisTextCode('H')),
        (67, 6, (ulong)AisTextCode('T')),
        (73, 6, (ulong)AisTextCode('H')),
        (79, 6, (ulong)AisTextCode('O')),
        (85, 6, (ulong)AisTextCode('U')),
        (91, 6, (ulong)AisTextCode('S')),
        (97, 6, (ulong)AisTextCode('E')),
        (163, 1, 1UL), (164, 28, 6000000UL), (192, 27, 12000000UL));
    var aid = new AisAssembledMessage("VDM", aidPayload, 4, "ais-aton", "A", time);
    Assert(AisPayloadDecoder.TryDecode(aid, out var decodedAid, out var aidError),
        aidError ?? "AIS aid-to-navigation report should decode.");
    Assert(decodedAid!.MessageType == 21 && decodedAid.Name == "LIGHTHOUSE" &&
        decodedAid.PositionAccuracy == true,
        "Aid-to-navigation name and position accuracy should decode.");
    AssertNear(10, decodedAid.LongitudeDegrees!.Value, 1e-9);
    AssertNear(20, decodedAid.LatitudeDegrees!.Value, 1e-9);

    var extendedClassBPayload = BuildAisPayload(312,
        (0, 6, 19UL), (8, 30, 333444555UL), (46, 10, 65UL),
        (56, 1, 1UL), (57, 28, 6000000UL), (85, 27, 12000000UL),
        (112, 12, 2700UL), (124, 9, 270UL),
        (143, 6, (ulong)AisTextCode('E')),
        (149, 6, (ulong)AisTextCode('X')),
        (155, 6, (ulong)AisTextCode('T')),
        (161, 6, (ulong)AisTextCode('B')),
        (167, 6, (ulong)AisTextCode(' ')),
        (173, 6, (ulong)AisTextCode('V')),
        (179, 6, (ulong)AisTextCode('E')),
        (185, 6, (ulong)AisTextCode('S')),
        (191, 6, (ulong)AisTextCode('S')),
        (197, 6, (ulong)AisTextCode('E')),
        (203, 6, (ulong)AisTextCode('L')),
        (263, 8, 70UL));
    var extendedClassB = new AisAssembledMessage("VDM", extendedClassBPayload, 0, "ais-class-b", "A", time);
    Assert(AisPayloadDecoder.TryDecode(extendedClassB, out var decodedExtended, out var extendedError),
        extendedError ?? "AIS extended Class B position report should decode.");
    Assert(decodedExtended!.MessageType == 19 && decodedExtended.Name == "EXTB VESSEL" &&
        decodedExtended.ShipType == 70 && decodedExtended.HeadingDegrees == 270,
        "Extended Class B name, ship type and heading should decode.");
    AssertNear(10, decodedExtended.LongitudeDegrees!.Value, 1e-9);
    AssertNear(20, decodedExtended.LatitudeDegrees!.Value, 1e-9);

    var classBStaticPartA = BuildAisPayload(168,
        (0, 6, 24UL), (8, 30, 555666777UL), (38, 2, 0UL),
        (40, 6, (ulong)AisTextCode('C')),
        (46, 6, (ulong)AisTextCode('L')),
        (52, 6, (ulong)AisTextCode('A')),
        (58, 6, (ulong)AisTextCode('S')),
        (64, 6, (ulong)AisTextCode('S')),
        (70, 6, (ulong)AisTextCode(' ')),
        (76, 6, (ulong)AisTextCode('B')));
    var classBPartA = new AisAssembledMessage("VDM", classBStaticPartA, 0, "ais-class-b", "A", time);
    Assert(AisPayloadDecoder.TryDecode(classBPartA, out var decodedPartA, out var partAError),
        partAError ?? "AIS Class B static part A should decode.");
    Assert(decodedPartA!.MessageType == 24 && decodedPartA.Name == "CLASS B",
        "Class B static part A should decode the vessel name.");

    var classBStaticPartB = BuildAisPayload(168,
        (0, 6, 24UL), (8, 30, 555666777UL), (38, 2, 1UL),
        (40, 8, 70UL),
        (90, 6, (ulong)AisTextCode('C')),
        (96, 6, (ulong)AisTextCode('B')),
        (102, 6, (ulong)AisTextCode('S')),
        (108, 6, (ulong)AisTextCode('I')),
        (114, 6, (ulong)AisTextCode('G')),
        (120, 6, (ulong)AisTextCode('N')),
        (126, 6, (ulong)AisTextCode('1')));
    var classBPartB = new AisAssembledMessage("VDM", classBStaticPartB, 0, "ais-class-b", "A", time);
    Assert(AisPayloadDecoder.TryDecode(classBPartB, out var decodedPartB, out var partBError),
        partBError ?? "AIS Class B static part B should decode.");
    Assert(decodedPartB!.MessageType == 24 && decodedPartB.ShipType == 70 &&
        decodedPartB.CallSign == "CBSIGN1",
        "Class B static part B should decode ship type and call sign.");

    var invalidFill = messageA with { FillBits = 6 };
    Assert(!AisPayloadDecoder.TryDecode(invalidFill, out _, out var fillError) &&
        fillError!.Contains("fill-bit", StringComparison.OrdinalIgnoreCase),
        "Out-of-range fill bits must be rejected.");

    var unsupported = new AisAssembledMessage("VDM",
        BuildAisPayload(168, (0, 6, 25UL), (8, 30, 111111111UL)),
        0, "ais-source", "A", time);
    Assert(!AisPayloadDecoder.TryDecode(unsupported, out _, out var unsupportedError) &&
        unsupportedError!.Contains("not supported", StringComparison.OrdinalIgnoreCase),
        "Unsupported message types must be explicit.");
}


static void TestAisTargetStore()
{
    var store = new AisTargetStore();
    var t0 = DateTimeOffset.Parse("2026-12-04T00:00:00Z");
    Assert(!store.Apply(new AisDecodedMessage(1, 1_000_000_000, "VDM", "invalid", t0)),
        "Out-of-range non-nine-digit MMSIs must be rejected.");

    var staticReport = new AisDecodedMessage(
        5, 123456789, "VDM", "ais-static", t0,
        CallSign: "CALL123", Name: "TEST VESSEL", ShipType: 70);
    Assert(store.Apply(staticReport), "A valid static report should create a target.");

    var dynamicReport = new AisDecodedMessage(
        1, 123456789, "VDM", "ais-dynamic", t0.AddSeconds(10),
        NavigationStatus: 0, LatitudeDegrees: 25.1, LongitudeDegrees: 55.2,
        SpeedOverGroundKnots: 12.3, CourseOverGroundDegrees: 90, HeadingDegrees: 88);
    Assert(store.Apply(dynamicReport), "A dynamic report should update the existing target.");

    Assert(store.TryGet(123456789, out var merged), "The MMSI should be queryable.");
    Assert(merged!.Name == "TEST VESSEL" && merged.CallSign == "CALL123" &&
        merged.ShipType == 70 && merged.HasUsablePosition,
        "Dynamic data must merge without erasing static vessel particulars.");
    Assert(merged.SpeedOverGroundKnots!.Value == 12.3 &&
        merged.SpeedOverGroundKnots.SourceId == "ais-dynamic",
        "Dynamic values must retain their source identity.");

    var olderDynamic = dynamicReport with
    {
        ReceivedAt = t0.AddSeconds(5),
        SpeedOverGroundKnots = 3.0,
        LatitudeDegrees = 1.0,
        LongitudeDegrees = 2.0
    };
    Assert(!store.Apply(olderDynamic), "An older dynamic report must not overwrite newer dynamic data.");

    var unavailableDynamic = dynamicReport with
    {
        ReceivedAt = t0.AddSeconds(20),
        SpeedOverGroundKnots = null,
        LatitudeDegrees = null,
        LongitudeDegrees = null
    };
    Assert(store.Apply(unavailableDynamic), "A newer report with unavailable fields should still be accepted.");
    Assert(store.TryGet(123456789, out merged) &&
        merged!.SpeedOverGroundKnots!.Value == 12.3 && merged.HasUsablePosition,
        "Unavailable AIS fields must not erase the last known values.");

    var olderStatic = staticReport with { ReceivedAt = t0.AddSeconds(-1), Name = "OLD NAME" };
    Assert(!store.Apply(olderStatic), "Older static data must not overwrite newer static data.");
    var newerStatic = staticReport with
    {
        ReceivedAt = t0.AddSeconds(30),
        Name = "UPDATED VESSEL",
        CallSign = "NEWCALL"
    };
    Assert(store.Apply(newerStatic), "Newer static data should be accepted.");
    Assert(store.TryGet(123456789, out merged) && merged!.Name == "UPDATED VESSEL" &&
        merged.SpeedOverGroundKnots!.Value == 12.3,
        "Static updates must preserve dynamic navigation data.");

    var otherVessel = dynamicReport with { Mmsi = 987654321 };
    Assert(store.Apply(otherVessel) && store.GetSnapshot().Count == 2,
        "Different MMSIs must remain separate targets.");

    Assert(store.RemoveStale(t0.AddMinutes(2), TimeSpan.FromMinutes(1)) == 2,
        "Targets older than the configured age should be removed.");
    Assert(store.GetSnapshot().Count == 0, "Expired targets should no longer appear in snapshots.");

    var baseStation = new AisDecodedMessage(4, 234567890, "VDM", "ais-base", t0.AddMinutes(3),
        LatitudeDegrees: 25.2, LongitudeDegrees: 55.3, PositionAccuracy: true);
    Assert(store.Apply(baseStation), "AIS base-station position reports must enter the target store.");
    Assert(store.TryGet(234567890, out var baseTarget) && baseTarget!.HasUsablePosition,
        "Base-station position data must be available to chart overlays.");

    var sar = new AisDecodedMessage(9, 345678901, "VDM", "ais-sar", t0.AddMinutes(3),
        LatitudeDegrees: 25.3, LongitudeDegrees: 55.4, SpeedOverGroundKnots: 8.5,
        CourseOverGroundDegrees: 180);
    Assert(store.Apply(sar), "AIS SAR aircraft position reports must enter the target store.");
    Assert(store.TryGet(345678901, out var sarTarget) &&
        sarTarget!.SpeedOverGroundKnots!.Value == 8.5 &&
        sarTarget.CourseOverGroundDegrees!.Value == 180,
        "SAR aircraft position and motion fields must be retained.");

    var extendedClassB = new AisDecodedMessage(19, 456789012, "VDM", "ais-class-b", t0.AddMinutes(3),
        LatitudeDegrees: 25.4, LongitudeDegrees: 55.5, SpeedOverGroundKnots: 6.5,
        CourseOverGroundDegrees: 90, Name: "EXTENDED B", ShipType: 70);
    Assert(store.Apply(extendedClassB), "AIS extended Class B reports must update dynamic and static fields together.");
    Assert(store.TryGet(456789012, out var extendedTarget) &&
        extendedTarget!.Name == "EXTENDED B" && extendedTarget.ShipType == 70 &&
        extendedTarget.HasUsablePosition && extendedTarget.SpeedOverGroundKnots!.Value == 6.5,
        "Extended Class B static particulars must merge with its position and motion.");

    var aid = new AisDecodedMessage(21, 567890123, "VDM", "ais-aton", t0.AddMinutes(3),
        LatitudeDegrees: 25.5, LongitudeDegrees: 55.6, Name: "LIGHTHOUSE");
    Assert(store.Apply(aid), "AIS aid-to-navigation reports must enter the target store.");
    Assert(store.TryGet(567890123, out var aidTarget) &&
        aidTarget!.Name == "LIGHTHOUSE" && aidTarget.HasUsablePosition,
        "Aid-to-navigation name and position must be retained.");

    var partA = new AisDecodedMessage(24, 678901234, "VDM", "ais-class-b", t0.AddMinutes(3),
        Name: "CLASS B VESSEL");
    var partB = partA with { ReceivedAt = t0.AddMinutes(3).AddSeconds(1), CallSign = "CBSIGN1", ShipType = 70 };
    Assert(store.Apply(partA) && store.Apply(partB),
        "AIS Class B static data parts A and B must both update the same target.");
    Assert(store.TryGet(678901234, out var classBTarget) &&
        classBTarget!.Name == "CLASS B VESSEL" && classBTarget.CallSign == "CBSIGN1" &&
        classBTarget.ShipType == 70,
        "Class B static data parts must merge without erasing one another.");
}

static string BuildAisPayload(
    int bitLength,
    params (int Start, int Length, ulong Value)[] fields)
{
    var bits = new byte[bitLength];
    foreach (var field in fields)
    {
        for (var i = 0; i < field.Length; i++)
        {
            var shift = field.Length - i - 1;
            bits[field.Start + i] = (byte)((field.Value >> shift) & 1);
        }
    }

    var payload = new System.Text.StringBuilder();
    for (var offset = 0; offset < bits.Length; offset += 6)
    {
        var value = 0;
        for (var i = 0; i < 6; i++)
            value = (value << 1) | (offset + i < bits.Length ? bits[offset + i] : 0);
        payload.Append((char)(value < 40 ? value + 48 : value + 56));
    }

    return payload.ToString();
}

static int AisTextCode(char character)
{
    const string table = "@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_ !\"#$%&'()*+,-./0123456789:;<=>?";
    return table.IndexOf(character);
}

static void TestAisNmeaProcessing()
{
    var payload = BuildAisPayload(168,
        (0, 6, 1UL), (8, 30, 111222333UL),
        (50, 10, 45UL), (61, 28, 600000UL), (89, 27, 1200000UL),
        (116, 12, 123UL), (128, 9, 45UL));
    var body = $"AIVDM,1,1,,A,{payload},0";
    var checksum = Nmea0183Parser.ComputeChecksum(body);
    var line = "!" + body + "*" + checksum.ToString("X2");
    var processor = new AisNmeaProcessor();

    var ignored = processor.ProcessLine("$GPRMC,ordinary,nmea", "gps-source");
    Assert(!ignored.IsAisSentence && ignored.DecodedMessage is null,
        "Non-AIS NMEA sentences should be ignored by the AIS pipeline.");

    var result = processor.ProcessLine(line, "ais-source");
    Assert(result.IsAisSentence && result.IsCompleteMessage && result.Error is null,
        result.Error ?? "A valid AIS NMEA sentence should pass through the full pipeline.");
    Assert(result.DecodedMessage?.Mmsi == 111222333 &&
        result.DecodedMessage.SourceId == "ais-source",
        "The pipeline should preserve decoded identity and source metadata.");
    Assert(result.ChecksumStatus == NmeaChecksumStatus.Valid,
        "The AIS pipeline should expose checksum quality.");

    var wrongChecksum = checksum == 0 ? "01" : "00";
    var invalidLine = line[..^2] + wrongChecksum;
    var invalid = processor.ProcessLine(invalidLine, "ais-source");
    Assert(invalid.IsAisSentence && !invalid.IsCompleteMessage &&
        invalid.Error!.Contains("checksum", StringComparison.OrdinalIgnoreCase),
        "AIS with an invalid NMEA checksum must be rejected with a diagnostic.");
}


static async Task TestChartLayerSettingsAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateLayerSettings", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "chart-settings.json");
    try
    {
        var store = new ChartSettingsStore(path);
        var layers = new[]
        {
            new ChartLayer("base", "Raster base", ChartLayerKind.RasterTiles, true, 0.85, 0,
                "Base provider attribution"),
            new ChartLayer("overlay", "Traffic overlay", ChartLayerKind.Overlay, false, 0.4, 20)
        };
        var onlineSource = new TileSourceDefinition("base-online", "Base provider",
            "https://tiles.example/{z}/{x}/{y}.png", "Base attribution", 0, 18);
        var offlinePath = Path.Combine(directory, "overlay.mbtiles");
        var layerSources = new[]
        {
            new ChartLayerSourceSettings(layers[0], onlineTileSource: onlineSource),
            new ChartLayerSourceSettings(
                new ChartLayer("offline", "Offline raster", ChartLayerKind.RasterTiles),
                offlineMbTilesPath: offlinePath)
        };
        await store.SaveAsync(new ChartUserSettings { Layers = layers, LayerSources = layerSources });
        var loaded = await store.LoadAsync();
        Assert(loaded.Status == ChartSettingsLoadStatus.Loaded && loaded.Settings.Layers.Count == 2,
            "Layer definitions should persist and reload.");
        Assert(loaded.Settings.Layers[0].Id == "base" &&
            loaded.Settings.Layers[0].IsVisible && loaded.Settings.Layers[0].Opacity == 0.85 &&
            loaded.Settings.Layers[0].ZIndex == 0 &&
            loaded.Settings.Layers[0].Attribution == "Base provider attribution",
            "Layer visibility, opacity, order and attribution should round-trip.");
        Assert(loaded.Settings.Layers[1].Id == "overlay" &&
            !loaded.Settings.Layers[1].IsVisible && loaded.Settings.Layers[1].Opacity == 0.4 &&
            loaded.Settings.Layers[1].ZIndex == 20,
            "Independent layer settings should remain independent.");
        Assert(loaded.Settings.LayerSources.Count == 2 &&
            loaded.Settings.LayerSources[0].OnlineTileSource?.UrlTemplate == onlineSource.UrlTemplate &&
            loaded.Settings.LayerSources[0].OfflineMbTilesPath is null &&
            loaded.Settings.LayerSources[1].OfflineMbTilesPath == offlinePath &&
            loaded.Settings.LayerSources[1].OnlineTileSource is null,
            "Online and offline sources should persist independently per layer.");

        await AssertThrowsAsync<ArgumentException>(() => store.SaveAsync(new ChartUserSettings
        {
            LayerSources = new[]
            {
                new ChartLayerSourceSettings(layers[0], onlineTileSource: onlineSource,
                    offlineMbTilesPath: offlinePath)
            }
        }));

        await AssertThrowsAsync<ArgumentException>(() => store.SaveAsync(new ChartUserSettings
        {
            Layers = new[]
            {
                new ChartLayer("same", "Layer A", ChartLayerKind.Overlay),
                new ChartLayer("same", "Layer B", ChartLayerKind.RasterTiles)
            }
        }));
    }
    finally
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}

static async Task TestChartSettingsStoreAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateSettingsTests", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "chart-settings.json");
    try
    {
        var missingStore = new ChartSettingsStore(path);
        var missing = await missingStore.LoadAsync();
        Assert(missing.Status == ChartSettingsLoadStatus.NotFound,
            "A missing settings file should return explicit NotFound status.");

        var expectedSource = new TileSourceDefinition("test-source", "Test provider",
            "https://tiles.example/{z}/{x}/{y}.png", "Test attribution", 0, 18, 256);
        var expected = new ChartUserSettings
        {
            TileSource = expectedSource,
            Center = new GeoPosition(25.2048, 55.2708),
            Zoom = 9,
            CpaMinimumDistanceNauticalMiles = 2.5,
            CpaWarningHorizonMinutes = 45
        };
        await missingStore.SaveAsync(expected);
        var loaded = await missingStore.LoadAsync();
        Assert(loaded.Status == ChartSettingsLoadStatus.Loaded && loaded.Settings.Zoom == 9,
            "Saved chart zoom should round-trip.");
        AssertNear(expected.Center.LatitudeDegrees, loaded.Settings.Center.LatitudeDegrees, 1e-9);
        AssertNear(expected.Center.LongitudeDegrees, loaded.Settings.Center.LongitudeDegrees, 1e-9);
        Assert(loaded.Settings.TileSource?.UrlTemplate == expectedSource.UrlTemplate &&
            loaded.Settings.TileSource.Attribution == expectedSource.Attribution,
            "Tile source configuration and attribution should round-trip.");
        AssertNear(2.5, loaded.Settings.CpaMinimumDistanceNauticalMiles, 1e-9);
        Assert(loaded.Settings.CpaWarningHorizonMinutes == 45,
            "CPA advisory preferences should round-trip with chart settings.");

        var offlinePath = Path.Combine(directory, "offline-chart.mbtiles");
        await missingStore.SaveAsync(new ChartUserSettings
        {
            OfflineMbTilesPath = offlinePath,
            Center = expected.Center,
            Zoom = 7
        });
        var offlineLoaded = await missingStore.LoadAsync();
        Assert(offlineLoaded.Status == ChartSettingsLoadStatus.Loaded &&
            offlineLoaded.Settings.OfflineMbTilesPath == offlinePath &&
            offlineLoaded.Settings.TileSource is null,
            "Offline MBTiles path should round-trip without requiring the file to exist.");

        await File.WriteAllTextAsync(path, """
            {"Center":{"latitudeDegrees":12.5,"longitudeDegrees":-45.25},"Zoom":6}
            """);
        var legacy = await missingStore.LoadAsync();
        Assert(legacy.Status == ChartSettingsLoadStatus.Loaded &&
            legacy.Settings.OfflineMbTilesPath is null && legacy.Settings.TileSource is null &&
            legacy.Settings.Zoom == 6,
            "Legacy settings without the offline path property must remain compatible.");

        await File.WriteAllTextAsync(path, "{ invalid json");
        var invalid = await missingStore.LoadAsync();
        Assert(invalid.Status == ChartSettingsLoadStatus.Invalid && !string.IsNullOrWhiteSpace(invalid.Error),
            "Corrupt settings JSON should be reported as Invalid instead of silently accepted.");

        await AssertThrowsAsync<ArgumentException>(() => missingStore.SaveAsync(
            expected with { Zoom = WebMercatorProjection.MaximumTileZoom + 1 }));
        await AssertThrowsAsync<ArgumentException>(() => missingStore.SaveAsync(
            new ChartUserSettings { TileSource = expectedSource, OfflineMbTilesPath = offlinePath }));
        await AssertThrowsAsync<ArgumentException>(() => missingStore.SaveAsync(
            expected with { CpaMinimumDistanceNauticalMiles = double.NaN }));
        await AssertThrowsAsync<ArgumentException>(() => missingStore.SaveAsync(
            expected with { CpaWarningHorizonMinutes = 0 }));
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}

static async Task AssertThrowsAsync<TException>(Func<Task> action) where TException : Exception
{
    try { await action(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}

static void Assert(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void AssertNear(double expected, double actual, double tolerance)
{
    if (Math.Abs(expected - actual) > tolerance)
        throw new InvalidOperationException($"Expected {expected}, got {actual} (tolerance {tolerance}).");
}

static void AssertThrows<TException>(Action action) where TException : Exception
{
    try { action(); }
    catch (TException) { return; }
    throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
}


static async Task TestTcpReceiverAsync()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var received = new List<NmeaReceivedLine>();
    var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    var receiver = NmeaNetworkReceiver.RunTcpClientAsync(
        IPAddress.Loopback.ToString(), port,
        item =>
        {
            lock (received)
            {
                received.Add(item);
                if (received.Count == 2) completed.TrySetResult(true);
            }
            return ValueTask.CompletedTask;
        },
        "loopback-tcp", cancellation.Token);

    using var peer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
    await using var stream = peer.GetStream();
    await stream.WriteAsync(Encoding.ASCII.GetBytes("$GPRMC,loop"));
    await stream.WriteAsync(Encoding.ASCII.GetBytes(",tcp*00\r\n$GPGGA,second*00\n"));
    await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));

    lock (received)
    {
        Assert(received[0].Line == "$GPRMC,loop,tcp*00", "TCP receiver should reconstruct a split sentence.");
        Assert(received[1].Line == "$GPGGA,second*00", "TCP receiver should emit multiple sentences.");
        Assert(received.All(item => item.SourceId == "loopback-tcp"), "TCP source ID should be retained.");
        Assert(received.All(item => item.RemoteEndpoint.Contains(":", StringComparison.Ordinal)),
            "TCP remote endpoint should be recorded.");
    }

    peer.Close();
    await receiver.WaitAsync(TimeSpan.FromSeconds(5));
}

static async Task TestTcpReconnectAsync()
{
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();
    var port = ((IPEndPoint)listener.LocalEndpoint).Port;
    using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    var received = new TaskCompletionSource<NmeaReceivedLine>(TaskCreationOptions.RunContinuationsAsynchronously);
    var statuses = new List<NmeaConnectionStatus>();

    var runner = NmeaTcpReconnectClient.RunAsync(
        IPAddress.Loopback.ToString(),
        port,
        line =>
        {
            received.TrySetResult(line);
            return ValueTask.CompletedTask;
        },
        "reconnect-test",
        status =>
        {
            lock (statuses) statuses.Add(status);
            return ValueTask.CompletedTask;
        },
        cancellation.Token,
        TimeSpan.FromMilliseconds(10),
        TimeSpan.FromMilliseconds(20));

    using (var firstPeer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5)))
    {
        // Closing the first peer simulates a remote TCP server disconnect.
    }

    using var secondPeer = await listener.AcceptTcpClientAsync().WaitAsync(TimeSpan.FromSeconds(5));
    await using var stream = secondPeer.GetStream();
    await stream.WriteAsync(Encoding.ASCII.GetBytes("$GPRMC,reconnected*00\r\n"));

    var receivedLine = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Assert(receivedLine.Line == "$GPRMC,reconnected*00", "The reconnected TCP session should deliver NMEA data.");
    Assert(receivedLine.SourceId == "reconnect-test", "The source ID should survive reconnection.");

    cancellation.Cancel();
    await AssertCanceledAsync(runner);

    lock (statuses)
    {
        Assert(statuses.Count(item => item.State == NmeaConnectionState.Connected) >= 2,
            "The connection should report both initial and restored sessions.");
        Assert(statuses.Any(item => item.State == NmeaConnectionState.Reconnecting),
            "A remote disconnect should report reconnecting.");
        Assert(statuses[^1].State == NmeaConnectionState.Disconnected,
            "Cancellation should report the final disconnected state.");
    }
}

static async Task TestUdpReceiverAsync()
{
    using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    var listening = new TaskCompletionSource<IPEndPoint>(TaskCreationOptions.RunContinuationsAsynchronously);
    int port;
    using (var reservation = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        port = ((IPEndPoint)reservation.Client.LocalEndPoint!).Port;
    var received = new List<NmeaReceivedLine>();
    var completed = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    var receiver = NmeaNetworkReceiver.RunUdpListenerAsync(
        port,
        item =>
        {
            lock (received)
            {
                received.Add(item);
                if (received.Count == 2) completed.TrySetResult(true);
            }
            return ValueTask.CompletedTask;
        },
        "loopback-udp",
        cancellation.Token,
        IPAddress.Loopback,
        onListening: endpoint =>
        {
            listening.TrySetResult(endpoint);
            return ValueTask.CompletedTask;
        });

    var endpoint = await listening.Task.WaitAsync(TimeSpan.FromSeconds(5));
    using var sender = new UdpClient(AddressFamily.InterNetwork);
    var payload = Encoding.ASCII.GetBytes("$GPRMC,udp*00\r\n$GPGGA,udp2*00");
    await sender.SendAsync(payload, endpoint);

    await completed.Task.WaitAsync(TimeSpan.FromSeconds(5));
    lock (received)
    {
        Assert(received[0].Line == "$GPRMC,udp*00", "UDP receiver should emit the first sentence in a datagram.");
        Assert(received[1].Line == "$GPGGA,udp2*00", "UDP receiver should emit the final unterminated sentence.");
        Assert(received.All(item => item.SourceId == "loopback-udp"), "UDP source ID should be retained.");
        Assert(received.All(item => item.RemoteEndpoint.Contains(":", StringComparison.Ordinal)),
            "UDP sender endpoint should be recorded.");
    }

    cancellation.Cancel();
    await AssertCanceledAsync(receiver);
}


static async Task TestNmeaProfileStoreAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateNmeaProfiles", Guid.NewGuid().ToString("N"));
    var path = Path.Combine(directory, "sources.json");
    try
    {
        var store = new NmeaConnectionProfileStore(path);
        var profiles = new[]
        {
            new NmeaConnectionProfile("gps-tcp", "GPS TCP", NmeaTransportProtocol.TcpClient,
                10110, Host: "192.168.1.10"),
            new NmeaConnectionProfile("ais-udp", "AIS UDP", NmeaTransportProtocol.UdpListener,
                10111, LocalAddress: "0.0.0.0", AutoReconnect: false)
        };
        await store.SaveAsync(profiles);
        var loaded = await store.LoadAsync();
        Assert(loaded.Count == 2 && loaded[0].Id == "gps-tcp" &&
            loaded[1].Protocol == NmeaTransportProtocol.UdpListener,
            "NMEA TCP/UDP profile configuration should round-trip.");

        await AssertThrowsAsync<ArgumentException>(() => store.SaveAsync(
            [profiles[0], profiles[0] with { Name = "Duplicate ID" }]));
        await File.WriteAllTextAsync(path, "{invalid json");
        await AssertThrowsAsync<InvalidDataException>(() => store.LoadAsync());
        var missing = await new NmeaConnectionProfileStore(Path.Combine(directory, "missing.json")).LoadAsync();
        Assert(missing.Count == 0, "A missing NMEA profile file should load as an empty list.");
    }
    finally
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}

static async Task TestMultipleNmeaSourcesAsync()
{
    static int GetFreeUdpPort()
    {
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
    }

    var portA = GetFreeUdpPort();
    var portB = GetFreeUdpPort();
    while (portB == portA) portB = GetFreeUdpPort();

    await using var manager = new NmeaSourceManager();
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
    var received = new List<NmeaReceivedLine>();
    var receivedGate = new object();
    var listeningCount = 0;
    var bothListening = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var bothMessages = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
    var disconnectedCount = 0;
    var bothStopped = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

    ValueTask OnLine(NmeaReceivedLine line)
    {
        lock (receivedGate)
        {
            received.Add(line);
            if (received.Count == 2) bothMessages.TrySetResult(true);
        }
        return ValueTask.CompletedTask;
    }

    ValueTask OnStatus(NmeaConnectionStatus status)
    {
        if (status.State == NmeaConnectionState.Listening &&
            Interlocked.Increment(ref listeningCount) == 2)
            bothListening.TrySetResult(true);

        if (status.State == NmeaConnectionState.Disconnected &&
            Interlocked.Increment(ref disconnectedCount) == 2)
            bothStopped.TrySetResult(true);

        return ValueTask.CompletedTask;
    }

    var sourceA = new NmeaConnectionProfile(
        "ais-udp-a", "AIS receiver A", NmeaTransportProtocol.UdpListener,
        portA, LocalAddress: IPAddress.Loopback.ToString(), AutoReconnect: false);
    var sourceB = new NmeaConnectionProfile(
        "gps-udp-b", "GPS receiver B", NmeaTransportProtocol.UdpListener,
        portB, LocalAddress: IPAddress.Loopback.ToString(), AutoReconnect: false);

    await manager.StartAsync(sourceA, OnLine, OnStatus, timeout.Token);
    await manager.StartAsync(sourceB, OnLine, OnStatus, timeout.Token);

    var duplicateRejected = false;
    try { await manager.StartAsync(sourceA, OnLine, OnStatus, timeout.Token); }
    catch (InvalidOperationException) { duplicateRejected = true; }
    Assert(duplicateRejected, "A running source ID must not be started twice.");

    await bothListening.Task.WaitAsync(TimeSpan.FromSeconds(5));
    using var sender = new UdpClient(AddressFamily.InterNetwork);
    await sender.SendAsync(Encoding.ASCII.GetBytes("$GPRMC,source-a*00\r\n"), new IPEndPoint(IPAddress.Loopback, portA));
    await sender.SendAsync(Encoding.ASCII.GetBytes("$GPGGA,source-b*00\r\n"), new IPEndPoint(IPAddress.Loopback, portB));
    await bothMessages.Task.WaitAsync(TimeSpan.FromSeconds(5));

    lock (receivedGate)
    {
        Assert(received.Any(item => item.SourceId == "ais-udp-a" && item.Line.StartsWith("$GPRMC", StringComparison.Ordinal)),
            "Source A data must retain source A identity.");
        Assert(received.Any(item => item.SourceId == "gps-udp-b" && item.Line.StartsWith("$GPGGA", StringComparison.Ordinal)),
            "Source B data must retain source B identity.");
    }

    await manager.StopAllAsync();
    await bothStopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
}

static async Task AssertCanceledAsync(Task task)
{
    try
    {
        await task.WaitAsync(TimeSpan.FromSeconds(5));
    }
    catch (OperationCanceledException)
    {
        return;
    }

    throw new InvalidOperationException("Expected receiver task to stop after cancellation.");
}


static async Task TestMbTilesReaderAsync()
{
    var directory = Path.Combine(Path.GetTempPath(), "CaptMateMbTilesTests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(directory);
    var path = Path.Combine(directory, "test.mbtiles");
    var xyzPath = Path.Combine(directory, "xyz.mbtiles");
    var invalidPath = Path.Combine(directory, "invalid.mbtiles");
    var boundsPath = Path.Combine(directory, "bounds.mbtiles");
    var invalidBoundsPath = Path.Combine(directory, "invalid-bounds.mbtiles");
    try
    {
        await CreateMbTilesDatabaseAsync(path, "tms", 0, 1, new byte[] { 1, 2, 3 });
        using (var reader = MbTilesReader.Open(path))
        {
            Assert(reader.Metadata.Name == "Test offline chart" &&
                reader.Metadata.Attribution == "Test chart attribution",
                "MBTiles metadata name and attribution should be read.");
            Assert(reader.Metadata.Scheme == MbTilesScheme.Tms &&
                reader.Metadata.Format == "png" && reader.Metadata.MinimumZoom == 0 &&
                reader.Metadata.MaximumZoom == 1,
                "MBTiles scheme, format and zoom metadata should be retained.");
            Assert(reader.Metadata.CoverageBounds is null,
                "Missing MBTiles bounds metadata must remain unknown, not imply world coverage.");
            var tile = reader.ReadTile(new TileCoordinate(1, 0, 0));
            Assert(tile.Status == MbTilesTileStatus.Loaded && tile.Content!.SequenceEqual(new byte[] { 1, 2, 3 }),
                "Default TMS row mapping should return the expected tile.");
            Assert(reader.ReadTile(new TileCoordinate(1, 1, 1)).Status == MbTilesTileStatus.NotFound,
                "A missing tile should be explicit.");
            Assert(reader.ReadTile(new TileCoordinate(2, 0, 0)).Status == MbTilesTileStatus.InvalidCoordinate,
                "Tiles outside metadata zoom limits should be rejected.");
        }

        await CreateMbTilesDatabaseAsync(boundsPath, "tms", 0, 1,
            new byte[] { 4, 5, 6 }, "170,-20,-170,20");
        using (var boundsReader = MbTilesReader.Open(boundsPath))
        {
            Assert(boundsReader.Metadata.CoverageBounds is { CrossesAntimeridian: true } bounds &&
                bounds.Contains(new GeoPosition(0, 179)) &&
                bounds.Contains(new GeoPosition(0, -179)) &&
                !bounds.Contains(new GeoPosition(0, 0)),
                "MBTiles bounds metadata should preserve antimeridian-crossing coverage.");
        }

        await CreateMbTilesDatabaseAsync(invalidBoundsPath, "tms", 0, 1,
            new byte[] { 1, 2, 3 }, "NaN,-20,170,20");
        await AssertThrowsAsync<MbTilesException>(() => Task.Run(() => MbTilesReader.Open(invalidBoundsPath)));

        await CreateMbTilesDatabaseAsync(xyzPath, "xyz", 0, 1, new byte[] { 9, 8, 7 });
        using (var reader = MbTilesReader.Open(xyzPath))
        {
            var tile = reader.ReadTile(new TileCoordinate(1, 0, 0));
            Assert(tile.Status == MbTilesTileStatus.Loaded && tile.Content!.SequenceEqual(new byte[] { 9, 8, 7 }),
                "The explicit xyz scheme should use XYZ row coordinates without inversion.");
        }

        await File.WriteAllTextAsync(invalidPath, "not a sqlite database");
        await AssertThrowsAsync<MbTilesException>(() => Task.Run(() => MbTilesReader.Open(invalidPath)));
    }
    finally
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}

static async Task CreateMbTilesDatabaseAsync(
    string path, string scheme, int minimumZoom, int maximumZoom, byte[] tileData,
    string? bounds = null)
{
    var builder = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false };
    await using var connection = new SqliteConnection(builder.ToString());
    await connection.OpenAsync();
    await using (var command = connection.CreateCommand())
    {
        command.CommandText = """
            CREATE TABLE metadata (name TEXT, value TEXT);
            CREATE TABLE tiles (
                zoom_level INTEGER NOT NULL,
                tile_column INTEGER NOT NULL,
                tile_row INTEGER NOT NULL,
                tile_data BLOB NOT NULL
            );
            INSERT INTO metadata(name, value) VALUES
                ('name', 'Test offline chart'),
                ('format', 'png'),
                ('scheme', $scheme),
                ('minzoom', $minzoom),
                ('maxzoom', $maxzoom),
                ('attribution', 'Test chart attribution');
            """;
        command.Parameters.AddWithValue("$scheme", scheme);
        command.Parameters.AddWithValue("$minzoom", minimumZoom.ToString());
        command.Parameters.AddWithValue("$maxzoom", maximumZoom.ToString());
        await command.ExecuteNonQueryAsync();
    }

    if (bounds is not null)
    {
        await using var boundsCommand = connection.CreateCommand();
        boundsCommand.CommandText = "INSERT INTO metadata(name, value) VALUES ('bounds', $bounds);";
        boundsCommand.Parameters.AddWithValue("$bounds", bounds);
        await boundsCommand.ExecuteNonQueryAsync();
    }

    await using (var insert = connection.CreateCommand())
    {
        insert.CommandText = """
            INSERT INTO tiles(zoom_level, tile_column, tile_row, tile_data)
            VALUES (1, 0, $row, $data);
            """;
        insert.Parameters.AddWithValue("$row", scheme == "tms" ? 1 : 0);
        insert.Parameters.Add("$data", SqliteType.Blob).Value = tileData;
        await insert.ExecuteNonQueryAsync();
    }
}


sealed class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _responseFactory;
    private int _requestCount;

    public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responseFactory) =>
        _responseFactory = responseFactory;

    public int RequestCount => Volatile.Read(ref _requestCount);

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        return Task.FromResult(_responseFactory(request));
    }
}

