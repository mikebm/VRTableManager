using Avalonia;
using Avalonia.Controls;
using VrTableManager.ViewModels;

namespace VrTableManager.Views.Setup;

public partial class FuturePinballControlsSection : UserControl
{
    ControlsViewModel? Vm => DataContext as ControlsViewModel;

    public FuturePinballControlsSection()
    {
        InitializeComponent();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && IsVisible)
            {
                Vm?.RefreshControls();
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsVisible)
        {
            Vm?.RefreshControls();
        }
    }
}
