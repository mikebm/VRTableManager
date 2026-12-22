using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using VrTableManager.Services;
using VrTableManager.ViewModels;

namespace VrTableManager.Views;

public partial class MainWindow : Window, IUiHost
{
    readonly MainViewModel _vm;
    readonly ButtonNavigator _navigator;
    bool _closeConfirmed;

    /// <summary>Ctrl+1, 2 and 3 pick VR, desktop and cabinet play.</summary>
    void OnPlayModeKey(object? sender, KeyEventArgs e)
    {
        // Setup → Controls takes the next key for itself. AltGr, which is Ctrl+Alt, types characters on some keyboards.
        if (e.KeyModifiers != KeyModifiers.Control || _vm.Controls.CapturingRow != null)
        {
            return;
        }

        PlayMode? mode = e.Key switch
        {
            Key.D1 or Key.NumPad1 => PlayMode.Vr,
            Key.D2 or Key.NumPad2 => PlayMode.Desktop,
            Key.D3 or Key.NumPad3 => PlayMode.Cabinet,
            _ => null,
        };
        if (mode is { } picked)
        {
            _vm.Play.SwitchTo(picked);
            e.Handled = true;
        }
    }

    // The window as it was before couch mode took the whole screen.
    WindowState _beforeCouch = WindowState.Normal;

    /// <summary>F11 opens and closes couch mode; in it, the keyboard moves through the tables.</summary>
    void OnCouchKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || _vm.Controls.CapturingRow != null)
        {
            return;
        }

        if (e.Key == Key.F11)
        {
            _vm.Couch.Toggle();
            e.Handled = true;
        }
        else if (_vm.Couch.IsOpen)
        {
            e.Handled = CouchView.HandleKey(_vm.Couch, e.Key);
        }
    }

    /// <summary>Full screen for couch mode, and back again.</summary>
    void ShowCouch(bool open)
    {
        TurnContents(); // couch mode has a turn of its own

        if (open)
        {
            _beforeCouch = _maximized ? WindowState.Maximized : WindowState.Normal;
            WindowState = WindowState.FullScreen;
            // So the keys come here, and not to a control that's now hidden.
            Dispatcher.UIThread.Post(() => CouchScreen.Focus());
        }
        else
        {
            WindowState = _beforeCouch;
            // Focus is still in the screen that's now hidden: back to the tabs, so the buttons move from there.
            Dispatcher.UIThread.Post(() =>
                NavTabs.ContainerFromIndex(NavTabs.SelectedIndex)?.Focus()
            );
        }
    }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm = new MainViewModel(this);
        RestorePlacement();
        TurnContents();
        Resized += (_, _) => TurnContents();
        _vm.PropertyChanged += (_, e) =>
        {
            if (
                e.PropertyName
                is nameof(MainViewModel.ScreenTurnIndex)
                    or nameof(MainViewModel.CouchScreenTurnIndex)
            )
            {
                TurnContents();
            }
        };
        AddHandler(KeyDownEvent, OnPlayModeKey, RoutingStrategies.Tunnel);
        // Before the navigator, so a key couch mode uses isn't acted on twice.
        AddHandler(KeyDownEvent, OnCouchKey, RoutingStrategies.Tunnel);
        _navigator = new ButtonNavigator(this, _vm);
        _vm.Couch.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CouchViewModel.IsOpen))
            {
                ShowCouch(_vm.Couch.IsOpen);
            }
        };
        // After a table: it was played, so the lists may have changed.
        Activated += (_, _) => _vm.Couch.Refresh();
        _vm.Play.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayViewModel.Mode))
            {
                _navigator.Reload();
            }
        };
        Closed += (_, _) => _navigator.Dispose();
        Opened += async (_, _) =>
        {
            StartupLog.Mark("window open");
            _ = Task.Run(Services.PinemhiSession.Sweep); // after a crash mid-game
            var library = _vm.Library.LoadInstalledAsync();
            if (_vm.Settings.StartInCouchMode)
            {
                _vm.Couch.Open();
            }

            await _vm.WarnIfSettingsUnreadableAsync();
            var catalog = _vm.Catalog.LoadCatalogAsync();
            await library;
            await catalog;
        };
        Closing += async (_, e) =>
        {
            // Downloads running? Ask first; if closing anyway, they're offered again next launch.
            var running = _vm.Downloads.RunningJobCount;
            if (!_closeConfirmed && running > 0 && !_vm.Updates.ClosingForUpdate)
            {
                e.Cancel = true;
                var pick = await ChoiceAsync(
                    running == 1
                        ? "A download is still running"
                        : $"{running} downloads are still running",
                    "If you close now they stop, and VR Table Manager offers to start downloads again the next time you open it. A table copy you have to start again yourself.",
                    ["KEEP OPEN", "CLOSE ANYWAY"]
                );
                if (pick == 1)
                {
                    _closeConfirmed = true;
                    Close();
                }
                return;
            }
            // The VPX folder box saves when it is left: closing while still in it saves it too.
            if (
                FocusManager?.GetFocusedElement() is TextBox
                {
                    Name: "VpxDirBox",
                    DataContext: ViewModels.VpxViewModel vpx
                } box
            )
            {
                vpx.VpxDir = box.Text ?? "";
            }
            SavePlacement();
            _vm.Controls.CancelKeyCapture();
            _vm.Controls.ReleaseControllers(); // SDL shut down before the process ends, not torn down under it
            _vm.PrepareToClose();
            await _vm.DisposeAsync();
        };
    }

    /// <summary>
    /// Turns everything in the window, as Setup → Pinball cabinet says for the table manager or for couch mode,
    /// whichever is showing.
    /// </summary>
    void TurnContents()
    {
        ScreenTurn.Current = _vm.Couch.IsOpen
            ? _vm.Settings.CouchScreenTurn
            : _vm.Settings.ScreenTurn;
        Turned.LayoutTransform = ScreenTurn.For(ClientSize);
    }

    /// <summary>Shows a pop-up over this window, turned the same way.</summary>
    Task ShowTurnedAsync(Window dialog)
    {
        // Turned, the pop-up's width runs up the screen; 40 is its title bar.
        var room =
            Screens.ScreenFromWindow(this) is { } screen
                ? screen.WorkingArea.Height / screen.Scaling - 40
                : double.PositiveInfinity;
        ScreenTurn.Turn(dialog, room);
        return dialog.ShowDialog(this);
    }

    // The window's last normal (not maximized or minimized) spot, and whether it's maximized over it.
    PixelPoint _normalPosition;
    Size _normalSize;
    bool _maximized;

    /// <summary>Opens where the window was when the app last closed, if that spot is still on a screen.</summary>
    void RestorePlacement()
    {
        _normalPosition = Position;
        _normalSize = new(Width, Height);
        if (_vm.Settings.MainWindow is { } p && p.Width >= MinWidth && p.Height >= MinHeight)
        {
            // A monitor unplugged since: only use the spot when its title bar is on a screen now.
            var titleBar = new PixelRect(p.X + 40, p.Y + 8, 200, 24);
            if (Screens.All.Any(s => s.WorkingArea.Intersects(titleBar)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Position = new PixelPoint(p.X, p.Y);
                _normalPosition = Position;
            }
            Width = p.Width;
            Height = p.Height;
            _normalSize = new(p.Width, p.Height);
            if (p.Maximized)
            {
                WindowState = WindowState.Maximized;
                _maximized = true;
            }
        }

        // Windows reports the new size and spot before the new state: maximizing resizes while the state still says
        // Normal. Look once the state has caught up, so a maximized or minimized spot is never taken as the normal one.
        PositionChanged += (_, _) => Dispatcher.UIThread.Post(SampleNormal);
        Resized += (_, _) => Dispatcher.UIThread.Post(SampleNormal);
        PropertyChanged += (_, e) =>
        {
            // Couch mode's full screen isn't how the window was left.
            if (
                e.Property == WindowStateProperty
                && WindowState != WindowState.Minimized
                && _vm?.Couch.IsOpen != true
            )
            {
                _maximized = WindowState is WindowState.Maximized or WindowState.FullScreen;
            }
        };
    }

    void SampleNormal()
    {
        if (WindowState == WindowState.Normal)
        {
            _normalPosition = Position;
            _normalSize = ClientSize;
        }
    }

    void SavePlacement()
    {
        try
        {
            SampleNormal();
            var placement = new WindowPlacement
            {
                X = _normalPosition.X,
                Y = _normalPosition.Y,
                Width = _normalSize.Width,
                Height = _normalSize.Height,
                Maximized = _maximized,
            };
            _vm.Settings.MainWindow = placement;
            // Only the placement: the file can hold newer settings than this copy (a backup restored meanwhile).
            var onDisk = AppSettings.LoadFrom(_vm.Settings.SourcePath ?? AppSettings.DefaultPath);
            onDisk.MainWindow = placement;
            onDisk.Save();
        }
        catch
        { /* next launch opens at the default spot */
        }
    }

    public async Task<string?> PickFolderAsync(string title)
    {
        var res = await StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions { Title = title }
        );
        return res.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<string?> PickFileAsync(
        string title,
        string pattern,
        string? preferredName = null,
        string? startFolder = null
    )
    {
        // pattern: one or more globs separated by ';' ("*.png;*.jpg").
        var all = new FilePickerFileType(
            pattern == "*.zip" ? "All ROM zips (*.zip)" : pattern.Replace(";", ", ")
        )
        {
            Patterns = pattern.Split(';'),
        };
        var options = new FilePickerOpenOptions
        {
            Title = title,
            // The first filter is the one selected when the dialog opens.
            FileTypeFilter =
                preferredName != null
                    ? [new FilePickerFileType(preferredName) { Patterns = [preferredName] }, all]
                    : [all],
        };
        if (startFolder != null && Directory.Exists(startFolder))
        {
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(
                startFolder
            );
        }

        var res = await StorageProvider.OpenFilePickerAsync(options);
        return res.FirstOrDefault()?.TryGetLocalPath();
    }

    public async Task<bool> ConfirmAsync(string title, string message, string okLabel = "Delete")
    {
        var result = false;
        var dialog = new Window
        {
            Title = title,
            Width = 460,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        var ok = new Button { Content = okLabel, Classes = { "accent" } };
        var cancel = new Button { Content = "Cancel" };
        ok.Click += (_, _) =>
        {
            result = true;
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, ok },
                },
            },
        };
        await ShowTurnedAsync(dialog);
        return result;
    }

    public async Task<string?> AskTextAsync(
        string title,
        string message,
        string initial,
        string okLabel,
        bool isPassword = false
    )
    {
        string? result = null;
        var dialog = new Window
        {
            Title = title,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = Icon,
        };
        var box = new TextBox
        {
            Text = initial,
            MaxLength = isPassword ? 256 : 80,
            PasswordChar = isPassword ? '*' : '\0',
        };
        var ok = new Button
        {
            Content = okLabel,
            Classes = { "primary" },
            IsDefault = true,
        };
        var cancel = new Button { Content = "CANCEL", IsCancel = true };
        ok.Click += (_, _) =>
        {
            result = box.Text ?? "";
            dialog.Close();
        };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new(24),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, Classes = { "h2" } },
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "body" },
                },
                box,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, ok },
                },
            },
        };
        dialog.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        await ShowTurnedAsync(dialog);
        return result;
    }

    public async Task<string?> PickSaveFileAsync(
        string title,
        string suggestedName,
        string pattern,
        string? startFolder = null
    )
    {
        var options = new FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
            DefaultExtension = Path.GetExtension(pattern),
            FileTypeChoices = [new FilePickerFileType(pattern) { Patterns = [pattern] }],
        };
        if (startFolder != null)
        {
            options.SuggestedStartLocation = await StorageProvider.TryGetFolderFromPathAsync(
                startFolder
            );
        }

        var file = await StorageProvider.SaveFilePickerAsync(options);
        return file?.TryGetLocalPath();
    }

    public async Task<int> ChoiceAsync(
        string title,
        string message,
        string[] buttons,
        string? details = null
    )
    {
        var result = -1;
        var dialog = new Window
        {
            Title = title,
            Width = details == null ? 560 : 760,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = Icon,
        };
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = new Button { Content = buttons[i], Margin = new(8, 8, 0, 0) };
            if (i == 0)
            {
                b.Classes.Add("primary");
            }

            b.Click += (_, _) =>
            {
                result = index;
                dialog.Close();
            };
            row.Children.Add(b);
        }
        var panel = new StackPanel
        {
            Margin = new(24),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, Classes = { "h2" } },
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "body" },
                },
            },
        };
        if (details != null)
        {
            panel.Children.Add(
                new Border
                {
                    Classes = { "panel" },
                    Padding = new(12),
                    MaxHeight = 320,
                    Child = new ScrollViewer
                    {
                        HorizontalScrollBarVisibility = Avalonia
                            .Controls
                            .Primitives
                            .ScrollBarVisibility
                            .Auto,
                        Content = new SelectableTextBlock
                        {
                            Text = details,
                            Classes = { "mono" },
                            FontSize = 11.5,
                        },
                    },
                }
            );
        }

        panel.Children.Add(row);
        dialog.Content = panel;
        await ShowTurnedAsync(dialog);
        return result;
    }

    public async Task<(int Button, IReadOnlyList<int> Ticked)> CheckListAsync(
        string title,
        string message,
        IReadOnlyList<CheckRow> rows,
        string[] buttons
    )
    {
        var result = -1;
        var dialog = new Window
        {
            Title = title,
            Width = 640,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = Icon,
        };
        var boxes = rows.Select(r => new CheckBox
            {
                IsChecked = r.Ticked,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = r.Title, TextWrapping = TextWrapping.Wrap },
                        new TextBlock
                        {
                            Text = r.Detail,
                            TextWrapping = TextWrapping.Wrap,
                            Classes = { "muted" },
                        },
                    },
                },
            })
            .ToList();
        var list = new StackPanel { Spacing = 6 };
        list.Children.AddRange(boxes);
        var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = new Button { Content = buttons[i], Margin = new(8, 8, 0, 0) };
            if (i == 0)
            {
                b.Classes.Add("primary");
                void Enable() => b.IsEnabled = boxes.Any(x => x.IsChecked == true);
                foreach (var box in boxes)
                {
                    box.IsCheckedChanged += (_, _) => Enable();
                }
                Enable();
            }

            b.Click += (_, _) =>
            {
                result = index;
                dialog.Close();
            };
            row.Children.Add(b);
        }
        dialog.Content = new StackPanel
        {
            Margin = new(24),
            Spacing = 14,
            Children =
            {
                new TextBlock
                {
                    Text = title,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "h2" },
                },
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "body" },
                },
                new ScrollViewer { MaxHeight = 340, Content = list },
                row,
            },
        };
        await ShowTurnedAsync(dialog);
        return (
            result,
            [.. Enumerable.Range(0, boxes.Count).Where(i => boxes[i].IsChecked == true)]
        );
    }

    public bool DialogOpen => OwnedWindows.Count > 0;

    public Task ShowScoresAsync(ScoresViewModel scores) =>
        ShowTurnedAsync(new Shared.ScoresWindow { DataContext = scores, Icon = Icon });

    public async Task<T?> PickAsync<T>(
        string title,
        string message,
        Func<string, IReadOnlyList<(T Value, string Label)>> items,
        string okLabel,
        string? query = null
    )
        where T : class
    {
        T? result = null;
        var dialog = new Window
        {
            Title = title,
            Width = 640,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Icon = Icon,
        };
        IReadOnlyList<(T Value, string Label)> shown = [];
        var list = new ListBox { Height = 320 };
        var empty = new TextBlock
        {
            Classes = { "body" },
            Opacity = 0.7,
            Margin = new(4, 0),
            IsVisible = false,
        };
        var ok = new Button
        {
            Content = okLabel,
            Classes = { "primary" },
            IsDefault = true,
            IsEnabled = false,
        };
        var cancel = new Button { Content = "CANCEL", IsCancel = true };
        void Fill(string text)
        {
            shown = items(text);
            list.ItemsSource = shown
                .Select(i => new TextBlock { Text = i.Label, TextWrapping = TextWrapping.Wrap })
                .ToList();
            list.SelectedIndex = shown.Count > 0 ? 0 : -1;
            empty.IsVisible = shown.Count == 0;
            empty.Text = string.IsNullOrWhiteSpace(text)
                ? "Type the table's name."
                : "Nothing in the catalog matches that.";
        }
        void Pick()
        {
            if (list.SelectedIndex >= 0 && list.SelectedIndex < shown.Count)
            {
                result = shown[list.SelectedIndex].Value;
                dialog.Close();
            }
        }
        list.SelectionChanged += (_, _) => ok.IsEnabled = list.SelectedIndex >= 0;
        // Only a double-tap on a row picks it, not one on the empty space below the rows.
        list.DoubleTapped += (_, e) =>
        {
            if (
                e.Source is Avalonia.Visual v
                && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ListBoxItem>(v, true)
                    != null
            )
            {
                Pick();
            }
        };
        ok.Click += (_, _) => Pick();
        cancel.Click += (_, _) => dialog.Close();

        var panel = new StackPanel
        {
            Margin = new(24),
            Spacing = 14,
            Children =
            {
                new TextBlock { Text = title, Classes = { "h2" } },
                new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { "body" },
                },
            },
        };
        TextBox? box = null;
        if (query != null)
        {
            box = new TextBox
            {
                Text = query,
                MaxLength = 80,
                PlaceholderText = "Search the catalog",
            };
            box.TextChanged += (_, _) => Fill(box.Text ?? "");
            // Down arrow from the box goes to the list, as in a search field.
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Avalonia.Input.Key.Down && shown.Count > 0)
                {
                    list.Focus();
                    e.Handled = true;
                }
            };
            panel.Children.Add(box);
        }
        panel.Children.Add(empty);
        panel.Children.Add(list);
        panel.Children.Add(
            new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
                Children = { cancel, ok },
            }
        );
        dialog.Content = panel;
        Fill(query ?? "");
        dialog.Opened += (_, _) =>
        {
            if (box != null)
            {
                box.Focus();
                box.SelectAll();
            }
            else
            {
                list.Focus();
            }
        };
        await ShowTurnedAsync(dialog);
        return result;
    }

    IReadOnlyList<VrTableManager.Lobby.CabinetScreen> IUiHost.Screens() =>
        [
            .. Screens.All.Select(s => new VrTableManager.Lobby.CabinetScreen(
                s.Bounds.X,
                s.Bounds.Y,
                s.Bounds.Width,
                s.Bounds.Height,
                s.IsPrimary
            )),
        ];

    public void ShowScreenLabels(IReadOnlyList<VrTableManager.Services.Display> displays)
    {
        for (var i = 0; i < displays.Count; i++)
        {
            var d = displays[i];
            var label = new Window
            {
                WindowDecorations = WindowDecorations.None,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                CanResize = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Position = new PixelPoint(d.X, d.Y),
                Width = 1,
                Height = 1,
                Background = Brushes.Black,
                Content = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = (i + 1).ToString(),
                            FontSize = 220,
                            FontWeight = FontWeight.Bold,
                            Foreground = Brushes.White,
                            HorizontalAlignment = HorizontalAlignment.Center,
                        },
                        new TextBlock
                        {
                            Text = d.Label,
                            FontSize = 28,
                            Foreground = Brushes.LightGray,
                            HorizontalAlignment = HorizontalAlignment.Center,
                        },
                    },
                },
            };
            label.Opened += (_, _) =>
            {
                // Sized in the screen's own pixels: Width and Height are in scaled units.
                var scale = label.RenderScaling;
                label.Width = d.Width / scale;
                label.Height = d.Height / scale;
                label.Position = new PixelPoint(d.X, d.Y);
            };
            label.PointerPressed += (_, _) => label.Close();
            label.Show();
            DispatcherTimer.RunOnce(
                () =>
                {
                    if (label.IsVisible)
                    {
                        label.Close();
                    }
                },
                TimeSpan.FromSeconds(5)
            );
        }
    }

    public void HideForPlay() => WindowState = WindowState.Minimized;

    public void ShowAfterPlay()
    {
        WindowState =
            _vm.Couch.IsOpen ? WindowState.FullScreen
            : _maximized ? WindowState.Maximized
            : WindowState.Normal;
        Activate();
    }

    public void OpenExternal(string pathOrUrl)
    {
        try
        {
            Process.Start(new ProcessStartInfo(pathOrUrl) { UseShellExecute = true });
        }
        catch
        { /* nothing registered to open it */
        }
    }
}

public static class Converters
{
    public static readonly IValueConverter ErrorBrush = new FuncValueConverter<bool, IBrush>(
        isError => isError ? Brushes.IndianRed : Brushes.Gainsboro
    );

    public static readonly IValueConverter NonZero = new FuncValueConverter<int, bool>(n => n != 0);
    public static readonly IValueConverter IsZero = new FuncValueConverter<int, bool>(n => n == 0);
    public static readonly IValueConverter Star = new FuncValueConverter<bool, string>(on =>
        on ? "★" : "☆"
    );

    /// <summary>
    /// Setup's section rail and pages: true when the bound section is the parameter. Back from a rail button that
    /// was switched on it picks that section; one switched off (because another was picked) changes nothing.
    /// </summary>
    public static readonly IValueConverter SectionIs = new SectionConverter();

    sealed class SectionConverter : IValueConverter
    {
        public object? Convert(
            object? value,
            Type targetType,
            object? parameter,
            System.Globalization.CultureInfo culture
        ) => value is string s && s == parameter as string;

        public object? ConvertBack(
            object? value,
            Type targetType,
            object? parameter,
            System.Globalization.CultureInfo culture
        ) => value is true ? parameter : Avalonia.Data.BindingOperations.DoNothing;
    }

    /// <summary>
    /// An update line ("v10.8.0 → v10.8.1 (40 MB)") as "You have v10.8.0 · NEW v10.8.1 (40 MB)", the new version
    /// in bright green so it stands out. Text without " → " is shown as it is.
    /// </summary>
    public static readonly IValueConverter VersionChange = new FuncValueConverter<
        string?,
        InlineCollection
    >(text =>
    {
        var inlines = new InlineCollection();
        var at = text?.IndexOf(" → ", StringComparison.Ordinal) ?? -1;
        if (text == null || at < 0)
        {
            inlines.Add(new Run(text ?? ""));
            return inlines;
        }
        var old = text[..at];
        var next = text[(at + 3)..];
        var space = next.IndexOf(' ');
        var (tag, rest) = space < 0 ? (next, "") : (next[..space], next[space..]);
        if (tag.EndsWith('.'))
        {
            (tag, rest) = (tag[..^1], "." + rest); // "v10.8.1-6815-f99. Newer…": the full stop isn't part of it
        }
        var green = new SolidColorBrush(Color.Parse("#63C46E"));
        var muted = new SolidColorBrush(Color.Parse("#9B9BA4"));
        if (old.StartsWith(VrTableManager.Services.VpxSetup.PinnedMark, StringComparison.Ordinal))
        {
            // A build you picked and are staying on: yours in yellow, so it reads as held rather than behind.
            var amber = new SolidColorBrush(Color.Parse("#FFB547"));
            inlines.Add(new Run("You have ") { Foreground = muted });
            inlines.Add(
                new Run($"{old[VrTableManager.Services.VpxSetup.PinnedMark.Length..]} PINNED")
                {
                    Foreground = amber,
                    FontWeight = FontWeight.Bold,
                }
            );
            inlines.Add(new Run("   "));
        }
        else
        {
            inlines.Add(new Run($"You have {old}   ") { Foreground = muted });
        }
        inlines.Add(new Run("NEW ") { Foreground = green, FontWeight = FontWeight.Bold });
        inlines.Add(new Run(tag) { Foreground = green, FontWeight = FontWeight.Bold });
        inlines.Add(new Run(rest));
        return inlines;
    });

    public static readonly IValueConverter StarBrush = new FuncValueConverter<bool, IBrush>(on =>
        on
            ? new SolidColorBrush(Color.Parse("#FFB547"))
            : new SolidColorBrush(Color.Parse("#9B9BA4"))
    );
}
