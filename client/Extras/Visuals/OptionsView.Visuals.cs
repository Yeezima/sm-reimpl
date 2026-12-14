using System.Collections.Generic;
using Godot;
using SmClient.Customizer;
using SmClient.Extras.Visuals;
using SmSim;

namespace SmClient.FrontEnd;

public sealed partial class OptionsView
{
    VisualSettings.Snapshot? _visualSnapshot;

    partial void ExtrasCaptureGraphicsOptions(ref string? error)
    {
        _visualSnapshot = VisualSettings.Current;
        error ??= VisualSettings.LastSaveError;
    }

    partial void ExtrasSaveGraphicsOptions(bool revert, ref string? error)
    {
        if (revert && _visualSnapshot is { } previous) VisualSettings.Restore(previous);
        else VisualSettings.SaveNow();
        error ??= VisualSettings.LastSaveError;
    }

    void ReportVisualSaveError()
    {
        if (VisualSettings.LastSaveError is { } error) ShowToast(NotSaved(error));
    }

    /// <summary>
    /// visuals-overhaul-1213 (owner card 2026-12-14: rows approved as mocked, a1-mockups 01-04): VISUAL STYLE under STORM LIGHTNING, then one OFF / ON row per
    /// part of the enhanced look (<see cref="VisualPart"/>, in its order). DEFAULT shows what it resolves to (ENHANCED on Forward+, CLASSIC LOOK on the client's
    /// faithful profile or the Compatibility renderer). While the style resolves to today's look the part rows keep their saved values but rest (greyed, skipped
    /// by up and down), and their tooltip says why. Client only; saved at once by <see cref="VisualSettings"/> (visual-settings.json) like STORM LIGHTNING,
    /// applied at the next map load (a run's <c>--visual-style</c> shows in the row and wins for that run). Only in a build with added content.
    /// </summary>
    void VisualsGraphicsRows()
    {
        if (!ContentExtras.Compiled) return;
        var parts = new List<(VisualPart Part, UiKit.MenuChoice Row, string Tip)>();
        UiKit.MenuChoice? style = null;
        void Rest()
        {
            var option = VisualsState.Choice;
            var (look, why) = VisualsState.ForMenu(option);
            style?.SetIndex((int)option);
            bool lowPoly = SmClient.Extras.LowPoly.LowPolyState.Choice;   // lowpoly-mode-1213: LOW POLY on rests VISUAL STYLE and every part (owner card 2026-12-14); the values are kept
            bool off = lowPoly || look != VisualStyle.Enhanced;
            string reason = lowPoly ? "LOW POLY is on: the enhanced look is off under it. The saved value is kept."
                : option == VisualStyleOption.Classic ? "CLASSIC LOOK is chosen: today's look, so this part has no effect."
                : $"No effect here ({why}). The saved value is kept.";
            if (style is not null)
            {
                style.SetDisabled(lowPoly);
                style.FocusMode = lowPoly ? FocusModeEnum.None : FocusModeEnum.All;
                style.TooltipText = lowPoly ? reason : StyleTip;
            }
            foreach (var (_, row, tip) in parts)
            {
                row.SetDisabled(off);
                row.FocusMode = off ? FocusModeEnum.None : FocusModeEnum.All;
                row.TooltipText = off ? reason : tip;
            }
        }
        string defaultWord = VisualsState.ForMenu(VisualStyleOption.Default).Style == VisualStyle.Enhanced ? "DEFAULT (ENHANCED)" : "DEFAULT (CLASSIC LOOK)";
        style = new UiKit.MenuChoice("Visual style", [defaultWord, "ENHANCED", "CLASSIC LOOK"], (int)VisualsState.Choice, i => { VisualSettings.Style = (VisualStyleOption)i; Rest(); ReportVisualSaveError(); }, StyleTip);
        style.Name = "VisualStyleRow";
        Add(style);
        foreach (var part in System.Enum.GetValues<VisualPart>())
        {
            var p = part;
            string tip = VisualsTip(p) + " Applies at the next map load.";
            var row = new UiKit.MenuChoice(VisualsLabel(p), OffOn, VisualSettings.Get(p) ? 1 : 0, i => { VisualSettings.Set(p, i == 1); ReportVisualSaveError(); }, tip);
            row.Name = "Visual" + p + "Row";
            Add(row);
            parts.Add((p, row, tip));
        }
        _visualsRest = Rest;
        Rest();
    }

    const string StyleTip = "The game's look on Forward+. Enhanced adds atmosphere, distance haze and sharper detail; Classic Look is the look before this update. Applies at the next map load.";

    static string VisualsLabel(VisualPart part) => part switch
    {
        VisualPart.ColourGrade => "Colour grade", VisualPart.Atmosphere => "Atmosphere", VisualPart.ContactShadows => "Contact shadows",
        VisualPart.SharpShadows => "Sharp shadows", VisualPart.EyeAdaptation => "Eye adaptation", VisualPart.ImageClarity => "Image clarity",
        VisualPart.SmogSky => "Smog sky", VisualPart.DistanceHaze => "Distance haze", VisualPart.RimLight => "Rim light", VisualPart.FilmGrain => "Film grain",
        _ => "Vignette",
    };

    static string VisualsTip(VisualPart part) => part switch
    {
        VisualPart.ColourGrade => "The enhanced look's tone and colour grade. Cheap.",
        VisualPart.Atmosphere => "Fog that starts a little away from you, smog and finer volumetric fog. Small cost.",
        VisualPart.ContactShadows => "Wider ambient occlusion and indirect light where things meet. Small cost.",
        VisualPart.SharpShadows => "Tighter near shadow cascades: crisper shadows close by. Small cost.",
        VisualPart.EyeAdaptation => "The picture slowly adjusts to bright and dark areas. Cheap.",
        VisualPart.ImageClarity => "Sharper textures at an angle, no colour banding, steadier highlights and smoother bloom. Small cost.",
        VisualPart.SmogSky => "Smoke banks in the sky. Cheap.",
        VisualPart.DistanceHaze => "Far haze over the outer walls and sky on enclosed maps; players and the floor you play on are never hazed. Small cost.",
        VisualPart.RimLight => "A subtle white edge on characters. Cheap.",
        VisualPart.FilmGrain => "A light film grain over the picture. Cheap.",
        _ => "Darkens the picture's corners a little. Cheap.",
    };
}
