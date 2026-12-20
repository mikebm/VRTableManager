using Avalonia;
using Avalonia.Controls;
using VrTableManager.ViewModels;

namespace VrTableManager.Views.Setup;

public partial class LeaderboardsSection : UserControl
{
    public LeaderboardsSection() => InitializeComponent();

    // Setup keeps every section in the tree and only hides it, so look again each time this one is shown.
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible)
        {
            (DataContext as LeaderboardsViewModel)?.RefreshProblem();
        }
    }
}
