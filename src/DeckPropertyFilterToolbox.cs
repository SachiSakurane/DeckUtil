using Godot;

namespace DeckUtil;

internal sealed class DeckPropertyFilterToolbox
{
    private const int ButtonGap = 2;
    private static readonly Vector2 DefaultPosition = new(24, 124);
    private static Vector2? _lastPosition;
    private readonly PanelContainer _panel = new()
    {
        Name = "DeckUtilPropertyFilterToolbox",
        MouseFilter = Control.MouseFilterEnum.Stop,
    };
    private readonly Control _bounds = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
    private (Vector2 Offset, Vector2 StartPosition)? _drag;

    public DeckPropertyFilterToolbox(Control screen)
    {
        var layer = new CanvasLayer { Layer = 20 };
        screen.AddChild(layer);
        layer.AddChild(_bounds);
        _bounds.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        _bounds.AddChild(_panel);
        _panel.Position = _lastPosition ??= DeckSettings.LoadToolboxPosition(DefaultPosition);
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color("182632f5"),
            BorderColor = new Color("5c7687"),
            BorderWidthLeft = 2,
            BorderWidthRight = 2,
            BorderWidthTop = 2,
            BorderWidthBottom = 2,
            CornerRadiusTopLeft = 6,
            CornerRadiusTopRight = 6,
            CornerRadiusBottomLeft = 6,
            CornerRadiusBottomRight = 6,
            ContentMarginLeft = 16,
            ContentMarginRight = 16,
            ContentMarginTop = 16,
            ContentMarginBottom = 16,
            ShadowColor = new Color("00000065"),
            ShadowSize = 5,
            ShadowOffset = new Vector2(2, 3),
        });

        var rows = new VBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        rows.AddThemeConstantOverride("separation", ButtonGap);
        _panel.AddChild(rows);
        CostRow = AddRow(rows);
        TypeRow = AddRow(rows);

        _panel.GuiInput += input =>
        {
            if (input is not InputEventMouse pointer)
            {
                return;
            }

            var position = _bounds.GetGlobalTransformWithCanvas().AffineInverse() *
                (_panel.GetGlobalTransformWithCanvas() * pointer.Position);
            if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
            {
                if (mouse.Pressed)
                {
                    _drag = (position - _panel.Position, _panel.Position);
                }
                else
                {
                    if (_drag is { } drag && _panel.Position != drag.StartPosition)
                    {
                        _lastPosition = _panel.Position;
                        DeckSettings.SaveToolboxPosition(_panel.Position);
                    }
                    _drag = null;
                }
                _panel.AcceptEvent();
            }
            else if (input is InputEventMouseMotion && _drag is { } drag)
            {
                _panel.Position = position - drag.Offset;
                KeepOnScreen();
                _panel.AcceptEvent();
            }
        };
        _bounds.Resized += KeepOnScreen;
        _panel.Resized += KeepOnScreen;
        screen.VisibilityChanged += UpdateVisibility;
        UpdateVisibility();

        void UpdateVisibility()
        {
            _bounds.Visible = screen.IsVisibleInTree();
            if (!_bounds.Visible)
            {
                _drag = null;
            }
            KeepOnScreen();
        }
    }

    public HBoxContainer CostRow { get; }
    public HBoxContainer TypeRow { get; }

    public bool Contains(Node target) => target == _panel || _panel.IsAncestorOf(target);

    private void KeepOnScreen()
    {
        if (_bounds.Size.X > 0 && _bounds.Size.Y > 0)
        {
            _panel.Position = ClampPosition(_panel.Position, _bounds.Size, _panel.Size);
        }
    }

    internal static Vector2 ClampPosition(Vector2 position, Vector2 available, Vector2 size) =>
        position.Clamp(Vector2.Zero, (available - size).Max(Vector2.Zero));

    private static HBoxContainer AddRow(VBoxContainer rows)
    {
        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", ButtonGap);
        rows.AddChild(row);
        return row;
    }
}
