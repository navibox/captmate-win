using System.ComponentModel;
using System.Runtime.CompilerServices;
using CaptMate.Desktop.Controls;

namespace CaptMate.Desktop;

public sealed class EncLayerViewModel : INotifyPropertyChanged
{
    private readonly ChartCanvas _canvas;
    private bool _isVisible = true;

    public EncLayerViewModel(ushort objectClass, string displayName, ChartCanvas canvas)
    {
        ObjectClass = objectClass;
        DisplayName = displayName;
        _canvas = canvas;
    }

    public ushort ObjectClass { get; }
    public string DisplayName { get; }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible == value) return;
            _isVisible = value;
            _canvas.SetLayerVisibility(ObjectClass, value);
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
