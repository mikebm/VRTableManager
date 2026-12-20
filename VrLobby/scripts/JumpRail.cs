using Godot;
using VrTableManager.Lobby;

namespace VrLobby;

/// <summary>
/// The jump rail: a curved console of letters (or manufacturers / decades) at knee height, just in front of the
/// selected cabinet. Pointing at one highlights it; picking it jumps to that group.
/// </summary>
public sealed class JumpRail
{
    public const float Radius = 0.8f;
    public const float Height = 0.5f;
    public static readonly float Tilt = Mathf.DegToRad(-55f);

    readonly Node3D _node = new();
    readonly List<(Label3D Label, int Group)> _items = [];
    readonly Font? _font;
    readonly Func<IReadOnlyList<LobbyGroup>> _groups;
    readonly Func<int> _selected;
    readonly Func<bool> _portrait;
    readonly Func<bool> _passthrough;

    /// <param name="font">The labels' font.</param>
    /// <param name="groups">The groups the list is split into now.</param>
    /// <param name="selected">The selected table's index in the list.</param>
    /// <param name="portrait">Whether the cabinet screen stands upright (fewer, closer letters).</param>
    /// <param name="passthrough">Whether passthrough is on (no see-through letters).</param>
    public JumpRail(
        Font? font,
        Func<IReadOnlyList<LobbyGroup>> groups,
        Func<int> selected,
        Func<bool> portrait,
        Func<bool> passthrough
    )
    {
        _font = font;
        _groups = groups;
        _selected = selected;
        _portrait = portrait;
        _passthrough = passthrough;
    }

    /// <summary>The node to add to the scene.</summary>
    public Node3D Node => _node;

    public bool Visible
    {
        get => _node.Visible;
        set => _node.Visible = value;
    }

    public int ItemCount => _items.Count;

    /// <summary>The group the laser points at, or -1.</summary>
    public int Hover { get; private set; } = -1;

    bool LetterRail => _groups().Count == LobbyNav.Letters.Length;

    /// <summary>The most rail entries on show at once.</summary>
    int Window =>
        !LetterRail ? 9
        : _portrait() ? 13
        : int.MaxValue;

    /// <summary>The laser moved on to another group (or off the rail: -1).</summary>
    public void SetHover(int group)
    {
        if (group != Hover)
        {
            Hover = group;
            Update();
        }
    }

    public void Build()
    {
        foreach (var (label, _) in _items)
        {
            label.QueueFree();
        }

        _items.Clear();
        var groups = _groups();
        if (groups.Count == 0)
        {
            return;
        }

        var current = LobbyNav.GroupAt(groups, _selected());
        // Letters all fit round you; long lists (manufacturers) show a window around the current one, as the letters
        // do on a cabinet's upright screen.
        int first = 0,
            count = groups.Count;
        if (count > Window)
        {
            first = Math.Clamp(current - Window / 2, 0, count - Window);
            count = Window;
        }
        var spread = Mathf.DegToRad(
            _portrait() ? 38f
            : LetterRail ? 74f
            : 66f
        );
        for (var k = 0; k < count; k++)
        {
            var g = first + k;
            var t = count == 1 ? 0.5f : (float)k / (count - 1);
            var a = Mathf.Lerp(-spread, spread, t);
            var label = new Label3D
            {
                Text = groups[g].Label,
                Font = _font,
                FontSize = LetterRail ? 58 : 34,
                PixelSize = 0.0012f,
                OutlineSize = 10,
                Position = new Vector3(Mathf.Sin(a) * Radius, Height, -Mathf.Cos(a) * Radius),
                Rotation = new Vector3(Tilt, -a, 0),
            };
            var area = new Area3D();
            area.AddChild(
                new CollisionShape3D
                {
                    Shape = new BoxShape3D
                    {
                        Size = new Vector3(LetterRail ? 0.06f : 0.2f, 0.08f, 0.02f),
                    },
                }
            );
            area.SetMeta("rail_group", g);
            label.AddChild(area);
            _node.AddChild(label);
            _items.Add((label, g));
        }
        Update();
    }

    /// <summary>Lights the current group's letter; also after a change of selection, hover or passthrough.</summary>
    public void Update()
    {
        var groups = _groups();
        var passthrough = _passthrough();
        var current = LobbyNav.GroupAt(groups, _selected());
        if (_items.Count > 0 && groups.Count > Window)
        {
            // Windowed rail: rebuild when the current group reaches the edge of the window.
            var firstShown = _items[0].Group;
            var lastShown = _items[^1].Group;
            if (
                current < firstShown
                || current > lastShown
                || (current == firstShown && current > 0)
                || (current == lastShown && current < groups.Count - 1)
            )
            {
                Callable.From(Build).CallDeferred();
                return;
            }
        }
        foreach (var (label, g) in _items)
        {
            if (g == current)
            {
                label.Modulate = Palette.Lamp; // lit, like a playfield insert
                label.Scale = Vector3.One * 1.35f;
            }
            else if (groups[g].Index == -1)
            {
                // Passthrough greys with a darker colour: a see-through letter would take on the key colour.
                label.Modulate = passthrough
                    ? Palette.Muted.Darkened(0.6f)
                    : new Color(Palette.Muted, 0.25f);
                label.Scale = Vector3.One;
            }
            else
            {
                label.Modulate =
                    g == Hover
                        ? Palette.Lamp.Lightened(0.35f)
                        : new Color(Palette.Text, passthrough ? 1f : 0.8f);
                label.Scale = Vector3.One * (g == Hover ? 1.2f : 1f);
            }
        }
    }
}
