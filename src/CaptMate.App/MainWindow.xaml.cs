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
            ChartView.Chart = _chart;
            LayerList.ItemsSource = _chart.Features.Values
                .GroupBy(feature => feature.Frid.ObjectClass).OrderBy(group => group.Key)
                .Select(group => new EncLayerViewModel(group.Key, $"Object class {group.Key} ({group.Count()})", ChartView))
                .ToArray();
            var validation = EncChartValidator.Validate(_chart);
            StatusText.Text = $"{Path.GetFileName(selectedCells[0])} · {selectedCells.Length - 1} updates · {_chart.Features.Count} features · {_chart.SpatialObjects.Count} spatial";
            if (!validation.IsValid || validation.Warnings.Count > 0)
            {
                var details = string.Join(Environment.NewLine, validation.Errors.Concat(validation.Warnings));
                MessageBox.Show(this, details, "ENC validation", MessageBoxButton.OK,
                    validation.IsValid ? MessageBoxImage.Warning : MessageBoxImage.Error);
            }
            InspectorPanel.Children.Clear();
            InspectorPanel.Children.Add(new TextBlock { Text = "Chart loaded. Click a feature to inspect it.", TextWrapping = TextWrapping.Wrap });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Unable to load ENC", MessageBoxButton.OK, MessageBoxImage.Error);
            StatusText.Text = "Chart load failed";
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
