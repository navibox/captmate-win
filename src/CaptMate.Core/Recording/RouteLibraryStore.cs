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

    public async Task UpdateAsync(
        string existingFilePath,
        RoutePlan route,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingFilePath);
        ArgumentNullException.ThrowIfNull(route);
        var fullPath = Path.GetFullPath(existingFilePath);
        var relativePath = Path.GetRelativePath(DirectoryPath, fullPath);
        if (Path.IsPathRooted(relativePath) ||
            relativePath == ".." ||
            relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal) ||
            relativePath.Contains(Path.DirectorySeparatorChar) ||
            relativePath.Contains(Path.AltDirectorySeparatorChar) ||
            !string.Equals(Path.GetExtension(fullPath), ".gpx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A route can only be updated inside the route library directory.", nameof(existingFilePath));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The saved route file no longer exists.", fullPath);

        await GpxRouteStore.WriteRouteAsync(fullPath, route, cancellationToken).ConfigureAwait(false);
    }

    public Task DeleteAsync(string existingFilePath, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(existingFilePath);
        cancellationToken.ThrowIfCancellationRequested();
        var fullPath = Path.GetFullPath(existingFilePath);
        var relativePath = Path.GetRelativePath(DirectoryPath, fullPath);
        if (Path.IsPathRooted(relativePath) ||
            relativePath == ".." ||
            relativePath.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            relativePath.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.Ordinal) ||
            relativePath.Contains(Path.DirectorySeparatorChar) ||
            relativePath.Contains(Path.AltDirectorySeparatorChar) ||
            !string.Equals(Path.GetExtension(fullPath), ".gpx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("A route can only be deleted from inside the route library directory.", nameof(existingFilePath));

        File.Delete(fullPath);
        return Task.CompletedTask;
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
