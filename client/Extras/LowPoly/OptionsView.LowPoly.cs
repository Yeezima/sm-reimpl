using System;
using Godot;
using SmClient.Customizer;
using SmClient.Extras.LowPoly;
using SmClient.Extras.Visuals;
using SmSim;

namespace SmClient.FrontEnd;

public sealed partial class OptionsView
{
    /// <summary>The visuals rows' resting rule (set by <see cref="VisualsGraphicsRows"/>): run again when LOW POLY changes, so VISUAL STYLE and its parts grey or wake.</summary>
    Action? _visualsRest;

    /// <summary>
    /// lowpoly-mode-1213 (owner card 2026-12-14, "Own On/Off row", mockups lowpoly-1213/row-mockups 01-03): LOW POLY, an OFF / ON row between STORM LIGHTNING and
    /// VISUAL STYLE, with the page's switch like the visuals toggles. Off by default, any renderer and any content profile, saved at once in
    /// <c>visual-settings.json</c> (<see cref="VisualSettings.LowPoly"/>) and applied at the next map load. While it is on, VISUAL STYLE and the enhanced look's
    /// eleven rows keep their values but rest (greyed, skipped by up and down; their tooltip says why). In safe mode (the Compatibility renderer) with LOW POLY off,
    /// the word "Suggested" stands beside the switch in the page's dim value style (as the RENDERER row's value), with its own tooltip; nothing turns on by itself.
    /// </summary>
    void LowPolyGraphicsRows()
    {
        if (!ContentExtras.Compiled) return;
        const string Tip = "Much simpler models, flat colours and fewer effects for low-end PCs. Everything you need to play stays visible. Applies at the next map load.";
        const string HintTip = "This PC runs the old GPU / safe mode renderer. Low Poly can raise the frame rate a lot. Applies at the next map load.";
        Label? hint = null;
        UiKit.MenuChoice? row = null;
        void Hint()
        {
            if (hint is null || row is null) return;
            bool show = SafeMode.Active && !LowPolyState.Choice;
            hint.Visible = show;
            row.TooltipText = show ? HintTip : Tip;
        }
        row = new UiKit.MenuChoice("Low poly", OffOn, LowPolyState.Choice ? 1 : 0, i => { VisualSettings.LowPoly = i == 1; LowPolyState.ClearArg(); Hint(); _visualsRest?.Invoke(); ReportVisualSaveError(); }, Tip);
        row.Name = "LowPolyRow";
        hint = UiKit.MenuText(UiText.Value("Suggested"), Steel.TextDim, clip: false);
        hint.Name = "LowPolySuggested";
        hint.ThemeTypeVariation = Steel.LabelType;
        hint.MouseFilter = Control.MouseFilterEnum.Stop;
        UiTooltip.Attach(hint, HintTip);
        hint.VerticalAlignment = VerticalAlignment.Center;
        row.AddChild(hint);
        void Place()
        {
            if (hint is null || row is null) return;
            var r = row.ConceptControlRect;
            float x = r.End.X + 24f;
            hint.Position = new Vector2(x, 0f);
            hint.Size = new Vector2(Mathf.Max(0f, row.Size.X - x), row.Size.Y);
        }
        row.Resized += Place;
        Add(row);
        Place();
        Hint();
    }
}
