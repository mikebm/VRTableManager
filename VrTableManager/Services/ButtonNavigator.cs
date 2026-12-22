using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using VrTableManager.Lobby;
using VrTableManager.ViewModels;
using VrTableManager.Views;
using VrTableManager.Views.MyTables;

namespace VrTableManager.Services;

/// <summary>
/// Moves around the manager with the buttons set up in VPX (<see cref="CabinetButtons"/>), from a keyboard (a
/// cabinet board that types Shift, Ctrl and 1) or a joystick (<see cref="JoystickReader"/>):
/// left and right flipper move left and right, magna-save up and down, Start or Launch presses the button, Exit
/// goes back, Credit changes the tab and Extra ball the play mode. In a menu or a list, the flippers go up and down it.
/// </summary>
public sealed class ButtonNavigator : IDisposable
{
    readonly MainWindow _window;
    readonly MainViewModel _vm;
    readonly JoystickReader _joysticks;
    volatile CabinetButtons _buttons = CabinetButtons.None;

    // A Shift, Ctrl or Alt button acts when it's let go, and only if nothing else was pressed meanwhile: Shift+Tab,
    // Shift-click and Ctrl+1 keep working.
    Key? _modifier;
    bool _otherInput;

    public ButtonNavigator(MainWindow window, MainViewModel vm)
    {
        _window = window;
        _vm = vm;
        _joysticks = new JoystickReader(
            () => _buttons,
            a => Dispatcher.UIThread.Post(() => Perform(a))
        );
        window.AddHandler(InputElement.KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        window.AddHandler(InputElement.KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        window.AddHandler(
            InputElement.PointerPressedEvent,
            (_, _) => _otherInput = true,
            RoutingStrategies.Tunnel
        );
        window.Activated += (_, _) => Reload();
        // A key let go while another window had the focus never arrives here.
        window.Deactivated += (_, _) => _modifier = null;
        Reload();
        _joysticks.Seen += text =>
            Dispatcher.UIThread.Post(() => _vm.Play.ButtonNavigationLastPress = text);
        _joysticks.DevicesChanged += text =>
            Dispatcher.UIThread.Post(() => _vm.Play.ButtonNavigationStatus = text);
        if (!OperatingSystem.IsWindows() || !_joysticks.Start())
        {
            // No joystick reading: the keyboard still works.
            _vm.Play.ButtonNavigationStatus =
                "Controllers can't be read here. The keyboard still works.";
        }
    }

    /// <summary>Reads the buttons VPX has for the current play mode (they may have been changed since).</summary>
    public void Reload()
    {
        try
        {
            _buttons = CabinetButtons.Load(_vm.Settings, _vm.Settings.CurrentPlayMode);
        }
        catch (Exception)
        {
            _buttons = CabinetButtons.None;
        }
    }

    // Not while a table the manager started is running: the buttons are the table's then.
    bool Enabled => _vm.Settings.ButtonNavigation && !_vm.Play.TableRunning;

    static KeyModifiers FlagOf(Key key) =>
        key is Key.LeftShift or Key.RightShift ? KeyModifiers.Shift
        : key is Key.LeftCtrl or Key.RightCtrl ? KeyModifiers.Control
        : KeyModifiers.Alt;

    // ---- Keyboard ----

    static readonly HashSet<Key> Modifiers =
    [
        Key.LeftShift,
        Key.RightShift,
        Key.LeftCtrl,
        Key.RightCtrl,
        Key.LeftAlt,
        Key.RightAlt,
    ];

    // Keys the controls already handle themselves.
    static readonly HashSet<Key> Native =
    [
        Key.Up,
        Key.Down,
        Key.Left,
        Key.Right,
        Key.Enter,
        Key.Escape,
        Key.Tab,
        Key.Space,
        Key.Back,
        Key.Home,
        Key.End,
        Key.PageUp,
        Key.PageDown,
        Key.Delete,
    ];

    static bool Typing(InputElement? focused) =>
        focused is TextBox or NumericUpDown || focused?.FindAncestorOfType<TextBox>() != null;

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (!Enabled || e.Handled || !_window.IsActive)
        {
            return;
        }

        // The key that was being held isn't any more (its key-up was missed): start over.
        if (_modifier is { } held && !e.KeyModifiers.HasFlag(FlagOf(held)))
        {
            _modifier = null;
        }

        if (Modifiers.Contains(e.Key))
        {
            if (_modifier == null)
            {
                _modifier = e.Key;
                _otherInput = false;
            }
            else if (_modifier != e.Key)
            {
                _otherInput = true;
            }

            return;
        }

        _otherInput = true;
        if (
            e.KeyModifiers != KeyModifiers.None
            || Native.Contains(e.Key)
            || Typing(_window.FocusManager?.GetFocusedElement() as InputElement)
            || ScanCodes.From(e.PhysicalKey) is not { } scancode
        )
        {
            return;
        }

        var action = _buttons.ForKey(scancode);
        if (action != CabinetAction.None)
        {
            e.Handled = true;
            Perform(action);
        }
    }

    void OnKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key != _modifier)
        {
            return;
        }

        _modifier = null;
        if (
            !Enabled
            || _otherInput
            || !_window.IsActive
            || Typing(_window.FocusManager?.GetFocusedElement() as InputElement)
            || ScanCodes.From(e.PhysicalKey) is not { } scancode
        )
        {
            return;
        }

        var action = _buttons.ForKey(scancode);
        if (action != CabinetAction.None)
        {
            Perform(action);
        }
    }

    // ---- Doing it ----

    /// <summary>
    /// Does what a button means. Only the main window is driven, from the keyboard and a controller alike: a dialog
    /// or the screen-number labels keep their own input.
    /// </summary>
    public void Perform(CabinetAction action)
    {
        try
        {
            Act(action);
        }
        catch (Exception e)
        {
            _vm.Play.ButtonNavigationStatus = "A button didn't work: " + e.Message;
        }
    }

    void Act(CabinetAction action)
    {
        if (!Enabled)
        {
            return;
        }

        if (!_window.IsActive)
        {
            // One of the app's own pop-ups is in front.
            if (_window.OwnedWindows.FirstOrDefault(w => w.IsActive) is { } dialog)
            {
                ActInDialog(dialog, action);
            }

            return;
        }

        // Couch mode has its own way around.
        if (_vm.Couch.IsOpen)
        {
            _vm.Couch.Perform(action);
            return;
        }

        var window = _window;
        var main = true;
        var focused = window.FocusManager?.GetFocusedElement() as InputElement;
        // Nothing to move yet: the first press only picks where to start.
        if (focused == null)
        {
            if (action != CabinetAction.Leave)
            {
                window.FocusManager?.TryMoveFocus(NavigationDirection.Next);
            }

            return;
        }

        var inMenu = IsInMenu(focused);
        if (main && !inMenu && CardAction(window, focused, action))
        {
            return;
        }

        switch (action)
        {
            case CabinetAction.PrevTable:
                Move(window, focused, inMenu ? Key.Up : Key.Left, NavigationDirection.Left);
                break;
            case CabinetAction.NextTable:
                Move(window, focused, inMenu ? Key.Down : Key.Right, NavigationDirection.Right);
                break;
            case CabinetAction.PrevLetter:
                Move(window, focused, Key.Up, NavigationDirection.Up);
                break;
            case CabinetAction.NextLetter:
                Move(window, focused, Key.Down, NavigationDirection.Down);
                break;
            case CabinetAction.Play:
                Press(focused, Key.Enter);
                break;
            case CabinetAction.Leave:
                if (inMenu)
                {
                    Press(focused, Key.Escape);
                }
                else
                {
                    _vm.MainTab = 0;
                }

                break;
            case CabinetAction.Filter or CabinetAction.NextTab when main && !inMenu:
                _vm.MainTab = (_vm.MainTab + 1) % 3;
                break;
            case CabinetAction.PrevTab when main && !inMenu:
                _vm.MainTab = (_vm.MainTab + 2) % 3;
                break;
            case CabinetAction.Random when main && !inMenu:
                var modes = Enum.GetValues<PlayMode>();
                _vm.Play.SwitchTo(modes[(Array.IndexOf(modes, _vm.Play.Mode) + 1) % modes.Length]);
                break;
        }
    }

    /// <summary>
    /// In a pop-up: the first press lights the main button (where there's a Cancel first, as before something is
    /// deleted, that one), the directions move between buttons, A or Start presses and B or Exit closes.
    /// </summary>
    static void ActInDialog(Window dialog, CabinetAction action)
    {
        var focused = dialog.FocusManager?.GetFocusedElement() as InputElement;
        if (focused != null && IsInMenu(focused))
        {
            if (action is CabinetAction.PrevLetter or CabinetAction.PrevTable)
            {
                Press(focused, Key.Up);
            }
            else if (action is CabinetAction.NextLetter or CabinetAction.NextTable)
            {
                Press(focused, Key.Down);
            }
            else if (action is CabinetAction.Play or CabinetAction.Leave)
            {
                Press(focused, action == CabinetAction.Play ? Key.Enter : Key.Escape);
            }

            return;
        }

        if (action == CabinetAction.Leave)
        {
            dialog.Close();
            return;
        }

        if (focused == null || focused == dialog)
        {
            var buttons = dialog
                .GetVisualDescendants()
                .OfType<Button>()
                .Where(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled)
                .ToList();
            (
                buttons.FirstOrDefault(b => b.Classes.Contains("primary"))
                ?? buttons.FirstOrDefault()
            )?.Focus(NavigationMethod.Directional);
            return;
        }

        switch (action)
        {
            case CabinetAction.PrevTable:
                Move(dialog, focused, Key.Left, NavigationDirection.Left);
                break;
            case CabinetAction.NextTable:
                Move(dialog, focused, Key.Right, NavigationDirection.Right);
                break;
            case CabinetAction.PrevLetter:
                Move(dialog, focused, Key.Up, NavigationDirection.Up);
                break;
            case CabinetAction.NextLetter:
                Move(dialog, focused, Key.Down, NavigationDirection.Down);
                break;
            case CabinetAction.Play:
                Press(focused, Key.Enter);
                break;
        }
    }

    /// <summary>
    /// On My Tables, the buttons go from table to table instead of through each card's buttons: left and right to the
    /// one before or after, up and down to the row above or below. Start plays it, and the controller's X opens its
    /// ⋯ menu. Whether it was a table's.
    /// </summary>
    bool CardAction(Window window, InputElement focused, CabinetAction action)
    {
        var card = focused as TableCard ?? focused.FindAncestorOfType<TableCard>();
        if (card == null)
        {
            return false;
        }

        switch (action)
        {
            case CabinetAction.PrevTable:
                MoveCard(window, card, -1, 0);
                return true;
            case CabinetAction.NextTable:
                MoveCard(window, card, 1, 0);
                return true;
            case CabinetAction.PrevLetter:
                MoveCard(window, card, 0, -1);
                return true;
            case CabinetAction.NextLetter:
                MoveCard(window, card, 0, 1);
                return true;
            case CabinetAction.Play when focused == card && card.DataContext is InstalledItem item:
                if (item.CanPlay)
                {
                    _vm.Play.PlayCommand.Execute(item);
                }

                return true;
            case CabinetAction.Favourite:
                card.MoreButton.Focus(NavigationMethod.Directional);
                Press(card.MoreButton, Key.Enter);
                return true;
            default:
                return false;
        }
    }

    static Control? Turned(Window window) =>
        window.FindControl<LayoutTransformControl>("Turned")?.Child;

    static List<List<(TableCard Card, double X)>> CardRows(Window window) =>
        window
            .GetVisualDescendants()
            .OfType<TableCard>()
            .Where(c => c.IsEffectivelyVisible)
            // Measured before any screen turn, so rows are rows.
            .Select(c =>
                (Card: c, At: c.TranslatePoint(default, (Visual?)Turned(window) ?? window) ?? default)
            )
            .OrderBy(c => c.At.Y)
            .Aggregate(
                new List<List<(TableCard Card, Point At)>>(),
                (rows, c) =>
                {
                    // A row starts where a card is more than 10 pixels lower than the row's first.
                    if (rows.Count == 0 || c.At.Y - rows[^1][0].At.Y > 10)
                    {
                        rows.Add([]);
                    }

                    rows[^1].Add(c);
                    return rows;
                }
            )
            .Select(r => r.OrderBy(c => c.At.X).Select(c => (c.Card, c.At.X)).ToList())
            .ToList();

    /// <summary>Focuses the table next to this one. At the bottom or top of what's built, it scrolls a row first.</summary>
    static void MoveCard(Window window, TableCard from, int dx, int dy)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var rows = CardRows(window);
            var row = rows.FindIndex(r => r.Any(c => c.Card == from));
            if (row < 0)
            {
                return;
            }

            var column = rows[row].FindIndex(c => c.Card == from);
            TableCard? target = null;
            if (dx != 0)
            {
                // Along the rows, on to the next row at the end of one.
                var all = rows.SelectMany(r => r).Select(c => c.Card).ToList();
                var at = all.IndexOf(from) + dx;
                target = at >= 0 && at < all.Count ? all[at] : null;
            }
            else if (row + dy >= 0 && row + dy < rows.Count)
            {
                var x = rows[row][column].X;
                target = rows[row + dy].OrderBy(c => Math.Abs(c.X - x)).First().Card;
            }

            if (target != null)
            {
                target.Focus(NavigationMethod.Directional);
                target.BringIntoView();
                return;
            }

            if (from.FindAncestorOfType<ScrollViewer>() is not { } scroll)
            {
                return;
            }

            // The next row isn't built yet: scroll to it, and look again.
            var step = (from.Bounds.Height + 16) * (dx != 0 ? dx : dy);
            scroll.Offset = new Vector(scroll.Offset.X, Math.Max(0, scroll.Offset.Y + step));
            scroll.UpdateLayout();
        }
    }

    /// <summary>In a list that's open (a drop-down, a menu), where left and right don't lead anywhere.</summary>
    static bool IsInMenu(InputElement focused) =>
        focused is ComboBox { IsDropDownOpen: true }
        || focused.FindAncestorOfType<ComboBox>() is { IsDropDownOpen: true }
        || TopLevel.GetTopLevel(focused) is PopupRoot
        || focused.FindAncestorOfType<ContextMenu>() != null
        || focused.FindAncestorOfType<MenuFlyoutPresenter>() != null;

    static void Move(
        Window window,
        InputElement focused,
        Key menuKey,
        NavigationDirection direction
    )
    {
        if (IsInMenu(focused))
        {
            Press(focused, menuKey);
            return;
        }

        // A number box and a slider change their value with left and right; up and down move on.
        if (direction is NavigationDirection.Left or NavigationDirection.Right)
        {
            var right = direction == NavigationDirection.Right;
            if (focused.FindAncestorOfType<NumericUpDown>() is { } number)
            {
                Press(number, right ? Key.Up : Key.Down);
                return;
            }

            if (focused is Slider)
            {
                Press(focused, right ? Key.Right : Key.Left);
                return;
            }
        }

        // On to the next control; a list or drop-down with nowhere to go changes its choice instead.
        if (
            !(window.FocusManager?.TryMoveFocus(ScreenTurn.OnScreen(direction)) ?? false)
            && focused is ComboBox or ListBox
        )
        {
            Press(focused, menuKey);
        }
    }

    /// <summary>Presses and lets go of a key on the control, as if typed.</summary>
    static void Press(InputElement target, Key key)
    {
        foreach (var routed in new[] { InputElement.KeyDownEvent, InputElement.KeyUpEvent })
        {
            target.RaiseEvent(
                new KeyEventArgs
                {
                    RoutedEvent = routed,
                    Key = key,
                    PhysicalKey = PhysicalKey.None,
                    KeyDeviceType = KeyDeviceType.Keyboard,
                    Source = target,
                }
            );
        }
    }

    public void Dispose() => _joysticks.Dispose();
}

/// <summary>SDL's scancodes (what VPX saves for a key) for the keys a cabinet board is likely to type.</summary>
static class ScanCodes
{
    static readonly Dictionary<PhysicalKey, int> Map = Build();

    public static int? From(PhysicalKey key) => Map.TryGetValue(key, out var s) ? s : null;

    static Dictionary<PhysicalKey, int> Build()
    {
        var map = new Dictionary<PhysicalKey, int>();
        for (var i = 0; i < 26; i++)
        {
            map[Enum.Parse<PhysicalKey>(((char)('A' + i)).ToString())] = 4 + i;
        }

        for (var i = 1; i <= 9; i++)
        {
            map[Enum.Parse<PhysicalKey>("Digit" + i)] = 29 + i;
            map[Enum.Parse<PhysicalKey>("NumPad" + i)] = 88 + i;
        }

        map[PhysicalKey.Digit0] = 39;
        map[PhysicalKey.NumPad0] = 98;
        for (var i = 1; i <= 12; i++)
        {
            map[Enum.Parse<PhysicalKey>("F" + i)] = 57 + i;
        }

        map[PhysicalKey.Enter] = 40;
        map[PhysicalKey.Escape] = 41;
        map[PhysicalKey.Backspace] = 42;
        map[PhysicalKey.Tab] = 43;
        map[PhysicalKey.Space] = 44;
        map[PhysicalKey.Minus] = 45;
        map[PhysicalKey.Equal] = 46;
        map[PhysicalKey.BracketLeft] = 47;
        map[PhysicalKey.BracketRight] = 48;
        map[PhysicalKey.Backslash] = 49;
        map[PhysicalKey.Semicolon] = 51;
        map[PhysicalKey.Quote] = 52;
        map[PhysicalKey.Backquote] = 53;
        map[PhysicalKey.Comma] = 54;
        map[PhysicalKey.Period] = 55;
        map[PhysicalKey.Slash] = 56;
        map[PhysicalKey.ArrowRight] = 79;
        map[PhysicalKey.ArrowLeft] = 80;
        map[PhysicalKey.ArrowDown] = 81;
        map[PhysicalKey.ArrowUp] = 82;
        map[PhysicalKey.NumPadDivide] = 84;
        map[PhysicalKey.NumPadMultiply] = 85;
        map[PhysicalKey.NumPadSubtract] = 86;
        map[PhysicalKey.NumPadAdd] = 87;
        map[PhysicalKey.NumPadEnter] = 88;
        map[PhysicalKey.NumPadDecimal] = 99;
        map[PhysicalKey.ControlLeft] = 224;
        map[PhysicalKey.ShiftLeft] = 225;
        map[PhysicalKey.AltLeft] = 226;
        map[PhysicalKey.ControlRight] = 228;
        map[PhysicalKey.ShiftRight] = 229;
        map[PhysicalKey.AltRight] = 230;
        return map;
    }
}
