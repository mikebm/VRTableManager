using Avalonia.Controls;
using Avalonia.Input;
using VrTableManager.ViewModels;

namespace VrTableManager.Views.Setup;

public partial class VpxSection : UserControl
{
    public VpxSection() => InitializeComponent();

    // The box saves when you leave it; Enter saves it too.
    void OnVpxDirKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox box && DataContext is VpxViewModel vm)
        {
            vm.VpxDir = box.Text ?? "";
        }
    }
}
