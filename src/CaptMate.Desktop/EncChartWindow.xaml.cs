using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CaptMate.Core.S57;
using Microsoft.Win32;

namespace CaptMate.Desktop;

public partial class EncChartWindow : Window
{
    private ChartDataset? _chart;
    private readonly S52DisplayPreferencesStore _displayPreferencesStore;
    private bool _loadingDisplayPreferences;

    public Action<ChartDataset, string>? ChartLoaded { get; init; }

    public EncChartWindow()
    {
        InitializeComponent();
        var preferencesPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CaptMate", "Settings", "enc-display.json");
        _displayPreferencesStore = new S52DisplayPreferencesStore(preferencesPath);
        Loaded += async (_, _) => await LoadDisplayPreferencesAsync();
    }

    private void OpenChart_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open S-57 ENC base cell",
            Filter = "S-57 ENC cells (*.000;*.???)|*.000;*.???|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var selectedCells = EncCellFileSequenceValidator.ValidateAndOrder(dialog.FileNames);
            using (var baseStream = File.OpenRead(selectedCells[0]))
                _chart = new EncChartReader().Read(baseStream, Path.GetFileName(selectedCells[0]));
            for (var index = 1; index < selectedCells.Count; index++)
            {
                using var updateStream = File.OpenRead(selectedCells[index]);
                new EncUpdateApplier().Apply(_chart, updateStream);
            }
            DisplayChart(_chart, Path.GetFileName(selectedCells[0]), selectedCells.Count - 1);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to load ENC", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "Chart load failed";
        }
    }

    private void OpenS63Chart_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cellDialog = new OpenFileDialog
            {
                Title = "Select S-63 encrypted base cell and updates",
                Filter = "ENC cell files (*.000;*.???)|*.000;*.???",
                CheckFileExists = true,
                Multiselect = true
            };
            if (cellDialog.ShowDialog(this) != true) return;

            var selectedCells = EncCellFileSequenceValidator.ValidateAndOrder(cellDialog.FileNames);
            var cellName = Path.GetFileNameWithoutExtension(selectedCells[0]);

            var permitDialog = new OpenFileDialog
            {
                Title = "Select PERMIT.TXT",
                Filter = "S-63 permit file (PERMIT.TXT)|PERMIT.TXT|Text files (*.txt)|*.txt",
                CheckFileExists = true
            };
            if (permitDialog.ShowDialog(this) != true) return;
            IReadOnlyList<S63Permit> permits;
            using (var permitReader = File.OpenText(permitDialog.FileName))
                permits = S63PermitFileParser.Parse(permitReader);
            var productsDialog = new OpenFileDialog
            {
                Title = "Select PRODUCTS.TXT for issue-date validation",
                Filter = "S-63 product list (PRODUCTS.TXT)|PRODUCTS.TXT|Text files (*.txt)|*.txt",
                CheckFileExists = true
            };
            if (productsDialog.ShowDialog(this) != true) return;
            S63ProductInfo product;
            using (var productsReader = File.OpenText(productsDialog.FileName))
            {
                var products = S63ProductsFileParser.Parse(productsReader);
                if (!products.TryGetValue(cellName, out product!))
                    throw new InvalidDataException($"PRODUCTS.TXT does not contain {cellName}.");
            }
            if (!product.IsEncrypted)
                throw new InvalidDataException($"PRODUCTS.TXT marks {cellName} as unencrypted.");
            if (!product.IsCompressed)
                throw new InvalidDataException($"PRODUCTS.TXT marks {cellName} as uncompressed; S-63 ZIP decryption cannot proceed.");

            var serialDialog = new OpenFileDialog
            {
                Title = "Select SERIAL.ENC for Data Server validation",
                Filter = "S-63 serial file (SERIAL.ENC)|SERIAL.ENC|All files (*.*)|*.*",
                CheckFileExists = true
            };
            if (serialDialog.ShowDialog(this) != true) return;
            S63SerialInfo serial;
            using (var serialStream = File.OpenRead(serialDialog.FileName))
                serial = S63SerialFileParser.Parse(serialStream);

            var exactPermits = permits.Where(item =>
                string.Equals(item.CellName, cellName, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(item.DataServerId, serial.DataServerId, StringComparison.OrdinalIgnoreCase)).ToArray();
            var fallbackPermits = permits.Where(item =>
                string.Equals(item.CellName, cellName, StringComparison.OrdinalIgnoreCase) &&
                string.IsNullOrWhiteSpace(item.DataServerId)).ToArray();
            var permit = exactPermits.Length == 1 ? exactPermits[0] :
                exactPermits.Length > 1 ? throw new InvalidDataException($"PERMIT.TXT contains duplicate permits for {cellName} and server {serial.DataServerId}.") :
                fallbackPermits.Length == 1 ? fallbackPermits[0] :
                throw new InvalidDataException($"No unique permit for {cellName} and Data Server {serial.DataServerId} was found.");

            var permitValidation = S63CellValidator.ValidatePermit(permit, cellName, serial.DataServerId);
            if (!permitValidation.IsValid)
                throw new InvalidDataException(
                    "S-63 permit validation failed: " + string.Join(" ", permitValidation.Errors));

            var catalogDialog = new OpenFileDialog
            {
                Title = "Select CATALOG.031 file(s) for DSID and update validation",
                Filter = "S-57 catalogue (CATALOG.031)|CATALOG.031|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = true
            };
            if (catalogDialog.ShowDialog(this) != true) return;
            var catalogCells = new Dictionary<string, S63CatalogCellInfo>(StringComparer.OrdinalIgnoreCase);
            foreach (var catalogPath in catalogDialog.FileNames)
            {
                using var catalogStream = File.OpenRead(catalogPath);
                foreach (var pair in S63CatalogFileParser.Parse(catalogStream))
                    catalogCells[pair.Key] = pair.Value;
            }

            var certificateDialog = new OpenFileDialog
            {
                Title = "Select independently installed IHO.CRT",
                Filter = "IHO certificate (IHO.CRT)|IHO.CRT|Certificate files (*.crt)|*.crt",
                CheckFileExists = true
            };
            if (certificateDialog.ShowDialog(this) != true) return;
            var ihoCertificateBytes = File.ReadAllBytes(certificateDialog.FileName);
            using var ihoCertificateStream = new MemoryStream(ihoCertificateBytes, writable: false);
            var ihoCertificate = new Org.BouncyCastle.X509.X509CertificateParser()
                .ReadCertificate(ihoCertificateStream);
            ihoCertificate.CheckValidity(DateTime.UtcNow);
            if (ihoCertificate.GetPublicKey() is not Org.BouncyCastle.Crypto.Parameters.DsaPublicKeyParameters ihoPublicKey)
                throw new InvalidDataException("IHO.CRT does not contain a DSA public key.");
            var yBytes = ihoPublicKey.Y.ToByteArrayUnsigned();
            var yLength = (ihoPublicKey.Parameters.P.BitLength + 7) / 8;
            if (yBytes.Length > yLength)
                throw new InvalidDataException("IHO.CRT DSA public key Y exceeds its modulus size.");
            var paddedY = new byte[yLength];
            yBytes.CopyTo(paddedY, yLength - yBytes.Length);
            var publicKeyY = Convert.ToHexString(paddedY);
            var thumbprint = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(ihoCertificateBytes));
            var sha256Fingerprint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(ihoCertificateBytes));
            var certificateDetails = $"Subject: {ihoCertificate.SubjectDN}\nValid: {ihoCertificate.NotBefore:u} to {ihoCertificate.NotAfter:u}\nDSA public key Y: {publicKeyY}\nSHA-1 thumbprint: {thumbprint}\nSHA-256 fingerprint: {sha256Fingerprint}\n\nCompare both DSA public key Y and SHA-256 fingerprint with independently published IHO Scheme Administrator references before continuing.";
            if (MessageBox.Show(this, certificateDetails, "Verify IHO.CRT trust anchor",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            var expectedFingerprint = PromptForIhoSha256Fingerprint();
            if (expectedFingerprint is null) return;
            var hardwareId = new WindowsS63HardwareIdProvider().GetHardwareId();

            var loader = new S63ChartLoader(
                new S63CellDecryptor(),
                new S63SignatureVerifier(ihoCertificateBytes, expectedFingerprint));
            _chart = null;
            if (!catalogCells.TryGetValue(Path.GetFileName(selectedCells[0]), out var baseCatalogInfo))
                throw new InvalidDataException($"CATALOG.031 does not contain the base cell {Path.GetFileName(selectedCells[0])}.");
            if (baseCatalogInfo.Edition > product.BaseEdition ||
                (baseCatalogInfo.Edition == product.BaseEdition &&
                 baseCatalogInfo.UpdateNumber > product.BaseCellUpdateNumber))
                throw new InvalidDataException("PRODUCTS.TXT is older than the selected base cell; load a current product list.");

            var baseIsOutOfDate = baseCatalogInfo.Edition < product.BaseEdition ||
                (baseCatalogInfo.Edition == product.BaseEdition &&
                 baseCatalogInfo.UpdateNumber < product.BaseCellUpdateNumber);
            if (baseIsOutOfDate && selectedCells.Count > 1)
                throw new InvalidDataException("The selected base cell is older than the latest re-issue. Load the current base cell before applying updates.");

            var currentEdition = baseCatalogInfo.Edition;
            var currentUpdateNumber = baseCatalogInfo.UpdateNumber;
            for (var index = 0; index < selectedCells.Count; index++)
            {
                var cellPath = selectedCells[index];
                var fileName = Path.GetFileName(cellPath);
                var extension = Path.GetExtension(cellPath);
                var isUpdate = !string.Equals(extension, ".000", StringComparison.OrdinalIgnoreCase);
                if (!catalogCells.TryGetValue(fileName, out var catalogInfo))
                    throw new InvalidDataException($"CATALOG.031 does not contain the DSID record for {fileName}.");
                if (catalogInfo.Edition != currentEdition)
                    throw new InvalidDataException($"ENC update {fileName} belongs to a different edition and cannot be applied.");
                if (isUpdate)
                {
                    if (!ushort.TryParse(extension.AsSpan(1), out var updateNumber) ||
                        catalogInfo.UpdateNumber != updateNumber ||
                        updateNumber != currentUpdateNumber + 1)
                        throw new InvalidDataException($"ENC update {fileName} is not the next sequential update (SSE 23).");
                }

                var signatureName = S63SignatureFileName.FromCellFileName(cellPath);
                var signaturePath = Path.Combine(Path.GetDirectoryName(cellPath)!, signatureName);
                if (!File.Exists(signaturePath))
                {
                    var signatureDialog = new OpenFileDialog
                    {
                        Title = $"Select matching signature for {Path.GetFileName(cellPath)}",
                        Filter = "Signature files (*.*)|*.*",
                        InitialDirectory = Path.GetDirectoryName(cellPath),
                        CheckFileExists = true
                    };
                    if (signatureDialog.ShowDialog(this) != true) return;
                    signaturePath = signatureDialog.FileName;
                }

                using var encryptedCell = File.OpenRead(cellPath);
                using var signatureFile = File.OpenRead(signaturePath);
                var loadedCell = loader.Load(encryptedCell, signatureFile, permit, hardwareId,
                    cellName, catalogInfo, _chart?.DisplayParameters, isUpdate, serial.DataServerId);
                if (_chart is null)
                    _chart = loadedCell;
                else
                    new EncUpdateApplier().Apply(_chart, loadedCell);
                if (isUpdate)
                    currentUpdateNumber = catalogInfo.UpdateNumber;
            }

            if (baseIsOutOfDate || (product.LatestUpdateNumber is { } latestUpdate && currentUpdateNumber < latestUpdate))
            {
                var latestText = product.LatestUpdateNumber is { } latest ? $" Latest update in service: {latest}." : string.Empty;
                _chart!.AddSecurityWarning($"SSE 27 — ENC {cellName} is not up to date. A new edition, re-issue or update is missing and MUST NOT be used for Primary NAVIGATION.{latestText}");
            }
            if (!baseIsOutOfDate && product.LatestUpdateNumber is { } newest && currentUpdateNumber > newest)
                throw new InvalidDataException("PRODUCTS.TXT is older than the selected update cells.");
            DisplayChart(_chart!, Path.GetFileName(selectedCells[0]) + " · S-63", selectedCells.Count - 1);
            if (permit.ServiceLevelIndicator == 0)
            {
                var expiry = DateOnly.ParseExact(permit.ExpiryDate, "yyyyMMdd");
                var daysRemaining = expiry.DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
                if (daysRemaining < 0)
                    MessageBox.Show(this, "SSE 25 — The permit for this ENC has expired. This cell may be out of date and MUST NOT be used for primary navigation.",
                        "S-63 permit warning", MessageBoxButton.OK, MessageBoxImage.Warning);
                else if (daysRemaining <= 30)
                    MessageBox.Show(this, $"SSE 20 — The S-63 subscription expires in {daysRemaining} day(s). Contact the data supplier to renew the licence.",
                        "S-63 permit warning", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to load S-63 ENC", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "S-63 chart load failed";
        }
    }


    private string? PromptForIhoSha256Fingerprint()
    {
        var dialog = new Window
        {
            Title = "Independently verify IHO certificate",
            Owner = this,
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize
        };
        var input = new TextBox
        {
            MinWidth = 500,
            Margin = new Thickness(0, 10, 0, 14),
            MaxLength = 95
        };
        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(new TextBlock
        {
            Text = "Paste the SHA-256 fingerprint obtained independently from the IHO Scheme Administrator. Do not copy the fingerprint displayed in the certificate details above.",
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 500
        });
        content.Children.Add(input);
        var buttons = new WrapPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancel = new Button { Content = "Cancel", MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsCancel = true };
        var confirm = new Button { Content = "Verify fingerprint", MinWidth = 130, IsDefault = true };
        confirm.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(input.Text))
            {
                MessageBox.Show(dialog, "An independently sourced SHA-256 fingerprint is required.",
                    "IHO trust anchor", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            dialog.DialogResult = true;
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        content.Children.Add(buttons);
        dialog.Content = content;
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void DisplayChart(ChartDataset chart, string displayName, int updateCount)
    {
        ChartView.Chart = chart;
        LayerList.ItemsSource = chart.Features.Values
            .GroupBy(feature => feature.Frid.ObjectClass).OrderBy(group => group.Key)
            .Select(group => new EncLayerViewModel(group.Key,
                $"Object class {group.Key} ({group.Count()})", ChartView))
            .ToArray();

        var validation = EncChartValidator.Validate(chart);
        StatusText.Text = $"{displayName} · {updateCount} updates · {chart.Features.Count} features · {chart.SpatialObjects.Count} spatial";
        SecurityWarningText.Text = string.Join("  ", chart.SecurityWarnings);
        SecurityWarningText.Visibility = chart.SecurityWarnings.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!validation.IsValid || validation.Warnings.Count > 0)
        {
            var details = string.Join(Environment.NewLine, validation.Errors.Concat(validation.Warnings));
            MessageBox.Show(this, details, "ENC validation", MessageBoxButton.OK,
                validation.IsValid ? MessageBoxImage.Warning : MessageBoxImage.Error);
        }
        InspectorPanel.Children.Clear();
        InspectorPanel.Children.Add(new TextBlock
        {
            Text = "Chart loaded. Click a feature to inspect it.",
            TextWrapping = TextWrapping.Wrap
        });
        ChartLoaded?.Invoke(chart, displayName);
    }

    private async Task LoadDisplayPreferencesAsync()
    {
        _loadingDisplayPreferences = true;
        try
        {
            var preferences = await _displayPreferencesStore.LoadAsync();
            ChartView.DisplaySettings = preferences.ToDisplaySettings();
            ChartView.ColorScheme = preferences.ColorScheme;
            SafetyDepthBox.Text = preferences.SafetyDepthMeters.ToString(
                "0.##", System.Globalization.CultureInfo.InvariantCulture);
            ColorSchemeBox.SelectedItem = ColorSchemeBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => string.Equals(item.Tag?.ToString(),
                    preferences.ColorScheme.ToString(), StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidDataException or System.Text.Json.JsonException or ArgumentOutOfRangeException)
        {
            StatusText.Text = $"Chart preferences unavailable; defaults active: {exception.Message}";
        }
        finally
        {
            _loadingDisplayPreferences = false;
        }
    }

    private async Task SaveDisplayPreferencesAsync()
    {
        var settings = ChartView.DisplaySettings;
        try
        {
            await _displayPreferencesStore.SaveAsync(new S52DisplayPreferences(
                ChartView.ColorScheme, settings.SafetyDepthMeters, settings.ShallowDepthMeters));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidDataException or System.Text.Json.JsonException or ArgumentOutOfRangeException)
        {
            StatusText.Text = $"Display preference applied but not saved: {exception.Message}";
        }
    }

    private async void ColorScheme_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _loadingDisplayPreferences || ChartView is null) return;
        if (ColorSchemeBox.SelectedItem is ComboBoxItem item &&
            Enum.TryParse<S52ColorScheme>(item.Tag?.ToString(), out var scheme))
        {
            ChartView.ColorScheme = scheme;
            await SaveDisplayPreferencesAsync();
        }
    }

    private async void ApplyDepthSettings_Click(object sender, RoutedEventArgs e)
    {
        if (!double.TryParse(SafetyDepthBox.Text, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var safetyDepth) ||
            !double.IsFinite(safetyDepth) || safetyDepth <= 0)
        {
            MessageBox.Show(this, "Safety depth must be a finite positive number in metres.",
                "Invalid depth setting", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            var shallowDepth = Math.Min(2, safetyDepth * 0.4);
            ChartView.DisplaySettings = new S52DisplaySettings(safetyDepth, shallowDepth);
            ChartView.InvalidateVisual();
            await SaveDisplayPreferencesAsync();
            StatusText.Text = $"Display safety depth: {safetyDepth:0.##} m";
        }
        catch (ArgumentOutOfRangeException exception)
        {
            MessageBox.Show(this, exception.Message, "Invalid depth setting",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void LayerVisibility_Changed(object sender, RoutedEventArgs e) => ChartView.InvalidateVisual();

    private void ChartView_FeatureSelected(object? sender, FeatureObject feature) => ShowFeature(feature);

    private void ShowFeature(FeatureObject feature)
    {
        InspectorPanel.Children.Clear();
        AddInspectorText("Object class", feature.Frid.ObjectClass.ToString());
        AddInspectorText("Record ID", feature.Frid.RecordId.ToString());
        AddInspectorText("Primitive", feature.Frid.Primitive.ToString());
        AddInspectorText("FOID", feature.Foid is null ? "Not assigned" : $"{feature.Foid.Agency}:{feature.Foid.FeatureId}:{feature.Foid.Subdivision}");
        foreach (var attribute in feature.Attributes)
            AddInspectorText($"Attribute {attribute.Code} · {attribute.SourceTag}", attribute.Value);
    }

    private void AddInspectorText(string label, string value)
    {
        InspectorPanel.Children.Add(new TextBlock { Text = label, FontSize = 11, Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 7, 0, 1) });
        InspectorPanel.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap, Foreground = System.Windows.Media.Brushes.DarkSlateGray });
    }

    private void Search_Click(object sender, RoutedEventArgs e) => SearchFeatures();

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) SearchFeatures();
    }

    private void SearchFeatures()
    {
        if (_chart is null || string.IsNullOrWhiteSpace(SearchBox.Text))
        {
            SearchResultsList.ItemsSource = null;
            return;
        }

        var results = _chart.SearchAttributes(SearchBox.Text.Trim())
            .Select(feature => new FeatureSearchResult(feature,
                $"Class {feature.Frid.ObjectClass} · Record {feature.Frid.RecordId} · " +
                string.Join(", ", feature.Attributes
                    .Where(attribute => attribute.Value.Contains(SearchBox.Text.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Select(attribute => $"{attribute.SourceTag}: {attribute.Value}"))))
            .ToArray();

        SearchResultsList.ItemsSource = results;
        if (results.Length == 0)
            MessageBox.Show(this, "No matching feature was found.", "Search", MessageBoxButton.OK, MessageBoxImage.Information);
        else
            SearchResultsList.SelectedIndex = 0;
    }

    private void SearchResultsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SearchResultsList.SelectedItem is not FeatureSearchResult result) return;
        ShowFeature(result.Feature);
        ChartView.FocusFeature(result.Feature);
    }

    private sealed record FeatureSearchResult(FeatureObject Feature, string Summary);
}
