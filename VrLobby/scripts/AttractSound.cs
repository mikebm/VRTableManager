using Godot;
using VrTableManager.Lobby;
using VrTableManager.Services;

namespace VrLobby;

/// <summary>
/// The selected table's attract sound: when a cabinet has been selected for a moment, plays a few seconds of a sound
/// file from the table's own folder (if there is one), quietly, from its backbox. Never downloads anything. A ROM
/// table with no sound gets one recorded in the background (<see cref="RomRecorder"/>).
/// </summary>
public sealed class AttractSound
{
    readonly AudioStreamPlayer3D _player = new() { VolumeDb = -12f, UnitSize = 3f };
    readonly RomRecorder _recorder = new();
    readonly Dictionary<string, string?> _files = [];
    readonly Func<bool> _closing;
    readonly Func<string, bool> _stillWanted;
    readonly Action<string> _trace;
    AppSettings _settings = null!;
    Vector3 _position;
    bool _recordRoms;
    double _left;
    string? _loading;

    /// <param name="closing">True once the lobby has left the tree: background work finishing after that doesn't call back in.</param>
    /// <param name="stillWanted">Whether this table is still the selected one and the lobby isn't launching (checked when a sound has loaded).</param>
    /// <param name="trace">The lobby's --perf-trace log.</param>
    public AttractSound(Func<bool> closing, Func<string, bool> stillWanted, Action<string> trace)
    {
        _closing = closing;
        _stillWanted = stillWanted;
        _trace = trace;
    }

    /// <summary>The file playing, or null.</summary>
    public string? Playing { get; private set; }

    /// <summary>How many seconds the playing (or last) attract sound plays for: Setup's music length.</summary>
    public double PlaysFor { get; private set; }

    /// <summary>Adds the player and the recorder to the lobby; the sound comes from <paramref name="position"/> (its backbox).</summary>
    public void Build(Node parent, Vector3 position)
    {
        _position = position;
        parent.AddChild(_player);
        parent.AddChild(_recorder);
        _recorder.Recorded += id => _files.Remove(id); // look again: it plays if the table is still selected
    }

    /// <summary>Reads Setup's choices. Never records in the self-test, which may run on the player's real settings.</summary>
    public void Configure(AppSettings settings, bool recordRoms)
    {
        _settings = settings;
        _recordRoms = recordRoms;
        _recorder.ManagerExe = LobbyLauncher.FindManagerExe(settings);
        _recorder.PinmameDll = RomAudio.PinmameDll(settings);
        _recorder.Seconds = settings.AttractSeconds;
    }

    /// <summary>A table is starting: nothing more is recorded.</summary>
    public void StopRecording() => _recorder.StopAll();

    /// <summary>Plays the table's sound, if it has one and it's not playing yet.</summary>
    public void MaybePlay(LobbyTable t)
    {
        if (Playing != null)
        {
            return;
        }

        if (!_files.TryGetValue(t.Id, out var file))
        {
            _files[t.Id] = file = LobbyArt.AttractSound(t, _settings.AttractSeconds);
        }

        if (file == null)
        {
            // A ROM table: record its own sound in the background, once; it plays when ready.
            if (_recordRoms)
            {
                _recorder.Request(t);
            }

            return;
        }
        // Read off the main thread: a recorded ROM sound is a WAV of several MB, and reading it on the main
        // thread cost the headset a frame just as the table arrived.
        if (_loading == t.Id)
        {
            return;
        }

        _loading = t.Id;
        var id = t.Id;
        LobbyWork
            .Run(() => LoadSound(file))
            .ContinueWith(task =>
            {
                if (!_closing())
                {
                    Callable.From(() => PlayLoaded(task, id, file)).CallDeferred();
                }
            });
    }

    void PlayLoaded(Task<AudioStream?> task, string id, string file)
    {
        if (_loading != id)
        {
            return; // moved on (or stopped) while it loaded
        }

        _loading = null;
        var stream = task.IsCompletedSuccessfully ? task.Result : null;
        if (stream == null)
        {
            _files[id] = null;
            return;
        } // unreadable: don't try again
        if (Playing != null || !_stillWanted(id))
        {
            return;
        }

        _player.Stream = stream;
        _player.Position = _position;
        _player.VolumeDb = -12f;
        _player.Play();
        _trace("attract " + Path.GetFileName(file));
        Playing = file;
        _left = PlaysFor = _settings.AttractSeconds;
    }

    static AudioStream? LoadSound(string file)
    {
        try
        {
            return Path.GetExtension(file).ToLowerInvariant() switch
            {
                ".ogg" => AudioStreamOggVorbis.LoadFromFile(file),
                ".mp3" => new AudioStreamMP3 { Data = File.ReadAllBytes(file) },
                ".wav" => AudioStreamWav.LoadFromFile(file),
                _ => null,
            };
        }
        catch (Exception e)
        {
            GD.PushWarning($"Attract sound {file}: {e.Message}");
            return null;
        }
    }

    /// <summary>Fades the sound out over its last second and a half, and stops it when its time is up.</summary>
    public void Update(double delta)
    {
        if (Playing == null)
        {
            return;
        }

        _left -= delta;
        if (_left < 1.5)
        {
            _player.VolumeDb = Mathf.Lerp(-40f, -12f, Mathf.Clamp((float)_left / 1.5f, 0f, 1f));
        }

        if (_left <= 0)
        {
            _player.Stop();
            _left = double.MaxValue;
        } // played once per selection
    }

    public void Stop()
    {
        _loading = null;
        if (Playing == null)
        {
            return;
        }

        _player.Stop();
        Playing = null;
    }
}
