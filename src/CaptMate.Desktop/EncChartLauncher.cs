using System.Windows;

namespace CaptMate.Desktop;

public partial class MainWindow
{
    private void OpenEncChart_Click(object sender, RoutedEventArgs e)
    {
        var window = new EncChartWindow { Owner = this, ChartLoaded = RegisterEncDataset };
        window.Show();
    }
}
