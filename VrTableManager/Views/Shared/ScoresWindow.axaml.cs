using Avalonia.Controls;
using Avalonia.Interactivity;

namespace VrTableManager.Views.Shared;

public partial class ScoresWindow : Window
{
    public ScoresWindow() => InitializeComponent();

    void CloseClicked(object? sender, RoutedEventArgs e) => Close();
}
