using System;
using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.Looks;

namespace SmClient.Extras.Warfront.Fallen;

/// <summary>
/// Death screen redesign M5 (lead 43; owner-approved 2026-12-01): Warfront's fallen screen. The Classic screen's own view (<see cref="DeathScreenView"/>) draws the frame, FALLEN, the countdown and the footer
/// (painted key caps, the watched name in the kit's value colour) at the same 75 % scale and in the same zones; this control lays the six rows out (<see cref="WarfrontFallenLayout"/>) and draws them over the
/// frame's custom body (<see cref="DeathScreenInputs.CustomBodyHeight"/>), in the menu face at the size table's Small, captions dim, values off-white, the cost of a wipe light red, what is kept in gold.
/// A full-window control in the HUD's layer, beside the Classic view. <b>Added content; look ours (after the approved r2 samples).</b>
/// </summary>
public sealed partial class WarfrontFallenScreen : Control
{
    static readonly Color WarnRed = new(1f, 0.47f, 0.42f), Gold = new(1f, 0.85f, 0.25f);

    readonly DeathScreenView _frame;
    readonly RowsDraw _rows;
    FontVariation? _font;

    /// <summary>The rows and the frame's inputs of the last <see cref="Show"/> (null: hidden).</summary>
    public DeathScreenInputs? Inputs { get; private set; }
    public IReadOnlyList<WarfrontFallenRow> Rows { get; private set; } = [];
    /// <summary>The last layout: the frame's (the custom body's box) and the rows' items in window-independent virtual units (selftest, demo log, tests).</summary>
    public DeathScreenLayoutResult? FrameLayout { get; private set; }
    public List<WarfrontFallenItem> RowItems { get; private set; } = new();

    public WarfrontFallenScreen()
    {
        Name = "WarfrontFallenScreen";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        _frame = new DeathScreenView { Name = "WarfrontFallenFrame" };
        _frame.Visible = true;
        AddChild(_frame);
        _rows = new RowsDraw(this) { Name = "WarfrontFallenRows" };
        AddChild(_rows);   // after the frame: drawn over its floor
        Visible = false;
    }

    public override void _Ready() => _font = UiKit.ConceptFontOld();   // classic-ui-1210 M1: the death screen keeps its lettering (owner, 2026-12-10)

    /// <summary>Shows the screen for this frame's inputs (the six rows, the phase's title, countdown and footer).</summary>
    public void Show(WarfrontFallenInputs input)
    {
        Rows = WarfrontFallenModel.Rows(input);
        _frame.LayoutFor(new DeathScreenInputs());   // sets the view's window scale, so its measure is in virtual units
        float width = DeathScreenLayout.PanelWidth - 2f * DeathScreenLayout.SidePad;
        var (items, height) = WarfrontFallenLayout.Compute(Rows, width, _frame.MeasureVirtual);
        RowItems = items;
        Inputs = new DeathScreenInputs
        {
            Title = WarfrontFallenModel.Title,
            Countdown = WarfrontFallenModel.Countdown(input.Phase, input.SecondsLeft),
            Hints = WarfrontFallenModel.Hints(input),
            CustomBodyHeight = height,
        };
        _frame.Inputs = Inputs;
        FrameLayout = _frame.LayoutFor(Inputs);
        Visible = true;
        _rows.QueueRedraw();
    }

    public void HideScreen()
    {
        if (!Visible && Inputs is null) return;
        Visible = false;
        Inputs = null;
        _frame.Inputs = null;
    }

    /// <summary>The rows over the frame (a child after the frame, so drawn on top of its dark floor).</summary>
    sealed partial class RowsDraw(WarfrontFallenScreen owner) : Control
    {
        public override void _Ready()
        {
            MouseFilter = MouseFilterEnum.Ignore;
            SetAnchorsPreset(LayoutPreset.FullRect);
        }

        public override void _Process(double delta) { if (owner.Visible) QueueRedraw(); }

        public override void _Draw()
        {
            if (owner._font is not { } font || owner.Inputs is not { } input) return;
            var size = GetViewportRect().Size;
            if (size.Y <= 0f) return;
            float scale = size.Y / 1080f;
            var layout = DeathScreenLayout.Compute(size.X / scale, 1080f, input, owner._frame.MeasureVirtual);
            owner.FrameLayout = layout;
            DeathBox? body = null;
            foreach (var i in layout.Items) if (i.Kind == DeathItemKind.CustomBody) { body = i.Box; break; }
            if (body is not { } b) return;
            foreach (var item in owner.RowItems)
            {
                var colour = item.Caption ? Steel.TextDim : item.Tone switch { WarfrontFallenTone.Warn => WarnRed, WarfrontFallenTone.Gold => Gold, _ => Steel.Text };
                int px = UiType.PxInMatch(item.Level);
                float top = (b.Y0 + item.Box.Y0) * scale, bottom = (b.Y0 + item.Box.Y1) * scale;
                float baseline = MathF.Round((top + bottom) / 2f + (font.GetAscent(px) - font.GetDescent(px)) / 2f);
                DrawString(font, new Vector2(MathF.Round((b.X0 + item.Box.X0) * scale), baseline), item.Text, HorizontalAlignment.Left, -1, px, colour);
            }
        }
    }
}
