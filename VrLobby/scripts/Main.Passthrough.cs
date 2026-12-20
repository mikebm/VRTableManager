using Godot;
using VrTableManager.Lobby;

namespace VrLobby;

// Passthrough: the room is hidden and the background is one solid colour, which the headset software (Virtual
// Desktop's colour-keyed passthrough) swaps for its camera view. Anything see-through would blend with that
// colour and leave a tinted patch, so those are made solid or hidden while it's on.
public partial class Main
{
    readonly Node3D _room = new() { Name = "Room" };
    Godot.Environment _environment = null!;
    StandardMaterial3D? _listPanel;

    readonly StandardMaterial3D _laserMaterial = new()
    {
        ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
        AlbedoColor = new Color(Palette.Lamp, 0.6f),
        Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
    };

    /// <summary>A pinball cabinet's screens have no camera behind them, so it never applies there.</summary>
    bool PassthroughOn => State.Passthrough && !_onCabinet;

    Color ListPanelColour => new(0, 0, 0, PassthroughOn ? 1f : 0.88f);

    public bool RoomShown => _room.Visible;
    public Color BackgroundColour => _environment.BackgroundColor;

    public void TogglePassthrough()
    {
        if (_onCabinet)
        {
            return;
        }

        State.RefreshPassthrough(); // switch from what the app last set
        State.Passthrough = !State.Passthrough;
        State.Save();
        ApplyPassthrough();
        UpdateRail();
        ShowFlash(State.Passthrough ? "Passthrough on" : "Passthrough off");
    }

    bool _passthroughApplied;

    /// <summary>The app's checkbox writes the same state file: follow it while the lobby is open.</summary>
    public void CheckPassthroughSetting()
    {
        State.RefreshPassthrough();
        if (PassthroughOn != _passthroughApplied)
        {
            ApplyPassthrough();
            UpdateRail();
        }
    }

    void ApplyPassthrough()
    {
        var on = _passthroughApplied = PassthroughOn;
        var key = Settings.LobbyPassthroughColour;
        _room.Visible = !on;
        _environment.BackgroundColor = !on
            ? Palette.Bg
            : new Color(Color.HtmlIsValid(key) ? key : PassthroughColours.Default);
        // The headset software matches the colour exactly. AgX, the exposure, glow and fog would all change it.
        _environment.TonemapMode = on
            ? Godot.Environment.ToneMapper.Linear
            : Godot.Environment.ToneMapper.Agx;
        _environment.TonemapExposure = on ? 1f : 1.25f;
        _environment.GlowEnabled = !on;
        _environment.FogEnabled = !on;

        // Edge smoothing mixes each outline with the key colour, which the headset software leaves as a tinted rim.
        GetViewport().Msaa3D = on ? Viewport.Msaa.Disabled : Viewport.Msaa.Msaa4X;

        _wheel.AlphaCut = on
            ? SpriteBase3D.AlphaCutMode.Discard
            : SpriteBase3D.AlphaCutMode.Disabled;

        foreach (var cab in _pool)
        {
            cab.ContactShadow = !on;
        }

        // The title's and scores' outlines are solid already.
        _status.OutlineModulate = _hint.OutlineModulate = new Color(0, 0, 0, on ? 1f : 0.85f);

        _laserMaterial.AlbedoColor = new Color(Palette.Lamp, on ? 1f : 0.6f);
        if (_listPanel != null)
        {
            _listPanel.AlbedoColor = ListPanelColour;
        }
    }
}
