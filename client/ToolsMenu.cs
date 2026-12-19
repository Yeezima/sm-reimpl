using System;
using System.Collections.Generic;
using Godot;
using SmNet;

namespace SmClient;

/// <summary>
/// tuning-panel M1-T3 (owner card 2026-12-19; mockup v2 <c>f7-menu.png</c>): the F7 tools menu. A small window in the top-left corner every developer window uses, listing
/// <c>1 Gameplay tuning</c>, <c>2 Animation cancel matrix</c> and <c>3 Sound mix</c>, each with its status ("open", "last open", or why it cannot be picked: the tuning panel and the
/// cancel matrix need a This PC only <c>--dev-tools</c> server). The rules live in <see cref="ToolsMenuModel"/>; this node draws it and turns clicks into picks. Client only.
/// </summary>
public partial class ToolsMenu : CanvasLayer
{
    /// <summary>The gold of every developer window's title and border, the blue of headings, the green of a status, the grey of secondary text (the F8 panel's colours).</summary>
    internal static readonly Color Gold = new(0.85f, 0.7f, 0.25f), TitleGold = new(0.95f, 0.8f, 0.3f), Blue = new(0.55f, 0.8f, 1f), Green = new(0.5f, 0.9f, 0.5f), Grey = new(0.65f, 0.65f, 0.65f);

    readonly ToolsMenuModel _model;
    readonly Func<ToolWindow, string?> _blocked;
    readonly Action<ToolWindow> _pick;
    PanelContainer? _panel;
    readonly List<(Button Button, Label Status)> _rows = [];

    public ToolsMenu(ToolsMenuModel model, Func<ToolWindow, string?> blocked, Action<ToolWindow> pick)
    {
        _model = model;
        _blocked = blocked;
        _pick = pick;
        Layer = 97;   // over the developer windows (95, 96): the window it was opened from hides behind it anyway
        Name = "ToolsMenu";
    }

    /// <summary>The window's frame (tests and the self-test read its size and style).</summary>
    public PanelContainer? Frame => _panel;
    /// <summary>The row buttons in menu order (the self-test presses them).</summary>
    public IReadOnlyList<(Button Button, Label Status)> Rows => _rows;

    /// <summary>The style every developer window uses: a dark panel with one 2 px gold border and the F8 panel's margins; <paramref name="alpha"/> 1 for an opaque one.</summary>
    internal static StyleBoxFlat WindowStyle(float alpha) => new()
    {
        BgColor = new Color(0.04f, 0.045f, 0.06f, alpha), BorderColor = Gold,
        BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
        ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8,
    };

    public override void _Ready()
    {
        var panel = new PanelContainer { Name = "Panel", MouseFilter = Control.MouseFilterEnum.Stop, Visible = false, Position = new Vector2(8, 8), CustomMinimumSize = new Vector2(560, 0) };
        panel.AddThemeStyleboxOverride("panel", WindowStyle(0.95f));
        AddChild(panel);
        _panel = panel;
        var outer = new VBoxContainer();
        outer.AddThemeConstantOverride("separation", 4);
        panel.AddChild(outer);
        outer.AddChild(new Label { Text = "TOOLS   (F7 or Esc closes)", Modulate = TitleGold });
        outer.AddChild(new Label { Text = "WINDOW", Modulate = Blue });
        for (int i = 0; i < ToolsMenuModel.Order.Count; i++)
        {
            var w = ToolsMenuModel.Order[i];
            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            outer.AddChild(row);
            var b = new Button { Text = $"{i + 1}  {ToolsMenuModel.Label(w)}", Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(382, 32), FocusMode = Control.FocusModeEnum.None, Name = "Row" + (i + 1) };
            b.Pressed += () => _pick(w);
            row.AddChild(b);
            var status = new Label { CustomMinimumSize = new Vector2(150, 0), VerticalAlignment = VerticalAlignment.Center, Name = "Status" + (i + 1) };
            row.AddChild(status);
            _rows.Add((b, status));
        }
        outer.AddChild(new Label { Text = "Click, press 1 / 2 / 3, or Up / Down and Enter.", Modulate = Grey });
        outer.AddChild(new Label { Text = "Pad: D-pad and A, B closes.  F7 again from a window returns here.", Modulate = Grey });
    }

    /// <summary>Shows the menu while the model has it open and draws the rows' focus, disabled look and status.</summary>
    public void Refresh()
    {
        if (_panel is null) return;
        _panel.Visible = _model.MenuOpen;
        if (!_model.MenuOpen) return;
        for (int i = 0; i < _rows.Count; i++)
        {
            var w = ToolsMenuModel.Order[i];
            var (b, status) = _rows[i];
            string? why = _blocked(w);
            b.Disabled = why is not null;
            bool focused = i == _model.Focus && why is null;
            var style = new StyleBoxFlat
            {
                BgColor = new Color(0.09f, 0.095f, 0.11f, 1f),
                BorderColor = focused ? Colors.White : new Color(0.09f, 0.095f, 0.11f, 1f),
                BorderWidthLeft = 2, BorderWidthRight = 2, BorderWidthTop = 2, BorderWidthBottom = 2,
                ContentMarginLeft = 6, ContentMarginRight = 6, ContentMarginTop = 3, ContentMarginBottom = 3,
            };
            foreach (var slot in new[] { "normal", "hover", "pressed", "disabled", "focus" }) b.AddThemeStyleboxOverride(slot, style);
            b.AddThemeColorOverride("font_disabled_color", new Color(0.5f, 0.5f, 0.5f));
            status.Text = _model.Status(w, _blocked);
            status.Modulate = why is not null ? Grey : Green;
        }
    }
}
