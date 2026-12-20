using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace VrTableManager.Views.MyTables;

public partial class TableCard : UserControl
{
    public TableCard()
    {
        InitializeComponent();
        // Lit while the buttons or keys have it (not after a mouse click), see "card.picked" in App.axaml.
        GotFocus += (_, e) =>
        {
            if (e.NavigationMethod != NavigationMethod.Pointer)
            {
                Classes.Set("picked", true);
            }
        };
        LostFocus += (_, _) =>
            Dispatcher.UIThread.Post(() =>
            {
                if (!IsKeyboardFocusWithin)
                {
                    Classes.Set("picked", false);
                }
            });
    }
}
