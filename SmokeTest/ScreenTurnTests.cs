using Avalonia.Controls;
using Avalonia.Input;
using VrTableManager.Views;

/// <summary>Turning the manager for a sideways screen (ScreenTurn).</summary>
public class ScreenTurnTests
{
    [Fact]
    public void AllChecks() => Ensure.All(Run());

    public static IEnumerable<(bool, string)> Run()
    {
        var was = ScreenTurn.Current;
        try
        {
            ScreenTurn.Current = 90;
            yield return (
                ScreenTurn.OnScreen(NavigationDirection.Left) == NavigationDirection.Up
                    && ScreenTurn.OnScreen(NavigationDirection.Down) == NavigationDirection.Left
                    && ScreenTurn.OnScreen(PlacementMode.Bottom) == PlacementMode.Left
                    && ScreenTurn.OnScreen(PlacementMode.BottomEdgeAlignedLeft)
                        == PlacementMode.LeftEdgeAlignedTop,
                "screen turn: clockwise, the player's left is up the screen and below is to its left"
            );
            ScreenTurn.Current = 270;
            yield return (
                ScreenTurn.OnScreen(NavigationDirection.Left) == NavigationDirection.Down
                    && ScreenTurn.OnScreen(PlacementMode.Bottom) == PlacementMode.Right
                    && ScreenTurn.OnScreen(PlacementMode.RightEdgeAlignedTop)
                        == PlacementMode.TopEdgeAlignedLeft,
                "screen turn: counterclockwise, the player's left is down the screen and below is to its right"
            );
            ScreenTurn.Current = 180;
            yield return (
                ScreenTurn.Current == 0
                    && ScreenTurn.OnScreen(NavigationDirection.Left) == NavigationDirection.Left
                    && ScreenTurn.For(new(1920, 1080)) == null,
                "screen turn: only quarter turns; anything else leaves the app as it is"
            );
        }
        finally
        {
            ScreenTurn.Current = was;
        }
    }
}
