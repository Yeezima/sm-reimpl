using System;
using Godot;
using SmClient.Customizer.Model;

namespace SmClient;

// HUD options (owner 2026-12-01; ours, client only): the HUD scale (75-125 %) and each part's own scale (50-150 %), the parts' places from edit mode, the opacity (40-100 %, the crosshair apart),
// the elements' switches, the kill feed's lines and time, the damage vignette's strength and the team colours of the name tags and point markers. Every part draws in its own frame: the 1080-high
// virtual space (_root) times the part's placement (HudLayout.Place: the default box to the drawn box), so the draw code of each part is unchanged. At the defaults every placement is the identity
// and the HUD draws exactly as before.
public sealed partial class Hud
{
    /// <summary>The settings this frame draws with (read once a frame).</summary>
    HudSettings _opt = HudSettings.Default;
    /// <summary>The virtual space's transform before any part's (the <see cref="_base"/> of the whole HUD).</summary>
    Transform2D _root = Transform2D.Identity;
    Vector2 _vs = new(1920f, HudLayout.RefHeight);
    /// <summary>While the crosshair is drawn: its added pieces keep their full strength (the HUD opacity leaves it alone).</summary>
    bool _crossDraw;

    /// <summary>The frame's settings and root (from <see cref="DrawHud"/>, once the virtual space is set).</summary>
    void BeginOptions(Vector2 vs)
    {
        _opt = HudOptions.Current;
        _root = _base;
        _vs = vs;
    }

    /// <summary>A part's placement this frame (the edit mode draws its boxes from the same numbers).</summary>
    public HudPlacement PlacementOf(HudPart part) => HudLayout.Place(part, _opt.Part(part), _opt.PartScale(part), _vs.X, _vs.Y, _opt.FeedLines);

    /// <summary>The virtual size the HUD last drew at.</summary>
    public Vector2 VirtualSize => _vs;

    /// <summary>Draws what follows in a part's frame (its placement over the virtual space).</summary>
    void BeginPart(HudPart part)
    {
        var pl = PlacementOf(part);
        var (ox, oy) = pl.Offset;
        _base = pl.Scale == 1f && ox == 0f && oy == 0f ? _root : _root * new Transform2D(0f, new Vector2(pl.Scale, pl.Scale), 0f, new Vector2(ox, oy));
        DrawSetTransformMatrix(_base);
    }

    /// <summary>Back to the virtual space.</summary>
    void EndPart()
    {
        _base = _root;
        DrawSetTransformMatrix(_base);
    }

    /// <summary>Draws what follows scaled by <paramref name="k"/> about <paramref name="c"/> (virtual units): the size-only parts (name tags, markers, hit markers) and the death text.</summary>
    void BeginScaledAbout(Vector2 c, float k)
    {
        _base = k == 1f ? _root : _root * new Transform2D(0f, new Vector2(k, k), 0f, c - c * k);
        DrawSetTransformMatrix(_base);
    }

    bool Shown(HudElement e) => _opt.IsShown(e);

    /// <summary>Hide HUD with a status up (connecting, refused, disconnected, a map error): only the status banner is drawn (NetworkView.ApplyHudShown; review M3).</summary>
    public bool StatusOnly { get; set; }

    /// <summary>While the name tags and markers draw under a team colour set other than ORIGINAL: their added pieces stay in the segment (recoloured) instead of the add layer.</summary>
    bool _recolourDraw;

    void BeginRecolour() => _recolourDraw = _segNodes is not null && _opt.Colours != TeamColourSet.Original;   // b8b round 2 (review L1): no mark on the --old-hud-redraw path (no shader there)
    void EndRecolour() { _recolourDraw = false; _markerMarkDraw = false; }

    /// <summary>
    /// b8b round 2 (review F1): the point markers' block. As <see cref="BeginRecolour"/>, and while a held-colour override is set their added pieces (the ORIGINAL markers' eagle and star are
    /// added art) carry the marker mark (vertex alpha 0.125) so the add layer recolours them with the markers' colours (the override, else the team pair's).
    /// </summary>
    void BeginMarkerRecolour()
    {
        BeginRecolour();
        _markerMarkDraw = _segNodes is not null && PointHudRules.RowRecolour(_opt.Points) is not null;
    }

    /// <summary>
    /// The corner row's colours (classic-ui-1210 M5 re-review R1): under NEW point icons the row draws SM1's triangles (boards 08 / 09), and it follows the team colour set like the standards: the
    /// held colours ("Held: ours / enemy", else the set's pair) replace the art's gold and red whenever the set is not ORIGINAL or a held override is set. Under ORIGINAL icons (and
    /// <c>--old-point-row</c>) the row keeps batch 8's rule: the held overrides only. Null: the art's own colours.
    /// </summary>
    HeldRecolour? RowColours(HudSettings o)
    {
        var held = PointHudRules.RowRecolour(o.Points);
        if (!PointIconsNew || OldPointRow || o.Colours == TeamColourSet.Original) return held;
        var pair = o.TeamPair;
        return new HeldRecolour(true, o.Points.Resolve(PointSlot.HeldOurs, pair), true, o.Points.Resolve(PointSlot.HeldEnemy, pair));
    }

    /// <summary>b8b round 2: while the point markers draw with a held-colour override set (<see cref="BeginMarkerRecolour"/>).</summary>
    bool _markerMarkDraw;

    /// <summary>b8b: while the ORIGINAL corner row replays with a held-colour override set, its added pieces carry the row mark (vertex alpha 0.25) for the add layer's recolour.</summary>
    bool _rowMarkDraw;

    /// <summary>The kill feed's rows and time (the movie feed shows 3 for 4 s by default).</summary>
    int FeedRowsShown => _opt.FeedLines;
    double FeedLifeShown => _opt.FeedSeconds;

    // ---- opacity and team colours: set on the segments' canvas items (no draw call changes) ----

    /// <summary>
    /// The recolour of the name tags' and point markers' segments (a canvas-item shader): the HUD's gold becomes the ally colour and its red the enemy colour, each pixel keeping its brightness
    /// (antialiased edges and the art's shading carry over); grey and white stay. Off while the set's colours are the HUD's own (none: even Original moves the red, the colour-blind nudge).
    /// </summary>
    const string RecolourShader = """
        shader_type canvas_item;
        uniform bool ally_on = false;
        uniform bool enemy_on = false;
        uniform bool enemy_rotate = false;
        uniform float enemy_shift = 0.0;
        uniform vec3 ally = vec3(0.98, 0.8, 0.12);
        uniform vec3 enemy = vec3(0.9, 0.08, 0.07);
        vec3 hsv(vec3 c) {
            vec4 K = vec4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
            vec4 p = mix(vec4(c.bg, K.wz), vec4(c.gb, K.xy), step(c.b, c.g));
            vec4 q = mix(vec4(p.xyw, c.r), vec4(c.r, p.yzx), step(p.x, c.r));
            float d = q.x - min(q.w, q.y);
            return vec3(abs(q.z + (q.w - q.y) / (6.0 * d + 1e-10)), d / (q.x + 1e-10), q.x);
        }
        vec3 rgb(vec3 c) {
            vec3 p = abs(fract(c.xxx + vec3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0);
            return c.z * mix(vec3(1.0), clamp(p - 1.0, 0.0, 1.0), c.y);
        }
        void fragment() {
            if (ally_on || enemy_on) {
                vec3 h = hsv(COLOR.rgb);
                float sat = smoothstep(0.30, 0.50, h.y);
                float gold = ally_on ? sat * (1.0 - smoothstep(0.035, 0.06, abs(h.x - 0.13))) : 0.0;
                float red = enemy_on ? sat * (1.0 - smoothstep(0.055, 0.075, min(h.x, 1.0 - h.x))) : 0.0;   // red to orange-red (the Chaos star's art)
                // A replaced colour keeps the pixel's share of the art's own brightness (its gold peaks near 0.98, its red near 0.9); Original's red only turns its hue (the nudge).
                vec3 toAlly = ally * clamp(h.z / 0.98, 0.0, 1.2);
                vec3 toEnemy = enemy_rotate ? rgb(vec3(fract(h.x + enemy_shift + 1.0), h.y, h.z)) : enemy * clamp(h.z / 0.90, 0.0, 1.2);
                COLOR.rgb = mix(mix(COLOR.rgb, toAlly, gold), toEnemy, red * (1.0 - gold));
            }
        }
        """;

    /// <summary>
    /// The add layer's version: added blend, and only marked pieces (in their vertex alpha) are recoloured: 0.5, drawn while <see cref="_recolourDraw"/>, with the team colours; 0.25, the ORIGINAL
    /// corner row's added pieces while a held-colour override is set (<see cref="_rowMarkDraw"/>; b8b: the row's glow is added art, so the row segment's material alone left it red), with the
    /// row's override colours (<c>row_*</c>); 0.125, the point markers' added pieces while an override is set (<see cref="_markerMarkDraw"/>; b8b round 2, review F1), with the markers'
    /// colours (<c>marker_*</c>, as <see cref="_markerRecolour"/>: the override, else the team pair's). Unmarked pieces (alpha 1) keep the art's colours.
    /// </summary>
    static string AddRecolourShader => RecolourShader
        .Replace("shader_type canvas_item;", "shader_type canvas_item;\nrender_mode blend_add;\nvarying float marked;\nuniform bool row_ally_on = false;\nuniform bool row_enemy_on = false;\nuniform vec3 row_ally = vec3(0.98, 0.8, 0.12);\nuniform vec3 row_enemy = vec3(0.9, 0.08, 0.07);\nuniform bool marker_ally_on = false;\nuniform bool marker_enemy_on = false;\nuniform bool marker_enemy_rotate = false;\nuniform vec3 marker_ally = vec3(0.98, 0.8, 0.12);\nuniform vec3 marker_enemy = vec3(0.9, 0.08, 0.07);")
        .Replace("void fragment() {", "void vertex() { marked = COLOR.a < 0.1875 ? 3.0 : COLOR.a < 0.375 ? 2.0 : COLOR.a < 0.75 ? 1.0 : 0.0; COLOR.a = 1.0; }\nvoid fragment() {")
        .Replace("if (ally_on || enemy_on) {", "bool mk = marked > 2.5;\n            bool row = marked > 1.5 && !mk;\n            bool a_on = mk ? marker_ally_on : row ? row_ally_on : ally_on;\n            bool e_on = mk ? marker_enemy_on : row ? row_enemy_on : enemy_on;\n            bool e_rot = mk ? marker_enemy_rotate : !row && enemy_rotate;\n            vec3 a_col = mk ? marker_ally : row ? row_ally : ally;\n            vec3 e_col = mk ? marker_enemy : row ? row_enemy : enemy;\n            if (marked > 0.5 && (a_on || e_on)) {")
        .Replace("float gold = ally_on ?", "float gold = a_on ?")
        .Replace("float red = enemy_on ?", "float red = e_on ?")
        .Replace("vec3 toAlly = ally *", "vec3 toAlly = a_col *")
        .Replace("vec3 toEnemy = enemy_rotate ?", "vec3 toEnemy = e_rot ?")
        .Replace(": enemy * clamp(", ": e_col * clamp(");

    ShaderMaterial? _recolour, _addRecolour;
    Material? _addPlain;
    float _opacityShown = -1f;
    (uint, uint, TeamColourSet, bool, uint, uint, bool) _coloursShown;
    ShaderMaterial? _markerRecolour, _rowRecolour;

    /// <summary>Per frame: the opacity on every segment but the status banner's and the crosshair's, the recolour's colours on the name tags' and markers' segments.</summary>
    void ApplyOptionNodes()
    {
        var o = HudOptions.Current;
        float a = o.Opacity;
        if (a != _opacityShown)
        {
            _opacityShown = a;
            if (_segNodes is not null)
                for (int i = 0; i < _segNodes.Length; i++)
                    _segNodes[i].Modulate = i is SegStatus or SegCross ? Colors.White : new Color(1f, 1f, 1f, a);
            else SelfModulate = new Color(1f, 1f, 1f, a);   // --old-hud-redraw: one canvas item (the crosshair fades with it there)
        }
        var pair = o.TeamPair;
        uint heldOurs = o.Points.Override(PointSlot.HeldOurs), heldEnemy = o.Points.Override(PointSlot.HeldEnemy);
        var key = (pair.Item1, pair.Item2, o.Colours, _addLayer is not null, heldOurs, heldEnemy, PointIconsNew);
        if (key != _coloursShown && _segNodes is not null)
        {
            _coloursShown = key;
            _recolour ??= new ShaderMaterial { Shader = new Shader { Code = RecolourShader } };
            Color C(uint c) => new(((c >> 24) & 0xFF) / 255f, ((c >> 16) & 0xFF) / 255f, ((c >> 8) & 0xFF) / 255f);
            // Original: the gold stays the art's own; the red turns by the nudge's hue (each pixel keeps its saturation and brightness). Any other pair replaces both.
            bool original = o.Colours == TeamColourSet.Original;
            _recolour.SetShaderParameter("ally_on", pair.Item1 != TeamColours.OriginalGold);
            _recolour.SetShaderParameter("enemy_on", pair.Item2 != TeamColours.OriginalRed);
            _recolour.SetShaderParameter("enemy_rotate", original);
            _recolour.SetShaderParameter("enemy_shift", TeamColours.NudgeHueShift);
            _recolour.SetShaderParameter("ally", C(pair.Item1));
            _recolour.SetShaderParameter("enemy", C(pair.Item2));
            _segNodes[SegTags].Material = _recolour;
            _segNodes[SegMarkers].Material = _recolour;
            // seize-point-hud-1208 review L5: the HUD editor's held-colour overrides reach the ORIGINAL triangles too (the markers' segment holds only the point markers): the art's gold
            // takes "Held: ours", its red "Held: enemy"; a slot left at TEAM keeps the pair's colour.
            if (heldOurs != 0 || heldEnemy != 0)
            {
                _markerRecolour ??= new ShaderMaterial { Shader = _recolour.Shader };
                foreach (var name in new[] { "ally_on", "enemy_on", "enemy_rotate", "enemy_shift", "ally", "enemy" }) _markerRecolour.SetShaderParameter(name, _recolour.GetShaderParameter(name));
                if (heldOurs != 0) { _markerRecolour.SetShaderParameter("ally_on", true); _markerRecolour.SetShaderParameter("ally", C(heldOurs)); }
                if (heldEnemy != 0) { _markerRecolour.SetShaderParameter("enemy_on", true); _markerRecolour.SetShaderParameter("enemy_rotate", false); _markerRecolour.SetShaderParameter("enemy", C(heldEnemy)); }
                _segNodes[SegMarkers].Material = _markerRecolour;
            }
            // Batch 8: the ORIGINAL corner row (SegRow) takes the held-colour overrides only (PointHudRules.RowRecolour); none while both slots are TEAM.
            if (RowColours(o) is { } row)
            {
                _rowRecolour ??= new ShaderMaterial { Shader = _recolour.Shader };
                _rowRecolour.SetShaderParameter("ally_on", row.AllyOn);
                _rowRecolour.SetShaderParameter("enemy_on", row.EnemyOn);
                _rowRecolour.SetShaderParameter("enemy_rotate", false);
                _rowRecolour.SetShaderParameter("ally", C(row.Ally));
                _rowRecolour.SetShaderParameter("enemy", C(row.Enemy));
                _segNodes[SegRow].Material = _rowRecolour;
            }
            else _segNodes[SegRow].Material = null;
            // The add layer: its own added blend until a set other than ORIGINAL marks pieces for the recolour.
            if (_addLayer is not null)
            {
                _addPlain ??= _addLayer.Material;
                var rowAdd = RowColours(o);
                if (original && rowAdd is null) _addLayer.Material = _addPlain;
                else
                {
                    _addRecolour ??= new ShaderMaterial { Shader = new Shader { Code = AddRecolourShader } };
                    foreach (var name in new[] { "ally_on", "enemy_on", "enemy_rotate", "enemy_shift", "ally", "enemy" }) _addRecolour.SetShaderParameter(name, _recolour.GetShaderParameter(name));
                    // b8b: the corner row's added pieces (marked 0.25) take the held-colour overrides; at ORIGINAL nothing is marked 0.5, so the team parameters touch nothing there.
                    _addRecolour.SetShaderParameter("row_ally_on", rowAdd is { AllyOn: true });
                    _addRecolour.SetShaderParameter("row_enemy_on", rowAdd is { EnemyOn: true });
                    if (rowAdd is { } r) { _addRecolour.SetShaderParameter("row_ally", C(r.Ally)); _addRecolour.SetShaderParameter("row_enemy", C(r.Enemy)); }
                    // b8b round 2 (review F1): the markers' added pieces (marked 0.125 only while an override is set) take the markers' segment colours: the override, else the team pair's.
                    if (rowAdd is not null && _markerRecolour is { } mr)
                    {
                        _addRecolour.SetShaderParameter("marker_ally_on", mr.GetShaderParameter("ally_on"));
                        _addRecolour.SetShaderParameter("marker_enemy_on", mr.GetShaderParameter("enemy_on"));
                        _addRecolour.SetShaderParameter("marker_enemy_rotate", mr.GetShaderParameter("enemy_rotate"));
                        _addRecolour.SetShaderParameter("marker_ally", mr.GetShaderParameter("ally"));
                        _addRecolour.SetShaderParameter("marker_enemy", mr.GetShaderParameter("enemy"));
                    }
                    _addLayer.Material = _addRecolour;
                }
            }
        }
    }

    /// <summary>The added pieces' strength under the HUD opacity (the crosshair's keep theirs).</summary>
    float AddOpacity => _crossDraw ? 1f : _opt.Opacity;
}
