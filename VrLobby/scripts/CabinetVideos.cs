using Godot;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrLobby;

/// <summary>
/// The lobby videos on the cabinets: the selected table's playfield video at full size with its depth, and the videos
/// on the cabinets beside it.
/// <para>
/// Lobby videos play on every cabinet you can see, not just the selected one, so a cabinet you turn to (or turn
/// your head to) is already moving when it comes into view: a still picture swapping to video as it arrived was a
/// visible pop. "In view" is measured from where the camera (your head) is looking: a cabinet within
/// <see cref="StartAngle"/> of that starts, a little wider than a headset shows so it's playing by the time it
/// comes in; it stops past <see cref="StopAngle"/>, so glancing about at the edge doesn't start and stop it.
/// They play flat (no depth) and at half size: a quarter of the pixels to decode and upload, at a distance where
/// it doesn't show. The selected one plays full size with its depth (<see cref="MaybePlay"/>).
/// </para>
/// </summary>
public sealed class CabinetVideos
{
    public const float StartAngle = 70f,
        StopAngle = 85f;

    readonly Node _host;
    readonly AppSettings _settings;
    readonly Action<string> _trace;
    readonly PlayfieldVideo _video = new();
    readonly List<PlayfieldVideo> _side = [];
    readonly HashSet<string> _noLobbyVideo = [];

    /// <summary>The table each side video plays for: a cabinet handed to another table drops it at once.</summary>
    readonly Dictionary<PlayfieldVideo, LobbyTable> _sideTables = [];

    string? _checkedFor; // looked for this selection's video already (once per selection, not every frame)

    /// <param name="host">The lobby: the videos are its children, and the camera is found through it.</param>
    /// <param name="trace">The lobby's --perf-trace log.</param>
    public CabinetVideos(Node host, AppSettings settings, Action<string> trace)
    {
        _host = host;
        _settings = settings;
        _trace = trace;
    }

    /// <summary>Flat playfield video, for comparing (PlayfieldDepth); also set when toys are on, which replace the depth.</summary>
    public bool NoDepth { get; set; }

    /// <summary>Folder of the lobby video playing on the selected cabinet, or null.</summary>
    public string? Playing => _video.Playing;

    public int FramesShown => _video.FramesShown;

    /// <summary>Cabinets playing a side video (tests).</summary>
    public int SidePlaying => _side.Count(v => v.Playing != null);

    /// <summary>Adds the selected video and one for every cabinet in the ring: any of them may be in view, if you turn round.</summary>
    public void Build(int cabinets)
    {
        _host.AddChild(_video);
        for (var i = 0; i < cabinets; i++)
        {
            var side = new PlayfieldVideo();
            _side.Add(side);
            _host.AddChild(side);
        }
        _video.FirstFrameShown += () => _trace("video first frame");
    }

    /// <summary>Keeps the playfield's depth: dropping to flat as the table starts is a jarring change.</summary>
    public void Freeze() => _video.Freeze();

    /// <summary>Degrees between where the camera looks and a cabinet's playfield, across the floor (yaw only).</summary>
    public float AngleFromView(Cabinet cab)
    {
        if (_host.GetViewport().GetCamera3D() is not { } cam)
        {
            return 0; // no camera (a test without one): everything counts as in view
        }

        var forward = -cam.GlobalBasis.Z;
        var to = cab.ToGlobal(cab.PlayfieldPosition) - cam.GlobalPosition;
        var f = new Vector2(forward.X, forward.Z);
        var t = new Vector2(to.X, to.Z);
        return f.LengthSquared() < 1e-6f || t.LengthSquared() < 1e-6f
            ? 0
            : Mathf.RadToDeg(Mathf.Abs(f.AngleTo(t)));
    }

    /// <summary>The selection moves on: its video carries on as a side video, and the new table is looked at afresh.</summary>
    public void OnSelectionChanged()
    {
        HandSelectedToSide(); // keeps playing as a side video: no drop back to the still picture
        _checkedFor = null;
    }

    /// <summary>
    /// Builds the height map of every table that has a lobby video, in the background, once: building one reads the
    /// .vpx (up to a second), and doing that as you arrive at a table held its depth back. Later runs find them cached.
    /// </summary>
    public void WarmDepth(IEnumerable<LobbyTable> library)
    {
        var jobs = library
            .Select(t => (Video: LobbyArt.PlayfieldVideo(t), t.Source.TablePath))
            .Where(j => j.Video != null)
            .Select(j => (j.Video!.Value.Folder, j.TablePath))
            .ToList();
        if (jobs.Count == 0)
        {
            return;
        }

        // Unhurried: with lobby videos on hundreds of tables this reads hundreds of .vpx files, and at normal priority
        // every cabinet you turned to waited behind it on a hard drive.
        LobbyWork.RunUnhurried(() =>
        {
            foreach (var (folder, vpx) in jobs)
            {
                if (LobbyWork.Closing.IsCancellationRequested)
                {
                    return; // the rest are built on a later run
                }

                try
                {
                    if (!PlayfieldDepth.IsKnown(folder, vpx))
                    {
                        PlayfieldDepth.Load(folder, vpx, LobbyWork.Closing);
                    }
                }
                catch (Exception e)
                {
                    GD.PushWarning($"Playfield depth warm-up {vpx}: {e.Message}");
                } // one table mustn't stop the rest
            }
        });
    }

    /// <summary>The selected cabinet's playfield comes alive with the table's lobby video, when it has one.</summary>
    public void MaybePlay(Cabinet? selected)
    {
        if (
            _video.Playing != null
            || selected is not { Table: { } t } cab
            || !_settings.LobbyPlayfieldVideos // turned off on Setup (weaker PCs, slow drives)
            || _checkedFor == t.Id
        )
        {
            return;
        }

        _checkedFor = t.Id;
        if (LobbyArt.PlayfieldVideo(t) is var (folder, info))
        {
            // Already playing beside the last selected one: carried on from the same frame, on the same picture, now
            // full size and with its depth, rather than started again.
            var side = _side.FirstOrDefault(v => v.Cabinet == cab && v.Playing == folder);
            if (side?.Release() is { } h)
            {
                _sideTables.Remove(side);
                _video.Play(
                    cab,
                    folder,
                    info,
                    NoDepth ? null : t.Source.TablePath,
                    startAt: h.NextFrame,
                    showing: h.Showing
                );
            }
            else
            {
                _video.Play(cab, folder, info, NoDepth ? null : t.Source.TablePath);
            }
            _trace("video start");
        }
    }

    /// <summary>Side videos whose cabinet now shows another table (it scrolled on): stopped, every frame.</summary>
    public void StopStale()
    {
        foreach (var v in _side)
        {
            if (
                v.Playing != null
                && (
                    v.Cabinet is not { } cab
                    || !_sideTables.TryGetValue(v, out var t)
                    || cab.Table != t
                    || !cab.Visible
                    || cab.Loading
                )
            )
            {
                v.Stop();
                _sideTables.Remove(v);
            }
        }
    }

    /// <summary>
    /// Once the ring has (nearly) stopped: the cabinets in view play, the ones out of view stop. None play when
    /// <paramref name="active"/> is false (no tables shown, or a table is launching).
    /// </summary>
    public void UpdateSide(IEnumerable<Cabinet> pool, bool active)
    {
        if (!_settings.LobbyPlayfieldVideos || !active)
        {
            StopSide();
            return;
        }

        var wanted = new HashSet<Cabinet>();
        foreach (var cab in pool)
        {
            if (cab == _video.Cabinet || !cab.Visible || cab.Loading || cab.Table == null)
            {
                continue;
            }

            var angle = AngleFromView(cab);
            var playing = _side.Any(v => v.Playing != null && v.Cabinet == cab);
            if (angle < StartAngle || (playing && angle < StopAngle))
            {
                wanted.Add(cab);
            }
        }
        foreach (var v in _side)
        {
            if (v.Playing != null && (v.Cabinet is not { } c || !wanted.Remove(c)))
            {
                v.Stop();
                _sideTables.Remove(v);
            }
        }
        foreach (var cab in wanted)
        {
            if (cab.Table is not { } t || _noLobbyVideo.Contains(t.Id))
            {
                continue;
            }

            if (LobbyArt.PlayfieldVideo(t) is not var (folder, info))
            {
                _noLobbyVideo.Add(t.Id); // looked once; not on every frame (a new video is found on the next lobby run)
                continue;
            }

            if (_side.FirstOrDefault(v => v.Playing == null) is { } free)
            {
                free.Play(cab, folder, info, t.Source.TablePath, halfSize: true, depth: false);
                _sideTables[free] = t;
            }
        }
    }

    void StopSide()
    {
        foreach (var v in _side)
        {
            v.Stop();
        }
        _sideTables.Clear();
    }

    /// <summary>
    /// The selected table's video, as the selection moves on: it keeps playing on its cabinet as a side video, from the
    /// same frame (with its depth until it's stopped), rather than stopping and dropping back to the still picture.
    /// </summary>
    void HandSelectedToSide()
    {
        if (
            _video.Cabinet is { Table: { } t } cab
            && _settings.LobbyPlayfieldVideos
            && _side.FirstOrDefault(v => v.Playing == null) is { } free
            && _video.Release() is { } h
        )
        {
            free.Play(
                cab,
                h.Folder,
                h.Info,
                t.Source.TablePath,
                startAt: h.NextFrame,
                showing: h.Showing,
                halfSize: true,
                depth: false
            );
            _sideTables[free] = t;
            return;
        }

        _video.Stop();
    }
}
