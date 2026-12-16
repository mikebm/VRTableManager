using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using VrTableManager.ViewModels;

namespace VrTableManager.Views.Setup;

public partial class LobbySection : UserControl
{
    Window? _window;

    public LobbySection() => InitializeComponent();

    // A lobby started from a shortcut can switch passthrough: read it again when this page is looked at.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
        {
            Refresh();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _window = TopLevel.GetTopLevel(this) as Window;
        if (_window != null)
        {
            _window.Activated += OnWindowActivated;
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_window != null)
        {
            _window.Activated -= OnWindowActivated;
        }
    }

    void OnWindowActivated(object? sender, EventArgs e) => Refresh();

    void Refresh() => (DataContext as LobbyViewModel)?.RefreshPassthrough();

    // A number box left empty changed nothing: put the value in use back. Its Tag is bound to that value.
    void RefillEmptyBox(object? sender, RoutedEventArgs e)
    {
        if (sender is NumericUpDown { Value: null, Tag: decimal inUse } box)
        {
            box.Value = inUse;
        }
    }
}
