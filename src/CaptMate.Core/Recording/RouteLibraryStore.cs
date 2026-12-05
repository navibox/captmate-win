using CaptMate.Core.Models;

namespace CaptMate.Core.Recording;

/// <summary>
/// Per-user route library backed by standard GPX files. Each route is stored
/// independently so one damaged file does not corrupt the entire catalogue.
/// </summary>
public sealed class RouteLibraryStore
{
    public RouteLibraryStore(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        DirectoryPath = Path.GetFullPath(directoryPath);
    }

    public string DirectoryPath { get; }

    public async Task<string> AddAsync(RoutePlan route, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(route);
        Directory.CreateDirectory(DirectoryPath);
        var fileName = $"route-{Guid.NewGuid():N}.gpx";
        var path = Path.Combine(DirectoryPath, fileName);
        await GpxRouteStore.WriteRouteAsync(path, route, cancellationToken).ConfigureAwait(false);
        return path;
    }

    public async Task<IReadOnlyList<RouteLibraryEntry>> LoadAllAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(DirectoryPath))
            return Array.Empty<RouteLibraryEntry>();

        var entries = new List<RouteLibraryEntry>();
        foreach (var path in Directory.EnumerateFiles(DirectoryPath, "*.gpx", SearchOption.TopDirectoryOnly)
                     .OrderBy(item => item, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var routes = await GpxRouteStore.ReadRoutesAsync(path, cancellationToken).ConfigureAwait(false);
                entries.AddRange(routes.Select(route => new RouteLibraryEntry(path, route, null)));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
            {
                entries.Add(new RouteLibraryEntry(path, null, exception.Message));
            }
        }

        return entries;
    }
}

public sealed record RouteLibraryEntry(string FilePath, RoutePlan? Route, string? Error)
{
    public bool IsValid => Route is not null && Error is null;
}
