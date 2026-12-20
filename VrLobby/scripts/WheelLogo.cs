using Godot;
using VrTableManager.Lobby;

namespace VrLobby;

/// <summary>
/// The selected game's logo (wheel art), floating over its title. Shown once its picture has loaded.
/// </summary>
public sealed class WheelLogo
{
    const float MaxWidth = 0.75f,
        MaxHeight = 0.28f;

    readonly Sprite3D _sprite = new();
    readonly Label3D _header;
    readonly ArtLoader _art;

    /// <summary>Each table's wheel art key (null: none), looked up once per lobby run: no folder reads while scrolling.</summary>
    readonly Dictionary<string, string?> _keys = [];
    string? _key;
    string? _checkedFor;

    public WheelLogo(Label3D header, ArtLoader art)
    {
        _header = header;
        _art = art;
    }

    /// <summary>The sprite to add to the scene.</summary>
    public Node3D Node => _sprite;

    public bool Showing => _sprite.Visible;
    public string? Key => _key;
    public bool Transparent =>
        _sprite.Texture?.GetImage() is { } img && img.DetectAlpha() != Image.AlphaMode.None;
    public bool AboveTitle =>
        _sprite.Position.Y - _sprite.Texture!.GetHeight() * _sprite.PixelSize / 2
        > _header.Position.Y;

    /// <summary>The logo floats over the title, unlit (like the lit display text) and keeping its transparency.</summary>
    public void Build()
    {
        _sprite.Shaded = false;
        _sprite.TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic;
        _sprite.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        _sprite.Visible = false;
    }

    /// <summary>Passthrough keys the logo's edge out by cutting it, not by blending.</summary>
    public void SetPassthrough(bool on)
    {
        _sprite.AlphaCut = on
            ? SpriteBase3D.AlphaCutMode.Discard
            : SpriteBase3D.AlphaCutMode.Disabled;
    }

    /// <summary>The selection changed: hides the logo until the new table's has loaded.</summary>
    public void OnSelectionChanged()
    {
        _sprite.Visible = false;
        _key = null;
        _checkedFor = null;
    }

    /// <summary>Looks each table's wheel art up again (it was added or removed in the manager).</summary>
    public void ForgetLookups()
    {
        _keys.Clear();
        _checkedFor = null;
    }

    /// <summary>Forgets what was found for each table, but not that the selected one was looked at.</summary>
    public void ForgetKeys() => _keys.Clear();

    /// <summary>
    /// Once the ring has (nearly) brought a table in, as for its playfield video, asks for its logo;
    /// <see cref="OnArtLoaded"/> puts it up when it's loaded. Tables flown past are never looked up or decoded.
    /// </summary>
    public void Request(LobbyTable? t)
    {
        if (t == null || _checkedFor == t.Id)
        {
            return;
        }

        _checkedFor = t.Id;
        if (!_keys.TryGetValue(t.Id, out var key))
        {
            try
            {
                key = LobbyArt.WheelFor(t);
            }
            catch (Exception e)
            {
                GD.PushWarning($"Wheel art for {t.Title}: {e.Message}");
                key = null;
            }
            _keys[t.Id] = key;
        }
        _key = key;
        if (_key != null)
        {
            _art.Request(_key, maxSide: ArtLoader.MaxSide, keepAlpha: true);
        }
    }

    /// <summary>A picture arrived: shows it when it's the wheel art asked for.</summary>
    public void OnArtLoaded(string url, Texture2D tex)
    {
        if (url != _key)
        {
            return;
        }

        int w = tex.GetWidth(),
            h = tex.GetHeight();
        if (w <= 0 || h <= 0)
        {
            return;
        }

        _sprite.Texture = tex;
        _sprite.PixelSize = Math.Min(MaxWidth / w, MaxHeight / h);
        Place();
        _sprite.Visible = true;
    }

    /// <summary>Just over the title, however many lines it wrapped to.</summary>
    public void Place()
    {
        if (_sprite.Texture is not { } tex)
        {
            return;
        }

        var title = (_header.Font ?? ThemeDB.FallbackFont).GetMultilineStringSize(
            _header.Text,
            HorizontalAlignment.Center,
            _header.Width,
            _header.FontSize
        );
        var height = tex.GetHeight() * _sprite.PixelSize;
        _sprite.Position =
            _header.Position + Vector3.Up * (title.Y * _header.PixelSize + 0.04f + height / 2);
    }
}
