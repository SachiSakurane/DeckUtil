using System;
using Godot;

namespace DeckUtil;

internal sealed class QuickFilterTooltip
{
    private const float IconGap = 10;
    private const float ViewportMargin = 4;

    private readonly Control _screen;
    private readonly PanelContainer _panel;
    private readonly Label _label;
    private readonly Timer _delay;
    private Button? _anchor;

    public QuickFilterTooltip(Control screen, HScrollBar scrollbar)
    {
        _screen = screen;
        _panel = new PanelContainer
        {
            Name = "DeckUtilFilterTooltip",
            Visible = false,
            ZIndex = 100,
            MouseFilter = Control.MouseFilterEnum.Ignore,
        };
        _panel.AddThemeStyleboxOverride("panel", screen.GetThemeStylebox("panel", "TooltipPanel"));
        _label = new Label { MouseFilter = Control.MouseFilterEnum.Ignore };
        _label.AddThemeFontOverride("font", screen.GetThemeFont("font", "TooltipLabel"));
        _label.AddThemeFontSizeOverride("font_size", screen.GetThemeFontSize("font_size", "TooltipLabel"));
        _label.AddThemeColorOverride("font_color", screen.GetThemeColor("font_color", "TooltipLabel"));
        screen.AddChild(_panel);
        _panel.AddChild(_label);

        _delay = new Timer
        {
            OneShot = true,
            WaitTime = Math.Max(0.001, (double)ProjectSettings.GetSetting("gui/timers/tooltip_delay_sec", 0.5)),
        };
        _panel.AddChild(_delay);
        _delay.Timeout += Show;
        scrollbar.ValueChanged += _ => Hide();
        screen.Resized += Hide;
    }

    public void Bind(Button button, string title)
    {
        button.MouseEntered += () =>
        {
            Hide();
            _anchor = button;
            _label.Text = title;
            _delay.Start();
        };
        button.MouseExited += () =>
        {
            if (_anchor == button)
            {
                Hide();
            }
        };
        button.VisibilityChanged += () =>
        {
            if (_anchor == button && !button.IsVisibleInTree())
            {
                Hide();
            }
        };
    }

    private void Show()
    {
        if (_anchor is not { } anchor || !anchor.IsHovered())
        {
            return;
        }

        _panel.Show();
        _panel.ResetSize();
        var toScreen = _screen.GetGlobalTransformWithCanvas().AffineInverse();
        var top = toScreen * (anchor.GetGlobalTransformWithCanvas() * new Vector2(anchor.Size.X * 0.5f, 0));
        var viewport = _screen.GetViewportRect();
        var min = toScreen * viewport.Position + new Vector2(ViewportMargin, ViewportMargin);
        var max = toScreen * viewport.End - new Vector2(ViewportMargin, ViewportMargin);
        _panel.Position = new Vector2(
            Mathf.Clamp(top.X - _panel.Size.X * 0.5f, min.X, Mathf.Max(min.X, max.X - _panel.Size.X)),
            Mathf.Max(min.Y, top.Y - _panel.Size.Y - IconGap));
    }

    private void Hide()
    {
        _delay.Stop();
        _anchor = null;
        _panel.Hide();
    }
}
