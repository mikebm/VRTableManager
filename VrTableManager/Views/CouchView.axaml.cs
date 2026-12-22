using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using VrTableManager.ViewModels;

namespace VrTableManager.Views;

public partial class CouchView : UserControl
{
    /// <summary>How far a drag along the cards goes for each table it moves on.</summary>
    const double DragStep = 160;

    double? _dragFrom;
    double _wheel;

    public CouchView()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Lay(e.NewSize);
        AddHandler(PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
        // A pointer that can't turn a wheel (a VR controller's, say) can still pull the cards along.
        Cards.AddHandler(
            PointerPressedEvent,
            (_, e) => _dragFrom = e.GetPosition(Cards).X,
            RoutingStrategies.Tunnel
        );
        Cards.AddHandler(PointerMovedEvent, OnDrag, RoutingStrategies.Tunnel);
        Cards.AddHandler(
            PointerReleasedEvent,
            (_, _) => _dragFrom = null,
            RoutingStrategies.Tunnel,
            handledEventsToo: true
        );
    }

    /// <summary>On an upright screen, a tall page with the options above the lists' names.</summary>
    void Lay(Size size)
    {
        var tall = size.Height > size.Width;
        (Page.Width, Page.Height) = tall ? (1080, 1920) : (1920, 1080);
        DockPanel.SetDock(Options, tall ? Dock.Top : Dock.Right);
        Options.Margin = new(0, 0, 0, tall ? 18 : 0);
    }

    CouchViewModel? Couch => DataContext as CouchViewModel;

    void OnPrevious(object? sender, RoutedEventArgs e) => Couch?.Move(-1);

    void OnNext(object? sender, RoutedEventArgs e) => Couch?.Move(1);

    void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        // Down or right goes on along the list. A touchpad sends small parts of a notch: added up.
        _wheel += e.Delta.X != 0 ? e.Delta.X : e.Delta.Y;
        var notches = (int)_wheel;
        if (notches != 0)
        {
            _wheel -= notches;
            Couch?.Move(-notches);
        }

        e.Handled = true;
    }

    void OnDrag(object? sender, PointerEventArgs e)
    {
        if (_dragFrom is not { } from || !e.GetCurrentPoint(Cards).Properties.IsLeftButtonPressed)
        {
            _dragFrom = null;
            return;
        }

        var steps = (int)((e.GetPosition(Cards).X - from) / DragStep);
        if (steps != 0)
        {
            _dragFrom = from + steps * DragStep;
            // Pulled to the left, the later tables come into view.
            Couch?.Move(-steps);
        }
    }

    void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        // On a card, not the space between them.
        if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true) != null)
        {
            Couch?.PlaySelected();
        }
    }

    /// <summary>The keyboard's own keys (a cabinet board's buttons come through ButtonNavigator). Whether used.</summary>
    public static bool HandleKey(CouchViewModel couch, Key key)
    {
        switch (key)
        {
            case Key.Left:
                couch.Move(-1);
                return true;
            case Key.Right:
                couch.Move(1);
                return true;
            case Key.Up:
                couch.MoveList(-1);
                return true;
            case Key.Down:
                couch.MoveList(1);
                return true;
            case Key.PageUp:
                couch.JumpLetter(-1);
                return true;
            case Key.PageDown:
                couch.JumpLetter(1);
                return true;
            case Key.Enter or Key.Space:
                couch.PlaySelected();
                return true;
            case Key.F:
                couch.ToggleFavourite();
                return true;
            case Key.Escape:
                couch.Close();
                return true;
            default:
                return false;
        }
    }
}
