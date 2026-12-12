using Godot;
using VrTableManager.Lobby;

namespace VrLobby;

/// <summary>
/// A cabinet's backbox screen: a second window with the picked table's backglass, else its logo, else its title. It
/// never takes the keyboard, and it's hidden while a table plays, whose own backglass has that screen then.
/// </summary>
public partial class BackboxScreen : Node
{
    /// <summary>A whole screen's worth, where a cabinet in the ring only needs half that.</summary>
    const int MaxSide = 2048;

    // Its own loader: the ring's keeps smaller copies of the same pictures.
    readonly ArtLoader _art = new() { KeepTextures = 8 };
    readonly Window _window = new()
    {
        Title = "VR Pinball Lobby backbox",
        Borderless = true,
        Unfocusable = true,
        AlwaysOnTop = true, // over the taskbar; hidden while a table has the screen
        InitialPosition = Window.WindowInitialPosition.Absolute,
        Visible = false,
    };
    readonly TextureRect _picture = new()
    {
        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
        TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps,
    };
    readonly Label _title = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
    };
    string? _glass,
        _wheel,
        _fallback;
    bool _hasGlass;

    /// <summary>The picture asked for, for the self-test and the log.</summary>
    public string? Wanted => _glass ?? _wheel;

    public void Open(Vector2I position, Vector2I size, Font? font)
    {
        _window.Position = position;
        _window.Size = size;
        var black = new ColorRect { Color = Colors.Black };
        _window.AddChild(black);
        _window.AddChild(_picture);
        _window.AddChild(_title);
        foreach (var c in new Control[] { black, _picture, _title })
        {
            c.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        }

        if (font != null)
        {
            _title.AddThemeFontOverride("font", font);
        }

        _title.AddThemeFontSizeOverride("font_size", Math.Max(size.Y / 14, 24));
        _title.AddThemeColorOverride("font_color", Palette.Dmd);
        AddChild(_art);
        _art.Loaded += OnLoaded;
        AddChild(_window);
        _window.Show();
    }

    /// <param name="glass">The table's backglass (Main.BackglassFor).</param>
    /// <param name="fallback">The catalog's picture, for a table file without one of its own.</param>
    public void ShowTable(string title, string? glass, string? fallback, string? wheel)
    {
        if (glass == _glass && fallback == _fallback && wheel == _wheel && _title.Text == title)
        {
            return;
        }

        _glass = glass;
        _fallback = fallback;
        _wheel = wheel;
        _hasGlass = false;
        _picture.Texture = null;
        _title.Text = title;
        _title.Visible = title.Length > 0;
        _art.Request(wheel, keepAlpha: true);
        _art.Request(glass, fallback, MaxSide);
    }

    public void SetShown(bool shown) => _window.Visible = shown;

    void OnLoaded(string url, Texture2D tex, Color average)
    {
        if (url == _glass)
        {
            _hasGlass = true;
        }
        else if (url != _wheel || _hasGlass)
        {
            return; // another table's, flown past; or the logo after the backglass
        }

        _picture.Texture = tex;
        _title.Visible = false;
    }
}
