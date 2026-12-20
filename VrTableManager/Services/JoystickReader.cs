using SDL;
using VrTableManager.Lobby;

namespace VrTableManager.Services;

/// <summary>
/// Reads joysticks and game controllers through SDL, which numbers their buttons the way VPX does, and turns a press
/// into the cabinet action VPX has on it (<see cref="CabinetButtons"/>). A board VPX has bindings for is read as a
/// plain joystick with VPX's numbers; any other game controller (Xbox, PlayStation…) by its standard layout.
/// A held left, right, up or down button repeats.
/// </summary>
public sealed unsafe class JoystickReader : IDisposable
{
    const int StandardOffset = 0x1000,
        RepeatAfterMs = 400,
        RepeatEveryMs = 120,
        RescanEveryMs = 1500;

    readonly Func<CabinetButtons> _buttons;
    readonly Action<CabinetAction> _onAction;
    readonly Thread _thread;
    volatile bool _stop;
    bool _started;

    sealed class Pad
    {
        public SDL_JoystickID Id;
        public string Guid = "";
        public SDL_Joystick* Joystick;
        public SDL_Gamepad* Gamepad;

        // Each held button with when it went down and when it last repeated.
        public readonly Dictionary<int, (long Since, long Last)> Down = [];
        public HashSet<int> Held = [];

        // Standard-layout buttons that are a button VPX has something on: VPX's action is the only one.
        public readonly HashSet<int> Shadowed = [];
    }

    readonly List<Pad> _pads = [];

    /// <summary>Says which controllers are being read, when that changes. Called on the reader's own thread.</summary>
    public event Action<string>? DevicesChanged;

    string _devices = "";

    /// <summary>Every new button press with what it is and the action it has, to tell what a controller sends.</summary>
    public event Action<string>? Seen;

    /// <param name="buttons">The buttons to use now; asked for on every press.</param>
    /// <param name="onAction">Called on the reader's own thread.</param>
    public JoystickReader(Func<CabinetButtons> buttons, Action<CabinetAction> onAction)
    {
        _buttons = buttons;
        _onAction = onAction;
        _thread = new Thread(Run) { IsBackground = true, Name = "Joystick reader" };
    }

    /// <summary>False when SDL isn't there or has no joystick support; nothing is read then.</summary>
    public bool Start()
    {
        try
        {
            SDL3.SDL_SetHint(SDL3.SDL_HINT_JOYSTICK_ALLOW_BACKGROUND_EVENTS, "1");
            if (!SDL3.SDL_Init(SDL_InitFlags.SDL_INIT_JOYSTICK | SDL_InitFlags.SDL_INIT_GAMEPAD))
            {
                return false;
            }
        }
        catch (Exception)
        {
            // SDL missing, the wrong build of it, or a driver that fails to start: no joysticks, the keyboard still works.
            return false;
        }

        _started = true;
        _thread.Start();
        return true;
    }

    void Run()
    {
        long lastScan = -RescanEveryMs;
        while (!_stop)
        {
            var now = Environment.TickCount64;
            if (now - lastScan >= RescanEveryMs)
            {
                lastScan = now;
                Rescan();
            }

            SDL3.SDL_UpdateJoysticks();
            foreach (var pad in _pads.ToArray())
            {
                Poll(pad, now);
            }

            Thread.Sleep(10);
        }
        foreach (var pad in _pads)
        {
            Close(pad);
        }

        _pads.Clear();
        SDL3.SDL_QuitSubSystem(SDL_InitFlags.SDL_INIT_JOYSTICK | SDL_InitFlags.SDL_INIT_GAMEPAD);
    }

    void Rescan()
    {
        int count;
        var ids = SDL3.SDL_GetJoysticks(&count);
        if (ids == null)
        {
            return;
        }

        var present = new HashSet<uint>();
        for (var i = 0; i < count; i++)
        {
            present.Add((uint)ids[i]);
        }

        foreach (var gone in _pads.Where(p => !present.Contains((uint)p.Id)).ToList())
        {
            Close(gone);
            _pads.Remove(gone);
        }

        for (var i = 0; i < count; i++)
        {
            var id = ids[i];
            if (_pads.Any(p => (uint)p.Id == (uint)id))
            {
                continue;
            }

            var guid = GuidOf(id);
            var pad = new Pad { Id = id, Guid = guid };
            // A game controller is read both ways: by VPX's button numbers for what VPX has set, and by its
            // standard layout (the d-pad, shoulders, face buttons) for the rest.
            if (SDL3.SDL_IsGamepad(id))
            {
                pad.Gamepad = SDL3.SDL_OpenGamepad(id);
                if (pad.Gamepad != null)
                {
                    pad.Joystick = SDL3.SDL_GetGamepadJoystick(pad.Gamepad);
                }
            }

            if (pad.Joystick == null)
            {
                pad.Joystick = SDL3.SDL_OpenJoystick(id);
            }

            if (pad.Gamepad != null || pad.Joystick != null)
            {
                _pads.Add(pad);
            }
        }
        SDL3.SDL_free(ids);
        var text =
            _pads.Count == 0
                ? "No controller found."
                : "Reading: "
                    + string.Join(
                        ", ",
                        _pads.Select(p =>
                            $"{SDL3.SDL_GetJoystickNameForID(p.Id)} ({(p.Gamepad != null ? "VPX's buttons, then the standard layout" : "buttons from VPX")})"
                        )
                    );
        if (text != _devices)
        {
            _devices = text;
            DevicesChanged?.Invoke(text);
        }
    }

    static string GuidOf(SDL_JoystickID id)
    {
        var buffer = stackalloc byte[33];
        SDL3.SDL_GUIDToString(SDL3.SDL_GetJoystickGUIDForID(id), buffer, 33);
        return System.Text.Encoding.ASCII.GetString(buffer, 32).ToLowerInvariant();
    }

    static void Close(Pad pad)
    {
        if (pad.Gamepad != null)
        {
            SDL3.SDL_CloseGamepad(pad.Gamepad);
        }
        else if (pad.Joystick != null)
        {
            SDL3.SDL_CloseJoystick(pad.Joystick);
        }
    }

    void Poll(Pad pad, long now)
    {
        var pressed = new HashSet<int>();
        if (pad.Gamepad != null)
        {
            // SDL's game controller buttons 0–14 (the numbers CabinetButtons.ForGamepadButton knows), kept apart
            // from VPX's numbers by StandardOffset.
            for (var b = 0; b <= 14; b++)
            {
                if (SDL3.SDL_GetGamepadButton(pad.Gamepad, (SDL_GamepadButton)b))
                {
                    pressed.Add(StandardOffset + b);
                }
            }
        }

        {
            var buttons = SDL3.SDL_GetNumJoystickButtons(pad.Joystick);
            for (var b = 0; b < buttons; b++)
            {
                if (SDL3.SDL_GetJoystickButton(pad.Joystick, b))
                {
                    pressed.Add(b);
                }
            }

            var hats = SDL3.SDL_GetNumJoystickHats(pad.Joystick);
            for (var h = 0; h < hats; h++)
            {
                var hat = (int)SDL3.SDL_GetJoystickHat(pad.Joystick, h);
                // VPX's hat directions: left, right, up, down.
                (int Flag, int Direction)[] directions = [(8, 0), (2, 1), (1, 2), (4, 3)];
                foreach (var (flag, direction) in directions)
                {
                    if ((hat & flag) != 0)
                    {
                        pressed.Add(0x100 + h * 4 + direction);
                    }
                }
            }
        }

        foreach (var id in pad.Down.Keys.Where(k => !pressed.Contains(k)).ToList())
        {
            pad.Down.Remove(id);
        }

        var news = new List<string>();
        foreach (var id in pressed.Where(i => !pad.Held.Contains(i)))
        {
            var what =
                id >= StandardOffset ? $"standard button {id - StandardOffset}"
                : id >= 0x100 ? $"hat {(id - 0x100) / 4} direction {(id - 0x100) % 4}"
                : $"button {id}";
            var does =
                id >= StandardOffset ? ManagerGamepad(id - StandardOffset) : RawAction(pad, id);
            news.Add($"{what} ({(does == CabinetAction.None ? "no action" : does)})");
        }

        if (news.Count > 0)
        {
            Seen?.Invoke("Last press: " + string.Join(", ", news));
        }

        // A game controller's button shows up twice, by VPX's number and by the standard layout, in the same
        // report. Where VPX has something on it, the standard layout's meaning is left out while it's held.
        var down = pressed.Where(i => !pad.Held.Contains(i)).ToList();
        pad.Shadowed.IntersectWith(pressed);
        if (down.Any(i => i < StandardOffset && RawAction(pad, i) != CabinetAction.None))
        {
            pad.Shadowed.UnionWith(down.Where(i => i >= StandardOffset));
        }

        pad.Held = pressed;

        // What VPX has set comes first, and a button both ways does its action once.
        var fired = new HashSet<CabinetAction>();
        foreach (
            var id in pressed
                .Where(i => !pad.Shadowed.Contains(i))
                .OrderBy(i => i >= StandardOffset)
        )
        {
            var action =
                id >= StandardOffset ? ManagerGamepad(id - StandardOffset) : RawAction(pad, id);
            if (action == CabinetAction.None)
            {
                continue;
            }

            // Every held button is tracked, also one that only repeats another's action, so letting go of the
            // first doesn't make the second count as a new press.
            var isNew = !pad.Down.TryGetValue(id, out var held);
            if (isNew)
            {
                held = (now, now);
                pad.Down[id] = held;
            }

            if (!fired.Add(action))
            {
                continue;
            }

            if (isNew)
            {
                _onAction(action);
            }
            else if (
                Repeats(action)
                && now - held.Since >= RepeatAfterMs
                && now - held.Last >= RepeatEveryMs
            )
            {
                pad.Down[id] = (held.Since, now);
                _onAction(action);
            }
        }
    }

    /// <summary>
    /// A game controller's buttons in the manager (SDL's layout, A is 0): the d-pad moves, A or Start presses, B or
    /// Back goes back, the bumpers change tab and Y changes the play mode.
    /// </summary>
    static CabinetAction ManagerGamepad(int button) =>
        button switch
        {
            9 => CabinetAction.PrevTab,
            10 => CabinetAction.NextTab,
            1 or 4 => CabinetAction.Leave,
            3 => CabinetAction.Random,
            2 => CabinetAction.Favourite,
            _ => CabinetButtons.ForGamepadButton(button),
        };

    /// <summary>
    /// What VPX has on a joystick button. Credit, which changes the tab for a keyboard, isn't used: on a controller
    /// the bumpers do that. A direction of the first hat that VPX has nothing on is the d-pad.
    /// </summary>
    CabinetAction RawAction(Pad pad, int id)
    {
        var action = _buttons().ForRaw(pad.Guid, id);
        if (action == CabinetAction.Filter)
        {
            return CabinetAction.None;
        }

        return action != CabinetAction.None || id is < 0x100 or >= 0x104
            ? action
            : (id - 0x100) switch
            {
                0 => CabinetAction.PrevTable,
                1 => CabinetAction.NextTable,
                2 => CabinetAction.PrevLetter,
                _ => CabinetAction.NextLetter,
            };
    }

    static bool Repeats(CabinetAction a) =>
        a
            is CabinetAction.PrevTable
                or CabinetAction.NextTable
                or CabinetAction.PrevLetter
                or CabinetAction.NextLetter;

    public void Dispose()
    {
        _stop = true;
        if (_started)
        {
            _thread.Join(1000);
        }
    }
}
