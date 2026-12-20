using Godot;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrLobby;

/// <summary>
/// What the lobby shows while a table loads (Main.StartLoading): a row of lamps under the status text, lit one after
/// another like an attract-mode chase, and the table's loading video on a big screen where its cabinet stood. Main
/// keeps the waiting itself (the table's status, the headset hand-over).
/// </summary>
public sealed class LoadingScreen
{
    const float ScreenTop = 2.0f,
        ScreenZ = -2.7f;

    readonly Node3D _chase = new();
    readonly List<StandardMaterial3D> _lamps = [];
    readonly LoadingScreenVideo _video = new(); // the loading screen's big screen (LoadingVideo)

    public bool LampsVisible
    {
        get => _chase.Visible;
        set => _chase.Visible = value;
    }

    public string? VideoPlaying => _video.Playing;
    public int VideoFrames => _video.FramesShown;
    public bool VideoSound => _video.SoundPlaying;

    /// <summary>Not one of the video's frames could be read.</summary>
    public bool VideoFailed => _video.Failed;

    /// <summary>The lamps' row, under the title: <paramref name="position"/> is where its middle stands.</summary>
    public void BuildLamps(Node parent, Vector3 position)
    {
        const int count = 15;
        const float gap = 0.075f;
        var mesh = new SphereMesh
        {
            Radius = 0.016f,
            Height = 0.032f,
            RadialSegments = 12,
            Rings = 6,
        };
        for (var i = 0; i < count; i++)
        {
            var mat = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = Palette.DmdPanel,
            };
            _lamps.Add(mat);
            _chase.AddChild(
                new MeshInstance3D
                {
                    Mesh = mesh,
                    MaterialOverride = mat,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                    Position = new Vector3((i - (count - 1) / 2f) * gap, 0, 0),
                }
            );
        }
        _chase.Position = position;
        _chase.Visible = false;
        parent.AddChild(_chase);
    }

    public void AddVideo(Node parent) => parent.AddChild(_video);

    /// <summary>"Loading..." and the seconds so far.</summary>
    public static string Text(double seconds) =>
        $"Loading{new string('.', 1 + (int)(seconds * 2) % 3), -3}  {(int)seconds} s";

    /// <summary>One step of the chase, <paramref name="seconds"/> into the loading.</summary>
    public void Animate(double seconds)
    {
        var n = _lamps.Count;
        var head = (int)(seconds * 12) % n;
        for (var i = 0; i < n; i++)
        {
            var glow = ((head - i + n) % n) switch
            {
                0 => 1f,
                1 => 0.5f,
                2 => 0.22f,
                _ => 0.06f,
            };
            _lamps[i].AlbedoColor = Palette.DmdPanel.Lerp(Palette.Lamp, glow);
        }
    }

    /// <summary>
    /// The table's loading video (or the one for every table), on a big screen where the cabinet stood: the cabinet
    /// steps aside for it, and its title, lamps and logo stay above the screen.
    /// </summary>
    /// <param name="cabinets">The ring's cabinets, which are hidden when there's a video.</param>
    /// <param name="aboveCabinetZ">How much further back a bigger cabinet's front stands.</param>
    public void StartVideo(
        LobbyTable t,
        AppSettings settings,
        IEnumerable<Cabinet> cabinets,
        float aboveCabinetZ
    )
    {
        LoadingVideo.Video? video;
        try
        {
            video = LobbyArt.LoadingVideoFor(t, settings);
        }
        catch (Exception e)
        {
            GD.PushWarning($"Loading video for {t.Title}: {e.Message}");
            return;
        }
        if (video == null)
        {
            return;
        }

        foreach (var cab in cabinets)
        {
            cab.Visible = false;
        }

        _video.Play(video);
        // Its top just under the lamps (which rise with bigger cabinets), so the screen sits a little below
        // eye level, the comfortable way to watch, and nothing floats over the picture.
        var top = Math.Min(ScreenTop, _chase.Position.Y - 0.12f);
        _video.Position = new Vector3(0, top - _video.Size.Y / 2, ScreenZ + aboveCabinetZ);
        GD.Print(
            $"Loading video: {video.Folder} ({video.Info.Frames} frames{(video.Audio != null ? ", with sound" : "")})"
        );
    }

    /// <summary>Its sound would play on under the table: hiding doesn't stop sound.</summary>
    public void StopVideo() => _video.Stop();

    public void MuteVideo() => _video.Mute();
}
