using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using SmClient.Customizer;
using SmClient.Looks;

namespace SmClient.FrontEnd;

/// <summary>What a Classic join from the online pages carries for the CONNECTING page: where it came from (the page to return to), the breadcrumb, the mode preference, the check line and who joins.</summary>
/// <param name="Origin"><see cref="OnlineJoin.Public"/> or <see cref="OnlineJoin.Direct"/>.</param>
public sealed record OnlineJoin(string Origin, string Breadcrumb, string? Preferred, string Checking, OnlineIdentity Who)
{
    public const string Public = "public", Direct = "direct";
}

/// <summary>The phase the CONNECTING page shows.</summary>
public enum ConnectPhase { Connecting, Failed }

/// <summary>
/// classic-ui-m4: CONNECTING (approved board 03), the state of the online lobby while a real join reaches the server. It stands over the join from the moment the loading black opens until the
/// server answers (then the loading screen of the map takes over) or the join fails. The left rail (CUSTOMIZER, CHALLENGES) is unavailable during the attempt; the centre has the emblem, the
/// phase word, the check line and the mode preference; the right has PLAYERS with the local player. CANCEL (Esc / B) drops the attempt and returns to the page that started it, its join control
/// focused; a late answer is ignored (the attempt is gone). A failed join shows why (no answer, full, refused, another version, lost) with RETRY (one new attempt) and BACK. Ours.
/// </summary>
public sealed partial class ConnectingPage : ConceptPanelPage
{
    readonly Label _lobbyTag = OnlineScreens.MakeLabel("LobbyTag", "Lobby"), _playersTag = OnlineScreens.MakeLabel("PlayersTag", "Players");
    readonly Label _railNote = OnlineScreens.MakeLabel("RailNote"), _phase = OnlineScreens.MakeLabel("Phase"), _line = OnlineScreens.MakeLabel("Line"), _preferred = OnlineScreens.MakeLabel("Preferred");
    readonly ColorRect _ruleL = OnlineScreens.Rule("LeftRule"), _ruleR = OnlineScreens.Rule("RightRule"), _playersTop = OnlineScreens.Rule("PlayersTop"), _playersBottom = OnlineScreens.Rule("PlayersBottom");
    readonly ConnectEmblem _emblem = new() { Name = "Emblem" };
    readonly OnlineJoin _join;
    public OnlineRow Customizer { get; } = new("Customizer", "Customizer");
    public OnlineRow Challenges { get; } = new("Challenges", "Challenges");
    public OnlinePlayer Player { get; } = new();
    public Button Cancel { get; }
    public Button Retry { get; }
    public Button Back { get; }
    public ConnectPhase Phase { get; private set; } = ConnectPhase.Connecting;
    public string PhaseText => _phase.Text;
    public string LineText => _line.Text;
    public string PreferredText => _preferred.Text;

    /// <summary>
    /// The black under the page's backdrop (<c>ModelViewer.ShowConnectingPage</c>). It stops every press beside the buttons (review C2: a click must not reach the match, which would capture the
    /// mouse) and, re-review RR1, passes no scroll event on: Godot lets wheel presses through a Stop control by default, and a sideways wheel (WheelLeft / WheelRight) would reach the networked view.
    /// </summary>
    public static ColorRect Blocker() => new() { Name = "Blocker", Color = Colors.Black, MouseFilter = MouseFilterEnum.Stop, MouseForcePassScrollEvents = false };

    /// <summary>
    /// Fable review finding 2: the page's own buttons (CANCEL, RETRY, BACK, the disabled rail rows) are Stop controls too, and Godot passes a wheel press over them on to the page root and from
    /// there, unhandled, to the networked view. Once the page is built every control on it that stops the mouse passes no scroll event on either.
    /// </summary>
    public override void _Ready()
    {
        base._Ready();
        foreach (var c in Stoppers(this)) c.MouseForcePassScrollEvents = false;
    }

    /// <summary>Every control under <paramref name="root"/> (itself included) that stops the mouse.</summary>
    static IEnumerable<Control> Stoppers(Node root)
    {
        if (root is Control { MouseFilter: MouseFilterEnum.Stop } c) yield return c;
        foreach (var child in root.GetChildren()) foreach (var s in Stoppers(child)) yield return s;
    }

    /// <summary>The controls on the page that stop the mouse yet still pass a wheel press on (the self-test expects none).</summary>
    public IReadOnlyList<Control> ScrollPassers() => Stoppers(this).Where(c => c.MouseForcePassScrollEvents).ToList();

    public ConnectingPage(OnlineJoin join, Action cancel, Action retry, Action back) : base("Connecting", join.Breadcrumb, "Online lobby")
    {
        _join = join;
        FrameFillY = 0.996f; FrameFillX = 0.975f; CentredHeading = true;
        Customizer.Disabled = true; Challenges.Disabled = true;   // no Armoury during the attempt (the menu is closed while the join runs); CHALLENGES has no source in this build
        Cancel = new Button { Name = "Cancel", Text = UiText.Row("Cancel"), FocusMode = FocusModeEnum.All };
        Retry = new Button { Name = "Retry", Text = UiText.Row("Retry"), FocusMode = FocusModeEnum.All, Visible = false };
        Back = new Button { Name = "Back", Text = UiText.Row("Back"), FocusMode = FocusModeEnum.All, Visible = false };
        Cancel.Pressed += cancel; Retry.Pressed += retry; Back.Pressed += back;
        foreach (var b in new Button[] { Cancel, Retry, Back, Customizer, Challenges }) b.MouseForcePassScrollEvents = false;   // review finding 2: a sideways wheel over a button stays on the page (_Ready covers the rest)
        foreach (var c in new Control[] { _ruleL, _ruleR, _lobbyTag, Customizer, Challenges, _railNote, _emblem, _phase, _line, _preferred, _playersTag, _playersTop, Player, _playersBottom, Cancel, Retry, Back }) AddChild(c);
        _railNote.Text = UiText.Small("Unavailable while connecting");
        UiKit.TextKind(_line, "progress"); UiKit.TextKind(_railNote, "description");   // the attempt's own line (a failure's sentence) and the rail's word
        Player.Set(join.Who);
        ShowConnecting();
    }

    /// <summary>The attempt is running.</summary>
    public void ShowConnecting()
    {
        Phase = ConnectPhase.Connecting;
        _phase.Text = UiText.Caps("Connecting");
        _line.Text = UiText.AsWritten(_join.Checking);
        FitLineBox();
        _preferred.Text = UiText.Caps(OnlineRules.PreferredLine(_join.Preferred));
        _emblem.Dim = false;
        Cancel.Visible = true; Retry.Visible = false; Back.Visible = false;
        _railNote.Text = UiText.Small("Unavailable while connecting");
        Cancel.FocusLater();
    }

    /// <summary>The attempt failed: <paramref name="title"/> (a few words) and <paramref name="why"/> (the join's own line), with RETRY and BACK.</summary>
    public void ShowFailed(string title, string why)
    {
        if (Phase == ConnectPhase.Failed && _phase.Text == UiText.Caps(title) && _line.Text == UiText.AsWritten(why)) return;
        Phase = ConnectPhase.Failed;
        _phase.Text = UiText.Caps(title);
        _line.Text = UiText.AsWritten(why);
        FitLineBox();
        _preferred.Text = "";   // the failure's own line may take three lines; the preference is not news here
        _emblem.Dim = true;
        Cancel.Visible = false; Retry.Visible = true; Back.Visible = true;
        _railNote.Text = UiText.Small("Unavailable");   // review N4: nothing is connecting any more
        Retry.FocusLater();
    }

    /// <summary>The check line's padding box: its own lines' height from the top (a centred description, top-aligned in its room).</summary>
    void FitLineBox()
    {
        if (_line.Size.X <= 0f) return;
        var font = _line.GetThemeFont("font"); int size = _line.GetThemeFontSize("font_size");
        float h = font.GetMultilineStringSize(_line.Text, HorizontalAlignment.Center, _line.Size.X, size, Mathf.Max(1, _line.MaxLinesVisible), TextServer.LineBreakFlag.WordBound | TextServer.LineBreakFlag.Mandatory).Y;
        _line.SetMeta(UiTextAudit.PadBoxMeta, new Rect2(0f, 0f, _line.Size.X, Mathf.Min(h, _line.Size.Y)));
        _line.SetMeta(UiTextAudit.PadInkMeta, UiText.Bone);
    }

    protected override bool PlaceOwn(Func<Rect2, Rect2> R, float s)
    {
        OnlineScreens.Header(_lobbyTag, R(HostScreens.V(209f, 270f, 280f, 34f)));
        float inset = OnlineScreens.Inset(R);
        OnlineScreens.Place(Customizer, R(HostScreens.V(207f, 308f, 280f, 58f))); Customizer.Configure(s, insetPx: inset);
        OnlineScreens.Place(Challenges, R(HostScreens.V(207f, 381f, 280f, 58f))); Challenges.Configure(s, insetPx: inset);
        OnlineScreens.Note(_railNote, R(HostScreens.V(237f, 452f, 250f, 60f)), UiText.Muted);
        OnlineScreens.PlaceRule(_ruleL, R(HostScreens.V(517f, 281f, 2f, 416f)));
        OnlineScreens.PlaceRule(_ruleR, R(HostScreens.V(1043f, 281f, 2f, 416f)));
        OnlineScreens.Place(_emblem, R(HostScreens.V(667f, 330f, 225f, 170f)));
        HostScreens.Place(_phase, R(HostScreens.V(521f, 508f, 516f, 56f)), UiText.Role.Title);
        _phase.HorizontalAlignment = HorizontalAlignment.Center; _phase.AddThemeColorOverride("font_color", UiText.Bone);
        // Review C6: the title face's capitals sit 2 board px low in this box (measured); the words go up and the padding box stays the box.
        float up = 2f * OnlineScreens.Inset(R) / 32f;
        _phase.Position -= new Vector2(0f, up);
        _phase.SetMeta(UiTextAudit.PadBoxMeta, new Rect2(0f, up, _phase.Size.X, _phase.Size.Y));
        OnlineScreens.Note(_line, R(HostScreens.V(541f, 570f, 476f, 120f)), UiText.Bone);   // up to four lines (a failure's own line); the preference under a one-line check
        _line.HorizontalAlignment = HorizontalAlignment.Center; _line.MaxLinesVisible = 4; _line.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;   // review N8: a long refusal stays in its box (the whole line is in the log and on the page it returns to)
        OnlineScreens.Header(_preferred, R(HostScreens.V(521f, 628f, 516f, 34f)), HorizontalAlignment.Center);
        FitLineBox();
        OnlineScreens.Header(_playersTag, R(HostScreens.V(1080f, 270f, 300f, 34f)));
        OnlineScreens.PlaceRule(_playersTop, R(HostScreens.V(1080f, 316f, 304f, 2f)));
        OnlineScreens.Place(Player, R(HostScreens.V(1080f, 338f, 304f, 76f)));
        OnlineScreens.PlaceRule(_playersBottom, R(HostScreens.V(1080f, 428f, 304f, 2f)));
        OnlineScreens.Place(Cancel, R(HostScreens.V(678f, 768f, 244f, 63f)));
        OnlineScreens.Place(Back, R(HostScreens.V(552f, 768f, 187f, 63f)));
        OnlineScreens.Place(Retry, R(HostScreens.V(754f, 768f, 304f, 63f)));
        foreach (var b in new[] { Cancel, Retry, Back }) HostScreens.StyleFooterPlate(b, s);
        return true;
    }
}

/// <summary>
/// The CONNECTING emblem (board 03: "native overlay-panel iron crest over new laurel"): the kit's winged-skull crest across an open gold laurel drawn here (two arcs of leaves meeting under the
/// crest). Dimmed when the attempt failed. Drawn, no new picture file. Ours.
/// </summary>
public sealed partial class ConnectEmblem : Control
{
    bool _dim;
    public bool Dim { get => _dim; set { _dim = value; QueueRedraw(); } }

    public ConnectEmblem() { MouseFilter = MouseFilterEnum.Ignore; }

    public override void _Notification(int what) { if (what == NotificationResized) QueueRedraw(); }

    public override void _Draw()
    {
        float k = Mathf.Min(Size.X / 225f, Size.Y / 170f);
        var c = new Vector2(Size.X / 2f, Size.Y * 0.52f);
        float r = 82f * k;
        var gold = _dim ? new Color(0.45f, 0.42f, 0.36f) : new Color(0.80f, 0.64f, 0.33f);
        var dark = _dim ? new Color(0.30f, 0.28f, 0.25f) : new Color(0.55f, 0.41f, 0.18f);
        // Two branches from the foot up each side, open at the top (mirrored; y down).
        foreach (int side in new[] { -1, 1 })
        {
            var stem = new Vector2[24];
            for (int i = 0; i < stem.Length; i++)
            {
                float a = Mathf.DegToRad(Mathf.Lerp(12f, 150f, i / (float)(stem.Length - 1)));   // 0 = straight down, 180 = straight up: from the foot up each side, open at the top
                stem[i] = c + new Vector2(side * Mathf.Sin(a) * r, Mathf.Cos(a) * r);
            }
            DrawPolyline(stem, dark, Mathf.Max(1.5f, 3f * k), true);
            for (int i = 0; i < 9; i++)
            {
                float a = Mathf.DegToRad(Mathf.Lerp(22f, 146f, i / 8f));
                var at = c + new Vector2(side * Mathf.Sin(a) * r, Mathf.Cos(a) * r);
                var tangent = new Vector2(side * Mathf.Cos(a), -Mathf.Sin(a)).Normalized();   // towards the top
                var outward = (at - c).Normalized();
                float len = Mathf.Lerp(26f, 17f, i / 8f) * k, wide = len * 0.36f;
                foreach (int lean in new[] { -1, 1 })
                {
                    var dir = (tangent + outward * lean * 0.75f).Normalized();
                    Leaf(at + outward * lean * 2f * k, dir, len, wide, lean > 0 ? gold : gold.Darkened(0.18f), dark);
                }
            }
        }
        if (ConceptArt.Get("crest") is { } crest)
        {
            float w = 205f * k, h = w * crest.GetHeight() / crest.GetWidth();
            DrawTextureRect(crest, new Rect2(c.X - w / 2f, c.Y - h * 0.62f, w, h), false, _dim ? new Color(0.55f, 0.55f, 0.55f) : Colors.White);
        }
    }

    void Leaf(Vector2 from, Vector2 dir, float len, float wide, Color fill, Color edge)
    {
        var n = new Vector2(-dir.Y, dir.X);
        var pts = new Vector2[12];
        for (int i = 0; i < 6; i++)
        {
            float t = i / 5f, w = Mathf.Sin(t * Mathf.Pi) * wide / 2f;
            pts[i] = from + dir * len * t + n * w;
            pts[11 - i] = from + dir * len * t - n * w;
        }
        DrawColoredPolygon(pts, fill);
        DrawPolyline([.. pts, pts[0]], edge, 1f, true);
    }
}
