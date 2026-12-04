using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CaptMate.Core.S57;
using Microsoft.Win32;

namespace CaptMate.App;

public partial class MainWindow : Window
{
    private ChartDataset? _chart;

    public MainWindow()
    {
        InitializeComponent();
    }

    private void OpenChart_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open S-57 ENC base cell",
            Filter = "S-57 ENC cells (*.000;*.001;*.002;*.003)|*.000;*.001;*.002;*.003|All files (*.*)|*.*",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true) return;

        try
        {
            var selectedCells = dialog.FileNames.OrderBy(path => Path.GetExtension(path), StringComparer.OrdinalIgnoreCase).ToArray();
            if (!string.Equals(Path.GetExtension(selectedCells[0]), ".000", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Select the base .000 ENC cell together with any update cells.");
            using (var baseStream = File.OpenRead(selectedCells[0]))
                _chart = new EncChartReader().Read(baseStream, Path.GetFileName(selectedCells[0]));
            for (var index = 1; index < selectedCells.Length; index++)
            {
                using var updateStream = File.OpenRead(selectedCells[index]);
                new EncUpdateApplier().Apply(_chart, updateStream);
            }
            DisplayChart(_chart, Path.GetFileName(selectedCells[0]), selectedCells.Length - 1);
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
                Title = "Select encrypted S-63 ENC cell",
                Filter = "ENC cell files (*.000;*.001;*.002;*.003)|*.000;*.001;*.002;*.003",
                CheckFileExists = true
            };
            if (cellDialog.ShowDialog(this) != true) return;

            var cellPath = cellDialog.FileName;
            var cellName = Path.GetFileNameWithoutExtension(cellPath);
            var signatureName = S63SignatureFileName.FromCellFileName(cellPath);
            var signaturePath = Path.Combine(Path.GetDirectoryName(cellPath)!, signatureName);
            if (!File.Exists(signaturePath))
            {
                var signatureDialog = new OpenFileDialog
                {
                    Title = "Select matching S-63 signature file",
                    Filter = "Signature files (*.*)|*.*",
                    InitialDirectory = Path.GetDirectoryName(cellPath),
                    CheckFileExists = true
                };
                if (signatureDialog.ShowDialog(this) != true) return;
                signaturePath = signatureDialog.FileName;
            }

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
            var permit = permits.FirstOrDefault(item =>
                string.Equals(item.CellName, cellName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidDataException($"PERMIT.TXT does not contain a permit for {cellName}.");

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

            var certificateDialog = new OpenFileDialog
            {
                Title = "Select independently installed IHO.CRT",
                Filter = "IHO certificate (IHO.CRT)|IHO.CRT|Certificate files (*.crt)|*.crt",
                CheckFileExists = true
            };
            if (certificateDialog.ShowDialog(this) != true) return;

            var hardwareId = S63HardwareIdPrompt.Show(this);
            if (hardwareId is null) return;

            using var encryptedCell = File.OpenRead(cellPath);
            using var signatureFile = File.OpenRead(signaturePath);
            var loader = new S63ChartLoader(
                new S63CellDecryptor(),
                new S63SignatureVerifier(File.ReadAllBytes(certificateDialog.FileName)));
            _chart = loader.Load(encryptedCell, signatureFile, permit, hardwareId,
                cellName, product.LatestIssueDate);
            DisplayChart(_chart, Path.GetFileName(cellPath) + " · S-63", 0);
            if (DateOnly.FromDateTime(DateTime.Today) > DateOnly.ParseExact(permit.ExpiryDate, "yyyyMMdd"))
                MessageBox.Show(this, "The S-63 subscription permit has expired. The loaded cell issue date is within the permit period; check current subscription status before use.",
                    "S-63 permit warning", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to load S-63 ENC", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "S-63 chart load failed";
        }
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
        if (_chart is null || string.IsNullOrWhiteSpace(SearchBox.Text)) return;
        var match = _chart.Features.Values.FirstOrDefault(feature =>
            feature.Attributes.Any(attribute => attribute.Value.Contains(SearchBox.Text, StringComparison.OrdinalIgnoreCase)));
        if (match is null)
        {
            MessageBox.Show(this, "No matching feature was found.", "Search", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ShowFeature(match);
        ChartView.FocusFeature(match);
    }
}
