using Godot;
using VrTableManager.Lobby;

namespace VrLobby;

// The table list: a panel in front of the ring that the flippers (or a stick) run down, one row per installed table.
public partial class Main
{
    const int ListRows = 15,
        ListRowLength = 44;
    const float ListWidth = 1.08f,
        ListRowHeight = 0.064f;

    readonly Node3D _list = new(), // open or not
        _listFace = new(); // what's seen of it
    bool _listOpen; // closed each time the lobby starts
    readonly List<Label3D> _listRows = [];
    readonly Label3D _listTitle = new(),
        _listHelp = new();
    List<LobbyTable>? _listFor; // the tables the labels were worked out for
    List<string> _listLabels = [];

    /// <summary>The list is up (self-test).</summary>
    public bool ListShown => _list.Visible;

    /// <summary>What the list's rows say, top to bottom (self-test).</summary>
    public IReadOnlyList<string> ListText => [.. _listRows.Select(r => r.Text)];

    void BuildList()
    {
        if (_vr)
        {
            // Upright over the selected cabinet's playfield, a quarter of the way up it: far enough to read at
            // ease, and wholly above the glass, so nothing cuts through it.
            const float size = 0.8f,
                clearOfGlass = 1.12f; // the glass is about 1 m up there, on a real-size cabinet
            _list.Scale = Vector3.One * size;
            _list.Position = new Vector3(
                0,
                clearOfGlass * CabinetScale + (ListRows + 3) * ListRowHeight * size / 2,
                -(SelectedFront + CabinetLength / 4)
            );
        }
        else
        {
            // On a screen there's no depth to clash with: leaned back to face the camera, which looks down.
            _list.Position = new Vector3(0, 1.27f, -1.15f);
            _list.Rotation = new Vector3(Mathf.DegToRad(-12), 0, 0);
        }

        _list.Visible = false;
        _list.AddChild(_listFace);
        var height = (ListRows + 3) * ListRowHeight;
        var panel = ListPanel(new Vector2(ListWidth, height), 0, ListPanelColour, 25); // the room shows through, faintly
        _listPanel = (StandardMaterial3D)panel.MaterialOverride;
        _listFace.AddChild(panel);
        _listFace.AddChild(
            ListPanel(
                new Vector2(ListWidth - 0.03f, ListRowHeight),
                0,
                new Color(Palette.Lamp, 0.28f),
                26
            )
        );
        for (var row = 0; row < ListRows; row++)
        {
            var label = ListLabel(_bodyFont, 40, (ListRows / 2 - row) * ListRowHeight);
            // Fading towards the ends, as a drum would.
            var far = Mathf.Abs(row - ListRows / 2) / (float)(ListRows / 2);
            label.Modulate =
                row == ListRows / 2 ? Palette.Lamp : new Color(Palette.Text, 1f - 0.6f * far * far);
            label.OutlineModulate = new Color(0, 0, 0, label.Modulate.A);
            _listRows.Add(label);
        }

        var edge = (ListRows / 2 + 1) * ListRowHeight;
        SetUp(_listTitle, ListLabel(_dmdFont, 42, edge), Palette.Dmd);
        SetUp(_listHelp, ListLabel(_bodyFont, 28, -edge), Palette.Muted);
        _listHelp.Text =
            _vr ? "Stick ↑ ↓ move · ← → letter · Trigger play · Menu close"
            : _onCabinet ? "Flippers move · Magna-saves letter · Start play · Exit close"
            : "↑ ↓ move · ← → letter · Enter play · Backspace close";
        AddChild(_list);

        // ListLabel adds its own node; the two kept in fields take its settings.
        void SetUp(Label3D field, Label3D made, Color colour)
        {
            field.Font = made.Font;
            field.FontSize = made.FontSize;
            field.PixelSize = made.PixelSize;
            field.Position = made.Position;
            field.OutlineSize = made.OutlineSize;
            field.NoDepthTest = true;
            field.RenderPriority = made.RenderPriority;
            field.OutlineRenderPriority = made.OutlineRenderPriority;
            field.Modulate = colour;
            _listFace.RemoveChild(made);
            made.QueueFree();
            _listFace.AddChild(field);
        }
    }

    Label3D ListLabel(Font? font, int size, float y)
    {
        var label = new Label3D
        {
            Font = font,
            FontSize = size,
            PixelSize = 0.0012f,
            OutlineSize = 8,
            Position = new Vector3(0, y, 0.002f),
            NoDepthTest = true, // over the cabinet it stands in front of
            RenderPriority = 30,
            OutlineRenderPriority = 29,
        };
        _listFace.AddChild(label);
        return label;
    }

    static MeshInstance3D ListPanel(Vector2 size, float y, Color colour, int priority) =>
        new()
        {
            Mesh = new QuadMesh { Size = size },
            Position = new Vector3(0, y, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoColor = colour,
                NoDepthTest = true,
                RenderPriority = priority,
            },
        };

    /// <summary>Opens or closes the list.</summary>
    public void ToggleList()
    {
        if (Shown.Count == 0)
        {
            return; // nothing to list: a tap mustn't flip the setting unseen
        }

        // A laser resting on a side cabinet as the list goes mustn't pick it: it has to move first.
        if (_ray != null)
        {
            _aimAtSelect = -_ray.GlobalBasis.Z;
        }

        _listOpen = !_listOpen;
        _flashTime = 0; // a flash still fading would sit on the list
        _flash.Visible = false;
        // A button held across the change would keep scrolling under its old meaning.
        _cabinetHeld.RemoveWhere(a => a != CabinetAction.Leave);
        UpdateList();
    }

    /// <summary>Puts the list round the selected table, or hides it (closed, or a table is starting).</summary>
    void UpdateList()
    {
        _list.Visible = _listOpen && !_launching && _loading == null && Shown.Count > 0;
        if (!_list.Visible)
        {
            return;
        }

        if (!ReferenceEquals(_listFor, Shown))
        {
            _listFor = Shown;
            _listLabels = TableList.Labels(Shown, ListRowLength);
        }

        var window = TableList.Window(Selected, Shown.Count, ListRows);
        for (var row = 0; row < ListRows; row++)
        {
            var i = window[row];
            Fit(
                _listRows[row],
                i < 0 ? "" : (State.IsFavourite(Shown[i].Id) ? "★ " : "") + _listLabels[i],
                40
            );
        }

        Fit(_listTitle, $"{State.Filter}  ·  {Selected + 1} / {Shown.Count}", 42);
    }

    /// <summary>Text on one line of the panel, smaller where it wouldn't fit (wide capitals, a long name).</summary>
    static void Fit(Label3D label, string text, int size)
    {
        const float room = (ListWidth - 0.05f) / 0.0012f; // in font pixels
        label.Text = text;
        var width = label.Font?.GetStringSize(text, HorizontalAlignment.Left, -1, size).X ?? 0;
        label.FontSize = width > room ? (int)(size * room / width) : size;
    }

    /// <summary>A stick while the list is up: up and down run through it, left and right jump letters.</summary>
    Vector2 ForList(Vector2 stick) => _list.Visible ? new Vector2(-stick.Y, -stick.X) : stick;
}
