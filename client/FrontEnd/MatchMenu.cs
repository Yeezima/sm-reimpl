using System;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// The in-match Esc menu (ui/menu-rebuild, the owner's menu; ours): the main menu's title and rows over a slightly opaque dark overlay, the match running behind it, no background image.
/// RESUME closes it (as Esc or B do), LOADOUT opens the loadout picker, OPTIONS the options (controls included), LEAVE MATCH asks and leaves.
/// </summary>
public sealed partial class MatchMenu : ConceptPanelPage
{
    public const float DimAlpha = 0.5f;
    readonly Action _resume;
    readonly Label _banner;
    readonly Button _resumeButton, _loadoutButton, _leaveButton;

    public MatchMenu(Action resume, Action loadout, Action options, Action? leave) : base("MatchMenu", UiText.Old ? "Match menu" : "", "Paused", 2, 0f)   // owner, 2026-12-10: no MATCH MENU subtitle (back under --old-menu-text)
    {
        _resume = resume;
        PrimaryTexts = ["RESUME"];   // RESUME is the tray's main action, as the other pages' (Opus review 2)
        if (!UiSlice1.Old)
        {
            // ui-slice1-build-1208 (owner-approved plate 4, match-menu.layout.json at 1920 x 1080): the dark Options plate rows at 724 x 81, 110 px apart, the first at y 378 (349 below the frame's top at 29),
            // the 36-unit plate lettering centred; MATCH MENU centred under PAUSED. The frame keeps its approved size; the dim stays 50 %.
            // classic-ui-1210 M1 second repair round (owner, 2026-12-10: "Remove the main menu text", the MATCH MENU subtitle): without the subtitle the rows and the respawn line stand 11 px (1080p) higher, so the block
            // sits in the middle between the frame's divider and the tray (ours); under --old-menu-text the subtitle and the approved first row at 378 come back.
            FixedPlateRows = new Vector4(724f, 81f, 110f, 378f - 29f - (UiText.Old ? 0f : 11f));
            CentredHeading = true;
        }
        var dim = new ColorRect { Name = "MatchDim", Color = new Color(0f, 0f, 0f, DimAlpha), MouseFilter = MouseFilterEnum.Stop };
        dim.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(dim);
        MoveChild(dim, 0);
        _resumeButton = UiKit.MenuButton("Resume", () => _resume());
        _loadoutButton = UiKit.MenuButton("Loadout", () => loadout());
        Rows.AddChild(_resumeButton);
        Rows.AddChild(_loadoutButton);
        Rows.AddChild(UiKit.MenuButton("Options", () => options()));
        _leaveButton = UiKit.MenuButton("Leave match", () => leave?.Invoke());
        _leaveButton.Visible = leave is not null;
        Rows.AddChild(_leaveButton);
        Rows.AddChild(UiKit.MenuGap());
        _banner = UiKit.MenuText("", UiKit.White, clip: false);
        _banner.Name = "MatchBanner";
        Rows.AddChild(_banner);
    }

    /// <summary>A further row above LEAVE MATCH (an added content's own action, through the view's <c>ExtrasMatchMenu</c> hook; none in a faithful build).</summary>
    public Button AddRow(string text, Action pressed)
    {
        var row = UiKit.MenuButton(text, () => pressed());
        Rows.AddChild(row);
        Rows.MoveChild(row, _leaveButton.GetIndex());
        RowsChanged();   // ui-slice1 repair: a row added after the first layout gets the plate look and the fixed rows' fit
        return row;
    }

    /// <summary>The respawn line (the picker's banner) under the rows.</summary>
    public string Banner { set => _banner.Text = UiText.AsWritten(value.Replace("\n", "   ")); }

    /// <summary>Shows the menu with the focus on the row a player most likely wants: RESUME, or LOADOUT while dead.</summary>
    public void Open(bool alive)
    {
        Visible = true;
        (alive ? _resumeButton : _loadoutButton).FocusLater();
    }

    public override void _Input(InputEvent e)
    {
        if (!IsVisibleInTree() || FocusBehaviorRecursive == FocusBehaviorRecursiveEnum.Disabled || !PadHost.IsBack(e)) return;   // an open question takes Esc and B itself
        GetViewport().SetInputAsHandled();
        _resume();
    }
}
