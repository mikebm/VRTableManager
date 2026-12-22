using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace VrTableManager.Views;

/// <summary>
/// Turns the manager's windows a quarter turn, for a screen that stands sideways while Windows shows it as
/// landscape (<see cref="Services.AppSettings.ScreenTurn"/> and
/// <see cref="Services.AppSettings.CouchScreenTurn"/>).
/// </summary>
public static class ScreenTurn
{
    /// <summary>The narrowest the main window's contents are laid out. A smaller screen scales them down.</summary>
    const double MainWidth = 980;

    static int _turn;

    // Where each popup was asked to open, and where it was put instead.
    static readonly ConditionalWeakTable<Popup, StrongBox<(PlacementMode Asked, PlacementMode Set)>> Placed =
    [];

    /// <summary>The turn in use: 0, 90 or 270 degrees clockwise.</summary>
    public static int Current
    {
        get => _turn;
        set => _turn = value is 90 or 270 ? value : 0;
    }

    // The transform each popup was last given here, and the scale it was built on.
    static readonly ConditionalWeakTable<Control, Tuple<ITransform, ITransform?>> Turns = [];

    // Dropdowns, menus and tooltips open outside the turned contents, so each is turned as it opens. Avalonia sets
    // the transform and size limits again when an open one's page scrolls or resizes, so those are watched too.
    static ScreenTurn()
    {
        Control.LoadedEvent.AddClassHandler<OverlayPopupHost>((host, _) => TurnPopup(host));
        Control.LoadedEvent.AddClassHandler<PopupRoot>((host, _) => TurnPopup(host));

        OverlayPopupHost.TransformProperty.Changed.AddClassHandler<OverlayPopupHost>((h, _) => Keep(h));
        PopupRoot.TransformProperty.Changed.AddClassHandler<PopupRoot>((h, _) => Keep(h));
        foreach (
            var limit in new[]
            {
                Layoutable.WidthProperty,
                Layoutable.HeightProperty,
                Layoutable.MinWidthProperty,
                Layoutable.MinHeightProperty,
                Layoutable.MaxWidthProperty,
                Layoutable.MaxHeightProperty,
            }
        )
        {
            limit.Changed.AddClassHandler<OverlayPopupHost>((h, _) => Keep(h));
            limit.Changed.AddClassHandler<PopupRoot>((h, _) => Keep(h));
        }
    }

    /// <summary>The transform for the main window's contents on a window this size. Null when not turned.</summary>
    public static ITransform? For(Size window)
    {
        if (Current == 0)
        {
            return null;
        }

        // Turned, the contents are as wide as the window is high.
        var scale = window.Height > 0 ? Math.Min(1, window.Height / MainWidth) : 1;
        return new TransformGroup
        {
            Children = { new ScaleTransform(scale, scale), new RotateTransform(Current) },
        };
    }

    /// <summary>
    /// Turns a pop-up window, before it's shown. It then sizes itself to its turned contents, scaled down if
    /// its width is more than <paramref name="room"/>, the height there is for it on the screen.
    /// </summary>
    public static void Turn(Window dialog, double room = double.PositiveInfinity)
    {
        if (Current == 0 || dialog.Content is not Control content)
        {
            return;
        }

        var scale = Math.Min(1, room / dialog.Width);
        content.Width = dialog.Width - content.Margin.Left - content.Margin.Right;
        content.MaxHeight = dialog.MaxHeight;
        dialog.Content = null;
        // In a panel, because LayoutTransformControl clips a child that has a margin.
        dialog.Content = new LayoutTransformControl
        {
            LayoutTransform = new TransformGroup
            {
                Children = { new ScaleTransform(scale, scale), new RotateTransform(Current) },
            },
            Child = new Panel { Children = { content } },
        };
        dialog.Width = double.NaN;
        dialog.MaxHeight = double.PositiveInfinity;
        dialog.SizeToContent = SizeToContent.WidthAndHeight;
    }

    /// <summary>The direction on screen that the player sees as this one.</summary>
    public static NavigationDirection OnScreen(NavigationDirection seen)
    {
        NavigationDirection[] clockwise =
        [
            NavigationDirection.Up,
            NavigationDirection.Right,
            NavigationDirection.Down,
            NavigationDirection.Left,
        ];
        var at = Array.IndexOf(clockwise, seen);
        return at < 0 ? seen : clockwise[(at + Current / 90) % 4];
    }

    /// <summary>The placement on screen that the player sees as this one.</summary>
    public static PlacementMode OnScreen(PlacementMode seen)
    {
        for (var i = 0; i < Current / 90; i++)
        {
            seen = seen switch
            {
                PlacementMode.Bottom => PlacementMode.Left,
                PlacementMode.Left => PlacementMode.Top,
                PlacementMode.Top => PlacementMode.Right,
                PlacementMode.Right => PlacementMode.Bottom,
                PlacementMode.BottomEdgeAlignedLeft => PlacementMode.LeftEdgeAlignedTop,
                PlacementMode.LeftEdgeAlignedTop => PlacementMode.TopEdgeAlignedRight,
                PlacementMode.TopEdgeAlignedRight => PlacementMode.RightEdgeAlignedBottom,
                PlacementMode.RightEdgeAlignedBottom => PlacementMode.BottomEdgeAlignedLeft,
                PlacementMode.BottomEdgeAlignedRight => PlacementMode.LeftEdgeAlignedBottom,
                PlacementMode.LeftEdgeAlignedBottom => PlacementMode.TopEdgeAlignedLeft,
                PlacementMode.TopEdgeAlignedLeft => PlacementMode.RightEdgeAlignedTop,
                PlacementMode.RightEdgeAlignedTop => PlacementMode.BottomEdgeAlignedRight,
                _ => seen,
            };
        }

        return seen;
    }

    static void TurnPopup(Control host)
    {
        if (host.Parent is not Popup popup)
        {
            return;
        }

        var known = Placed.TryGetValue(popup, out var placed);
        if (Current == 0 && !known)
        {
            return;
        }

        // Opened again without being given a new placement: it still has the turned one.
        var asked = known && popup.Placement == placed!.Value.Set ? placed.Value.Asked : popup.Placement;
        var set = OnScreen(asked);
        Placed.AddOrUpdate(popup, new((asked, set)));
        popup.Placement = set;

        Keep(host);
    }

    /// <summary>Turns a popup's transform and size limits, or turns them again after Avalonia has reset them.</summary>
    static void Keep(Control host)
    {
        if (Current == 0 || host.Parent is not Popup popup)
        {
            return;
        }

        var property = host is PopupRoot ? PopupRoot.TransformProperty : OverlayPopupHost.TransformProperty;
        var now = host.GetValue(property) as ITransform;
        // Anything but the turn set here is the popup's scale from the window, set by Avalonia.
        var scale = Turns.TryGetValue(host, out var last) && ReferenceEquals(now, last.Item1) ? last.Item2 : now;
        if (
            last == null
            || !ReferenceEquals(now, last.Item1)
            || Angle(last.Item1) != Current
        )
        {
            var turned = new TransformGroup();
            if (scale is Transform s)
            {
                turned.Children.Add(s);
            }

            turned.Children.Add(new RotateTransform(Current));
            Turns.AddOrUpdate(host, Tuple.Create<ITransform, ITransform?>(turned, scale));
            host.SetValue(property, turned);
        }

        // The size limits are the popup's, as the player sees it: a dropdown is at least as wide as its box.
        var by = scale?.Value.M11 ?? 1;
        (host.Width, host.Height) = (popup.Height * by, popup.Width * by);
        (host.MinWidth, host.MinHeight) = (popup.MinHeight * by, popup.MinWidth * by);
        (host.MaxWidth, host.MaxHeight) = (popup.MaxHeight * by, popup.MaxWidth * by);
    }

    static double Angle(ITransform turned) =>
        ((RotateTransform)((TransformGroup)turned).Children[^1]).Angle;
}
