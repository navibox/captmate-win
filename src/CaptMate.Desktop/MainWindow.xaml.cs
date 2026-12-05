using System.Globalization;
using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media;

using Microsoft.Win32;
using CaptMate.Core.Charts;
using CaptMate.Core.Geo;
using CaptMate.Core.Models;
using CaptMate.Core.Recording;
using CaptMate.Core.Networking;
using CaptMate.Core.Parsing;
using CaptMate.Core.Diagnostics;
using CaptMate.Core.S57;
using BerthDefinition = CaptMate.Core.Mooring.BerthDefinition;
using BerthDefinitionStore = CaptMate.Core.Mooring.BerthDefinitionStore;
using BerthFixture = CaptMate.Core.Mooring.BerthFixture;
using BerthFixtureType = CaptMate.Core.Mooring.BerthFixtureType;
using MooringCalculator = CaptMate.Core.Mooring.MooringCalculator;
using MooringLimits = CaptMate.Core.Mooring.MooringLimits;
using MooringObservation = CaptMate.Core.Mooring.MooringObservation;
using MooringPhase = CaptMate.Core.Mooring.MooringPhase;
using MooringStateMachine = CaptMate.Core.Mooring.MooringStateMachine;
using MooringSessionStore = CaptMate.Core.Mooring.MooringSessionStore;
using MooringSensorTraceStore = CaptMate.Core.Mooring.MooringSensorTraceStore;
using MooringSensorTraceSample = CaptMate.Core.Mooring.MooringSensorTraceSample;
using MooringSensorTraceCsv = CaptMate.Core.Mooring.MooringSensorTraceCsv;
using MooringAuditCsv = CaptMate.Core.Mooring.MooringAuditCsv;
using MooringLimitsStore = CaptMate.Core.Mooring.MooringLimitsStore;
using MooringVesselProfile = CaptMate.Core.Mooring.MooringVesselProfile;
using MooringVesselProfileStore = CaptMate.Core.Mooring.MooringVesselProfileStore;
using MooringGeoPosition = CaptMate.Core.Mooring.GeoPosition;
using VesselGeometry = CaptMate.Core.Mooring.VesselGeometry;

namespace CaptMate.Desktop;

public partial class MainWindow : Window
{
    private readonly TileLoader _tileLoader;
    private readonly ChartSettingsStore _settingsStore;
    private readonly List<ChartLayer> _layers = new();
    private readonly List<ChartLayerSourceSettings> _layerSources = new();
    private readonly Dictionary<string, ChartDataset> _encDatasets = new(StringComparer.Ordinal);
    private S52ColorScheme _encColorScheme = S52ColorScheme.Day;
    private S52DisplaySettings _s52DisplaySettings = S52DisplaySettings.Default;
    private readonly List<RoutePlan> _routes = new();
    private readonly Dictionary<string, string> _routeFilePaths = new(StringComparer.Ordinal);
    private readonly List<RouteWaypoint> _draftRouteWaypoints = new();
    private bool _routeDrawing;
    private bool _routeSaving;
    private int? _routeWaypointDragIndex;
    private RoutePlan? _routeBeforeDrag;
    private bool _routeWaypointDragMoved;
    private readonly NmeaSourceManager _nmeaSources = new();
    private readonly NmeaConnectionProfileStore _nmeaProfileStore;
    private readonly NmeaDiagnosticHistoryStore _diagnosticHistoryStore;
    private System.Windows.Threading.DispatcherTimer? _diagnosticHistoryTimer;
    private readonly RouteLibraryStore _routeLibraryStore;
    private readonly BerthDefinitionStore _berthDefinitionStore;
    private readonly MooringSessionStore _mooringSessionStore;
    private readonly MooringSensorTraceStore _mooringSensorTraceStore;
    private DateTimeOffset? _lastMooringTraceRecordedAt;
    private readonly MooringLimitsStore _mooringLimitsStore;
    private readonly MooringVesselProfileStore _mooringVesselProfileStore;
    private readonly List<MooringVesselProfile> _mooringVesselProfiles = new();
    private MooringLimits _mooringLimits = MooringLimits.Default;
    private readonly List<BerthDefinition> _berthDefinitions = new();
    private readonly List<BerthFixture> _berthFixtures = new();
    private MooringStateMachine? _mooringSession;
    private bool _loadingMooringSessions;
    private bool _mooringLiveMonitoring;
    private readonly List<NmeaConnectionProfile> _nmeaProfiles = new();
    private readonly HashSet<string> _runningNmeaSourceIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, NmeaNavigationProcessor> _navigationProcessors = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, AisNmeaProcessor> _aisProcessors = new(StringComparer.Ordinal);
    private readonly AisTargetStore _aisTargets = new();
    private CpaAlarmMonitor _cpaAlarmMonitor = new(new CpaAlarmThresholds(1.0, TimeSpan.FromMinutes(20), TimeSpan.FromMinutes(2)));
    private double _cpaThresholdNauticalMiles = 1.0;
    private int _cpaHorizonMinutes = 20;
    private readonly NmeaDiagnostics _nmeaDiagnostics = new();
    private readonly CpaAlarmHistoryStore _cpaAlarmHistoryStore;
    private readonly SemaphoreSlim _cpaAlarmHistoryGate = new(1, 1);
    private readonly Dictionary<uint, CpaAlarmSnapshot> _lastPersistedCpaAlarmSnapshots = new();
    private readonly List<CpaAlarmSnapshot> _cpaAlarmHistory = new();
    private NmeaRecordingWriter? _recordingWriter;
    private bool _replayRunning;
    private RoutePlan? _selectedRoute;
    private int _activeRouteLegIndex;
    private readonly Dictionary<string, MbTilesReader> _layerReaders = new(StringComparer.Ordinal);
    private MbTilesReader? _mbTilesReader;
    private string? _offlineMbTilesPath;
    private CancellationTokenSource? _renderCancellation;
    private TileSourceDefinition? _source;
    private GeoPosition _center = new(0, 0);
    private int _zoom = 3;
    private bool _vrmEblPlacing;
    private GeoPosition? _vrmEblOrigin;
    private GeoPosition? _vrmEblTarget;
    private Point? _dragOrigin;
    private GeoPosition _dragCenter;
    private bool _closing;
    private bool _shutdownPrepared;
    private int _renderVersion;
    private readonly string _uiThemePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CaptMate", "ui-theme.txt");
    private bool _uiThemeReady;

    public MainWindow()
    {
        InitializeComponent();
        var savedTheme = "night";
        try
        {
            if (File.Exists(_uiThemePath))
                savedTheme = File.ReadAllText(_uiThemePath).Trim().ToLowerInvariant();
        }
        catch (IOException) { }
        UiThemeBox.SelectedIndex = savedTheme switch { "day" => 1, "red" => 2, "green" => 3, _ => 0 };
        ApplyUiTheme(savedTheme);
        _uiThemeReady = true;
        var cachePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "TileCache");
        _tileLoader = new TileLoader(cachePath);
        _settingsStore = new ChartSettingsStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "chart-settings.json"));
        _nmeaProfileStore = new NmeaConnectionProfileStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "nmea-sources.json"));
        _routeLibraryStore = new RouteLibraryStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Routes"));
        _berthDefinitionStore = new BerthDefinitionStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Mooring", "berths.db"));
        var mooringDatabasePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Mooring", "sessions.db");
        _mooringSessionStore = new MooringSessionStore(mooringDatabasePath);
        _mooringSensorTraceStore = new MooringSensorTraceStore(mooringDatabasePath);
        _mooringLimitsStore = new MooringLimitsStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Mooring", "limits.json"));
        _mooringVesselProfileStore = new MooringVesselProfileStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Mooring", "vessels.json"));
        _diagnosticHistoryStore = new NmeaDiagnosticHistoryStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Diagnostics", "nmea-history.jsonl"));
        _cpaAlarmHistoryStore = new CpaAlarmHistoryStore(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Diagnostics", "cpa-alarm-history.jsonl"));
        UpdateZoomLabel();
    }

    private void UiTheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_uiThemeReady || UiThemeBox.SelectedItem is not ComboBoxItem item || item.Tag is not string theme)
            return;

        ApplyUiTheme(theme);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_uiThemePath)!);
            File.WriteAllText(_uiThemePath, theme);
        }
        catch (IOException ex)
        {
            ConnectionStatus.Text = $"Theme not saved: {ex.Message}";
        }
    }

    private static void ApplyUiTheme(string theme)
    {
        var palette = theme switch
        {
            "day" => new Dictionary<string, string>
            {
                ["AppBackground"] = "#E3E7EB", ["PanelBackground"] = "#F1F3F5",
                ["PanelBorder"] = "#C9D0D8", ["Accent"] = "#1565C0",
                ["PrimaryText"] = "#10181E", ["SecondaryText"] = "#46525C",
                ["SurfaceDeep"] = "#D5DADE", ["SurfaceToolbar"] = "#FFFFFF",
                ["SurfaceAlt"] = "#EEF1F4", ["OnAccent"] = "#FFFFFF",
                ["WarningText"] = "#8A5A00", ["StatusAmber"] = "#8A5A00",
                ["ChartBackground"] = "#DDE4E9", ["ChartBorder"] = "#C9D0D8"
            },
            "red" => new Dictionary<string, string>
            {
                ["AppBackground"] = "#000000", ["PanelBackground"] = "#140303",
                ["PanelBorder"] = "#4A1410", ["Accent"] = "#FF4A40",
                ["PrimaryText"] = "#FF6A55", ["SecondaryText"] = "#C94636",
                ["SurfaceDeep"] = "#140303", ["SurfaceToolbar"] = "#1E0504",
                ["SurfaceAlt"] = "#2C0907", ["OnAccent"] = "#1A0000",
                ["WarningText"] = "#E07A30", ["StatusAmber"] = "#D08A2A",
                ["ChartBackground"] = "#0A0101", ["ChartBorder"] = "#4A1410"
            },
            "green" => new Dictionary<string, string>
            {
                ["AppBackground"] = "#000000", ["PanelBackground"] = "#010A03",
                ["PanelBorder"] = "#0F3A1A", ["Accent"] = "#3DFF6E",
                ["PrimaryText"] = "#3DFF6E", ["SecondaryText"] = "#26B84E",
                ["SurfaceDeep"] = "#010A03", ["SurfaceToolbar"] = "#021007",
                ["SurfaceAlt"] = "#05190A", ["OnAccent"] = "#001A06",
                ["WarningText"] = "#D4FF3A", ["StatusAmber"] = "#D4FF3A",
                ["ChartBackground"] = "#000000", ["ChartBorder"] = "#0F3A1A"
            },
            _ => new Dictionary<string, string>
            {
                ["AppBackground"] = "#000000", ["PanelBackground"] = "#111111",
                ["PanelBorder"] = "#34405A", ["Accent"] = "#42A5F5",
                ["PrimaryText"] = "#FFFFFF", ["SecondaryText"] = "#B0B7BE",
                ["SurfaceDeep"] = "#101820", ["SurfaceToolbar"] = "#1B2230",
                ["SurfaceAlt"] = "#232C3B", ["OnAccent"] = "#0B2A3D",
                ["WarningText"] = "#FFB74D", ["StatusAmber"] = "#D19A45",
                ["ChartBackground"] = "#0D1921", ["ChartBorder"] = "#2B414B"
            }
        };

        foreach (var pair in palette)
        {
            var color = (Color)ColorConverter.ConvertFromString(pair.Value);
            Application.Current.Resources[pair.Key] = new SolidColorBrush(color);
        }
    }

    private void WorkspaceQuickNav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tabName)
            return;

        var target = WorkspaceTabs.Items.OfType<TabItem>()
            .FirstOrDefault(tab => string.Equals(tab.Header?.ToString(), tabName, StringComparison.OrdinalIgnoreCase));
        if (target is not null)
            WorkspaceTabs.SelectedItem = target;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        var loaded = await _settingsStore.LoadAsync();
        if (loaded.Status == ChartSettingsLoadStatus.Loaded)
        {
            _center = loaded.Settings.Center;
            _zoom = loaded.Settings.Zoom;
            _cpaThresholdNauticalMiles = loaded.Settings.CpaMinimumDistanceNauticalMiles;
            _cpaHorizonMinutes = loaded.Settings.CpaWarningHorizonMinutes;
            _s52DisplaySettings = new S52DisplaySettings(
                loaded.Settings.S52SafetyDepthMeters,
                Math.Min(2, loaded.Settings.S52SafetyDepthMeters * 0.4));
            EncSafetyDepthBox.Text = _s52DisplaySettings.SafetyDepthMeters.ToString("0.##", CultureInfo.InvariantCulture);
            CpaThresholdBox.Text = _cpaThresholdNauticalMiles.ToString("F1", CultureInfo.InvariantCulture);
            CpaHorizonBox.Text = _cpaHorizonMinutes.ToString(CultureInfo.InvariantCulture);
            _cpaAlarmMonitor = new CpaAlarmMonitor(new CpaAlarmThresholds(
                _cpaThresholdNauticalMiles, TimeSpan.FromMinutes(_cpaHorizonMinutes), TimeSpan.FromMinutes(2)));
            _source = loaded.Settings.TileSource;
            _layers.AddRange(loaded.Settings.Layers.Where(layer => layer.Kind != ChartLayerKind.Enc));
            _layerSources.AddRange(loaded.Settings.LayerSources);
            UpdateCenterFields();
            UpdateZoomLabel();
            if (!string.IsNullOrWhiteSpace(loaded.Settings.OfflineMbTilesPath))
            {
                await RestoreOfflineMbTilesAsync(loaded.Settings.OfflineMbTilesPath);
            }
            else if (_source is not null)
            {
                SourceNameBox.Text = _source.Name;
                UrlTemplateBox.Text = _source.UrlTemplate;
                AttributionBox.Text = _source.Attribution;
                YOriginBox.SelectedIndex = _source.YOrigin == TileYOrigin.BottomLeft ? 1 : 0;
                AttributionText.Text = _source.Attribution;
                SourceStatusText.Text = $"Restored: {_source.Name}";
                ConnectionStatus.Text = "CHART SOURCE RESTORED";
                ConnectionIndicator.Fill = System.Windows.Media.Brushes.SeaGreen;
                EmptyState.Visibility = Visibility.Collapsed;
            }
        }
        else if (loaded.Status is ChartSettingsLoadStatus.Invalid or ChartSettingsLoadStatus.IoError)
        {
            SourceStatusText.Text = $"Saved chart settings could not be loaded: {loaded.Error}";
        }

        try
        {
            var history = await _cpaAlarmHistoryStore.ReadAllAsync();
            _cpaAlarmHistory.AddRange(history);
            foreach (var latest in history.GroupBy(item => item.Mmsi).Select(group => group.Last()))
                _lastPersistedCpaAlarmSnapshots[latest.Mmsi] = latest;
            RefreshCpaAlarmHistoryText();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            CpaAlarmHistoryText.Text = $"CPA alarm history could not be loaded: {exception.Message}";
        }

        try
        {
            await _berthDefinitionStore.InitializeAsync();
            _berthDefinitions.AddRange(await _berthDefinitionStore.GetAllAsync());
            BerthListBox.ItemsSource = _berthDefinitions.ToArray();
            if (_berthDefinitions.Count > 0)
                BerthListBox.SelectedIndex = 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            MooringStatusText.Text = $"Berth catalogue could not be loaded: {exception.Message}";
        }

        try
        {
            await _mooringSessionStore.InitializeAsync();
            await _mooringSensorTraceStore.InitializeAsync();
            await RefreshMooringSessionsAsync();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            MooringStatusText.Text = $"Mooring session history could not be restored: {exception.Message}";
        }

        try
        {
            _mooringLimits = await _mooringLimitsStore.LoadAsync();
            ApplyMooringLimitsToFields();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            _mooringLimits = MooringLimits.Default;
            ApplyMooringLimitsToFields();
            MooringStatusText.Text = $"Saved mooring thresholds are invalid; safe defaults are active: {exception.Message}";
        }

        try
        {
            _mooringVesselProfiles.AddRange(await _mooringVesselProfileStore.LoadAllAsync());
            MooringVesselProfileBox.ItemsSource = _mooringVesselProfiles.ToArray();
            if (_mooringVesselProfiles.Count > 0)
                MooringVesselProfileBox.SelectedIndex = 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            MooringStatusText.Text = $"Saved vessel profiles could not be loaded: {exception.Message}";
        }

        try
        {
            var routeEntries = await _routeLibraryStore.LoadAllAsync();
            foreach (var entry in routeEntries.Where(item => item.IsValid))
            {
                var sourceRoute = entry.Route!;
                var route = new RoutePlan(Guid.NewGuid().ToString("N"), sourceRoute.Name, sourceRoute.Waypoints);
                _routes.Add(route);
                _routeFilePaths[route.Id] = entry.FilePath;
            }
            RouteListBox.ItemsSource = _routes.ToArray();
            var invalidRouteFiles = routeEntries.Count(item => !item.IsValid);
            if (invalidRouteFiles > 0)
                ChartMessage.Text = $"{invalidRouteFiles} saved GPX route file(s) could not be loaded.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ChartMessage.Text = $"Saved route library could not be loaded: {exception.Message}";
        }

        try
        {
            _nmeaProfiles.AddRange(await _nmeaProfileStore.LoadAsync());
            NmeaProfileListBox.ItemsSource = _nmeaProfiles.ToArray();
            MooringNmeaSourceBox.ItemsSource = _nmeaProfiles.ToArray();
            if (_nmeaProfiles.Count > 0)
            {
                NmeaProfileListBox.SelectedIndex = 0;
                MooringNmeaSourceBox.SelectedIndex = 0;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            NmeaStatusText.Text = $"Saved NMEA profiles could not be loaded: {exception.Message}";
        }

        EnsureBaseLayer();
        // Migrate pre-layer-source settings into the new per-layer source model.
        if (!_layerSources.Any(item => item.Layer.Id == "base-raster"))
        {
            if (_source is not null)
                _layerSources.Add(new ChartLayerSourceSettings(_layers.First(layer => layer.Id == "base-raster"),
                    onlineTileSource: _source));
            else if (_offlineMbTilesPath is not null)
                _layerSources.Add(new ChartLayerSourceSettings(_layers.First(layer => layer.Id == "base-raster"),
                    offlineMbTilesPath: _offlineMbTilesPath));
        }
        await RestoreConfiguredLayerReadersAsync();
        _diagnosticHistoryTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _diagnosticHistoryTimer.Tick += async (_, _) => await PersistDiagnosticSnapshotAsync();
        _diagnosticHistoryTimer.Start();
        RefreshLayerPanel();
        await RenderVisibleTilesAsync();
    }

    private async void Window_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_shutdownPrepared)
            return;

        e.Cancel = true;
        if (_closing)
            return;

        _closing = true;
        _diagnosticHistoryTimer?.Stop();
        _renderCancellation?.Cancel();
        try
        {
            try { await _nmeaSources.DisposeAsync(); }
            catch (Exception exception) { NmeaStatusText.Text = $"NMEA shutdown warning: {exception.Message}"; }

            if (_recordingWriter is not null)
            {
                try { await _recordingWriter.DisposeAsync(); }
                catch (Exception exception) { RecordingStatusText.Text = $"Recording shutdown warning: {exception.Message}"; }
                _recordingWriter = null;
            }
            await _cpaAlarmHistoryGate.WaitAsync();
            _cpaAlarmHistoryGate.Release();
        }
        finally
        {
            _tileLoader.Dispose();
            var readers = new HashSet<MbTilesReader>(_layerReaders.Values);
            if (_mbTilesReader is not null) readers.Add(_mbTilesReader);
            foreach (var reader in readers) reader.Dispose();
            _layerReaders.Clear();
            _mbTilesReader = null;
            _shutdownPrepared = true;
            Close();
        }
    }

    private void ChartCanvas_SizeChanged(object sender, SizeChangedEventArgs e) => RenderVisibleTiles();

    private async void ApplySource_Click(object sender, RoutedEventArgs e)
    {
        var urlTemplate = UrlTemplateBox.Text.Trim();
        var yOrigin = (YOriginBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "BottomLeft"
            ? TileYOrigin.BottomLeft : TileYOrigin.TopLeft;
        var sourceId = CreateTileSourceId(urlTemplate, yOrigin, 256);
        var candidate = new TileSourceDefinition(sourceId, SourceNameBox.Text.Trim(),
            urlTemplate, AttributionBox.Text.Trim(), 0, 22, 256, yOrigin);
        var errors = candidate.Validate();
        if (errors.Count > 0)
        {
            SetSourceError(string.Join(Environment.NewLine, errors));
            return;
        }

        RetireReader(_mbTilesReader);
        _mbTilesReader = null;
        _layerReaders.Remove("base-raster");
        _source = candidate;
        _offlineMbTilesPath = null;
        EnsureBaseLayer(candidate.Name, candidate.Attribution);
        _layerSources.RemoveAll(item => item.Layer.Id == "base-raster");
        _layerSources.Add(new ChartLayerSourceSettings(_layers.First(layer => layer.Id == "base-raster"),
            onlineTileSource: candidate));
        RefreshLayerPanel();
        _zoom = GetZoomRange().Clamp(_zoom);
        UpdateZoomLabel();
        ConnectionStatus.Text = "CHART SOURCE CONFIGURED";
        ConnectionIndicator.Fill = System.Windows.Media.Brushes.SeaGreen;
        SourceStatusText.Text = $"Configured: {candidate.Name}\nTiles load on demand from the supplied endpoint.";
        AttributionText.Text = candidate.Attribution;
        EmptyState.Visibility = Visibility.Collapsed;
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private void LayerSourceTarget_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (LayerSourceTargetBox.SelectedValue is not string layerId)
            return;
        var layer = _layers.FirstOrDefault(item => item.Id == layerId);
        if (layer is null) return;

        LayerNameBox.Text = layer.Name;
        var binding = _layerSources.FirstOrDefault(item => item.Layer.Id == layerId);
        if (binding?.OnlineTileSource is { } source)
        {
            SourceNameBox.Text = source.Name;
            UrlTemplateBox.Text = source.UrlTemplate;
            AttributionBox.Text = source.Attribution;
            YOriginBox.SelectedIndex = source.YOrigin == TileYOrigin.BottomLeft ? 1 : 0;
        }
        else if (binding?.OfflineMbTilesPath is { } path)
        {
            SourceNameBox.Text = layer.Name;
            UrlTemplateBox.Text = string.Empty;
            AttributionBox.Text = layer.Attribution ?? string.Empty;
            SourceStatusText.Text = $"Selected offline layer: {path}";
        }
    }

    private async void UpdateSelectedOnlineLayer_Click(object sender, RoutedEventArgs e)
    {
        if (LayerSourceTargetBox.SelectedValue is not string layerId)
        {
            ChartMessage.Text = "Select a chart layer to update first.";
            return;
        }

        var index = _layers.FindIndex(item => item.Id == layerId);
        if (index < 0 || _layers[index].Kind != ChartLayerKind.RasterTiles) return;
        var oldLayer = _layers[index];
        var urlTemplate = UrlTemplateBox.Text.Trim();
        var yOrigin = (YOriginBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "BottomLeft"
            ? TileYOrigin.BottomLeft : TileYOrigin.TopLeft;
        var name = string.IsNullOrWhiteSpace(LayerNameBox.Text) ? SourceNameBox.Text.Trim() : LayerNameBox.Text.Trim();
        var attribution = AttributionBox.Text.Trim();
        var candidate = new TileSourceDefinition(CreateTileSourceId(urlTemplate, yOrigin, 256),
            SourceNameBox.Text.Trim(), urlTemplate, attribution, 0, 22, 256, yOrigin);
        var errors = candidate.Validate();
        if (errors.Count > 0)
        {
            SetSourceError(string.Join(Environment.NewLine, errors));
            return;
        }

        if (_layerReaders.Remove(layerId, out var previousReader))
            RetireReader(previousReader);
        var updatedLayer = new ChartLayer(oldLayer.Id, name, oldLayer.Kind, oldLayer.IsVisible,
            oldLayer.Opacity, oldLayer.ZIndex, attribution);
        _layers[index] = updatedLayer;
        _layerSources.RemoveAll(item => item.Layer.Id == layerId);
        _layerSources.Add(new ChartLayerSourceSettings(updatedLayer, onlineTileSource: candidate));
        if (layerId == "base-raster")
        {
            _mbTilesReader = null;
            _offlineMbTilesPath = null;
            _source = candidate;
            SourceStatusText.Text = $"Configured: {candidate.Name}";
            AttributionText.Text = attribution;
        }
        RefreshLayerPanel();
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private async void UpdateSelectedOfflineLayer_Click(object sender, RoutedEventArgs e)
    {
        if (LayerSourceTargetBox.SelectedValue is not string layerId)
        {
            ChartMessage.Text = "Select a chart layer to update first.";
            return;
        }

        var index = _layers.FindIndex(item => item.Id == layerId);
        if (index < 0 || _layers[index].Kind != ChartLayerKind.RasterTiles) return;
        var dialog = new OpenFileDialog
        {
            Title = "Replace selected layer with offline MBTiles",
            Filter = "MBTiles databases (*.mbtiles)|*.mbtiles|SQLite databases (*.sqlite;*.db)|*.sqlite;*.db|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        MbTilesReader? candidate = null;
        try
        {
            candidate = await Task.Run(() => MbTilesReader.Open(dialog.FileName));
            var metadata = candidate.Metadata;
            if (!metadata.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new MbTilesException("Only raster MBTiles can be rendered; PBF/MVT vector rendering is not implemented.");

            var oldLayer = _layers[index];
            var name = string.IsNullOrWhiteSpace(LayerNameBox.Text) ? metadata.Name : LayerNameBox.Text.Trim();
            var updatedLayer = new ChartLayer(oldLayer.Id, name, oldLayer.Kind, oldLayer.IsVisible,
                oldLayer.Opacity, oldLayer.ZIndex, metadata.Attribution);
            _layers[index] = updatedLayer;
            _layerSources.RemoveAll(item => item.Layer.Id == layerId);
            _layerSources.Add(new ChartLayerSourceSettings(updatedLayer,
                offlineMbTilesPath: Path.GetFullPath(dialog.FileName)));
            if (_layerReaders.Remove(layerId, out var previousReader))
                RetireReader(previousReader);
            _layerReaders[layerId] = candidate;
            candidate = null;

            if (layerId == "base-raster")
            {
                _mbTilesReader = _layerReaders[layerId];
                _source = null;
                _offlineMbTilesPath = Path.GetFullPath(dialog.FileName);
                SourceStatusText.Text = $"Offline MBTiles · {metadata.Name}";
                AttributionText.Text = metadata.Attribution;
                _zoom = GetZoomRange().Clamp(_zoom);
                UpdateZoomLabel();
            }

            RefreshLayerPanel();
            await SaveSettingsAsync();
            await RenderVisibleTilesAsync();
        }
        catch (Exception exception) when (exception is MbTilesException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChartMessage.Text = $"Could not update selected layer: {exception.Message}";
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    private async void ApplyEncDepthSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(EncSafetyDepthBox.Text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var safetyDepth) ||
            !double.IsFinite(safetyDepth) || safetyDepth <= 0)
        {
            MessageBox.Show(this, "Safety depth must be a finite positive number in metres.",
                "Invalid depth setting", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var shallowDepth = Math.Min(2, safetyDepth * 0.4);
            _s52DisplaySettings = new S52DisplaySettings(safetyDepth, shallowDepth);
            await RenderVisibleTilesAsync();
            ChartMessage.Text = $"Simplified ENC depth portrayal · safety depth {safetyDepth:0.##} m";
        }
        catch (ArgumentOutOfRangeException exception)
        {
            MessageBox.Show(this, exception.Message, "Invalid depth setting",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void EncColorScheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EncColorSchemeBox.SelectedItem is not ComboBoxItem item ||
            !Enum.TryParse<S52ColorScheme>(item.Tag?.ToString(), out var scheme))
            return;
        _encColorScheme = scheme;
        if (IsLoaded) RenderVisibleTiles();
    }

    private void RegisterEncDataset(ChartDataset chart, string displayName)
    {
        ArgumentNullException.ThrowIfNull(chart);
        var identity = string.IsNullOrWhiteSpace(chart.DatasetName) ? displayName : chart.DatasetName;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var layerId = "enc-" + hash[..16].ToLowerInvariant();
        var existing = _layers.FindIndex(layer => layer.Id == layerId);
        var layer = existing >= 0
            ? new ChartLayer(layerId, displayName, ChartLayerKind.Enc, _layers[existing].IsVisible,
                _layers[existing].Opacity, _layers[existing].ZIndex, "S-57 ENC vector data")
            : new ChartLayer(layerId, displayName, ChartLayerKind.Enc, true, 1.0,
                _layers.Count == 0 ? 0 : _layers.Max(item => item.ZIndex) + 1, "S-57 ENC vector data");
        if (existing >= 0) _layers[existing] = layer;
        else _layers.Add(layer);
        _encDatasets[layerId] = chart;
        RefreshLayerPanel();
        _ = SaveSettingsAsync();
        _ = RenderVisibleTilesAsync();
        ChartMessage.Text = $"ENC layer loaded: {displayName} · {chart.Features.Count} features";
    }

    private static string BuildEncFeatureTooltip(FeatureObject feature)
    {
        var lines = new List<string>
        {
            $"S-57 object class: {feature.Frid.ObjectClass}",
            $"Record ID: {feature.Frid.RecordId}",
            $"Primitive: {feature.Frid.Primitive switch { 1 => "Point", 2 => "Line", 3 => "Area", _ => "Unknown" }}"
        };
        if (feature.Foid is { } foid)
            lines.Add($"FOID: agency {foid.Agency} · ID {foid.FeatureId} · subdivision {foid.Subdivision}");
        foreach (var attribute in feature.Attributes)
        {
            var value = string.IsNullOrWhiteSpace(attribute.Value) ? "(empty)" : attribute.Value;
            lines.Add($"Attribute {attribute.Code} [{attribute.SourceTag}]: {value}");
        }
        return string.Join(Environment.NewLine, lines);
    }

    private void RenderEncLayers()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is FrameworkElement element &&
                element.Tag is string tag && tag == "enc-vector")
                ChartCanvas.Children.RemoveAt(index);

        var visibleLayers = _layers
            .Where(layer => layer.Kind == ChartLayerKind.Enc && layer.IsVisible && layer.Opacity > 0 &&
                            _encDatasets.ContainsKey(layer.Id))
            .OrderBy(layer => layer.ZIndex)
            .ToArray();
        if (visibleLayers.Length == 0 || ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1)
            return;

        const int tileSize = 256;
        var centerPixel = WebMercatorProjection.Project(_center, _zoom, tileSize);
        var worldSize = tileSize * Math.Pow(2, _zoom);
        var originX = centerPixel.X - ChartCanvas.ActualWidth / 2;
        var originY = centerPixel.Y - ChartCanvas.ActualHeight / 2;

        Point ToCanvasPoint(GeoCoordinate coordinate)
        {
            var pixel = WebMercatorProjection.Project(
                new GeoPosition(coordinate.Latitude, coordinate.Longitude), _zoom, tileSize);
            var wrappedX = pixel.X + Math.Round((centerPixel.X - pixel.X) / worldSize) * worldSize;
            return new Point(wrappedX - originX, pixel.Y - originY);
        }

        foreach (var layer in visibleLayers)
        {
            var chart = _encDatasets[layer.Id];
            foreach (var feature in chart.Features.Values
                         .OrderBy(feature => S52Portrayal.Resolve(
                             feature, _encColorScheme, _s52DisplaySettings).DisplayPriority))
            {
                var parts = chart.BuildGeometryParts(feature)
                    .Select(part => part.Select(ToCanvasPoint).ToArray())
                    .Where(part => part.Length > 0).ToArray();
                if (parts.Length == 0) continue;

                var style = S52Portrayal.Resolve(feature, _encColorScheme, _s52DisplaySettings);
                static Color ToColor(uint argb) => Color.FromArgb(
                    (byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

                var geometry = new StreamGeometry { FillRule = FillRule.EvenOdd };
                var isArea = feature.Frid.Primitive == 3;
                using (var context = geometry.Open())
                {
                    foreach (var part in parts)
                    {
                        context.BeginFigure(part[0], isArea, isArea);
                        if (part.Length > 1)
                            context.PolyLineTo(part.Skip(1).ToArray(), true, true);
                    }
                }
                geometry.Freeze();

                var fill = style.FillArgb >> 24 == 0 ? null : new SolidColorBrush(ToColor(style.FillArgb));
                var stroke = style.LineArgb >> 24 == 0 ? null :
                    new Pen(new SolidColorBrush(ToColor(style.LineArgb)), Math.Max(.5, style.LineWidth));
                var path = new System.Windows.Shapes.Path
                {
                    Data = geometry,
                    Fill = fill,
                    Stroke = stroke?.Brush,
                    StrokeThickness = stroke?.Thickness ?? 0,
                    Opacity = layer.Opacity,
                    IsHitTestVisible = true,
                    ToolTip = BuildEncFeatureTooltip(feature),
                    Tag = "enc-vector"
                };
                ToolTipService.SetInitialShowDelay(path, 450);
                ToolTipService.SetShowDuration(path, 15000);
                Panel.SetZIndex(path, 1000 + layer.ZIndex * 2);
                ChartCanvas.Children.Add(path);

                if (style.SymbolRadius > 0 && style.SymbolShape != S52SymbolShape.None)
                {
                    var symbolBrush = new SolidColorBrush(ToColor(style.SymbolArgb));
                    foreach (var part in parts)
                    {
                        FrameworkElement marker;
                        if (style.SymbolShape == S52SymbolShape.Circle)
                        {
                            marker = new System.Windows.Shapes.Ellipse
                            {
                                Width = style.SymbolRadius * 2,
                                Height = style.SymbolRadius * 2,
                                Fill = symbolBrush
                            };
                        }
                        else
                        {
                            var radius = style.SymbolRadius;
                            var points = style.SymbolShape switch
                            {
                                S52SymbolShape.Star => Enumerable.Range(0, 10)
                                    .Select(i =>
                                    {
                                        var angle = -Math.PI / 2 + i * Math.PI / 5;
                                        var r = i % 2 == 0 ? radius : radius * .42;
                                        return new Point(radius + Math.Cos(angle) * r, radius + Math.Sin(angle) * r);
                                    }),
                                S52SymbolShape.Cross => new[]
                                {
                                    new Point(radius * .35, 0), new Point(radius * .65, 0),
                                    new Point(radius * .65, radius * .35), new Point(radius, radius * .35),
                                    new Point(radius, radius * .65), new Point(radius * .65, radius * .65),
                                    new Point(radius * .65, radius), new Point(radius * .35, radius),
                                    new Point(radius * .35, radius * .65), new Point(0, radius * .65),
                                    new Point(0, radius * .35), new Point(radius * .35, radius * .35)
                                },
                                _ => new[]
                                {
                                    new Point(radius, 0), new Point(radius * 2, radius),
                                    new Point(radius, radius * 2), new Point(0, radius)
                                }
                            };
                            marker = new System.Windows.Shapes.Polygon
                            {
                                Points = new PointCollection(points),
                                Fill = symbolBrush,
                                Width = radius * 2,
                                Height = radius * 2
                            };
                        }
                        marker.Opacity = layer.Opacity;
                        marker.IsHitTestVisible = false;
                        marker.Tag = "enc-vector";
                        Canvas.SetLeft(marker, part[0].X - style.SymbolRadius);
                        Canvas.SetTop(marker, part[0].Y - style.SymbolRadius);
                        Panel.SetZIndex(marker, 1001 + layer.ZIndex * 2);
                        ChartCanvas.Children.Add(marker);
                    }
                }
            }
        }
    }

    private void RenderOwnShipMotionOverlay()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is System.Windows.Shapes.Shape shape && Equals(shape.Tag, "motion-overlay"))
                ChartCanvas.Children.RemoveAt(index);

        var predictionNow = DateTimeOffset.UtcNow;
        var state = _navigationProcessors.Values
            .Select(item => item.Snapshot)
            .FirstOrDefault(item => item.HasUsablePosition &&
                item.LatitudeDegrees?.IsUsable == true && item.LongitudeDegrees?.IsUsable == true &&
                item.CourseOverGroundDegrees?.IsUsable == true &&
                item.SpeedOverGroundKnots?.IsUsable == true &&
                predictionNow - item.LatitudeDegrees.ReceivedAt <= TimeSpan.FromSeconds(15) &&
                predictionNow - item.LongitudeDegrees.ReceivedAt <= TimeSpan.FromSeconds(15) &&
                predictionNow - item.CourseOverGroundDegrees.ReceivedAt <= TimeSpan.FromSeconds(15) &&
                predictionNow - item.SpeedOverGroundKnots.ReceivedAt <= TimeSpan.FromSeconds(15));
        if (state is null || !state.HasUsablePosition)
        {
            MotionPredictionText.Text = "Motion prediction unavailable · waiting for valid own-ship data.";
            return;
        }

        try
        {
            var start = new GeoPosition(state.LatitudeDegrees!.Value, state.LongitudeDegrees!.Value);
            var prediction = VesselMotionPredictor.Predict(start,
                state.CourseOverGroundDegrees, state.SpeedOverGroundKnots,
                state.RateOfTurnDegreesPerMinute, DateTimeOffset.UtcNow,
                TimeSpan.FromSeconds(15), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(3));

            var centerPixel = WebMercatorProjection.Project(_center, _zoom, 256);
            var topLeftX = centerPixel.X - ChartCanvas.ActualWidth / 2;
            var topLeftY = centerPixel.Y - ChartCanvas.ActualHeight / 2;
            var points = new PointCollection();
            var ownPixel = WebMercatorProjection.Project(start, _zoom, 256);
            points.Add(new Point(ownPixel.X - topLeftX, ownPixel.Y - topLeftY));
            foreach (var point in prediction.Points)
            {
                var pixel = WebMercatorProjection.Project(point.Position, _zoom, 256);
                points.Add(new Point(pixel.X - topLeftX, pixel.Y - topLeftY));
            }

            var line = new System.Windows.Shapes.Polyline
            {
                Points = points,
                Stroke = Brushes.DeepSkyBlue,
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 3, 2 },
                IsHitTestVisible = false,
                Tag = "motion-overlay"
            };
            Panel.SetZIndex(line, int.MaxValue - 2);
            ChartCanvas.Children.Add(line);

            var marker = new System.Windows.Shapes.Ellipse
            {
                Width = 10, Height = 10, Fill = Brushes.DeepSkyBlue,
                Stroke = Brushes.White, StrokeThickness = 1,
                IsHitTestVisible = false, Tag = "motion-overlay"
            };
            Canvas.SetLeft(marker, points[0].X - 5);
            Canvas.SetTop(marker, points[0].Y - 5);
            Panel.SetZIndex(marker, int.MaxValue - 1);
            ChartCanvas.Children.Add(marker);
            MotionPredictionText.Text = prediction.QualityNote;
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentOutOfRangeException)
        {
            MotionPredictionText.Text = $"Motion prediction unavailable · {exception.Message}";
        }
    }

    private void RenderMooringOverlay()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is FrameworkElement element &&
                Equals(element.Tag, "mooring-overlay"))
                ChartCanvas.Children.RemoveAt(index);

        if (ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1 ||
            BerthListBox.SelectedItem is not BerthDefinition berth)
            return;

        var berthVertices = (berth.Points?.Count >= 2
            ? berth.Points
            : new[] { berth.Start, berth.End })
            .Select(position => GeoToCanvasPoint(new CaptMate.Core.Geo.GeoPosition(position.Latitude, position.Longitude))).ToArray();
        for (var i = 0; i < berthVertices.Length - 1; i++)
        {
            var segment = new System.Windows.Shapes.Line
            {
                X1 = berthVertices[i].X,
                Y1 = berthVertices[i].Y,
                X2 = berthVertices[i + 1].X,
                Y2 = berthVertices[i + 1].Y,
                Stroke = Brushes.Orange,
                StrokeThickness = 3,
                StrokeDashArray = new DoubleCollection { 8, 3 },
                Tag = "mooring-overlay",
                IsHitTestVisible = false
            };
            Panel.SetZIndex(segment, 5000);
            ChartCanvas.Children.Add(segment);
        }

        for (var i = 0; i < berthVertices.Length; i++)
        {
            var vertex = new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = Brushes.Orange,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                Tag = "mooring-overlay",
                IsHitTestVisible = false
            };
            Canvas.SetLeft(vertex, berthVertices[i].X - 3.5);
            Canvas.SetTop(vertex, berthVertices[i].Y - 3.5);
            Panel.SetZIndex(vertex, 5001);
            ChartCanvas.Children.Add(vertex);
        }

        var labelAnchor = berthVertices[berthVertices.Length / 2];
        var label = new TextBlock
        {
            Text = $"BERTH · {berth.Name} · {berthVertices.Length} PTS",
            Foreground = Brushes.Orange,
            Background = new SolidColorBrush(Color.FromArgb(190, 12, 24, 32)),
            FontSize = 10,
            FontWeight = FontWeights.Bold,
            Padding = new Thickness(4, 2, 4, 2),
            Tag = "mooring-overlay",
            IsHitTestVisible = false
        };
        Canvas.SetLeft(label, labelAnchor.X + 5);
        Canvas.SetTop(label, labelAnchor.Y + 5);
        Panel.SetZIndex(label, 5002);
        ChartCanvas.Children.Add(label);

        foreach (var fixture in berth.Fixtures)
        {
            var position = GeoToCanvasPoint(new GeoPosition(
                fixture.Position.Latitude, fixture.Position.Longitude));
            System.Windows.Shapes.Shape marker = fixture.Type switch
            {
                BerthFixtureType.Fender => new System.Windows.Shapes.Ellipse
                {
                    Width = 10, Height = 10, Fill = Brushes.DeepSkyBlue,
                    Stroke = Brushes.White, StrokeThickness = 1
                },
                BerthFixtureType.Bollard => new System.Windows.Shapes.Rectangle
                {
                    Width = 10, Height = 10, Fill = Brushes.Gold,
                    Stroke = Brushes.Black, StrokeThickness = 1
                },
                _ => new System.Windows.Shapes.Ellipse
                {
                    Width = 8, Height = 8, Fill = Brushes.Gray
                }
            };
            marker.ToolTip = fixture.DisplayLabel;
            marker.Tag = "mooring-overlay";
            marker.IsHitTestVisible = true;
            Canvas.SetLeft(marker, position.X - marker.Width / 2);
            Canvas.SetTop(marker, position.Y - marker.Height / 2);
            Panel.SetZIndex(marker, 5003);
            ChartCanvas.Children.Add(marker);
        }

        if (!_mooringLiveMonitoring ||
            MooringVesselProfileBox.SelectedItem is not MooringVesselProfile vesselProfile)
            return;

        var vesselGeometry = vesselProfile.ToGeometry();
        var now = DateTimeOffset.UtcNow;
        var maximumAge = _mooringLimits.MaximumFixAge;
        var selectedSource = MooringNmeaSourceBox.SelectedItem as NmeaConnectionProfile;
        if (selectedSource is null ||
            !_navigationProcessors.TryGetValue(selectedSource.Id, out var selectedProcessor))
            return;
        var state = selectedProcessor.Snapshot;
        if (state.LatitudeDegrees?.Quality != DataQuality.Valid ||
            state.LongitudeDegrees?.Quality != DataQuality.Valid ||
            state.HeadingTrueDegrees?.Quality != DataQuality.Valid ||
            !Fresh(state.LatitudeDegrees.ReceivedAt, now, maximumAge) ||
            !Fresh(state.LongitudeDegrees.ReceivedAt, now, maximumAge) ||
            !Fresh(state.HeadingTrueDegrees.ReceivedAt, now, maximumAge))
            return;

        try
        {
            var length = vesselGeometry.LengthMetres;
            var beam = vesselGeometry.BeamMetres;
            var antennaForward = vesselGeometry.AntennaForwardOfCentreMetres;
            var antennaStarboard = vesselGeometry.AntennaStarboardOfCentreMetres;

            var heading = state.HeadingTrueDegrees!.Value * Math.PI / 180;
            var antennaEast = antennaForward * Math.Sin(heading) + antennaStarboard * Math.Cos(heading);
            var antennaNorth = antennaForward * Math.Cos(heading) - antennaStarboard * Math.Sin(heading);
            var centreEast = -antennaEast;
            var centreNorth = -antennaNorth;
            var forward = new Point(Math.Sin(heading), Math.Cos(heading));
            var starboard = new Point(Math.Cos(heading), -Math.Sin(heading));
            var halfLength = length / 2;
            var halfBeam = beam / 2;
            var corners = new[]
            {
                (-halfLength, -halfBeam),
                ( halfLength, -halfBeam),
                ( halfLength,  halfBeam),
                (-halfLength,  halfBeam)
            };
            var hullPoints = new PointCollection();
            foreach (var corner in corners)
            {
                var east = centreEast + corner.Item1 * forward.X + corner.Item2 * starboard.X;
                var north = centreNorth + corner.Item1 * forward.Y + corner.Item2 * starboard.Y;
                var latitude = state.LatitudeDegrees.Value + north / 6_371_008.8 * 180 / Math.PI;
                var cosine = Math.Cos(state.LatitudeDegrees.Value * Math.PI / 180);
                if (Math.Abs(cosine) < 1e-8)
                    return;
                var longitude = state.LongitudeDegrees.Value + east /
                    (6_371_008.8 * cosine) * 180 / Math.PI;
                hullPoints.Add(GeoToCanvasPoint(new GeoPosition(latitude, longitude)));
            }

            var hull = new System.Windows.Shapes.Polygon
            {
                Points = hullPoints,
                Stroke = Brushes.Gold,
                StrokeThickness = 2,
                Fill = new SolidColorBrush(Color.FromArgb(35, 255, 215, 0)),
                Tag = "mooring-overlay",
                IsHitTestVisible = false
            };
            Panel.SetZIndex(hull, 5002);
            ChartCanvas.Children.Add(hull);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            MooringStatusText.Text = $"Mooring overlay unavailable: {exception.Message}";
        }
    }

    private sealed record AisTargetDisplayRow(uint Mmsi, string Label);

    private void RefreshAisPanel()
    {
        var now = DateTimeOffset.UtcNow;
        // Retain a generous window for periodic static/AtoN reports while bounding
        // memory and canvas work during long-running bridge sessions.
        _aisTargets.RemoveStale(now, TimeSpan.FromMinutes(10));
        var targets = _aisTargets.GetSnapshot();
        AisDataText.Text = $"AIS targets: {targets.Count} · with position: {targets.Count(item => item.HasUsablePosition)}";
        var ownShip = _navigationProcessors.Values
            .Select(item => item.Snapshot)
            .FirstOrDefault(item => item.HasUsablePosition &&
                item.LatitudeDegrees?.IsUsable == true && item.LongitudeDegrees?.IsUsable == true &&
                item.CourseOverGroundDegrees?.IsUsable == true &&
                item.SpeedOverGroundKnots?.IsUsable == true &&
                now - item.LatitudeDegrees.ReceivedAt <= TimeSpan.FromMinutes(2) &&
                now - item.LongitudeDegrees.ReceivedAt <= TimeSpan.FromMinutes(2) &&
                now - item.CourseOverGroundDegrees.ReceivedAt <= TimeSpan.FromMinutes(2) &&
                now - item.SpeedOverGroundKnots.ReceivedAt <= TimeSpan.FromMinutes(2));

        if (ownShip is null)
        {
            // Do not leave a previously raised warning looking active when own-ship
            // data disappears. The monitor moves active alarms to DataUnavailable.
            var unavailableAlarms = _cpaAlarmMonitor.Evaluate(new VesselState(), targets, now);
            _ = PersistCpaAlarmTransitionsAsync(unavailableAlarms);
            var unavailableAlarmByMmsi = unavailableAlarms.ToDictionary(item => item.Mmsi);
            AisTargetListBox.ItemsSource = targets.Select(target =>
            {
                var label = string.IsNullOrWhiteSpace(target.Name)
                    ? target.Mmsi.ToString(CultureInfo.InvariantCulture) : target.Name;
                var prefix = unavailableAlarmByMmsi.GetValueOrDefault(target.Mmsi)?.State ==
                    CpaAlarmState.DataUnavailable ? "DATA UNAVAILABLE · " : string.Empty;
                return new AisTargetDisplayRow(target.Mmsi, $"{prefix}{label} · CPA unavailable");
            }).ToArray();
            CpaAlarmStatusText.Text = "CPA advisory unavailable · own-ship position is missing; active warnings moved to data unavailable.";
            RenderAisTargetVectors();
            return;
        }

        var alarms = _cpaAlarmMonitor.Evaluate(ownShip, targets, now);
        _ = PersistCpaAlarmTransitionsAsync(alarms);
        var alarmByMmsi = alarms.ToDictionary(item => item.Mmsi);
        AisTargetListBox.ItemsSource = targets
            .OrderBy(target => target.Name ?? target.Mmsi.ToString(CultureInfo.InvariantCulture))
            .Select(target =>
            {
                var label = string.IsNullOrWhiteSpace(target.Name)
                    ? target.Mmsi.ToString(CultureInfo.InvariantCulture) : target.Name;
                var cpa = CpaCalculator.Calculate(ownShip, target, now, TimeSpan.FromMinutes(2));
                var risk = alarmByMmsi.GetValueOrDefault(target.Mmsi);
                var prefix = risk?.State switch
                {
                    CpaAlarmState.Warning => "WARNING · ",
                    CpaAlarmState.Acknowledged => "ACK · ",
                    CpaAlarmState.DataUnavailable => "DATA UNAVAILABLE · ",
                    _ => string.Empty
                };
                var detail = !cpa.IsAvailable
                    ? "CPA unavailable"
                    : $"{cpa.RangeNauticalMiles:F1} NM range · CPA {cpa.ClosestPointOfApproachNauticalMiles:F1} NM · " +
                      (cpa.TimeToCpaMinutes is { } minutes ? $"TCPA {minutes:F0} min" : "TCPA indeterminate");
                return new AisTargetDisplayRow(target.Mmsi, $"{prefix}{label} · {detail}");
            }).ToArray();

        var active = alarms.Count(item => item.State == CpaAlarmState.Warning);
        var acknowledged = alarms.Count(item => item.State == CpaAlarmState.Acknowledged);
        var unavailable = alarms.Count(item => item.State == CpaAlarmState.DataUnavailable);
        CpaAlarmStatusText.Text = $"CPA advisory · {active} warning(s) · {acknowledged} acknowledged · {unavailable} data unavailable · threshold {_cpaThresholdNauticalMiles:F1} NM / {_cpaHorizonMinutes} min";
        RenderAisTargetVectors();
    }

    private void RenderAisTargetVectors()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is FrameworkElement element &&
                Equals(element.Tag, "ais-target-vector"))
                ChartCanvas.Children.RemoveAt(index);

        if (ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1)
            return;

        var now = DateTimeOffset.UtcNow;
        var maximumAge = TimeSpan.FromMinutes(2);
        var visibleTargets = _aisTargets.GetSnapshot()
            .Where(target => target.HasUsablePosition &&
                target.LatitudeDegrees is not null && target.LongitudeDegrees is not null &&
                Fresh(target.LatitudeDegrees.ReceivedAt, now, maximumAge) &&
                Fresh(target.LongitudeDegrees.ReceivedAt, now, maximumAge))
            .OrderBy(target => NavigationMath.DistanceNauticalMiles(_center,
                new GeoPosition(target.LatitudeDegrees!.Value, target.LongitudeDegrees!.Value)))
            .Take(100);
        foreach (var target in visibleTargets)
        {
            var position = new GeoPosition(target.LatitudeDegrees!.Value, target.LongitudeDegrees!.Value);
            var point = GeoToCanvasPoint(position);
            if (point.X < -20 || point.X > ChartCanvas.ActualWidth + 20 ||
                point.Y < -20 || point.Y > ChartCanvas.ActualHeight + 20)
                continue;

            var marker = new System.Windows.Shapes.Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = Brushes.LimeGreen,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                Tag = "ais-target-vector",
                IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, point.X - 5);
            Canvas.SetTop(marker, point.Y - 5);
            Panel.SetZIndex(marker, 4200);
            ChartCanvas.Children.Add(marker);

            var hasFreshMotion =
                target.CourseOverGroundDegrees?.IsUsable == true &&
                target.SpeedOverGroundKnots?.IsUsable == true &&
                Fresh(target.CourseOverGroundDegrees.ReceivedAt, now, maximumAge) &&
                Fresh(target.SpeedOverGroundKnots.ReceivedAt, now, maximumAge);
            if (hasFreshMotion)
            {
                var vectorDistanceNm = target.SpeedOverGroundKnots!.Value * (10.0 / 60.0);
                if (vectorDistanceNm > 0.01)
                {
                    var endPosition = NavigationMath.Destination(position,
                        target.CourseOverGroundDegrees!.Value, vectorDistanceNm);
                    var endPoint = GeoToCanvasPoint(endPosition);
                    var vector = new System.Windows.Shapes.Line
                    {
                        X1 = point.X,
                        Y1 = point.Y,
                        X2 = endPoint.X,
                        Y2 = endPoint.Y,
                        Stroke = Brushes.LimeGreen,
                        StrokeThickness = 1.8,
                        Tag = "ais-target-vector",
                        IsHitTestVisible = false
                    };
                    Panel.SetZIndex(vector, 4199);
                    ChartCanvas.Children.Add(vector);
                }
            }

            var name = string.IsNullOrWhiteSpace(target.Name)
                ? target.Mmsi.ToString(CultureInfo.InvariantCulture) : target.Name;
            var label = new TextBlock
            {
                Text = name,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(185, 8, 25, 20)),
                FontSize = 9,
                Padding = new Thickness(3, 1, 3, 1),
                Tag = "ais-target-vector",
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, point.X + 7);
            Canvas.SetTop(label, point.Y + 5);
            Panel.SetZIndex(label, 4201);
            ChartCanvas.Children.Add(label);
        }
    }

    private async Task PersistCpaAlarmTransitionsAsync(IReadOnlyList<CpaAlarmSnapshot> snapshots)
    {
        await _cpaAlarmHistoryGate.WaitAsync();
        try
        {
            var changed = false;
            foreach (var snapshot in snapshots)
            {
                if (_lastPersistedCpaAlarmSnapshots.TryGetValue(snapshot.Mmsi, out var previous) &&
                    previous.State == snapshot.State &&
                    previous.RaisedAt == snapshot.RaisedAt &&
                    previous.AcknowledgedAt == snapshot.AcknowledgedAt)
                    continue;

                await _cpaAlarmHistoryStore.AppendAsync(snapshot);
                _lastPersistedCpaAlarmSnapshots[snapshot.Mmsi] = snapshot;
                _cpaAlarmHistory.Add(snapshot);
                changed = true;
            }

            if (changed)
                RefreshCpaAlarmHistoryText();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            CpaAlarmHistoryText.Text = $"CPA alarm history could not be saved: {exception.Message}";
        }
        finally
        {
            _cpaAlarmHistoryGate.Release();
        }
    }

    private void RefreshCpaAlarmHistoryText()
    {
        var recent = _cpaAlarmHistory.TakeLast(5).Reverse().ToArray();
        CpaAlarmHistoryText.Text = recent.Length == 0
            ? "No saved CPA alarm transitions."
            : string.Join(Environment.NewLine, recent.Select(item =>
                $"{item.UpdatedAt.ToLocalTime():HH:mm:ss} · {item.Mmsi} · {item.State}" +
                (item.ClosestPointOfApproachNauticalMiles is { } cpa ? $" · CPA {cpa:F2} NM" : string.Empty) +
                (item.TimeToCpaMinutes is { } tcpa ? $" · TCPA {tcpa:F0} min" : string.Empty)));
    }

    private void ApplyCpaThresholds_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(CpaThresholdBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold) ||
            !double.IsFinite(threshold) || threshold <= 0 ||
            !int.TryParse(CpaHorizonBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var horizon) ||
            horizon is < 1 or > 360)
        {
            CpaAlarmStatusText.Text = "CPA threshold must be positive; TCPA window must be 1–360 minutes.";
            return;
        }

        _cpaThresholdNauticalMiles = threshold;
        _cpaHorizonMinutes = horizon;
        _cpaAlarmMonitor = new CpaAlarmMonitor(new CpaAlarmThresholds(
            threshold, TimeSpan.FromMinutes(horizon), TimeSpan.FromMinutes(2)));
        _ = SaveSettingsAsync();
        RefreshAisPanel();
    }

    private void AcknowledgeCpaAlarm_Click(object sender, RoutedEventArgs e)
    {
        if (AisTargetListBox.SelectedItem is not AisTargetDisplayRow selected)
        {
            CpaAlarmStatusText.Text = "Select an AIS target first.";
            return;
        }
        if (!_cpaAlarmMonitor.Acknowledge(selected.Mmsi, DateTimeOffset.UtcNow))
        {
            CpaAlarmStatusText.Text = "The selected target has no active unacknowledged CPA warning.";
            return;
        }
        RefreshAisPanel();
    }

    private void StartRecording_Click(object sender, RoutedEventArgs e)
    {
        if (_recordingWriter is not null)
        {
            RecordingStatusText.Text = "A recording is already active.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Record incoming NMEA data",
            Filter = "CaptMate NMEA log (*.jsonl)|*.jsonl|All files (*.*)|*.*",
            DefaultExt = ".jsonl",
            AddExtension = true,
            FileName = $"captmate-{DateTime.Now:yyyyMMdd-HHmmss}.jsonl"
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            _recordingWriter = new NmeaRecordingWriter(dialog.FileName);
            RecordingStatusText.Text = $"Recording to {dialog.FileName}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            RecordingStatusText.Text = $"Could not start recording: {exception.Message}";
        }
    }

    private async void StopRecording_Click(object sender, RoutedEventArgs e)
    {
        if (_recordingWriter is null)
        {
            RecordingStatusText.Text = "No recording is active.";
            return;
        }

        var writer = _recordingWriter;
        _recordingWriter = null;
        try
        {
            await writer.DisposeAsync();
            RecordingStatusText.Text = "Recording saved and closed.";
        }
        catch (IOException exception)
        {
            RecordingStatusText.Text = $"Recording close failed: {exception.Message}";
        }
    }

    private async void ReplayRecording_Click(object sender, RoutedEventArgs e)
    {
        if (_replayRunning)
        {
            RecordingStatusText.Text = "A replay is already running.";
            return;
        }

        var dialog = new OpenFileDialog
        {
            Title = "Replay CaptMate NMEA log",
            Filter = "CaptMate NMEA log (*.jsonl)|*.jsonl|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true) return;

        _replayRunning = true;
        try
        {
            var player = new NmeaReplayPlayer();
            var count = await player.PlayAsync(dialog.FileName,
                line => HandleNmeaLineAsync(line, record: false), speed: 1.0);
            RecordingStatusText.Text = $"Replay complete · {count} NMEA lines.";
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or ArgumentException)
        {
            RecordingStatusText.Text = $"Replay failed: {exception.Message}";
        }
        finally
        {
            _replayRunning = false;
        }
    }

    private async Task PersistDiagnosticSnapshotAsync()
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            await _diagnosticHistoryStore.AppendAsync(
                _nmeaDiagnostics.GetSnapshot(now, TimeSpan.FromSeconds(10)), now);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            NmeaStatusText.Text = $"Could not save NMEA diagnostic history: {exception.Message}";
        }
    }

    private async void AddNmeaProfile_Click(object sender, RoutedEventArgs e)
    {
        var id = NmeaSourceIdBox.Text.Trim();
        var name = NmeaSourceNameBox.Text.Trim();
        if (!int.TryParse(NmeaPortBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port))
        {
            NmeaStatusText.Text = "NMEA port must be an integer from 1 to 65535.";
            return;
        }

        var protocol = (NmeaTransportBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "UdpListener"
            ? NmeaTransportProtocol.UdpListener : NmeaTransportProtocol.TcpClient;
        var profile = protocol == NmeaTransportProtocol.TcpClient
            ? new NmeaConnectionProfile(id, name, protocol, port, Host: NmeaHostBox.Text.Trim(), AutoReconnect: true)
            : new NmeaConnectionProfile(id, name, protocol, port,
                LocalAddress: "0.0.0.0", AutoReconnect: false);
        var errors = profile.Validate();
        if (errors.Count > 0)
        {
            NmeaStatusText.Text = string.Join(" ", errors);
            return;
        }
        if (_nmeaProfiles.Any(item => item.Id == id))
        {
            NmeaStatusText.Text = $"Source ID '{id}' already exists.";
            return;
        }

        _nmeaProfiles.Add(profile);
        NmeaProfileListBox.ItemsSource = null;
        NmeaProfileListBox.ItemsSource = _nmeaProfiles.ToArray();
        MooringNmeaSourceBox.ItemsSource = _nmeaProfiles.ToArray();
        NmeaProfileListBox.SelectedItem = profile;
        MooringNmeaSourceBox.SelectedItem ??= profile;
        try
        {
            await _nmeaProfileStore.SaveAsync(_nmeaProfiles);
            NmeaStatusText.Text = $"Added and saved {protocol} profile '{name}'.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            NmeaStatusText.Text = $"Profile added for this session but could not be saved: {exception.Message}";
        }
    }

    private void NmeaProfileListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NmeaProfileListBox.SelectedItem is not NmeaConnectionProfile profile) return;
        NmeaSourceIdBox.Text = profile.Id;
        NmeaSourceNameBox.Text = profile.Name;
        NmeaPortBox.Text = profile.Port.ToString(CultureInfo.InvariantCulture);
        NmeaHostBox.Text = profile.Host ?? "127.0.0.1";
        NmeaTransportBox.SelectedIndex = profile.Protocol == NmeaTransportProtocol.UdpListener ? 1 : 0;
    }

    private async void StartNmeaSource_Click(object sender, RoutedEventArgs e)
    {
        if (NmeaProfileListBox.SelectedItem is not NmeaConnectionProfile profile)
        {
            NmeaStatusText.Text = "Select an NMEA source profile first.";
            return;
        }

        if (_runningNmeaSourceIds.Contains(profile.Id))
        {
            NmeaStatusText.Text = $"Source '{profile.Name}' is already running.";
            return;
        }

        _navigationProcessors[profile.Id] = new NmeaNavigationProcessor();
        _aisProcessors[profile.Id] = new AisNmeaProcessor();
        try
        {
            await _nmeaSources.StartAsync(profile, line => HandleNmeaLineAsync(line), HandleNmeaStatusAsync);
            _runningNmeaSourceIds.Add(profile.Id);
            NmeaStatusText.Text = $"Starting {profile.Name}…";
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException)
        {
            _navigationProcessors.TryRemove(profile.Id, out _);
            _aisProcessors.TryRemove(profile.Id, out _);
            NmeaStatusText.Text = $"Could not start source: {exception.Message}";
        }
    }

    private async void StopNmeaSource_Click(object sender, RoutedEventArgs e)
    {
        if (NmeaProfileListBox.SelectedItem is not NmeaConnectionProfile profile) return;
        await _nmeaSources.StopAsync(profile.Id);
        _runningNmeaSourceIds.Remove(profile.Id);
        NmeaStatusText.Text = $"Stopped {profile.Name}.";
    }

    private void MooringNmeaSource_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        RenderMooringOverlay();
        if (_mooringLiveMonitoring)
            RefreshMooringAdvisory();
    }

    private void BerthListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BerthListBox.SelectedItem is not BerthDefinition berth)
            return;
        BerthNameBox.Text = berth.Name;
        BerthStartLatBox.Text = berth.Start.Latitude.ToString("F7", CultureInfo.InvariantCulture);
        BerthStartLonBox.Text = berth.Start.Longitude.ToString("F7", CultureInfo.InvariantCulture);
        BerthEndLatBox.Text = berth.End.Latitude.ToString("F7", CultureInfo.InvariantCulture);
        BerthEndLonBox.Text = berth.End.Longitude.ToString("F7", CultureInfo.InvariantCulture);
        _berthFixtures.Clear();
        _berthFixtures.AddRange(berth.Fixtures);
        RefreshBerthFixturesList();
        RenderMooringOverlay();
        MooringStatusText.Text = $"Selected berth: {berth.Name} · {berth.Fixtures.Count} fixtures";
    }

    private async void SaveBerth_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var id = (BerthListBox.SelectedItem as BerthDefinition)?.Id ?? Guid.NewGuid().ToString("N");
            var berth = new BerthDefinition(id, BerthNameBox.Text,
                new MooringGeoPosition(ParseMooringNumber(BerthStartLatBox, "start latitude"),
                    ParseMooringNumber(BerthStartLonBox, "start longitude")),
                new MooringGeoPosition(ParseMooringNumber(BerthEndLatBox, "end latitude"),
                    ParseMooringNumber(BerthEndLonBox, "end longitude")))
            {
                Fixtures = _berthFixtures.ToArray()
            };
            await _berthDefinitionStore.SaveAsync(berth);
            var selectedId = berth.Id;
            _berthDefinitions.Clear();
            _berthDefinitions.AddRange(await _berthDefinitionStore.GetAllAsync());
            BerthListBox.ItemsSource = null;
            BerthListBox.ItemsSource = _berthDefinitions.ToArray();
            BerthListBox.SelectedItem = _berthDefinitions.FirstOrDefault(item => item.Id == selectedId);
            MooringStatusText.Text = $"Saved berth '{berth.Name}' locally.";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            MooringStatusText.Text = $"Could not save berth: {exception.Message}";
        }
    }

    private void AddBerthFixture_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (BerthFixtureTypeBox.SelectedItem is not ComboBoxItem typeItem ||
                !Enum.TryParse<BerthFixtureType>(typeItem.Tag?.ToString(), out var type))
                throw new ArgumentException("Select a valid berth fixture type.");

            var fixture = new BerthFixture(
                Guid.NewGuid().ToString("N"),
                BerthFixtureNameBox.Text.Trim(),
                type,
                new MooringGeoPosition(
                    ParseMooringNumber(BerthFixtureLatBox, "fixture latitude"),
                    ParseMooringNumber(BerthFixtureLonBox, "fixture longitude")),
                SafeWorkingLoadTonnes: type == BerthFixtureType.Bollard
                    ? ParseOptionalMooringNumber(BerthFixtureSwlBox, "bollard SWL") : null,
                EnergyAbsorptionKiloJoules: type == BerthFixtureType.Fender
                    ? ParseOptionalMooringNumber(BerthFixtureEnergyBox, "fender energy") : null,
                ReactionForceKiloNewtons: type == BerthFixtureType.Fender
                    ? ParseOptionalMooringNumber(BerthFixtureReactionBox, "fender reaction") : null);
            _berthFixtures.Add(fixture);
            RefreshBerthFixturesList();
            MooringStatusText.Text = $"Added {fixture.Type.ToString().ToLowerInvariant()}: {fixture.Name}. Save the berth to persist it.";
        }
        catch (ArgumentException exception)
        {
            MooringStatusText.Text = $"Could not add fixture: {exception.Message}";
        }
    }

    private void RemoveBerthFixture_Click(object sender, RoutedEventArgs e)
    {
        if (BerthFixturesListBox.SelectedItem is not BerthFixture fixture)
            return;
        _berthFixtures.Remove(fixture);
        RefreshBerthFixturesList();
        MooringStatusText.Text = $"Removed {fixture.Name}. Save the berth to persist the change.";
    }

    private void RefreshBerthFixturesList()
    {
        BerthFixturesListBox.ItemsSource = null;
        BerthFixturesListBox.ItemsSource = _berthFixtures.ToArray();
    }

    private static double? ParseOptionalMooringNumber(TextBox input, string label)
    {
        if (string.IsNullOrWhiteSpace(input.Text))
            return null;
        return ParseMooringNumber(input, label);
    }

    private static double ParseMooringNumber(TextBox input, string label)
    {
        if (!double.TryParse(input.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ||
            !double.IsFinite(value))
            throw new ArgumentException($"Enter a finite numeric value for {label}.");
        return value;
    }

    private void MooringVesselProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MooringVesselProfileBox.SelectedItem is not MooringVesselProfile profile)
            return;
        MooringVesselProfileNameBox.Text = profile.Name;
        MooringLengthBox.Text = profile.LengthMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringBeamBox.Text = profile.BeamMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringAntennaForwardBox.Text = profile.AntennaForwardOfCentreMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringAntennaStarboardBox.Text = profile.AntennaStarboardOfCentreMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringStatusText.Text = $"Selected vessel profile: {profile.Name}";
        if (_mooringLiveMonitoring)
            RefreshMooringAdvisory();
        RenderMooringOverlay();
    }

    private async void SaveMooringVesselProfile_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var id = (MooringVesselProfileBox.SelectedItem as MooringVesselProfile)?.Id ??
                Guid.NewGuid().ToString("N");
            var profile = new MooringVesselProfile(
                id,
                MooringVesselProfileNameBox.Text,
                ParseMooringNumber(MooringLengthBox, "vessel length"),
                ParseMooringNumber(MooringBeamBox, "vessel beam"),
                ParseMooringNumber(MooringAntennaForwardBox, "GNSS forward offset"),
                ParseMooringNumber(MooringAntennaStarboardBox, "GNSS starboard offset"));
            var errors = profile.Validate();
            if (errors.Count > 0)
                throw new ArgumentException(string.Join(" ", errors));

            await _mooringVesselProfileStore.SaveAsync(profile);
            _mooringVesselProfiles.Clear();
            _mooringVesselProfiles.AddRange(await _mooringVesselProfileStore.LoadAllAsync());
            MooringVesselProfileBox.ItemsSource = null;
            MooringVesselProfileBox.ItemsSource = _mooringVesselProfiles.ToArray();
            MooringVesselProfileBox.SelectedItem =
                _mooringVesselProfiles.FirstOrDefault(item => item.Id == profile.Id);
            MooringStatusText.Text = $"Vessel profile '{profile.Name}' saved locally.";
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            MooringStatusText.Text = $"Vessel profile was not saved: {exception.Message}";
        }
    }

    private void ApplyMooringLimitsToFields()
    {
        MooringCautionDistanceBox.Text = _mooringLimits.CautionDistanceMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringWarningDistanceBox.Text = _mooringLimits.WarningDistanceMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringCriticalDistanceBox.Text = _mooringLimits.CriticalDistanceMetres.ToString("0.##", CultureInfo.InvariantCulture);
        MooringMaxClosingSpeedBox.Text = _mooringLimits.MaximumClosingSpeedKnots.ToString("0.##", CultureInfo.InvariantCulture);
        MooringMaxLateralSpeedBox.Text = _mooringLimits.MaximumLateralSpeedKnots.ToString("0.##", CultureInfo.InvariantCulture);
        MooringFixAgeBox.Text = _mooringLimits.MaximumFixAge.TotalSeconds.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private async void SaveMooringLimits_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var limits = new MooringLimits(
                TimeSpan.FromSeconds(ParseMooringNumber(MooringFixAgeBox, "maximum GNSS fix age")),
                ParseMooringNumber(MooringCautionDistanceBox, "caution clearance"),
                ParseMooringNumber(MooringWarningDistanceBox, "warning clearance"),
                ParseMooringNumber(MooringCriticalDistanceBox, "critical clearance"),
                ParseMooringNumber(MooringMaxClosingSpeedBox, "maximum closing speed"),
                ParseMooringNumber(MooringMaxLateralSpeedBox, "maximum along-berth speed"));
            var errors = limits.Validate();
            if (errors.Count > 0)
                throw new ArgumentException(string.Join(" ", errors));

            await _mooringLimitsStore.SaveAsync(limits);
            _mooringLimits = limits;
            MooringStatusText.Text = "Mooring advisory thresholds saved locally.";
            if (_mooringLiveMonitoring)
                RefreshMooringAdvisory();
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or UnauthorizedAccessException)
        {
            MooringStatusText.Text = $"Mooring thresholds were not saved: {exception.Message}";
        }
    }

    private async void StartMooringSession_Click(object sender, RoutedEventArgs e)
    {
        if (BerthListBox.SelectedItem is not BerthDefinition)
        {
            MooringStatusText.Text = "Select or save a berth before starting a mooring session.";
            return;
        }

        _mooringSession = new MooringStateMachine(DateTimeOffset.UtcNow);
        _mooringLiveMonitoring = false;
        _lastMooringTraceRecordedAt = null;
        MooringSensorTraceText.Text = "Sensor trace: no samples recorded in this session.";
        try
        {
            await _mooringSessionStore.AppendEventAsync(_mooringSession.History[0]);
            MooringPhaseText.Text = $"Session {_mooringSession.SessionId:N} · Preparation";
            RefreshMooringHistory(_mooringSession.History);
            MooringResultText.Text = "Session started and saved. Start live advisory when valid own-ship data is available.";
            MooringStatusText.Text = "Operator-controlled mooring session created. Physical line status is not inferred.";
            await RefreshMooringSessionsAsync(_mooringSession.SessionId);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _mooringSession = null;
            MooringStatusText.Text = $"Could not persist the new mooring session: {exception.Message}";
        }
    }

    private async void MooringTransition_Click(object sender, RoutedEventArgs e)
    {
        if (_mooringSession is null || sender is not Button { Tag: string phaseText } ||
            !Enum.TryParse<MooringPhase>(phaseText, out var phase))
        {
            MooringStatusText.Text = "Start a mooring session before changing its phase.";
            return;
        }

        var persistedHistory = _mooringSession.History;
        try
        {
            var entry = _mooringSession.TransitionTo(phase, DateTimeOffset.UtcNow);
            await _mooringSessionStore.AppendEventAsync(entry);
            MooringPhaseText.Text = $"Session {_mooringSession.SessionId:N} · {entry.To}";
            RefreshMooringHistory(_mooringSession.History);
            MooringStatusText.Text = $"Phase changed: {entry.From} → {entry.To} · {_mooringSession.History.Count} durable events in this session.";
            if (phase == MooringPhase.Completed)
                StopMooringMonitoring_Click(this, new RoutedEventArgs());
            await RefreshMooringSessionsAsync(_mooringSession.SessionId);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentOutOfRangeException or IOException or UnauthorizedAccessException)
        {
            // TransitionTo updates memory before the SQLite append. Restore the last
            // known durable snapshot so a failed write cannot advance the workflow.
            _mooringSession = MooringStateMachine.Restore(persistedHistory);
            _mooringLiveMonitoring = false;
            MooringPhaseText.Text = $"Session {_mooringSession.SessionId:N} · {_mooringSession.CurrentPhase}";
            RefreshMooringHistory(persistedHistory);
            MooringStatusText.Text = $"Phase change was not saved; workflow returned to {_mooringSession.CurrentPhase}. Live advisory stopped: {exception.Message}";
        }
    }

    private async Task RefreshMooringSessionsAsync(Guid? selectSessionId = null)
    {
        var sessions = await _mooringSessionStore.GetSessionsAsync();
        _loadingMooringSessions = true;
        try
        {
            MooringSessionsListBox.ItemsSource = sessions;
            var selected = selectSessionId is Guid id
                ? sessions.FirstOrDefault(session => session.SessionId == id)
                : sessions.FirstOrDefault();
            MooringSessionsListBox.SelectedItem = selected;
        }
        finally
        {
            _loadingMooringSessions = false;
        }

        if (MooringSessionsListBox.SelectedItem is CaptMate.Core.Mooring.MooringSessionSummary summary)
            await LoadMooringSessionAsync(summary);
        else
        {
            _mooringSession = null;
            MooringPhaseText.Text = "No saved mooring sessions.";
            MooringHistoryText.Text = "No saved mooring events.";
        }
    }

    private async Task LoadMooringSessionAsync(CaptMate.Core.Mooring.MooringSessionSummary summary)
    {
        var history = await _mooringSessionStore.GetHistoryAsync(summary.SessionId);
        var restored = MooringStateMachine.Restore(history);
        _mooringLiveMonitoring = false;
        _mooringSession = restored;
        _lastMooringTraceRecordedAt = null;
        var traceSummary = await _mooringSensorTraceStore.GetSummaryAsync(
            summary.SessionId, _mooringLimits.MaximumFixAge);
        MooringSensorTraceText.Text = FormatMooringSensorTraceSummary(traceSummary);
        MooringPhaseText.Text = $"Session {_mooringSession.SessionId:N} · {_mooringSession.CurrentPhase}";
        RefreshMooringHistory(history);
        MooringStatusText.Text = $"Loaded saved session · {summary.StartedAt.ToLocalTime():g} · {history.Count} durable phase events. Live advisory is stopped.";
    }

    private async void MooringSessionsListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingMooringSessions ||
            MooringSessionsListBox.SelectedItem is not CaptMate.Core.Mooring.MooringSessionSummary summary)
            return;

        try
        {
            await LoadMooringSessionAsync(summary);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            _mooringSession = null;
            _mooringLiveMonitoring = false;
            MooringStatusText.Text = $"Selected mooring session could not be loaded: {exception.Message}";
        }
    }

    private void RefreshMooringHistory(IReadOnlyList<CaptMate.Core.Mooring.MooringPhaseEvent> history)
    {
        MooringHistoryText.Text = string.Join(Environment.NewLine,
            history.TakeLast(8).Select(entry =>
                $"{entry.Timestamp:HH:mm:ss}  {entry.From} → {entry.To}" +
                (string.IsNullOrWhiteSpace(entry.Note) ? string.Empty : $" · {entry.Note}")));
    }

    private async void ExportMooringAudit_Click(object sender, RoutedEventArgs e)
    {
        if (_mooringSession is null)
        {
            MooringStatusText.Text = "Start or restore a mooring session before exporting its audit.";
            return;
        }

        var history = _mooringSession.History;
        if (history.Count == 0)
        {
            MooringStatusText.Text = "The current mooring session has no events to export.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export mooring session audit",
            Filter = "CSV files (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"CaptMate-Mooring-{_mooringSession.SessionId:N}.csv"
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var csv = MooringAuditCsv.Export(_mooringSession.SessionId, history);
            await File.WriteAllTextAsync(dialog.FileName, csv, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MooringStatusText.Text = $"Exported {history.Count} phase events to {dialog.FileName}. This audit contains workflow events, not sensor traces.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            MooringStatusText.Text = $"Mooring audit export failed: {exception.Message}";
        }
    }

    private async void ExportMooringFullReport_Click(object sender, RoutedEventArgs e)
    {
        if (_mooringSession is null)
        {
            MooringStatusText.Text = "Start or restore a mooring session before exporting its full report.";
            return;
        }

        var sessionId = _mooringSession.SessionId;
        try
        {
            var history = await _mooringSessionStore.GetHistoryAsync(sessionId);
            var samples = await _mooringSensorTraceStore.GetSamplesAsync(sessionId, 100000);
            var summary = await _mooringSensorTraceStore.GetSummaryAsync(
                sessionId, _mooringLimits.MaximumFixAge);
            var csv = MooringAuditCsv.ExportFullReport(sessionId, history, samples, summary);

            var dialog = new SaveFileDialog
            {
                Title = "Export complete mooring session report",
                Filter = "CSV files (*.csv)|*.csv",
                DefaultExt = ".csv",
                AddExtension = true,
                FileName = $"CaptMate-Mooring-Report-{sessionId:N}.csv"
            };
            if (dialog.ShowDialog(this) != true) return;

            await File.WriteAllTextAsync(dialog.FileName, csv,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MooringStatusText.Text =
                $"Exported full session report · {history.Count} phase events · {samples.Count} sensor snapshots.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            MooringStatusText.Text = $"Full mooring report export failed: {exception.Message}";
        }
    }

    private void CalculateMooring_Click(object sender, RoutedEventArgs e)
    {
        if (_mooringSession is null)
        {
            MooringStatusText.Text = "Start a mooring session first.";
            return;
        }
        if (BerthListBox.SelectedItem is not BerthDefinition)
        {
            MooringStatusText.Text = "Select a berth before starting live advisory.";
            return;
        }
        if (MooringVesselProfileBox.SelectedItem is not MooringVesselProfile)
        {
            MooringStatusText.Text = "Create or select a validated vessel profile before starting live advisory.";
            return;
        }

        _mooringLiveMonitoring = true;
        RefreshMooringAdvisory();
    }

    private void StopMooringMonitoring_Click(object sender, RoutedEventArgs e)
    {
        _mooringLiveMonitoring = false;
        MooringStatusText.Text = "Live mooring advisory stopped.";
    }

    private void RefreshMooringAdvisory()
    {
        if (!_mooringLiveMonitoring || _mooringSession is null ||
            BerthListBox.SelectedItem is not BerthDefinition berth ||
            MooringVesselProfileBox.SelectedItem is not MooringVesselProfile vesselProfile)
            return;

        try
        {
            var vesselGeometry = vesselProfile.ToGeometry();
            var length = vesselGeometry.LengthMetres;
            var beam = vesselGeometry.BeamMetres;
            var antennaForward = vesselGeometry.AntennaForwardOfCentreMetres;
            var antennaStarboard = vesselGeometry.AntennaStarboardOfCentreMetres;
            var now = DateTimeOffset.UtcNow;
            var maximumAge = _mooringLimits.MaximumFixAge;
            var selectedSource = MooringNmeaSourceBox.SelectedItem as NmeaConnectionProfile;
            var state = selectedSource is not null &&
                _navigationProcessors.TryGetValue(selectedSource.Id, out var selectedProcessor)
                    ? selectedProcessor.Snapshot : null;

            // Record a bounded-rate snapshot even when required inputs are missing;
            // the trace must expose gaps rather than only recording successful fixes.
            if (selectedSource is not null &&
                (_lastMooringTraceRecordedAt is null ||
                 now - _lastMooringTraceRecordedAt.Value >= TimeSpan.FromSeconds(1)))
            {
                var traceSample = MooringSensorTraceSample.FromVesselState(
                    _mooringSession.SessionId, now, selectedSource.Id, state ?? new VesselState());
                _lastMooringTraceRecordedAt = now;
                _ = AppendMooringSensorTraceAsync(traceSample);
            }

            if (state is null ||
                state.LatitudeDegrees?.Quality != DataQuality.Valid ||
                state.LongitudeDegrees?.Quality != DataQuality.Valid ||
                state.HeadingTrueDegrees?.Quality != DataQuality.Valid ||
                state.SpeedOverGroundKnots?.Quality != DataQuality.Valid ||
                state.CourseOverGroundDegrees?.Quality != DataQuality.Valid ||
                !Fresh(state.LatitudeDegrees.ReceivedAt, now, maximumAge) ||
                !Fresh(state.LongitudeDegrees.ReceivedAt, now, maximumAge) ||
                !Fresh(state.HeadingTrueDegrees.ReceivedAt, now, maximumAge) ||
                !Fresh(state.SpeedOverGroundKnots.ReceivedAt, now, maximumAge) ||
                !Fresh(state.CourseOverGroundDegrees.ReceivedAt, now, maximumAge))
            {
                MooringResultText.Text = "Live advisory unavailable: waiting for fresh, checksum-validated GNSS, true heading, SOG and COG from the selected source.";
                MooringStatusText.Text = selectedSource is null
                    ? "Select a dedicated NMEA source for mooring."
                    : $"No complete, fresh, checksum-validated own-ship solution from '{selectedSource.Name}'.";
                return;
            }

            var receivedAt = new[]
            {
                state.LatitudeDegrees!.ReceivedAt,
                state.LongitudeDegrees!.ReceivedAt,
                state.HeadingTrueDegrees!.ReceivedAt,
                state.SpeedOverGroundKnots!.ReceivedAt,
                state.CourseOverGroundDegrees!.ReceivedAt
            }.Min();
            var observation = new MooringObservation(
                new MooringGeoPosition(state.LatitudeDegrees.Value, state.LongitudeDegrees.Value),
                receivedAt,
                state.HeadingTrueDegrees.Value,
                state.SpeedOverGroundKnots.Value,
                state.CourseOverGroundDegrees.Value,
                state.RateOfTurnDegreesPerMinute?.Value);
            var solution = MooringCalculator.Calculate(observation,
                new VesselGeometry(length, beam, antennaForward, antennaStarboard),
                berth.ToBerthFace(), now, _mooringLimits);

            var contact = solution.EstimatedContactSeconds is double seconds
                ? $"{seconds:F0} s" : "—";
            MooringResultText.Text =
                $"Hull clearance: {solution.HullClearanceToBerthMetres:F1} m\n" +
                $"Antenna-to-berth: {solution.DistanceToBerthMetres:F1} m\n" +
                $"Along-berth position: {solution.AlongBerthPositionMetres:F1} m\n" +
                $"Closing speed: {solution.ClosingSpeedKnots:F2} kn · Along-berth speed: {solution.LateralSpeedKnots:F2} kn\n" +
                $"Estimated hull contact: {contact}";
            MooringStatusText.Text = $"{solution.AlertLevel}: " +
                (solution.Alerts.Count == 0 ? "No configured threshold exceeded." : string.Join(" ", solution.Alerts));
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            MooringResultText.Text = "Live advisory unavailable.";
            MooringStatusText.Text = $"Mooring calculation rejected: {exception.Message}";
        }
    }

    private async Task AppendMooringSensorTraceAsync(MooringSensorTraceSample sample)
    {
        try
        {
            await _mooringSensorTraceStore.AppendAsync(sample);
            var summary = await _mooringSensorTraceStore.GetSummaryAsync(
                sample.SessionId, _mooringLimits.MaximumFixAge);
            await Dispatcher.InvokeAsync(() =>
            {
                if (_mooringSession?.SessionId != sample.SessionId) return;
                MooringSensorTraceText.Text = FormatMooringSensorTraceSummary(summary);
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (_mooringSession?.SessionId == sample.SessionId)
                    MooringSensorTraceText.Text = $"Sensor trace write failed: {exception.Message}";
            });
        }
    }

    private static string FormatMooringSensorTraceSummary(
        CaptMate.Core.Mooring.MooringSensorTraceSummary summary)
    {
        var missing = string.Join(", ", summary.MissingBySensor
            .Where(item => item.Value > 0)
            .Select(item => $"{item.Key}:{item.Value}"));
        return $"Sensor trace · {summary.SampleCount} samples · complete {summary.CompleteRequiredSamples} · " +
            $"incomplete {summary.IncompleteRequiredSamples} · estimated {summary.EstimatedRequiredSamples} · " +
            $"invalid {summary.InvalidRequiredSamples} · stale {summary.StaleRequiredSamples} · " +
            $"mixed sources {summary.MixedSourceSamples}" +
            (missing.Length == 0 ? string.Empty : $" · missing {missing}");
    }

    private async void ExportMooringSensorTrace_Click(object sender, RoutedEventArgs e)
    {
        if (_mooringSession is null)
        {
            MooringStatusText.Text = "Start or restore a mooring session before exporting its sensor trace.";
            return;
        }

        try
        {
            var samples = await _mooringSensorTraceStore.GetSamplesAsync(_mooringSession.SessionId);
            if (samples.Count == 0)
            {
                MooringSensorTraceText.Text = "No sensor samples are available to export.";
                return;
            }

            var dialog = new SaveFileDialog
            {
                Filter = "CSV files (*.csv)|*.csv",
                DefaultExt = ".csv",
                AddExtension = true,
                FileName = $"CaptMate-Mooring-Sensors-{_mooringSession.SessionId:N}.csv"
            };
            if (dialog.ShowDialog(this) != true) return;
            var csv = MooringSensorTraceCsv.Export(samples);
            await File.WriteAllTextAsync(dialog.FileName, csv,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            MooringSensorTraceText.Text = $"Exported {samples.Count} sensor snapshots to {dialog.FileName}.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or ArgumentException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            MooringSensorTraceText.Text = $"Sensor trace export failed: {exception.Message}";
        }
    }

    private static bool Fresh(DateTimeOffset timestamp, DateTimeOffset now, TimeSpan maximumAge)
    {
        var age = now - timestamp;
        return age >= TimeSpan.FromSeconds(-2) && age <= maximumAge;
    }

    private async ValueTask HandleNmeaLineAsync(NmeaReceivedLine line, bool record = true)
    {
        _nmeaDiagnostics.Observe(line);
        var activeWriter = record ? _recordingWriter : null;
        if (activeWriter is not null)
        {
            try
            {
                await activeWriter.WriteAsync(line);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                if (ReferenceEquals(_recordingWriter, activeWriter))
                    _recordingWriter = null;
                try { await activeWriter.DisposeAsync(); }
                catch (Exception) { }
                await Dispatcher.InvokeAsync(() =>
                    RecordingStatusText.Text = $"Recording stopped after a write error: {exception.Message}");
            }
        }
        var navigation = _navigationProcessors.GetOrAdd(line.SourceId, _ => new NmeaNavigationProcessor());
        if (Nmea0183Parser.TryParse(line.Line, out var sentence, out _, line.SourceId, line.ReceivedAt) &&
            sentence is not null)
            navigation.Process(sentence);

        var ais = _aisProcessors.GetOrAdd(line.SourceId, _ => new AisNmeaProcessor());
        var aisResult = ais.ProcessLine(line.Line, line.SourceId, line.ReceivedAt);
        if (aisResult.DecodedMessage is not null)
            _aisTargets.Apply(aisResult.DecodedMessage);

        await Dispatcher.InvokeAsync(() =>
        {
            if (_navigationProcessors.TryGetValue(line.SourceId, out var processor))
            {
                var state = processor.Snapshot;
                OwnShipDataText.Text = state.HasUsablePosition
                    ? $"Own ship · {state.LatitudeDegrees!.Value:F5}, {state.LongitudeDegrees!.Value:F5} · " +
                      $"SOG {(state.SpeedOverGroundKnots?.Value.ToString("F1", CultureInfo.InvariantCulture) ?? "—")} kn · " +
                      $"COG {(state.CourseOverGroundDegrees?.Value.ToString("F1", CultureInfo.InvariantCulture) ?? "—")}°"
                    : $"Own ship: no valid position from {line.SourceId}.";
            }
            RefreshAisPanel();
            RenderOwnShipMotionOverlay();
            RenderMarinersOverlay();
            RenderMooringOverlay();
            RefreshRouteNavigation();
            RefreshMooringAdvisory();
            NmeaStatusText.Text = $"Last data: {line.SourceId} · {line.ReceivedAt:HH:mm:ss} · {_nmeaDiagnostics.GetSnapshot(line.ReceivedAt, TimeSpan.FromSeconds(10)).Sum(item => item.TotalLines)} lines";
        });
    }

    private async ValueTask HandleNmeaStatusAsync(NmeaConnectionStatus status)
    {
        await Dispatcher.InvokeAsync(() =>
        {
            NmeaStatusText.Text = $"{status.State} · {status.Detail}";
        });
    }

    private void StartRouteDrawing_Click(object sender, RoutedEventArgs e)
    {
        if (_routeSaving) return;
        if (!HasConfiguredRasterLayer() &&
            !_layers.Any(layer => layer.Kind == ChartLayerKind.Enc && layer.IsVisible))
        {
            RouteDrawingStatusText.Text = "Load or enable a chart layer before drawing a route.";
            return;
        }

        _draftRouteWaypoints.Clear();
        _vrmEblPlacing = false;
        _routeDrawing = true;
        RouteDrawingStatusText.Text = "Route drawing active · click the chart to add the first waypoint.";
        RenderRouteDraftOverlay();
    }

    private void UndoRouteWaypoint_Click(object sender, RoutedEventArgs e)
    {
        if (_draftRouteWaypoints.Count == 0)
            return;
        _draftRouteWaypoints.RemoveAt(_draftRouteWaypoints.Count - 1);
        RouteDrawingStatusText.Text = $"{_draftRouteWaypoints.Count} waypoint(s) in draft route.";
        RenderRouteDraftOverlay();
    }

    private async void SaveDrawnRoute_Click(object sender, RoutedEventArgs e)
    {
        if (_routeSaving) return;
        if (_draftRouteWaypoints.Count < 2)
        {
            RouteDrawingStatusText.Text = "Add at least two chart waypoints before saving.";
            return;
        }
        var name = NewRouteNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            RouteDrawingStatusText.Text = "Enter a route name before saving.";
            return;
        }

        _routeSaving = true;
        _routeDrawing = false;
        try
        {
            var route = new RoutePlan(Guid.NewGuid().ToString("N"), name, _draftRouteWaypoints.ToArray());
            var savedPath = await _routeLibraryStore.AddAsync(route);
            _routeFilePaths[route.Id] = savedPath;
            _routes.Add(route);
            RouteListBox.ItemsSource = null;
            RouteListBox.ItemsSource = _routes.ToArray();
            RouteListBox.SelectedItem = route;
            _routeSaving = false;
            _routeDrawing = false;
            _draftRouteWaypoints.Clear();
            RouteDrawingStatusText.Text = $"Saved '{route.Name}' · {route.Waypoints.Count} waypoints · {route.TotalDistanceNauticalMiles:F1} NM.";
            RenderRouteDraftOverlay();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            _routeSaving = false;
            _routeDrawing = true;
            RouteDrawingStatusText.Text = $"Route could not be saved: {exception.Message} · Draft retained for retry.";
        }
    }

    private void RenderRouteDraftOverlay()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is FrameworkElement element &&
                Equals(element.Tag, "route-draft"))
                ChartCanvas.Children.RemoveAt(index);

        if (_draftRouteWaypoints.Count == 0 || ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1)
            return;

        var points = _draftRouteWaypoints.Select(item => GeoToCanvasPoint(item.Position)).ToArray();
        if (points.Length > 1)
        {
            var line = new System.Windows.Shapes.Polyline
            {
                Points = new PointCollection(points),
                Stroke = Brushes.Cyan,
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 6, 3 },
                Tag = "route-draft",
                IsHitTestVisible = false
            };
            Panel.SetZIndex(line, 4500);
            ChartCanvas.Children.Add(line);
        }

        for (var index = 0; index < points.Length; index++)
        {
            var marker = new System.Windows.Shapes.Ellipse
            {
                Width = 12,
                Height = 12,
                Fill = Brushes.Cyan,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                Tag = "route-draft",
                IsHitTestVisible = false
            };
            Canvas.SetLeft(marker, points[index].X - 6);
            Canvas.SetTop(marker, points[index].Y - 6);
            Panel.SetZIndex(marker, 4501);
            ChartCanvas.Children.Add(marker);

            var label = new TextBlock
            {
                Text = _draftRouteWaypoints[index].Name,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromArgb(190, 8, 28, 36)),
                FontSize = 9,
                Padding = new Thickness(3, 1, 3, 1),
                Tag = "route-draft",
                IsHitTestVisible = false
            };
            Canvas.SetLeft(label, points[index].X + 7);
            Canvas.SetTop(label, points[index].Y - 8);
            Panel.SetZIndex(label, 4502);
            ChartCanvas.Children.Add(label);
        }
    }

    private async void ImportGpxRoutes_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import GPX routes",
            Filter = "GPX files (*.gpx)|*.gpx|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var imported = new List<RoutePlan>();
            foreach (var path in dialog.FileNames)
                imported.AddRange(await GpxRouteStore.ReadRoutesAsync(path));

            foreach (var importedRoute in imported)
            {
                var route = new RoutePlan(Guid.NewGuid().ToString("N"),
                    importedRoute.Name, importedRoute.Waypoints);
                var savedPath = await _routeLibraryStore.AddAsync(route);
                _routes.Add(route);
                _routeFilePaths[route.Id] = savedPath;
            }
            RouteListBox.ItemsSource = null;
            RouteListBox.ItemsSource = _routes.ToArray();
            if (imported.Count > 0)
                RouteListBox.SelectedItem = imported[0];
            RouteSummaryText.Text = $"Imported {imported.Count} route(s). Review route geometry and source data before any operational use.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or System.Xml.XmlException)
        {
            ChartMessage.Text = $"GPX import failed: {exception.Message}";
        }
    }

    private void RouteListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selectedRoute = RouteListBox.SelectedItem as RoutePlan;
        if (_selectedRoute is null)
        {
            RouteSummaryText.Text = "No route selected.";
            RouteLegBox.ItemsSource = null;
            RouteWaypointListBox.ItemsSource = null;
            RouteWaypointNameBox.Text = string.Empty;
            _activeRouteLegIndex = 0;
        }
        else
        {
            RouteSummaryText.Text = $"{_selectedRoute.Waypoints.Count} waypoints · {_selectedRoute.TotalDistanceNauticalMiles:F1} NM planned distance";
            RouteWaypointListBox.ItemsSource = _selectedRoute.Waypoints;
            RouteWaypointListBox.SelectedIndex = 0;
            RouteWaypointNameBox.Text = _selectedRoute.Waypoints[0].Name;
            RouteLegBox.ItemsSource = Enumerable.Range(0, _selectedRoute.LegCount).Select(index =>
                $"Leg {index + 1}: {_selectedRoute.Waypoints[index].Name} → {_selectedRoute.Waypoints[index + 1].Name}").ToArray();
            RouteLegBox.SelectedIndex = 0;
            _activeRouteLegIndex = 0;
        }
        RenderSelectedRouteOverlay();
        RefreshRouteNavigation();
    }

    private void RouteWaypointListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RouteWaypointListBox.SelectedItem is RouteWaypoint waypoint)
            RouteWaypointNameBox.Text = waypoint.Name;
    }

    private async void RenameRouteWaypoint_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRoute is null || RouteWaypointListBox.SelectedIndex < 0)
            return;
        var name = RouteWaypointNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            RouteDrawingStatusText.Text = "Waypoint name cannot be empty.";
            return;
        }

        var index = RouteWaypointListBox.SelectedIndex;
        var waypoints = _selectedRoute.Waypoints.ToArray();
        var selectedWaypoint = waypoints[index];
        waypoints[index] = new RouteWaypoint(selectedWaypoint.Id, name, selectedWaypoint.Position);
        await SaveRouteWaypointChangesAsync(waypoints, index);
    }

    private async void MoveRouteWaypointUp_Click(object sender, RoutedEventArgs e) =>
        await MoveRouteWaypointAsync(-1);

    private async void MoveRouteWaypointDown_Click(object sender, RoutedEventArgs e) =>
        await MoveRouteWaypointAsync(1);

    private async Task MoveRouteWaypointAsync(int offset)
    {
        if (_selectedRoute is null || RouteWaypointListBox.SelectedIndex < 0)
            return;
        var index = RouteWaypointListBox.SelectedIndex;
        var destination = index + offset;
        if (destination < 0 || destination >= _selectedRoute.Waypoints.Count)
            return;
        var waypoints = _selectedRoute.Waypoints.ToArray();
        (waypoints[index], waypoints[destination]) = (waypoints[destination], waypoints[index]);
        await SaveRouteWaypointChangesAsync(waypoints, destination);
    }

    private async void RemoveRouteWaypoint_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRoute is null || RouteWaypointListBox.SelectedIndex < 0)
            return;
        if (_selectedRoute.Waypoints.Count <= 2)
        {
            RouteDrawingStatusText.Text = "A route must retain at least two waypoints.";
            return;
        }
        var index = RouteWaypointListBox.SelectedIndex;
        var waypoints = _selectedRoute.Waypoints.Where((_, itemIndex) => itemIndex != index).ToArray();
        await SaveRouteWaypointChangesAsync(waypoints, Math.Min(index, waypoints.Length - 1));
    }

    private async Task SaveRouteWaypointChangesAsync(
        IReadOnlyList<RouteWaypoint> waypoints,
        int selectedIndex)
    {
        if (_routeSaving) return;
        if (_selectedRoute is null ||
            !_routeFilePaths.TryGetValue(_selectedRoute.Id, out var filePath))
        {
            RouteDrawingStatusText.Text = "The selected route is not linked to a saved library file.";
            return;
        }

        _routeSaving = true;
        try
        {
            var updated = new RoutePlan(_selectedRoute.Id, _selectedRoute.Name, waypoints);
            await _routeLibraryStore.UpdateAsync(filePath, updated);
            var routeIndex = _routes.FindIndex(item => item.Id == updated.Id);
            if (routeIndex >= 0)
                _routes[routeIndex] = updated;
            _selectedRoute = updated;
            RouteListBox.ItemsSource = null;
            RouteListBox.ItemsSource = _routes.ToArray();
            RouteListBox.SelectedItem = updated;
            RouteWaypointListBox.ItemsSource = updated.Waypoints;
            RouteWaypointListBox.SelectedIndex = Math.Clamp(selectedIndex, 0, updated.Waypoints.Count - 1);
            RouteWaypointNameBox.Text = updated.Waypoints[RouteWaypointListBox.SelectedIndex].Name;
            RouteDrawingStatusText.Text = $"Saved waypoint changes · {updated.Waypoints.Count} waypoints · {updated.TotalDistanceNauticalMiles:F1} NM.";
            RenderSelectedRouteOverlay();
            RefreshRouteNavigation();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException)
        {
            var previousRoute = _selectedRoute;
            if (previousRoute is not null)
            {
                var routeIndex = _routes.FindIndex(item => item.Id == previousRoute.Id);
                if (routeIndex >= 0)
                    _routes[routeIndex] = previousRoute;
                RouteListBox.ItemsSource = null;
                RouteListBox.ItemsSource = _routes.ToArray();
                RouteListBox.SelectedItem = previousRoute;
                RouteWaypointListBox.ItemsSource = previousRoute.Waypoints;
                RouteWaypointListBox.SelectedIndex = Math.Clamp(selectedIndex, 0, previousRoute.Waypoints.Count - 1);
                RouteWaypointNameBox.Text = previousRoute.Waypoints[RouteWaypointListBox.SelectedIndex].Name;
                RenderSelectedRouteOverlay();
                RefreshRouteNavigation();
            }
            RouteDrawingStatusText.Text = $"Waypoint changes could not be saved: {exception.Message}";
        }
        finally
        {
            _routeSaving = false;
        }
    }

    private async void DeleteSelectedRoute_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRoute is null)
        {
            ChartMessage.Text = "Select a route before deleting.";
            return;
        }
        if (!_routeFilePaths.TryGetValue(_selectedRoute.Id, out var filePath))
        {
            ChartMessage.Text = "The selected route is not linked to a saved library file.";
            return;
        }

        var confirmation = MessageBox.Show(this,
            $"Delete the saved route '{_selectedRoute.Name}'? This removes its local GPX library file.",
            "Delete saved route", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirmation != MessageBoxResult.Yes)
            return;

        var routeId = _selectedRoute.Id;
        try
        {
            await _routeLibraryStore.DeleteAsync(filePath);
            _routeFilePaths.Remove(routeId);
            _routes.RemoveAll(item => item.Id == routeId);
            _selectedRoute = null;
            RouteListBox.ItemsSource = null;
            RouteListBox.ItemsSource = _routes.ToArray();
            RouteWaypointListBox.ItemsSource = null;
            RouteWaypointNameBox.Text = string.Empty;
            RouteLegBox.ItemsSource = null;
            RouteSummaryText.Text = "No route selected.";
            RouteProgressText.Text = "Route monitoring unavailable · no route selected.";
            RouteDrawingStatusText.Text = "Saved route deleted.";
            RenderSelectedRouteOverlay();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChartMessage.Text = $"Route deletion failed: {exception.Message}";
        }
    }

    private async void ExportSelectedRoute_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedRoute is null)
        {
            ChartMessage.Text = "Select a route before exporting.";
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = "Export selected GPX route",
            Filter = "GPX files (*.gpx)|*.gpx",
            DefaultExt = ".gpx",
            AddExtension = true,
            FileName = string.Join("_", _selectedRoute.Name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries))
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            await GpxRouteStore.WriteRouteAsync(dialog.FileName, _selectedRoute);
            ChartMessage.Text = $"Exported route '{_selectedRoute.Name}' to GPX.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChartMessage.Text = $"GPX export failed: {exception.Message}";
        }
    }

    private void RouteLegBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (RouteLegBox.SelectedIndex >= 0)
        {
            _activeRouteLegIndex = RouteLegBox.SelectedIndex;
            RefreshRouteNavigation();
        }
    }

    private void RefreshRouteNavigation()
    {
        if (_selectedRoute is null)
        {
            RouteProgressText.Text = "Route monitoring unavailable · no route selected.";
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var state = _navigationProcessors.Values
            .Select(item => item.Snapshot)
            .FirstOrDefault(item => item.HasUsablePosition &&
                item.LatitudeDegrees?.IsUsable == true && item.LongitudeDegrees?.IsUsable == true &&
                now - item.LatitudeDegrees.ReceivedAt <= TimeSpan.FromSeconds(15) &&
                now - item.LongitudeDegrees.ReceivedAt <= TimeSpan.FromSeconds(15));
        if (state is null || !state.HasUsablePosition)
        {
            RouteProgressText.Text = "Route monitoring unavailable · own-ship position missing.";
            return;
        }

        var position = new GeoPosition(state.LatitudeDegrees!.Value, state.LongitudeDegrees!.Value);
        try
        {
            var result = RouteNavigation.Calculate(_selectedRoute, _activeRouteLegIndex,
                position, state.SpeedOverGroundKnots, DateTimeOffset.UtcNow,
                TimeSpan.FromSeconds(15));
            RouteProgressText.Text =
                $"BRG {result.LegBearingTrueDegrees:F1}° · WP {result.DistanceToWaypointNauticalMiles:F1} NM · " +
                $"XTE {result.CrossTrackErrorNauticalMiles:+0.00;-0.00;0.00} NM · Remaining {result.RemainingRouteDistanceNauticalMiles:F1} NM · " +
                (result.EstimatedArrivalAt is { } eta
                    ? $"ETA {eta.ToLocalTime():HH:mm}"
                    : "ETA unavailable · fresh valid SOG required");
        }
        catch (ArgumentOutOfRangeException exception)
        {
            RouteProgressText.Text = $"Route monitoring unavailable · {exception.Message}";
        }
    }

    private void RenderSelectedRouteOverlay()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is System.Windows.Shapes.Shape shape &&
                (Equals(shape.Tag, "route-overlay") ||
                 shape.Tag is string tag && tag.StartsWith("route-waypoint-marker:", StringComparison.Ordinal)))
                ChartCanvas.Children.RemoveAt(index);

        if (_selectedRoute is null || ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1)
            return;

        var tileSize = 256;
        var centerPixel = WebMercatorProjection.Project(_center, _zoom, tileSize);
        var topLeftX = centerPixel.X - ChartCanvas.ActualWidth / 2;
        var topLeftY = centerPixel.Y - ChartCanvas.ActualHeight / 2;
        var points = new PointCollection();
        foreach (var waypoint in _selectedRoute.Waypoints)
        {
            var pixel = WebMercatorProjection.Project(waypoint.Position, _zoom, tileSize);
            var x = pixel.X - topLeftX;
            var y = pixel.Y - topLeftY;
            if (double.IsFinite(x) && double.IsFinite(y))
                points.Add(new Point(x, y));
        }
        if (points.Count < 2) return;

        var line = new System.Windows.Shapes.Polyline
        {
            Points = points,
            Stroke = Brushes.Gold,
            StrokeThickness = 2.5,
            StrokeLineJoin = PenLineJoin.Round,
            Opacity = 0.95,
            IsHitTestVisible = false,
            Tag = "route-overlay"
        };
        Panel.SetZIndex(line, int.MaxValue - 1);
        ChartCanvas.Children.Add(line);

        for (var index = 0; index < points.Count; index++)
        {
            var marker = new System.Windows.Shapes.Ellipse
            {
                Width = index == 0 || index == points.Count - 1 ? 11 : 8,
                Height = index == 0 || index == points.Count - 1 ? 11 : 8,
                Fill = index == 0 ? Brushes.LightGreen : index == points.Count - 1 ? Brushes.Orange : Brushes.White,
                Stroke = Brushes.Black,
                StrokeThickness = 1,
                IsHitTestVisible = true,
                Tag = $"route-waypoint-marker:{index}"
            };
            Canvas.SetLeft(marker, points[index].X - marker.Width / 2);
            Canvas.SetTop(marker, points[index].Y - marker.Height / 2);
            Panel.SetZIndex(marker, int.MaxValue);
            ChartCanvas.Children.Add(marker);
        }
    }

    private async void AddOnlineLayer_Click(object sender, RoutedEventArgs e)
    {
        var urlTemplate = UrlTemplateBox.Text.Trim();
        var yOrigin = (YOriginBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "BottomLeft"
            ? TileYOrigin.BottomLeft : TileYOrigin.TopLeft;
        var sourceId = CreateTileSourceId(urlTemplate, yOrigin, 256);
        var name = SourceNameBox.Text.Trim();
        var attribution = AttributionBox.Text.Trim();
        var candidate = new TileSourceDefinition(sourceId, name, urlTemplate, attribution, 0, 22, 256, yOrigin);
        var errors = candidate.Validate();
        if (errors.Count > 0)
        {
            SetSourceError(string.Join(Environment.NewLine, errors));
            return;
        }

        var layerId = "raster-" + Guid.NewGuid().ToString("N");
        var layer = new ChartLayer(layerId, candidate.Name, ChartLayerKind.RasterTiles,
            true, 1.0, _layers.Count == 0 ? 0 : _layers.Max(item => item.ZIndex) + 1,
            candidate.Attribution);
        _layers.Add(layer);
        _layerSources.Add(new ChartLayerSourceSettings(layer, onlineTileSource: candidate));
        RefreshLayerPanel();
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private async void AddOfflineLayer_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Add offline MBTiles raster overlay",
            Filter = "MBTiles databases (*.mbtiles)|*.mbtiles|SQLite databases (*.sqlite;*.db)|*.sqlite;*.db|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        MbTilesReader? candidate = null;
        try
        {
            candidate = await Task.Run(() => MbTilesReader.Open(dialog.FileName));
            var metadata = candidate.Metadata;
            if (!metadata.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                throw new MbTilesException("Vector PBF/MVT rendering is not implemented; only raster MBTiles overlays can be added.");

            var layerId = "mbtiles-" + Guid.NewGuid().ToString("N");
            var layer = new ChartLayer(layerId, metadata.Name, ChartLayerKind.RasterTiles,
                true, 1.0, _layers.Count == 0 ? 0 : _layers.Max(item => item.ZIndex) + 1,
                metadata.Attribution);
            _layers.Add(layer);
            _layerSources.Add(new ChartLayerSourceSettings(layer,
                offlineMbTilesPath: Path.GetFullPath(dialog.FileName)));
            _layerReaders[layerId] = candidate;
            candidate = null;
            RefreshLayerPanel();
            await SaveSettingsAsync();
            await RenderVisibleTilesAsync();
        }
        catch (Exception exception) when (exception is MbTilesException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChartMessage.Text = $"Could not add offline MBTiles layer: {exception.Message}";
        }
        finally
        {
            candidate?.Dispose();
        }
    }

    private async void RemoveLayer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string layerId } || layerId == "base-raster")
            return;

        _layers.RemoveAll(layer => layer.Id == layerId);
        _encDatasets.Remove(layerId);
        _layerSources.RemoveAll(source => source.Layer.Id == layerId);
        if (_layerReaders.Remove(layerId, out var reader))
            RetireReader(reader);
        RefreshLayerPanel();
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private async void OpenMbTiles_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open offline MBTiles chart",
            Filter = "MBTiles databases (*.mbtiles)|*.mbtiles|SQLite databases (*.sqlite;*.db)|*.sqlite;*.db|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = false
        };
        if (dialog.ShowDialog(this) != true)
            return;

        try
        {
            var candidate = MbTilesReader.Open(dialog.FileName);
            var metadata = candidate.Metadata;
            if (!metadata.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                candidate.Dispose();
                throw new MbTilesException("This MBTiles file contains vector tiles. PBF/MVT rendering is not implemented yet; only raster PNG/JPEG/WebP tiles can be displayed.");
            }
            RetireReader(_mbTilesReader);
            _source = null;
            _offlineMbTilesPath = Path.GetFullPath(dialog.FileName);
            _mbTilesReader = candidate;
            _layerReaders["base-raster"] = candidate;
            EnsureBaseLayer(metadata.Name, metadata.Attribution);
            _layerSources.RemoveAll(item => item.Layer.Id == "base-raster");
            _layerSources.Add(new ChartLayerSourceSettings(_layers.First(layer => layer.Id == "base-raster"),
                offlineMbTilesPath: _offlineMbTilesPath));
            RefreshLayerPanel();
            _zoom = GetZoomRange().Clamp(_zoom);
            SourceNameBox.Text = metadata.Name;
            AttributionBox.Text = metadata.Attribution;
            AttributionText.Text = metadata.Attribution;
            SourceStatusText.Text = $"Offline MBTiles · {metadata.Name}\n{metadata.Format.ToUpperInvariant()} · {metadata.Scheme} · Zoom {metadata.MinimumZoom}–{metadata.MaximumZoom}\n{dialog.FileName}";
            ConnectionStatus.Text = "OFFLINE MBTILES OPEN";
            ConnectionIndicator.Fill = System.Windows.Media.Brushes.SeaGreen;
            EmptyState.Visibility = Visibility.Collapsed;

            if (metadata.CenterLatitude is double latitude && metadata.CenterLongitude is double longitude)
                _center = new GeoPosition(latitude, longitude);
            if (metadata.CenterZoom is int centerZoom)
                _zoom = Math.Clamp(centerZoom, metadata.MinimumZoom, metadata.MaximumZoom);
            else
                _zoom = Math.Clamp(_zoom, metadata.MinimumZoom, metadata.MaximumZoom);

            UpdateCenterFields();
            UpdateZoomLabel();
            await SaveSettingsAsync();
            await RenderVisibleTilesAsync();
        }
        catch (Exception exception) when (exception is MbTilesException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChartMessage.Text = $"Could not open MBTiles: {exception.Message}";
            ConnectionStatus.Text = "MBTILES OPEN ERROR";
            ConnectionIndicator.Fill = System.Windows.Media.Brushes.DarkOrange;
        }
    }

    private async void GoToView_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(LatitudeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude) ||
            !double.TryParse(LongitudeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude) ||
            !int.TryParse(ZoomBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var zoom))
        {
            ChartMessage.Text = "Enter valid numeric latitude, longitude and zoom values.";
            return;
        }

        try
        {
            _center = new GeoPosition(latitude, longitude);
            if (zoom is < 0 or > WebMercatorProjection.MaximumTileZoom)
                throw new ArgumentOutOfRangeException(nameof(zoom));
            var range = GetZoomRange();
            _zoom = range.Clamp(zoom);
            if (_zoom != zoom)
                ChartMessage.Text = $"Requested zoom {zoom} is outside the active chart range ({range.Minimum}–{range.Maximum}); using {_zoom}.";
            UpdateZoomLabel();
            await SaveSettingsAsync();
            await RenderVisibleTilesAsync();
        }
        catch (ArgumentOutOfRangeException)
        {
            ChartMessage.Text = "Latitude must be −90..90, longitude −180..180 and zoom 0..22.";
        }
    }

    private async void ZoomIn_Click(object sender, RoutedEventArgs e)
    {
        _zoom = GetZoomRange().Clamp(_zoom + 1);
        UpdateZoomLabel();
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private async void ZoomOut_Click(object sender, RoutedEventArgs e)
    {
        _zoom = GetZoomRange().Clamp(_zoom - 1);
        UpdateZoomLabel();
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private void ChartCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_routeSaving)
        {
            e.Handled = true;
            return;
        }

        if (_routeDrawing)
        {
            var position = CanvasPointToGeo(e.GetPosition(ChartCanvas));
            var waypoint = new RouteWaypoint(Guid.NewGuid().ToString("N"),
                $"WP {_draftRouteWaypoints.Count + 1:00}", position);
            _draftRouteWaypoints.Add(waypoint);
            RouteDrawingStatusText.Text = $"{_draftRouteWaypoints.Count} waypoint(s) added · click chart to continue, Undo to remove the last point.";
            RenderRouteDraftOverlay();
            e.Handled = true;
            return;
        }

        if (_selectedRoute is not null &&
            e.OriginalSource is FrameworkElement source &&
            source.Tag is string markerTag &&
            markerTag.StartsWith("route-waypoint-marker:", StringComparison.Ordinal) &&
            int.TryParse(markerTag.AsSpan("route-waypoint-marker:".Length), out var waypointIndex) &&
            waypointIndex >= 0 && waypointIndex < _selectedRoute.Waypoints.Count)
        {
            _routeBeforeDrag = _selectedRoute;
            _routeWaypointDragIndex = waypointIndex;
            _routeWaypointDragMoved = false;
            ChartCanvas.CaptureMouse();
            ChartCanvas.Cursor = Cursors.Hand;
            e.Handled = true;
            return;
        }

        if (_vrmEblPlacing)
        {
            var position = CanvasPointToGeo(e.GetPosition(ChartCanvas));
            if (_vrmEblOrigin is null)
            {
                _vrmEblOrigin = position;
                _vrmEblTarget = position;
                ChartMessage.Text = "VRM / EBL: origin set · move the pointer and click to set range and bearing.";
            }
            else
            {
                _vrmEblTarget = position;
                _vrmEblPlacing = false;
                UpdateVrmEblSummary();
            }
            RenderMarinersOverlay();
            RenderMooringOverlay();
            e.Handled = true;
            return;
        }

        if (!HasConfiguredRasterLayer() && !_layers.Any(layer => layer.Kind == ChartLayerKind.Enc && layer.IsVisible))
            return;
        _dragOrigin = e.GetPosition(ChartCanvas);
        _dragCenter = _center;
        ChartCanvas.CaptureMouse();
        ChartCanvas.Cursor = Cursors.SizeAll;
    }

    private async void ChartCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_routeWaypointDragIndex is { } waypointIndex)
        {
            var original = _routeBeforeDrag;
            var draft = _selectedRoute;
            var moved = _routeWaypointDragMoved;
            _routeWaypointDragIndex = null;
            _routeBeforeDrag = null;
            _routeWaypointDragMoved = false;
            ChartCanvas.ReleaseMouseCapture();
            ChartCanvas.Cursor = Cursors.Arrow;
            if (original is not null)
            {
                _selectedRoute = original;
                if (moved && draft is not null)
                    await SaveRouteWaypointChangesAsync(draft.Waypoints, waypointIndex);
                else
                    RenderSelectedRouteOverlay();
            }
            e.Handled = true;
            return;
        }

        if (_dragOrigin is null) return;
        _dragOrigin = null;
        ChartCanvas.ReleaseMouseCapture();
        ChartCanvas.Cursor = Cursors.Arrow;
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }

    private void ChartCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (_routeWaypointDragIndex is { } waypointIndex && _routeBeforeDrag is { } original)
        {
            var position = CanvasPointToGeo(e.GetPosition(ChartCanvas));
            var previous = original.Waypoints[waypointIndex];
            if (NavigationMath.DistanceNauticalMiles(previous.Position, position) > 0.0001)
            {
                var waypoints = original.Waypoints.ToArray();
                waypoints[waypointIndex] = new RouteWaypoint(previous.Id, previous.Name, position);
                _selectedRoute = new RoutePlan(original.Id, original.Name, waypoints);
                _routeWaypointDragMoved = true;
                RenderSelectedRouteOverlay();
            }
            return;
        }

        if (_vrmEblPlacing && _vrmEblOrigin is not null)
        {
            _vrmEblTarget = CanvasPointToGeo(e.GetPosition(ChartCanvas));
            RenderMarinersOverlay();
            RenderMooringOverlay();
            return;
        }

        if (_dragOrigin is not Point origin || e.LeftButton != MouseButtonState.Pressed) return;
        var delta = e.GetPosition(ChartCanvas) - origin;
        var centerPixel = WebMercatorProjection.Project(_dragCenter, _zoom);
        _center = WebMercatorProjection.Unproject(
            new MapPoint(centerPixel.X - delta.X, centerPixel.Y - delta.Y), _zoom);
        UpdateCenterFields();
        RenderVisibleTiles();
    }

    private async void ChartCanvas_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!HasConfiguredRasterLayer() || ChartCanvas.ActualWidth <= 0 || ChartCanvas.ActualHeight <= 0) return;
        var anchor = e.GetPosition(ChartCanvas);
        var oldCenterPixel = WebMercatorProjection.Project(_center, _zoom);
        var anchorGeo = WebMercatorProjection.Unproject(
            new MapPoint(oldCenterPixel.X + anchor.X - ChartCanvas.ActualWidth / 2,
                oldCenterPixel.Y + anchor.Y - ChartCanvas.ActualHeight / 2), _zoom);
        var nextZoom = GetZoomRange().Clamp(_zoom + (e.Delta > 0 ? 1 : -1));
        if (nextZoom == _zoom) return;
        var anchorAtNewZoom = WebMercatorProjection.Project(anchorGeo, nextZoom);
        _zoom = nextZoom;
        _center = WebMercatorProjection.Unproject(
            new MapPoint(anchorAtNewZoom.X - anchor.X + ChartCanvas.ActualWidth / 2,
                anchorAtNewZoom.Y - anchor.Y + ChartCanvas.ActualHeight / 2), _zoom);
        UpdateZoomLabel();
        UpdateCenterFields();
        await SaveSettingsAsync();
        await RenderVisibleTilesAsync();
    }


    private async Task RestoreOfflineMbTilesAsync(string savedPath)
    {
        try
        {
            var fullPath = Path.GetFullPath(savedPath);
            if (!File.Exists(fullPath))
            {
                _offlineMbTilesPath = fullPath;
                SourceStatusText.Text = $"Saved offline chart is unavailable. File not found:\n{fullPath}";
                ChartMessage.Text = "The saved MBTiles file is missing. Select the file again to restore offline charts.";
                ConnectionStatus.Text = "OFFLINE CHART MISSING";
                ConnectionIndicator.Fill = System.Windows.Media.Brushes.DarkOrange;
                EmptyState.Visibility = Visibility.Visible;
                return;
            }

            var candidate = MbTilesReader.Open(fullPath);
            if (!candidate.Metadata.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                candidate.Dispose();
                throw new MbTilesException("The saved file contains vector tiles; PBF/MVT rendering is not implemented.");
            }

            RetireReader(_mbTilesReader);
            _mbTilesReader = candidate;
            _layerReaders["base-raster"] = candidate;
            _offlineMbTilesPath = fullPath;
            EnsureBaseLayer(candidate.Metadata.Name, candidate.Metadata.Attribution);
            RefreshLayerPanel();
            var metadata = candidate.Metadata;
            SourceNameBox.Text = metadata.Name;
            AttributionBox.Text = metadata.Attribution;
            AttributionText.Text = metadata.Attribution;
            SourceStatusText.Text = $"Restored offline MBTiles · {metadata.Name}\n{metadata.Format.ToUpperInvariant()} · {metadata.Scheme} · Zoom {metadata.MinimumZoom}–{metadata.MaximumZoom}\n{fullPath}";
            ConnectionStatus.Text = "OFFLINE MBTILES RESTORED";
            ConnectionIndicator.Fill = System.Windows.Media.Brushes.SeaGreen;
            EmptyState.Visibility = Visibility.Collapsed;
            _zoom = GetZoomRange().Clamp(_zoom);
        }
        catch (Exception exception) when (exception is MbTilesException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            _offlineMbTilesPath = savedPath;
            SourceStatusText.Text = $"Saved offline chart could not be opened: {exception.Message}\n{savedPath}";
            ChartMessage.Text = "Offline chart restore failed. The saved path is retained; choose a valid MBTiles file to recover.";
            ConnectionStatus.Text = "OFFLINE CHART RESTORE ERROR";
            ConnectionIndicator.Fill = System.Windows.Media.Brushes.DarkOrange;
            EmptyState.Visibility = Visibility.Visible;
        }
        UpdateCenterFields();
        UpdateZoomLabel();
        await Task.CompletedTask;
    }

    private bool HasConfiguredRasterLayer() =>
        _layers.Any(layer => layer.Kind == ChartLayerKind.RasterTiles && layer.IsVisible &&
            _layerSources.Any(source => source.Layer.Id == layer.Id));

    private async Task RestoreConfiguredLayerReadersAsync()
    {
        foreach (var source in _layerSources)
        {
            if (string.IsNullOrWhiteSpace(source.OfflineMbTilesPath))
                continue;

            var layer = _layers.FirstOrDefault(item => item.Id == source.Layer.Id);
            if (layer is null)
                continue;

            if (string.Equals(layer.Id, "base-raster", StringComparison.Ordinal) && _mbTilesReader is not null)
            {
                _layerReaders[layer.Id] = _mbTilesReader;
                continue;
            }

            try
            {
                var fullPath = Path.GetFullPath(source.OfflineMbTilesPath);
                if (!File.Exists(fullPath))
                    throw new FileNotFoundException("Offline MBTiles file was not found.", fullPath);

                var reader = await Task.Run(() => MbTilesReader.Open(fullPath));
                if (!reader.Metadata.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                {
                    reader.Dispose();
                    throw new MbTilesException("Vector PBF/MVT rendering is not implemented; this layer requires raster MBTiles.");
                }
                if (_layerReaders.Remove(layer.Id, out var previous))
                    RetireReader(previous);
                _layerReaders[layer.Id] = reader;
            }
            catch (Exception exception) when (exception is MbTilesException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                SourceStatusText.Text = $"Layer '{layer.Name}' could not be restored: {exception.Message}";
            }
        }
    }

    private static void RetireReader(MbTilesReader? reader)
    {
        // MBTilesReader serializes ReadTile and Dispose on the same lock. An
        // in-flight read completes before close; a later read reports disposed.
        reader?.Dispose();
    }

    private ChartZoomRange GetZoomRange()
    {
        if (_mbTilesReader is not null)
            return new ChartZoomRange(_mbTilesReader.Metadata.MinimumZoom, _mbTilesReader.Metadata.MaximumZoom);
        if (_source is not null)
            return new ChartZoomRange(_source.MinimumZoom, _source.MaximumZoom);
        return new ChartZoomRange(0, WebMercatorProjection.MaximumTileZoom);
    }

    private static string CreateTileSourceId(string urlTemplate, TileYOrigin yOrigin, int tileSize)
    {
        var identity = $"{urlTemplate.Trim()}|{yOrigin}|{tileSize}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
    }

    private void EnsureBaseLayer(string? name = null, string? attribution = null)
    {
        var existingIndex = _layers.FindIndex(layer => layer.Id == "base-raster");
        var current = existingIndex >= 0 ? _layers[existingIndex] : null;
        var replacement = new ChartLayer("base-raster", name ?? current?.Name ?? "Raster base",
            ChartLayerKind.RasterTiles, current?.IsVisible ?? true, current?.Opacity ?? 1.0,
            current?.ZIndex ?? 0, attribution ?? current?.Attribution);
        if (existingIndex >= 0) _layers[existingIndex] = replacement;
        else _layers.Add(replacement);
    }

    private void RefreshLayerPanel()
    {
        LayerPanel.Children.Clear();
        var selectedLayerId = LayerSourceTargetBox.SelectedValue as string;
        LayerSourceTargetBox.ItemsSource = null;
        LayerSourceTargetBox.ItemsSource = _layers.OrderBy(item => item.ZIndex).ThenBy(item => item.Id, StringComparer.Ordinal).ToList();
        if (selectedLayerId is not null && _layers.Any(layer => layer.Id == selectedLayerId))
            LayerSourceTargetBox.SelectedValue = selectedLayerId;
        else if (_layers.Count > 0)
            LayerSourceTargetBox.SelectedIndex = 0;

        foreach (var layer in _layers.OrderBy(item => item.ZIndex).ThenBy(item => item.Id, StringComparer.Ordinal))
        {
            var container = new Border { BorderBrush = System.Windows.Media.Brushes.Gray, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 7, 0, 7), Margin = new Thickness(0, 0, 0, 3) };
            var stack = new StackPanel();
            var header = new DockPanel();
            var visibility = new CheckBox { Content = layer.Name, IsChecked = layer.IsVisible, Foreground = System.Windows.Media.Brushes.White, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, ToolTip = $"{layer.Kind} · Z {layer.ZIndex}" };
            visibility.Checked += (_, _) => UpdateLayer(layer.Id, item => item with { IsVisible = true });
            visibility.Unchecked += (_, _) => UpdateLayer(layer.Id, item => item with { IsVisible = false });
            header.Children.Add(visibility);
            var moveUp = new Button { Content = "↑", Width = 25, Height = 23, Margin = new Thickness(3, 0, 0, 0) };
            var moveDown = new Button { Content = "↓", Width = 25, Height = 23, Margin = new Thickness(3, 0, 0, 0) };
            var remove = new Button { Content = "×", Width = 25, Height = 23, Margin = new Thickness(3, 0, 0, 0), Tag = layer.Id,
                IsEnabled = layer.Id != "base-raster", ToolTip = "Remove layer" };
            moveUp.Click += (_, _) => MoveLayer(layer.Id, -1);
            moveDown.Click += (_, _) => MoveLayer(layer.Id, 1);
            remove.Click += RemoveLayer_Click;
            DockPanel.SetDock(remove, Dock.Right); DockPanel.SetDock(moveDown, Dock.Right); DockPanel.SetDock(moveUp, Dock.Right);
            header.Children.Add(remove); header.Children.Add(moveDown); header.Children.Add(moveUp); stack.Children.Add(header);
            if (layer.Kind is ChartLayerKind.RasterTiles or ChartLayerKind.Enc)
            {
                var opacityRow = new DockPanel { Margin = new Thickness(0, 5, 0, 0) };
                var opacityLabel = new TextBlock
                {
                    Text = $"Opacity {layer.Opacity:P0}",
                    Width = 75,
                    FontSize = 10,
                    Foreground = System.Windows.Media.Brushes.LightGray,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var opacity = new Slider { Minimum = 0, Maximum = 1, Value = layer.Opacity };
                opacity.ValueChanged += (_, args) =>
                {
                    if (args.NewValue == args.OldValue) return;
                    var index = _layers.FindIndex(item => item.Id == layer.Id);
                    if (index < 0) return;
                    _layers[index] = _layers[index] with { Opacity = args.NewValue };
                    opacityLabel.Text = $"Opacity {args.NewValue:P0}";
                    RenderVisibleTiles();
                };
                // Persist once after a pointer drag or keyboard adjustment, not on every slider tick.
                opacity.PreviewMouseLeftButtonUp += async (_, _) => await SaveSettingsAsync();
                opacity.KeyUp += async (_, _) => await SaveSettingsAsync();
                opacityRow.Children.Add(opacityLabel);
                opacityRow.Children.Add(opacity);
                stack.Children.Add(opacityRow);
            }
            if (!string.IsNullOrWhiteSpace(layer.Attribution)) stack.Children.Add(new TextBlock { Text = layer.Attribution, FontSize = 9, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            container.Child = stack; LayerPanel.Children.Add(container);
        }
        if (_layers.Count == 0) LayerPanel.Children.Add(new TextBlock { Text = "No chart layers configured.", FontSize = 10, Foreground = System.Windows.Media.Brushes.Gray });
    }

    private void UpdateLayer(string id, Func<ChartLayer, ChartLayer> update, bool refresh = true)
    {
        var index = _layers.FindIndex(layer => layer.Id == id);
        if (index < 0) return;
        _layers[index] = update(_layers[index]);
        if (refresh) RefreshLayerPanel();
        _ = SaveSettingsAsync(); RenderVisibleTiles();
    }

    private void MoveLayer(string id, int direction)
    {
        var ordered = _layers.OrderBy(layer => layer.ZIndex).ThenBy(layer => layer.Id, StringComparer.Ordinal).ToList();
        var index = ordered.FindIndex(layer => layer.Id == id); var target = index + direction;
        if (index < 0 || target < 0 || target >= ordered.Count) return;
        (ordered[index], ordered[target]) = (ordered[target], ordered[index]);
        for (var i = 0; i < ordered.Count; i++) { var originalIndex = _layers.FindIndex(layer => layer.Id == ordered[i].Id); _layers[originalIndex] = ordered[i] with { ZIndex = i }; }
        RefreshLayerPanel(); _ = SaveSettingsAsync(); RenderVisibleTiles();
    }
    private async Task SaveSettingsAsync()
    {
        try
        {
            await _settingsStore.SaveAsync(new ChartUserSettings
            {
                TileSource = _source,
                OfflineMbTilesPath = _offlineMbTilesPath,
                Layers = _layers.Where(layer => layer.Kind != ChartLayerKind.Enc).OrderBy(layer => layer.ZIndex).ToArray(),
                LayerSources = _layerSources
                    .Select(source => source with
                    {
                        Layer = _layers.FirstOrDefault(layer => layer.Id == source.Layer.Id) ?? source.Layer
                    }).ToArray(),
                Center = _center,
                Zoom = _zoom,
                CpaMinimumDistanceNauticalMiles = _cpaThresholdNauticalMiles,
                CpaWarningHorizonMinutes = _cpaHorizonMinutes,
                S52SafetyDepthMeters = _s52DisplaySettings.SafetyDepthMeters
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            ChartMessage.Text = $"Could not save chart settings: {exception.Message}";
        }
    }

    private async Task RenderVisibleTilesAsync()
    {
        if (_closing || ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1)
            return;

        var renderLayers = _layers
            .Where(layer => layer.Kind == ChartLayerKind.RasterTiles && layer.IsVisible && layer.Opacity > 0)
            .OrderBy(layer => layer.ZIndex)
            .ThenBy(layer => layer.Id, StringComparer.Ordinal)
            .Select(layer => (Layer: layer, Source: _layerSources.FirstOrDefault(item => item.Layer.Id == layer.Id)))
            .Where(item => item.Source is not null)
            .ToArray();

        if (renderLayers.Length == 0)
        {
            _renderCancellation?.Cancel();
            ChartCanvas.Children.Clear();
            RenderEncLayers();
            var hasVisibleEnc = _layers.Any(layer => layer.Kind == ChartLayerKind.Enc &&
                layer.IsVisible && layer.Opacity > 0 && _encDatasets.ContainsKey(layer.Id));
            if (!hasVisibleEnc)
                ChartMessage.Text = "No visible raster or ENC layers have a configured source.";
            else
                ChartMessage.Text = "ENC vector layer displayed · no visible raster source configured.";
            RenderSelectedRouteOverlay();
            RenderRouteDraftOverlay();
            RenderOwnShipMotionOverlay();
            RenderMarinersOverlay();
            RenderMooringOverlay();
            RenderAisTargetVectors();
            return;
        }

        _renderCancellation?.Cancel();
        _renderCancellation?.Dispose();
        _renderCancellation = new CancellationTokenSource();
        var token = _renderCancellation.Token;
        var version = ++_renderVersion;
        ChartCanvas.Children.Clear();
        var loaded = 0;
        var failed = 0;
        var layerErrors = new List<string>();

        try
        {
            foreach (var item in renderLayers)
            {
                token.ThrowIfCancellationRequested();
                if (version != _renderVersion || _closing) return;

                var layer = item.Layer;
                var sourceSettings = item.Source!;
                var source = sourceSettings.OnlineTileSource;
                _layerReaders.TryGetValue(layer.Id, out var reader);
                if (source is null && reader is null)
                {
                    failed++;
                    layerErrors.Add($"{layer.Name}: offline source unavailable");
                    continue;
                }

                var minimumZoom = source?.MinimumZoom ?? reader!.Metadata.MinimumZoom;
                var maximumZoom = source?.MaximumZoom ?? reader!.Metadata.MaximumZoom;
                if (_zoom < minimumZoom || _zoom > maximumZoom)
                {
                    layerErrors.Add($"{layer.Name}: unavailable at zoom {_zoom} (supported {minimumZoom}–{maximumZoom})");
                    continue;
                }

                var coverage = reader?.Metadata.CoverageBounds;
                if (coverage is null)
                    layerErrors.Add(reader is null
                        ? $"{layer.Name}: geographic coverage unknown (online provider bounds are not declared)"
                        : $"{layer.Name}: geographic coverage unknown (MBTiles has no bounds metadata)");

                var tileSize = source?.TileSize ?? 256;
                var centerPixel = WebMercatorProjection.Project(_center, _zoom, tileSize);
                var topLeftX = centerPixel.X - ChartCanvas.ActualWidth / 2;
                var topLeftY = centerPixel.Y - ChartCanvas.ActualHeight / 2;
                var minTileX = (int)Math.Floor(topLeftX / tileSize);
                var maxTileX = (int)Math.Floor((topLeftX + ChartCanvas.ActualWidth) / tileSize);
                var minTileY = (int)Math.Floor(topLeftY / tileSize);
                var maxTileY = (int)Math.Floor((topLeftY + ChartCanvas.ActualHeight) / tileSize);
                var tileCount = 1 << _zoom;
                var requests = new List<(TileCoordinate Tile, double Left, double Top)>();
                var coverageExcludedTiles = 0;
                for (var unwrappedX = minTileX; unwrappedX <= maxTileX; unwrappedX++)
                {
                    for (var y = minTileY; y <= maxTileY; y++)
                    {
                        if (y < 0 || y >= tileCount) continue;
                        var wrappedX = ((unwrappedX % tileCount) + tileCount) % tileCount;
                        var tile = new TileCoordinate(_zoom, wrappedX, y);
                        if (coverage is not null && !coverage.IntersectsTile(tile))
                        {
                            coverageExcludedTiles++;
                            continue;
                        }
                        requests.Add((tile, unwrappedX * tileSize - topLeftX, y * tileSize - topLeftY));
                    }
                }

                if (coverage is not null && requests.Count == 0)
                    layerErrors.Add($"{layer.Name}: viewport is outside declared geographic coverage");
                else if (coverageExcludedTiles > 0)
                    layerErrors.Add($"{layer.Name}: {coverageExcludedTiles} tile(s) outside declared coverage were excluded");

                ChartMessage.Text = $"Loading layer {layer.Name} · {requests.Count} in-coverage tiles…";
                var layerFailedBefore = failed;
                var tasks = requests.Select(async request =>
                {
                    try
                    {
                        if (reader is not null)
                        {
                            var offline = await Task.Run(() => reader.ReadTile(request.Tile), token);
                            var status = offline.Status switch
                            {
                                MbTilesTileStatus.Loaded => TileLoadStatus.Downloaded,
                                MbTilesTileStatus.NotFound => TileLoadStatus.NotFound,
                                _ => TileLoadStatus.InvalidSource
                            };
                            return (request, result: new TileLoadResult(status, offline.Content,
                                offline.ContentType, offline.Attribution, offline.Error));
                        }

                        var result = await _tileLoader.LoadAsync(source!, request.Tile, token);
                        return (request, result);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (Exception exception) when (exception is IOException or InvalidOperationException or ArgumentException)
                    {
                        return (request, result: new TileLoadResult(TileLoadStatus.NetworkError,
                            null, null, source?.Attribution ?? reader?.Metadata.Attribution ?? string.Empty,
                            exception.Message));
                    }
                }).ToArray();

                var results = await Task.WhenAll(tasks);
                if (token.IsCancellationRequested || version != _renderVersion || _closing) return;

                foreach (var tileResult in results)
                {
                    if (!tileResult.result.IsAvailable || tileResult.result.Content is null)
                    {
                        failed++;
                        continue;
                    }

                    try
                    {
                        using var stream = new MemoryStream(tileResult.result.Content, writable: false);
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.StreamSource = stream;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        var image = new Image
                        {
                            Source = bitmap,
                            Width = tileSize,
                            Height = tileSize,
                            Stretch = System.Windows.Media.Stretch.Fill,
                            SnapsToDevicePixels = true,
                            Opacity = layer.Opacity
                        };
                        Canvas.SetLeft(image, tileResult.request.Left);
                        Canvas.SetTop(image, tileResult.request.Top);
                        Panel.SetZIndex(image, layer.ZIndex);
                        ChartCanvas.Children.Add(image);
                        loaded++;
                    }
                    catch (Exception exception) when (exception is NotSupportedException or IOException or FormatException)
                    {
                        failed++;
                    }
                }

                var layerFailureCount = failed - layerFailedBefore;
                if (layerFailureCount > 0)
                    layerErrors.Add($"{layer.Name}: {layerFailureCount} tile(s) unavailable");
            }

            if (token.IsCancellationRequested || version != _renderVersion || _closing) return;
            RenderSelectedRouteOverlay();
            RenderOwnShipMotionOverlay();
            RenderMarinersOverlay();
            RenderMooringOverlay();
            ChartMessage.Text = failed == 0
                ? $"Tiles displayed: {loaded} across {renderLayers.Length} layer(s) · Zoom {_zoom}"
                : $"Tiles displayed: {loaded} · Unavailable/invalid: {failed}";
            if (layerErrors.Count > 0)
                ChartMessage.Text += " · " + string.Join("; ", layerErrors.Distinct());
            ConnectionIndicator.Fill = loaded > 0
                ? System.Windows.Media.Brushes.SeaGreen : System.Windows.Media.Brushes.DarkOrange;
            ConnectionStatus.Text = loaded > 0 ? "CHART TILES LOADED" : "NO TILES AVAILABLE";
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (version == _renderVersion)
            {
                ChartMessage.Text = $"Chart loading failed: {exception.Message}";
                ConnectionIndicator.Fill = System.Windows.Media.Brushes.DarkOrange;
                ConnectionStatus.Text = "CHART LOAD ERROR";
            }
        }
    }

    private void RenderVisibleTiles() => _ = RenderVisibleTilesAsync();

    private void SetSourceError(string message)
    {
        SourceStatusText.Text = message;
        ChartMessage.Text = "Chart source configuration is invalid.";
        ConnectionIndicator.Fill = System.Windows.Media.Brushes.DarkOrange;
        ConnectionStatus.Text = "INVALID CHART SOURCE";
    }

    private void UpdateZoomLabel()
    {
        ZoomLabel.Text = $"ZOOM {_zoom}";
        ZoomBox.Text = _zoom.ToString(CultureInfo.InvariantCulture);
    }

    private void UpdateCenterFields()
    {
        LatitudeBox.Text = _center.LatitudeDegrees.ToString("F6", CultureInfo.InvariantCulture);
        LongitudeBox.Text = _center.LongitudeDegrees.ToString("F6", CultureInfo.InvariantCulture);
    }
    private void StartVrmEbl_Click(object sender, RoutedEventArgs e)
    {
        _vrmEblPlacing = true;
        _vrmEblOrigin = null;
        _vrmEblTarget = null;
        RenderMarinersOverlay();
        RenderMooringOverlay();
        ChartMessage.Text = "VRM / EBL: click the chart to place the origin, then click again to set the range and bearing.";
        WorkspaceTabs.SelectedIndex = 3;
    }

    private void ClearVrmEbl_Click(object sender, RoutedEventArgs e)
    {
        _vrmEblPlacing = false;
        _vrmEblOrigin = null;
        _vrmEblTarget = null;
        RenderMarinersOverlay();
        RenderMooringOverlay();
        ChartMessage.Text = "VRM / EBL measurement cleared.";
    }

    private GeoPosition CanvasPointToGeo(Point point)
    {
        var centerPixel = WebMercatorProjection.Project(_center, _zoom);
        var worldPixel = new MapPoint(
            centerPixel.X + point.X - ChartCanvas.ActualWidth / 2,
            centerPixel.Y + point.Y - ChartCanvas.ActualHeight / 2);
        return WebMercatorProjection.Unproject(worldPixel, _zoom);
    }

    private Point GeoToCanvasPoint(GeoPosition position)
    {
        var centerPixel = WebMercatorProjection.Project(_center, _zoom);
        var worldPixel = WebMercatorProjection.Project(position, _zoom);
        var worldSize = 256 * Math.Pow(2, _zoom);
        var wrappedX = worldPixel.X + Math.Round((centerPixel.X - worldPixel.X) / worldSize) * worldSize;
        return new Point(
            wrappedX - centerPixel.X + ChartCanvas.ActualWidth / 2,
            worldPixel.Y - centerPixel.Y + ChartCanvas.ActualHeight / 2);
    }

    private void RenderMarinersOverlay()
    {
        for (var index = ChartCanvas.Children.Count - 1; index >= 0; index--)
            if (ChartCanvas.Children[index] is FrameworkElement element &&
                Equals(element.Tag, "mariners-tool"))
                ChartCanvas.Children.RemoveAt(index);

        if (_vrmEblOrigin is not GeoPosition origin ||
            ChartCanvas.ActualWidth < 1 || ChartCanvas.ActualHeight < 1)
            return;

        var originPoint = GeoToCanvasPoint(origin);
        var originMarker = new System.Windows.Shapes.Ellipse
        {
            Width = 12,
            Height = 12,
            Fill = System.Windows.Media.Brushes.Transparent,
            Stroke = System.Windows.Media.Brushes.Cyan,
            StrokeThickness = 2,
            Tag = "mariners-tool",
            IsHitTestVisible = false
        };
        Canvas.SetLeft(originMarker, originPoint.X - 6);
        Canvas.SetTop(originMarker, originPoint.Y - 6);
        Panel.SetZIndex(originMarker, 4000);
        ChartCanvas.Children.Add(originMarker);

        if (_vrmEblTarget is not GeoPosition target)
            return;

        var targetPoint = GeoToCanvasPoint(target);
        var dx = targetPoint.X - originPoint.X;
        var dy = targetPoint.Y - originPoint.Y;
        var radius = Math.Sqrt(dx * dx + dy * dy);
        var vrm = new System.Windows.Shapes.Ellipse
        {
            Width = Math.Max(2, radius * 2),
            Height = Math.Max(2, radius * 2),
            Stroke = System.Windows.Media.Brushes.Cyan,
            StrokeThickness = 1.2,
            StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = System.Windows.Media.Brushes.Transparent,
            Tag = "mariners-tool",
            IsHitTestVisible = false
        };
        Canvas.SetLeft(vrm, originPoint.X - radius);
        Canvas.SetTop(vrm, originPoint.Y - radius);
        Panel.SetZIndex(vrm, 3998);
        ChartCanvas.Children.Add(vrm);

        var ebl = new System.Windows.Shapes.Line
        {
            X1 = originPoint.X,
            Y1 = originPoint.Y,
            X2 = targetPoint.X,
            Y2 = targetPoint.Y,
            Stroke = System.Windows.Media.Brushes.Cyan,
            StrokeThickness = 1.6,
            StrokeDashArray = new DoubleCollection { 7, 3 },
            Tag = "mariners-tool",
            IsHitTestVisible = false
        };
        Panel.SetZIndex(ebl, 3999);
        ChartCanvas.Children.Add(ebl);

        var targetMarker = new System.Windows.Shapes.Ellipse
        {
            Width = 8,
            Height = 8,
            Fill = System.Windows.Media.Brushes.Cyan,
            Stroke = System.Windows.Media.Brushes.Black,
            StrokeThickness = 1,
            Tag = "mariners-tool",
            IsHitTestVisible = false
        };
        Canvas.SetLeft(targetMarker, targetPoint.X - 4);
        Canvas.SetTop(targetMarker, targetPoint.Y - 4);
        Panel.SetZIndex(targetMarker, 4001);
        ChartCanvas.Children.Add(targetMarker);

        var range = NavigationMath.DistanceNauticalMiles(origin, target);
        var bearing = NavigationMath.InitialBearingDegrees(origin, target);
        var label = new TextBlock
        {
            Text = $"VRM {range:F2} NM   EBL {bearing:F1}°T",
            Foreground = System.Windows.Media.Brushes.White,
            Background = new SolidColorBrush(Color.FromArgb(220, 10, 35, 45)),
            Padding = new Thickness(7, 4, 7, 4),
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            Tag = "mariners-tool",
            IsHitTestVisible = false
        };
        Canvas.SetLeft(label, Math.Clamp(targetPoint.X + 12, 4, Math.Max(4, ChartCanvas.ActualWidth - 190)));
        Canvas.SetTop(label, Math.Clamp(targetPoint.Y + 10, 4, Math.Max(4, ChartCanvas.ActualHeight - 32)));
        Panel.SetZIndex(label, 4002);
        ChartCanvas.Children.Add(label);
    }

    private void UpdateVrmEblSummary()
    {
        if (_vrmEblOrigin is not GeoPosition origin || _vrmEblTarget is not GeoPosition target)
            return;

        var range = NavigationMath.DistanceNauticalMiles(origin, target);
        var bearing = NavigationMath.InitialBearingDegrees(origin, target);
        ChartMessage.Text = $"VRM / EBL set · Range {range:F2} NM · True bearing {bearing:F1}°";
    }

}