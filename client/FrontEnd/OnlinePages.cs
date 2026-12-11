using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;

namespace SmClient.FrontEnd;

/// <summary>
/// classic-ui-m4 (classic-ui-1210 M4, the owner-approved boards 01 to 04 of 2026-12-08): one row of the online pages. The painted steel plate (gold under the focus or the pointer), its label in the row face
/// at the plate's own inset from the left end, and an optional status word (Planned, Unavailable) in the hint face at the same inset from the right end, so the space between text and rim is even.
/// A disabled row with a word draws its label in the muted grey (the ramp's unavailable colour, always with a word); one without a word in the off grey. A selected row (the public lobby's mode
/// preference) keeps a gold bar at its left end while the focus is elsewhere. Ours.
/// </summary>
public sealed partial class OnlineRow : Button
{
    readonly Label _label = new() { Name = "Label", MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, ClipText = true };
    readonly Label _status = new() { Name = "Status", MouseFilter = MouseFilterEnum.Ignore, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, ClipText = false };
    bool _hover, _selected;
    float _insetFactor = 1f;

    public string LabelText => _label.Text;
    public string StatusText => _status.Text;
    /// <summary>The description shown beside the rows while this row has the focus or the pointer.</summary>
    public string Description { get; set; } = "";

    public OnlineRow(string name, string label, string? status = null, string description = "")
    {
        Name = name; Text = ""; FocusMode = FocusModeEnum.All; Description = description;
        _label.Text = UiText.Row(label);
        _status.Text = status is { Length: > 0 } ? UiText.Small(status) : "";
        _status.Visible = _status.Text.Length > 0;
        if (_status.Visible) { Disabled = true; FocusMode = FocusModeEnum.None; }   // a row with a status word has no action in this build, and takes no focus (review C5)
        AddChild(_label); AddChild(_status);
        FocusEntered += Paint; FocusExited += Paint;
        MouseEntered += () => { _hover = true; Paint(); }; MouseExited += () => { _hover = false; Paint(); };
    }

    /// <summary>The public lobby's chosen mode: a gold bar at the left end while the row is not lit.</summary>
    public bool Selected { get => _selected; set { _selected = value; Paint(); } }

    /// <summary>
    /// The plate at scale <paramref name="s"/>; the text's inset from each end is <paramref name="insetPx"/> window pixels (one inset for every row of a page, so the labels of a column line up), or
    /// <paramref name="insetFactor"/> times the plate's height without it.
    /// </summary>
    public void Configure(float s, float insetFactor = 1f, float insetPx = 0f)
    {
        _insetFactor = insetFactor; _insetPx = insetPx;
        AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Row)); AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Row));   // the plate's own size (its words are its labels)
        foreach (var (l, role) in new[] { (_label, UiText.Role.Row), (_status, UiText.Role.Small) })
        {
            l.AddThemeFontOverride("font", UiText.FontOf(role));
            l.AddThemeFontSizeOverride("font_size", UiText.Px(role));
        }
        if (PaintedButtons.Apply(this, "opt-plate-blank", "opt-plate-gold-blank", new PaintedButtons.Pad(0f), new PaintedButtons.Pad(0f), s, true, paintedText: false, noGlow: true)
            && GetThemeStylebox("pressed") is { } gold) { AddThemeStyleboxOverride("hover", gold); AddThemeStyleboxOverride("hover_pressed", gold); HostScreens.ZeroSidesOf(this); }
        Layout(); Paint();
    }

    /// <summary>The inset of text from either end of the plate.</summary>
    public float Inset => _insetPx > 0f ? Mathf.Round(_insetPx) : Mathf.Round(Size.Y * _insetFactor);
    float _insetPx;

    /// <summary>The width the row needs for its label, a gap and its status word at <paramref name="height"/> (the private lobby sizes its footer plates with it).</summary>
    public float NeedWidth(float insetPx)
    {
        float w = 2f * Mathf.Round(insetPx) + UiText.FontOf(UiText.Role.Row).GetStringSize(_label.Text, HorizontalAlignment.Left, -1, UiText.Px(UiText.Role.Row)).X;
        if (_status.Visible) w += UiType.Snap(14) + UiText.FontOf(UiText.Role.Small).GetStringSize(_status.Text, HorizontalAlignment.Left, -1, UiText.Px(UiText.Role.Small)).X;
        return w;
    }

    void Layout()
    {
        if (Size.X <= 0f) return;
        float statusW = _status.Visible ? UiText.FontOf(UiText.Role.Small).GetStringSize(_status.Text, HorizontalAlignment.Left, -1, UiText.Px(UiText.Role.Small)).X : 0f;
        // Review C6 (padding measured on captures): the painted plate's face sits a little low on plates under 56 board px (its bottom rim is the same art at a smaller height): one board px down there.
        float low = _insetPx > 0f && Size.Y * 32f / _insetPx < 56f ? _insetPx / 32f : 0f;
        float labelOff = UiText.CentreOffset(UiText.FontOf(UiText.Role.Row), UiText.Px(UiText.Role.Row)) + low;
        float statusOff = UiText.CentreOffset(UiText.FontOf(UiText.Role.Small), UiText.Px(UiText.Role.Small)) + low;
        float right = Size.X - Inset - (statusW > 0f ? statusW + UiType.Snap(14) : 0f);
        _label.Position = new Vector2(Inset, labelOff); _label.Size = new Vector2(Mathf.Max(10f, right - Inset), Size.Y);
        _status.Position = new Vector2(Size.X - Inset - statusW, statusOff); _status.Size = new Vector2(statusW, Size.Y);
        // The padding check judges a row with a status word as one line of ink (the label's inset against the word's); a plain row is a left-aligned label, listed but not judged.
        if (_status.Visible) SetMeta(UiTextAudit.PadBoxMeta, new Rect2(Vector2.Zero, Size)); else if (HasMeta(UiTextAudit.PadBoxMeta)) RemoveMeta(UiTextAudit.PadBoxMeta);
    }

    void Paint()
    {
        var wantFocus = Disabled ? FocusModeEnum.None : FocusModeEnum.All;   // review C5: a disabled row (status word, or Host Local without a server) takes no focus
        if (FocusMode != wantFocus) FocusMode = wantFocus;
        bool lit = (HasFocus() || _hover) && !Disabled;
        var ink = Disabled ? (_status.Visible ? UiText.Muted : UiText.Off) : lit ? UiText.InkOnGold : UiText.Bone;
        _label.AddThemeColorOverride("font_color", ink);
        _status.AddThemeColorOverride("font_color", lit ? UiText.InkOnGold : UiText.Muted);
        if (_status.Visible) SetMeta(UiTextAudit.PadInkMeta, ink);
        QueueRedraw();
    }

    public override void _Notification(int what) { if (what == NotificationResized) Layout(); }

    public override void _Draw()
    {
        if (!_selected || HasFocus() || _hover) return;
        float h = Mathf.Round(Size.Y * 0.5f), w = Mathf.Max(3f, Mathf.Round(Size.Y / 12f));
        DrawRect(new Rect2(Mathf.Round(Inset * 0.45f - w / 2f), (Size.Y - h) / 2f, w, h), UiText.GoldPlate);
    }
}

/// <summary>A picture pane of the online pages: the menu's own picture (the owner's image), cropped to the pane and framed by a fine steel line; the quiet preview frame without the picture. Ours.</summary>
public sealed partial class OnlineArt : Control
{
    readonly TextureRect _picture = new() { Name = "Picture", MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
    readonly PreviewFrame _quiet = new() { Name = "Quiet", MouseFilter = MouseFilterEnum.Ignore };
    Vector2 _focus = new(0.5f, 0.5f);

    public OnlineArt(string name)
    {
        Name = name; MouseFilter = MouseFilterEnum.Ignore; ClipContents = true;
        AddChild(_quiet); AddChild(_picture);
        _picture.Texture = UiKit.MenuBackgroundImage();
        _quiet.Visible = _picture.Texture is null;
    }

    /// <summary>Whether the picture is shown (false: the file is missing and the quiet frame stands in).</summary>
    public bool HasPicture => _picture.Texture is not null;

    /// <summary>The part of the picture the pane centres on (0..1 across and down): each mode or row its own crop of the one picture.</summary>
    public void Crop(float x, float y) { _focus = new Vector2(x, y); Fit(); }

    /// <summary>Lays the picture out for the pane's size now.</summary>
    public void Refit() { Fit(); QueueRedraw(); }

    void Fit()
    {
        _quiet.Position = Vector2.Zero; _quiet.Size = Size;
        if (_picture.Texture is not { } t || Size.X <= 0f) return;
        // Covered at 1.6 times the cover size, so a crop can move: the part at _focus sits in the pane's middle, clamped to the picture's edges.
        float k = 1.6f * Mathf.Max(Size.X / t.GetWidth(), Size.Y / t.GetHeight());
        var full = new Vector2(t.GetWidth(), t.GetHeight()) * k;
        var at = Size / 2f - full * _focus;
        at.X = Mathf.Clamp(at.X, Size.X - full.X, 0f); at.Y = Mathf.Clamp(at.Y, Size.Y - full.Y, 0f);
        _picture.Position = at; _picture.Size = full;
    }

    public override void _Notification(int what) { if (what == NotificationResized) { Fit(); QueueRedraw(); } }

    public override void _Draw()
    {
        if (!HasPicture) return;
        float w = Mathf.Max(1f, Mathf.Round(Size.Y / 130f));
        DrawRect(new Rect2(Vector2.Zero, Size).Grow(-w / 2f), new Color(0.62f, 0.61f, 0.57f, 0.85f), false, w);
    }
}

/// <summary>One player of a roster: the class emblem, the name in the row face, the class under it in the hint face. Ours.</summary>
public sealed partial class OnlinePlayer : Control
{
    readonly TextureRect _emblem = new() { Name = "Emblem", MouseFilter = MouseFilterEnum.Ignore, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered, TextureFilter = TextureFilterEnum.LinearWithMipmaps };
    readonly Label _name = new() { Name = "Name", MouseFilter = MouseFilterEnum.Ignore, ClipText = true };
    readonly Label _class = new() { Name = "Class", MouseFilter = MouseFilterEnum.Ignore, ClipText = true };

    public OnlinePlayer() { Name = "LocalPlayer"; MouseFilter = MouseFilterEnum.Ignore; AddChild(_emblem); AddChild(_name); AddChild(_class); }

    public string PlayerName => _name.Text;
    public string ClassText => _class.Text;

    string _raw = "";

    public void Set(OnlineIdentity who)
    {
        _raw = who.Name;
        _name.Text = UiText.AsWritten(who.Name);   // player names as typed (owner, M0 answer 3)
        _class.Text = UiText.Small(who.Detail);
        _emblem.Texture = who.Emblem is { } e ? ConceptArt.Get(e) : null;
        _emblem.Visible = _emblem.Texture is not null;
        Layout();
    }

    /// <summary>Lays the parts out for the control's size now.</summary>
    public void Relayout() => Layout();

    public override void _Notification(int what) { if (what == NotificationResized) Layout(); }

    void Layout()
    {
        UiText.Apply(_name, UiText.Role.Row, colour: true); UiText.Apply(_class, UiText.Role.Small, colour: true);
        _name.Text = UiText.AsWritten(_raw);   // the role's case is not a name's: as typed
        float row = UiText.Px(UiText.Role.Row), small = UiText.Px(UiText.Role.Small);
        float em = Mathf.Round(row * 1.6f);
        _emblem.Position = Vector2.Zero; _emblem.Size = new Vector2(em, em);
        float x = _emblem.Visible ? em + UiType.Snap(14) : 0f;
        _name.Position = new Vector2(x, 0f); _name.Size = new Vector2(Mathf.Max(10f, Size.X - x), row * 1.35f);
        _class.Position = new Vector2(x, row * 1.35f); _class.Size = new Vector2(Mathf.Max(10f, Size.X - x), small * 1.4f);
    }
}

/// <summary>Who joins: the player's name (OPTIONS, INTERFACE; "Local player" without one), the active loadout's class and its emblem's art name.</summary>
public sealed record OnlineIdentity(string Name, string Detail, string? Emblem);

/// <summary>Layout helpers of the online pages (board pixels at 1600 x 900, <see cref="HostScreens.V"/>).</summary>
public static class OnlineScreens
{
    /// <summary>A header label (the one header style: Oswald capitals, gold) in a board rectangle.</summary>
    public static void Header(Label l, Rect2 r, HorizontalAlignment align = HorizontalAlignment.Left)
    {
        HostScreens.Place(l, r, UiText.Role.Header);
        l.Text = UiText.Caps(l.Text); l.HorizontalAlignment = align;
        l.AddThemeColorOverride("font_color", UiText.Header);
    }

    /// <summary>A description in the hint face, wrapped, from the top of its rectangle.</summary>
    public static void Note(Label l, Rect2 r, Color colour)
    {
        l.AddThemeFontOverride("font", UiText.FontOf(UiText.Role.Small));
        l.AddThemeFontSizeOverride("font_size", UiText.Px(UiText.Role.Small));
        l.AutowrapMode = TextServer.AutowrapMode.WordSmart; l.VerticalAlignment = VerticalAlignment.Top;
        l.Position = r.Position; l.Size = r.Size;
        l.AddThemeColorOverride("font_color", colour);
    }

    /// <summary>A fine steel rule (dividers between the columns and under the detail titles).</summary>
    public static ColorRect Rule(string name) => new() { Name = name, Color = new Color(0.47f, 0.46f, 0.42f, 0.55f), MouseFilter = Control.MouseFilterEnum.Ignore };

    public static void PlaceRule(ColorRect rule, Rect2 r) { rule.Position = r.Position; rule.Size = new Vector2(Mathf.Max(1f, Mathf.Round(r.Size.X)), Mathf.Max(1f, Mathf.Round(r.Size.Y))); }

    /// <summary>The one text inset of the online pages' rows: 32 board pixels (the boards' labels sit 31 to 45 px in; one value for every row, so labels line up and the status words end as far in).</summary>
    public static float Inset(Func<Rect2, Rect2> R) => Mathf.Round(R(HostScreens.V(0f, 0f, 32f, 1f)).Size.X);

    public static Label MakeLabel(string name, string text = "") => new() { Name = name, Text = text, MouseFilter = Control.MouseFilterEnum.Ignore };

    public static void Place(Control c, Rect2 r)
    {
        c.CustomMinimumSize = Vector2.Zero; c.Position = r.Position; c.Size = r.Size;
        // The size may be set before the control has a size notification to give (a page laid out before it is shown): the parts are laid out here too.
        if (c is OnlinePlayer p) p.Relayout(); else if (c is OnlineArt a) a.Refit();
    }

    /// <summary>The row the description pane follows: the focused one, else the one under the pointer, else <paramref name="fallback"/>.</summary>
    public static void FollowDescription(IEnumerable<OnlineRow> rows, Action<OnlineRow> show)
    {
        foreach (var row in rows)
        {
            var r = row;
            r.FocusEntered += () => show(r);
            r.MouseEntered += () => show(r);
        }
    }
}

/// <summary>
/// classic-ui-m4: ONLINE MENU (approved board 01), the Classic PvP door of the main menu. PLAY ONLINE: VERSUS (the public lobby), VERSUS PRIVATE (Planned: the shared room needs a private session
/// service this build does not have), CUSTOMIZER (the Armoury), LEADERBOARDS and CHALLENGES (Unavailable: no source in this build). LOCAL &amp; DIRECT: HOST LOCAL (the Host page) and DIRECT JOIN
/// (the address page). The right column: a picture, the focused row's name and what it does. BACK in the frame's tray. Ours (layout and words after the board).
/// </summary>
public sealed partial class OnlineMenuPage : ConceptPanelPage
{
    readonly Label _playTag = OnlineScreens.MakeLabel("PlayOnlineTag", "Play online"), _localTag = OnlineScreens.MakeLabel("LocalDirectTag", "Local & direct");
    readonly OnlineArt _art = new("VersusArt");
    readonly Label _detailTitle = OnlineScreens.MakeLabel("DetailTitle"), _detail = OnlineScreens.MakeLabel("Detail");
    readonly ColorRect _divider = OnlineScreens.Rule("ColumnRule"), _titleRule = OnlineScreens.Rule("DetailRule");
    public OnlineRow Versus { get; }
    public OnlineRow VersusPrivate { get; }
    public OnlineRow Customizer { get; }
    public OnlineRow Leaderboards { get; }
    public OnlineRow Challenges { get; }
    public OnlineRow HostLocal { get; }
    public OnlineRow DirectJoin { get; }
    public Button Back { get; }
    public IReadOnlyList<OnlineRow> AllRows => [Versus, VersusPrivate, Customizer, Leaderboards, Challenges, HostLocal, DirectJoin];
    /// <summary>The row whose description is shown.</summary>
    public OnlineRow? Described { get; private set; }
    public string DetailTitleText => _detailTitle.Text;
    public string DetailText => _detail.Text;

    public OnlineMenuPage(Action versus, Action customizer, Action hostLocal, Action directJoin, Action back, string? hostDisabledReason)
        : base("OnlineMenu", "Classic PvP", "Online menu")
    {
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        Versus = new OnlineRow("Versus", "Versus", null, "Join a public Classic PvP game on the configured server.");
        VersusPrivate = new OnlineRow("VersusPrivate", "Versus private", "Planned", "A shared room where friends pick teams before the match. Planned: it needs a private session service this build does not have yet. Host Local and Direct Join work today.");
        Customizer = new OnlineRow("Customizer", "Customizer", null, "Edit your loadouts and your armour in the Armoury.");
        Leaderboards = new OnlineRow("Leaderboards", "Leaderboards", "Unavailable", "Unavailable: this build keeps no global leaderboard.");
        Challenges = new OnlineRow("Challenges", "Challenges", "Unavailable", "Unavailable: this build has no challenges.");
        HostLocal = new OnlineRow("HostLocal", "Host local", null, "Host a Classic PvP match on this PC for others to join.");
        DirectJoin = new OnlineRow("DirectJoin", "Direct join", null, "Join a match hosted on another PC by its address.");
        if (hostDisabledReason is { } why) { HostLocal.Disabled = true; HostLocal.Description = why; }
        Versus.Pressed += versus; Customizer.Pressed += customizer; HostLocal.Pressed += hostLocal; DirectJoin.Pressed += directJoin;
        Back = new Button { Name = "Back", Text = UiText.Row("Back"), FocusMode = FocusModeEnum.All };
        Back.Pressed += back;
        UiKit.TextKind(_detail, "description");   // the board's description of the focused row
        foreach (var c in new Control[] { _divider, _playTag, _localTag, _art, _detailTitle, _titleRule, _detail }) AddChild(c);
        foreach (var r in AllRows) AddChild(r);
        AddChild(Back);
        OnlineScreens.FollowDescription(AllRows, Describe);
        Describe(Versus);
    }

    void Describe(OnlineRow row)
    {
        Described = row;
        _detailTitle.Text = UiText.Caps(row.LabelText);
        _detail.Text = UiText.Small(row.Description);
        // One picture, a crop per row (the menu's own picture; the board's crop is a scene too).
        int i = Math.Max(0, AllRows.ToList().IndexOf(row));
        _art.Crop(0.30f + 0.08f * (i % 5), 0.42f + 0.03f * (i % 3));
    }

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        OnlineScreens.Header(_playTag, R(HostScreens.V(209f, 270f, 400f, 34f)));
        var rows = new (OnlineRow Row, Rect2 Box)[]
        {
            (Versus, HostScreens.V(207f, 308f, 541f, 54f)), (VersusPrivate, HostScreens.V(207f, 370f, 541f, 54f)), (Customizer, HostScreens.V(207f, 432f, 541f, 54f)),
            (Leaderboards, HostScreens.V(207f, 494f, 541f, 54f)), (Challenges, HostScreens.V(207f, 556f, 541f, 54f)),
            (HostLocal, HostScreens.V(207f, 668f, 263f, 48f)), (DirectJoin, HostScreens.V(480f, 668f, 268f, 48f)),
        };
        float inset = OnlineScreens.Inset(R);
        foreach (var (row, box) in rows) { OnlineScreens.Place(row, R(box)); row.Configure(s, insetPx: inset); }
        OnlineScreens.Header(_localTag, R(HostScreens.V(209f, 628f, 400f, 34f)));
        OnlineScreens.PlaceRule(_divider, R(HostScreens.V(793f, 281f, 2f, 422f)));
        OnlineScreens.Place(_art, R(HostScreens.V(839f, 297f, 541f, 236f)));
        OnlineScreens.Header(_detailTitle, R(HostScreens.V(839f, 552f, 541f, 50f)));
        OnlineScreens.PlaceRule(_titleRule, R(HostScreens.V(839f, 612f, 536f, 2f)));
        OnlineScreens.Note(_detail, R(HostScreens.V(839f, 630f, 536f, 96f)), UiText.Bone);
        OnlineScreens.Place(Back, R(HostScreens.V(700f, 768f, 200f, 63f)));
        HostScreens.StyleFooterPlate(Back, s);
        return true;
    }

    /// <summary>VERSUS takes the focus when the page opens.</summary>
    public void FocusFirst() => Versus.FocusLater();
}

/// <summary>
/// classic-ui-m4: the public lobby (approved board 02), VERSUS / PUBLIC SERVER. MODE PREFERENCE: Seize Ground and Annihilation (a preference: joining the one configured server cannot choose its
/// mode, and the server sends no mode before the join, so the page says the server sets it); Capture the Flag and Capture and Control Unavailable (not in this game build). CUSTOMIZER (the Armoury)
/// and CHALLENGES (Unavailable). The right column: a picture, the chosen mode, what it is, the server note, PLAYERS with the local player. BACK and JOIN SERVER in the tray. Ours.
/// </summary>
public sealed partial class PublicLobbyPage : ConceptPanelPage
{
    /// <summary>The mode words and their descriptions (Seize Ground first, the board's order).</summary>
    public static readonly (string Mode, string Label, string Description)[] Modes =
    [
        ("seize", "Seize Ground", "Hold control points to score for your team."),
        ("annihilation", "Annihilation", "Kill the enemy team. The first team to the score limit wins."),
    ];

    /// <summary>The preference this run (it survives BACK and a cancelled or failed join; not saved).</summary>
    public static string Preferred { get; set; } = "seize";

    /// <summary>The server note: the mode is the server's (no mode is known before the join).</summary>
    public const string ServerNote = "The server sets the active mode.";

    readonly Label _modeTag = OnlineScreens.MakeLabel("ModeTag", "Mode preference"), _playersTag = OnlineScreens.MakeLabel("PlayersTag", "Players");
    readonly OnlineArt _art = new("ModeArt");
    readonly Label _modeTitle = OnlineScreens.MakeLabel("ModeTitle"), _modeText = OnlineScreens.MakeLabel("ModeText"), _serverNote = OnlineScreens.MakeLabel("ServerNote"), _choices = OnlineScreens.MakeLabel("JoinChoices");
    readonly ColorRect _divider = OnlineScreens.Rule("ColumnRule"), _railRule = OnlineScreens.Rule("RailRule"), _playersRule = OnlineScreens.Rule("PlayersRule");
    readonly List<OnlineRow> _modes = new();
    readonly Func<OnlineIdentity> _who;
    readonly Func<string> _choicesLine;
    public OnlinePlayer Player { get; } = new();
    public OnlineRow CaptureTheFlag { get; }
    public OnlineRow CaptureAndControl { get; }
    public OnlineRow Customizer { get; }
    public OnlineRow Challenges { get; }
    public Button Back { get; }
    public Button JoinServer { get; }
    public IReadOnlyList<OnlineRow> ModeRows => _modes;
    public string ModeTitleText => _modeTitle.Text;
    public string ServerNoteText => _serverNote.Text;
    public string ChoicesText => _choices.Text;

    public PublicLobbyPage(Action<string> join, Action customizer, Action back, Func<OnlineIdentity> who, Func<string> choicesLine)
        : base("PublicLobby", "Versus  /  Public server", "Online lobby")
    {
        _who = who; _choicesLine = choicesLine;
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        foreach (var (mode, label, text) in Modes)
        {
            var row = new OnlineRow("Mode" + label.Replace(" ", ""), label, null, text);
            string m = mode;
            row.Pressed += () => { Choose(m); JoinServer!.FocusLater(); };
            row.FocusEntered += () => Show(m);
            _modes.Add(row);
        }
        CaptureTheFlag = new OnlineRow("ModeCaptureTheFlag", "Capture the Flag", "Unavailable");
        CaptureAndControl = new OnlineRow("ModeCaptureAndControl", "Capture and Control", "Unavailable");
        Customizer = new OnlineRow("Customizer", "Customizer");
        Customizer.Pressed += customizer;
        Challenges = new OnlineRow("Challenges", "Challenges", "Unavailable");
        Back = new Button { Name = "Back", Text = UiText.Row("Back"), FocusMode = FocusModeEnum.All };
        Back.Pressed += back;
        JoinServer = new Button { Name = "JoinServer", Text = UiText.Row("Join server"), FocusMode = FocusModeEnum.All };
        JoinServer.Pressed += () => join(Preferred);
        foreach (var c in new Control[] { _divider, _modeTag, _railRule, _art, _modeTitle, _modeText, _serverNote, _playersRule, _playersTag, Player, _choices }) AddChild(c);
        foreach (var r in _modes) AddChild(r);
        foreach (var c in new Control[] { CaptureTheFlag, CaptureAndControl, Customizer, Challenges, Back, JoinServer }) AddChild(c);
        _serverNote.Text = UiText.Small(ServerNote);
        UiKit.TextKind(_modeText, "description"); UiKit.TextKind(_serverNote, "description"); UiKit.TextKind(_choices, "description");   // board 02's mode line and server note
        Refresh();
    }

    /// <summary>The player, the join choices and the chosen mode again (the page opens, a choice changed).</summary>
    public void Refresh()
    {
        Player.Set(_who());
        _choices.Text = UiText.Small(_choicesLine());
        Choose(Preferred);
    }

    /// <summary>Chooses the mode preference (a mode word of <see cref="Modes"/>).</summary>
    public void Choose(string mode)
    {
        if (Modes.All(m => m.Mode != mode)) mode = Modes[0].Mode;
        Preferred = mode;
        for (int i = 0; i < Modes.Length; i++) _modes[i].Selected = Modes[i].Mode == mode;
        Show(mode);
    }

    void Show(string mode)
    {
        var m = Modes.First(x => x.Mode == mode);
        _modeTitle.Text = UiText.Caps(m.Label);
        _modeText.Text = UiText.Small(m.Description);
        _art.Crop(mode == "seize" ? 0.62f : 0.30f, 0.55f);
    }

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        OnlineScreens.Header(_modeTag, R(HostScreens.V(209f, 270f, 400f, 34f)));
        var rows = new List<(OnlineRow, Rect2)>
        {
            (_modes[0], HostScreens.V(207f, 308f, 541f, 57f)), (_modes[1], HostScreens.V(207f, 372f, 541f, 57f)),
            (CaptureTheFlag, HostScreens.V(207f, 436f, 541f, 57f)), (CaptureAndControl, HostScreens.V(207f, 500f, 541f, 57f)),
            (Customizer, HostScreens.V(207f, 609f, 541f, 49f)), (Challenges, HostScreens.V(207f, 668f, 541f, 49f)),
        };
        float inset = OnlineScreens.Inset(R);
        foreach (var (row, box) in rows) { OnlineScreens.Place(row, R(box)); row.Configure(s, insetPx: inset); }
        OnlineScreens.PlaceRule(_railRule, R(HostScreens.V(211f, 587f, 533f, 2f)));
        OnlineScreens.PlaceRule(_divider, R(HostScreens.V(793f, 281f, 2f, 422f)));
        OnlineScreens.Place(_art, R(HostScreens.V(839f, 297f, 541f, 124f)));
        OnlineScreens.Header(_modeTitle, R(HostScreens.V(839f, 438f, 541f, 46f)));
        OnlineScreens.Note(_modeText, R(HostScreens.V(839f, 488f, 541f, 50f)), UiText.Bone);
        OnlineScreens.Note(_serverNote, R(HostScreens.V(839f, 532f, 541f, 30f)), UiText.Header);
        OnlineScreens.PlaceRule(_playersRule, R(HostScreens.V(839f, 580f, 538f, 2f)));
        OnlineScreens.Header(_playersTag, R(HostScreens.V(839f, 598f, 300f, 34f)));
        OnlineScreens.Place(Player, R(HostScreens.V(839f, 642f, 300f, 76f)));
        OnlineScreens.Note(_choices, R(HostScreens.V(1150f, 650f, 230f, 70f)), UiText.Muted);
        _choices.HorizontalAlignment = HorizontalAlignment.Right;
        OnlineScreens.Place(Back, R(HostScreens.V(552f, 768f, 187f, 63f)));
        OnlineScreens.Place(JoinServer, R(HostScreens.V(754f, 768f, 304f, 63f)));
        HostScreens.StyleFooterPlate(Back, s); HostScreens.StyleFooterPlate(JoinServer, s);
        return true;
    }

    /// <summary>The chosen mode's row takes the focus when the page opens.</summary>
    public void FocusFirst() => _modes[Math.Max(0, Array.FindIndex(Modes, m => m.Mode == Preferred))].FocusLater();
}

/// <summary>
/// classic-ui-m4: PRIVATE LOBBY (approved board 04) as a fixture: the proposed shared team room, not reachable from the shipping menu (VERSUS PRIVATE is Planned) until a private session service
/// exists. The chosen map's picture, the actions (GAME SETTINGS opens the host's settings, CUSTOMIZER the Armoury; DEPLOY, TEAM SELECT, CHAT, MUTE ALL and INVITE FRIENDS are Planned; CHALLENGES
/// Unavailable), both rosters with the real capacity (8 a side), the local player in the first Space Marines slot (marked You) and empty slots as dashes. Screenshot aid <c>--menu-screen private</c>. Ours.
/// </summary>
public sealed partial class PrivateLobbyPage : ConceptPanelPage
{
    public const int Capacity = 8;
    readonly OnlineArt _map = new("MapPreview");
    readonly Label _mapName = OnlineScreens.MakeLabel("MapName", "Manufactorum");
    readonly Label[] _teamName = [OnlineScreens.MakeLabel("MarinesName", "Space Marines"), OnlineScreens.MakeLabel("ChaosName", "Chaos")];
    readonly Label[] _teamCount = [OnlineScreens.MakeLabel("MarinesCount"), OnlineScreens.MakeLabel("ChaosCount")];
    readonly TextureRect[] _teamEmblem = [new() { Name = "MarinesEmblem" }, new() { Name = "ChaosEmblem" }];
    readonly Panel[] _teamHead = [new() { Name = "MarinesHead" }, new() { Name = "ChaosHead" }];
    readonly List<(ColorRect Box, Label Name, Label Tag)>[] _slots = [new(), new()];
    readonly Func<OnlineIdentity> _who;
    public OnlineRow Deploy { get; }
    public OnlineRow GameSettings { get; }
    public OnlineRow TeamSelect { get; }
    public OnlineRow Customizer { get; }
    public OnlineRow Challenges { get; }
    public OnlineRow Chat { get; }
    public OnlineRow MuteAll { get; }
    public OnlineRow InviteFriends { get; }
    public Button Back { get; }
    public IReadOnlyList<OnlineRow> Actions => [Deploy, GameSettings, TeamSelect, Customizer, Challenges];
    public IReadOnlyList<OnlineRow> Footer => [Chat, MuteAll, InviteFriends];
    public string SlotText(int team, int slot) => _slots[team][slot].Name.Text;
    public string CountText(int team) => _teamCount[team].Text;

    public PrivateLobbyPage(Action? gameSettings, Action customizer, Action back, Func<OnlineIdentity> who)
        : base("PrivateLobby", "Seize Ground", "Private lobby")
    {
        _who = who;
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        Deploy = new OnlineRow("Deploy", "Deploy", "Planned");
        GameSettings = new OnlineRow("GameSettings", "Game settings", gameSettings is null ? "Unavailable" : null);
        if (gameSettings is not null) GameSettings.Pressed += gameSettings;
        TeamSelect = new OnlineRow("TeamSelect", "Team select", "Planned");
        Customizer = new OnlineRow("Customizer", "Customizer");
        Customizer.Pressed += customizer;
        Challenges = new OnlineRow("Challenges", "Challenges", "Unavailable");
        Chat = new OnlineRow("Chat", "Chat", "Planned");
        MuteAll = new OnlineRow("MuteAll", "Mute all", "Planned");
        InviteFriends = new OnlineRow("InviteFriends", "Invite friends", "Planned");
        Back = new Button { Name = "Back", Text = UiText.Row("Back"), FocusMode = FocusModeEnum.All };
        Back.Pressed += back;
        AddChild(_map); _map.AddChild(_mapName);
        for (int t = 0; t < 2; t++)
        {
            AddChild(_teamHead[t]); _teamHead[t].AddChild(_teamEmblem[t]); _teamHead[t].AddChild(_teamName[t]); _teamHead[t].AddChild(_teamCount[t]);
            _teamHead[t].MouseFilter = MouseFilterEnum.Ignore;
            _teamEmblem[t].ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize; _teamEmblem[t].StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered; _teamEmblem[t].TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            _teamEmblem[t].Texture = ConceptArt.Get(t == 0 ? "emblem-tactical" : "emblem-chaos-tactical");
            for (int i = 0; i < Capacity; i++)
            {
                var box = new ColorRect { Name = $"Slot{t}{i}", MouseFilter = MouseFilterEnum.Ignore };
                var name = OnlineScreens.MakeLabel("Name"); var tag = OnlineScreens.MakeLabel("Tag");
                box.AddChild(name); box.AddChild(tag); AddChild(box);
                _slots[t].Add((box, name, tag));
            }
        }
        foreach (var r in Actions) AddChild(r);
        foreach (var r in Footer) AddChild(r);
        AddChild(Back);
        Refresh();
    }

    /// <summary>The fixture's roster: the local player in the first Space Marines slot, every other slot empty.</summary>
    public void Refresh()
    {
        var me = _who();
        int[] occupied = [1, 0];
        for (int t = 0; t < 2; t++)
        {
            _teamCount[t].Text = $"{occupied[t]} / {Capacity}";
            for (int i = 0; i < Capacity; i++)
            {
                bool mine = t == 0 && i == 0;
                _slots[t][i].Name.Text = mine ? UiText.AsWritten(me.Name) : "—";
                _slots[t][i].Tag.Text = mine ? UiText.Caps("You") : "";
            }
        }
    }

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        OnlineScreens.Place(_map, R(HostScreens.V(181f, 265f, 363f, 165f)));
        var pad = UiText.Inset;
        HostScreens.Place(_mapName, new Rect2(pad, _map.Size.Y - UiText.Px(UiText.Role.Header) * 1.8f, _map.Size.X - 2f * pad, UiText.Px(UiText.Role.Header) * 1.4f), UiText.Role.Header);
        _mapName.Text = UiText.Caps(_mapName.Text);
        _mapName.AddThemeColorOverride("font_color", UiText.Bone);
        _mapName.AddThemeColorOverride("font_shadow_color", new Color(0f, 0f, 0f, 0.8f));
        float inset = OnlineScreens.Inset(R);
        for (int i = 0; i < Actions.Count; i++) { OnlineScreens.Place(Actions[i], R(HostScreens.V(181f, 447f + 50f * i, 363f, 46f))); Actions[i].Configure(s, insetPx: inset); }
        for (int t = 0; t < 2; t++)
        {
            float x = t == 0 ? 575f : 1003f;
            var head = R(HostScreens.V(x, 265f, 411f, 57f));
            OnlineScreens.Place(_teamHead[t], head);
            _teamHead[t].AddThemeStyleboxOverride("panel", new Steel.SteelStyle(Steel.Kind.Recess, 5f, 0f, 0f));
            float h = head.Size.Y, em = Mathf.Round(h * 0.62f), headInset = Mathf.Round(h * 0.45f);
            _teamEmblem[t].Position = new Vector2(headInset, (h - em) / 2f); _teamEmblem[t].Size = new Vector2(em, em);
            _teamEmblem[t].Modulate = UiText.Bone;
            float countW = UiText.FontOf(UiText.Role.Header).GetStringSize(_teamCount[t].Text, HorizontalAlignment.Left, -1, UiText.Px(UiText.Role.Header)).X;
            HostScreens.Place(_teamName[t], new Rect2(headInset + em + UiType.Snap(14), 0f, head.Size.X - 2f * headInset - em - countW - UiType.Snap(28), h), UiText.Role.Header);
            _teamName[t].Text = UiText.Caps(_teamName[t].Text); _teamName[t].ClipText = true;
            _teamName[t].AddThemeColorOverride("font_color", t == 0 ? UiText.Header : new Color(0.86f, 0.42f, 0.36f));   // the viewer's ally gold and enemy red (faction words stay)
            HostScreens.Place(_teamCount[t], new Rect2(head.Size.X - headInset - countW, 0f, countW, h), UiText.Role.Header);
            _teamCount[t].AddThemeColorOverride("font_color", UiText.Bone);
            for (int i = 0; i < Capacity; i++)
            {
                var (box, name, tag) = _slots[t][i];
                var r = R(HostScreens.V(x + 3f, 330f + 38f * i, 405f, 35f));
                OnlineScreens.Place(box, r);
                bool mine = name.Text != "—";
                box.Color = mine ? new Color(0.32f, 0.27f, 0.16f, 0.85f) : new Color(0.10f, 0.10f, 0.09f, 0.85f);
                float tagW = tag.Text.Length == 0 ? 0f : UiText.FontOf(UiText.Role.Tag).GetStringSize(tag.Text, HorizontalAlignment.Left, -1, UiText.Px(UiText.Role.Tag)).X;
                float rowInset = Mathf.Round(r.Size.Y * 0.6f);
                HostScreens.Place(name, new Rect2(rowInset, 0f, r.Size.X - 2f * rowInset - tagW - UiType.Snap(12), r.Size.Y), UiText.Role.Small);
                name.ClipText = true; name.AddThemeColorOverride("font_color", mine ? UiText.Bone : UiText.Off);
                HostScreens.Place(tag, new Rect2(r.Size.X - rowInset - tagW, 0f, tagW, r.Size.Y), UiText.Role.Tag);
                tag.AddThemeColorOverride("font_color", UiText.Header);
            }
        }
        // The footer plates share the rosters' width in proportion to what each word and its status need (the board's three plates; longer words take more).
        var span = R(HostScreens.V(575f, 660f, 839f, 43f));
        float gap = Mathf.Round(20f * span.Size.Y / 43f);
        float footInset = Mathf.Round(inset * 0.75f);   // the footer's three plates need a little less end room to keep their words and Planned inside the rosters' width
        var needs = Footer.Select(f => f.NeedWidth(footInset)).ToArray();
        float extra = Mathf.Max(0f, (span.Size.X - 2f * gap - needs.Sum()) / 3f), fx = span.Position.X;
        for (int i = 0; i < Footer.Count; i++)
        {
            float w = needs[i] + extra;
            OnlineScreens.Place(Footer[i], new Rect2(fx, span.Position.Y, w, span.Size.Y)); Footer[i].Configure(s, insetPx: footInset);
            fx += w + gap;
        }
        OnlineScreens.Place(Back, R(HostScreens.V(684f, 765f, 232f, 61f)));
        HostScreens.StyleFooterPlate(Back, s);
        return true;
    }

    /// <summary>The first action that works takes the focus (DEPLOY is Planned).</summary>
    public void FocusFirst() => Actions.FirstOrDefault(a => !a.Disabled)?.FocusLater();
}
