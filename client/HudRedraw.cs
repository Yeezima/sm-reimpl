using System;
using System.Globalization;
using Godot;

namespace SmClient;

// perf-variants-1130, variant 1 (performance only; every profile; no simulation, server or network change): the HUD is redrawn only where something it draws has changed.
//
// Before, Hud._Process asked for a full redraw every frame (QueueRedraw): the engine cleared the HUD's canvas item and the HUD issued all its draw calls again (the lighting-1130
// recovery measurements: with the HUD off the median frame is 0.35 ms shorter). Now the HUD's draw code runs every frame exactly as before, at the same moment (a deferred call queued
// where QueueRedraw used to queue the redraw, so it sees the same state the old _Draw saw), but in record mode: every draw call it makes (the CanvasItem draw methods are hidden in
// this class, below) writes its operation and all its arguments into a HudDrawList instead of the canvas. The stream is cut into segments in drawing order (status, world markers,
// vitals, feed, panels, objective markers, centre, top), each shown by its own child canvas item (HudSegment) stacked in the same order; a segment's item is redrawn (its commands
// replayed through the same CanvasItem methods) only when its recorded calls differ from the ones it shows. Equal calls with equal arguments in the same order draw the same pixels,
// so the dirty check covers every input the draw reads (timers, fades, spread, hit markers, the movies' pieces as they finish rendering, the window size ...) without listing them:
// an input that changes nothing drawn cannot change a pixel. The movies' "add" layer is compared and rewritten the same way.
//
// --old-hud-redraw restores the old path (a full redraw every frame, drawn into the HUD's own canvas item). --hud-redraw-stats prints the segments' redraw counts every 10 s.
// --hud-redraw-verify [every] (test aid, windowed): every that many frames the tree is paused for two frames and the new path's frame and the old path's frame of the same state
// are read back and compared pixel by pixel (the 3D world is not drawn in this mode, so only the 2D layers are compared); --hud-redraw-verify-dir <dir> keeps the first differing pair.
public sealed partial class Hud
{
    /// <summary><c>--old-hud-redraw</c>: the HUD redrawn whole every frame into its own canvas item, as before perf-variants-1130.</summary>
    static readonly bool OldHudRedraw = Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-hud-redraw") >= 0;

    static readonly bool RedrawStats = Array.IndexOf(OS.GetCmdlineUserArgs(), "--hud-redraw-stats") >= 0;

    /// <summary>
    /// The segments in drawing order (<see cref="DrawHud"/> moves through them with <see cref="Seg"/>). HUD options (2026-12-01): the name tags have their own segment (<see cref="SegTags"/>, under the team
    /// colours' recolour like the markers) and the crosshair its own (<see cref="SegCross"/>, which the HUD opacity leaves at full strength). seize-point-hud-1208: <see cref="SegPoints"/>, the point HUD's
    /// directly coloured pieces, after the markers' recoloured segment and without its recolour. Batch 8: <see cref="SegRow"/>, the ORIGINAL corner row's triangles, under the held-colour overrides only.
    /// </summary>
    const int SegStatus = 0, SegWorld = 1, SegTags = 2, SegVitals = 3, SegFeed = 4, SegPanels = 5, SegRow = 6, SegMarkers = 7, SegPoints = 8, SegCross = 9, SegCentre = 10, SegTop = 11, SegCount = 12;

    // Operation codes of the recorded stream.
    const int OpRect = 1, OpLine = 2, OpXf = 3, OpCircle = 4, OpTexRect = 5, OpTexRegion = 6, OpTex = 7, OpPolyline = 8, OpPolygon = 9, OpColoredPolygon = 10, OpArc = 11,
        OpStyleBox = 12, OpString = 13, OpStringOutline = 14;

    HudSegmentLists? _segs;
    HudSegment[]? _segNodes;
    HudDrawList _addsRec = new(), _addsShown = new();
    bool _addsEverShown, _addsRecorded;
    System.Collections.Generic.List<(Texture2D Texture, Transform2D Transform, Color Modulate)> _addsSnapshot = new(), _addsShownSnapshot = new();
    /// <summary>The list being recorded into (null: draw calls go to the canvas, the old path and the verify's live frame).</summary>
    HudDrawList? _rec;
    int _seg;
    Transform2D _recXf = Transform2D.Identity;
    bool _recordQueued, _liveDraw;
    /// <summary>Fable review M1: the last recording was skipped because the HUD was hidden; <see cref="_recording"/>: a recording is running (re-entry guard).</summary>
    bool _recordSkippedHidden, _recording;
    /// <summary>Fable review M1: the queued <see cref="RecordFrame"/> was overtaken by <see cref="RecordOnShow"/> and does nothing.</summary>
    bool _skipQueuedRecord;
    Callable? _recordCall;
    long _addsRedraws;
    double _statsAt;

    /// <summary>Made in <see cref="_Ready"/>, before the add layer: the segments' canvas items, the HUD's first children (so they draw after its own item and before the add layer).</summary>
    void RedrawReady()
    {
        if (OldHudRedraw) { GD.Print("hud redraw: the whole HUD every frame (--old-hud-redraw)"); return; }
        _segs = new HudSegmentLists(SegCount);
        _segNodes = new HudSegment[SegCount];
        for (int i = 0; i < SegCount; i++)
        {
            var n = new HudSegment(this, i) { Name = "HudSeg" + i.ToString(CultureInfo.InvariantCulture) };
            if (i == SegPoints) n.TextureFilter = TextureFilterEnum.LinearWithMipmaps;   // seize-point-hud-1208: the banners are drawn from 192 px down to about 40
            _segNodes[i] = n;
            AddChild(n);
            MoveChild(n, i);
        }
        if (VerifyEvery > 0 && DisplayServer.GetName() == "headless") GD.Print("hud redraw verify: needs a drawn window (godot.cmd --windowed); off in this headless run");
        else if (VerifyEvery > 0) { _verifyEvery = VerifyEvery; AddChild(new HudRedrawVerifier(this)); }
        GD.Print($"hud redraw: only the segments that changed ({SegCount} segments; --old-hud-redraw draws the whole HUD every frame){(_verifyEvery > 0 ? $"; verify every {_verifyEvery} frames" : "")}");
    }

    /// <summary>End of <see cref="_Process"/>: the old path asks for the full redraw; the new one queues the recording at the same place in the frame's deferred calls.</summary>
    void RequestRedraw()
    {
        if (OldHudRedraw || _segs is null) { QueueRedraw(); return; }
        if (_recordQueued) return;
        _recordQueued = true;
        (_recordCall ??= Callable.From(RecordFrame)).CallDeferred();
    }

    /// <summary>Moves the recording on to segment <paramref name="next"/> (never back), carrying the current draw transform into it.</summary>
    void Seg(int next)
    {
        if (_rec is null || _segs is null || next <= _seg) return;
        _seg = next;
        _rec = _segs.Recording(next);
        if (_recXf != Transform2D.Identity) { _rec.Op(OpXf); X(_rec, _recXf); }
    }

    /// <summary>The frame's recording (a deferred call, where the old redraw ran): the draw code in record mode, then each changed segment redrawn and the add layer rewritten if it changed.</summary>
    void RecordFrame()
    {
        if (!IsInstanceValid(this)) return;   // review NIT 8: freed (Free(), not QueueFree) after the call was queued
        _recordQueued = false;
        // Fable review M1: the HUD was shown after this call was queued and its own redraw, which ran first, recorded the frame (RecordOnShow); the old path's redraw request was
        // already pending then and drew once, so nothing more here.
        if (_skipQueuedRecord) { _skipQueuedRecord = false; return; }
        Record();
    }

    /// <summary>The recording itself (<see cref="RecordFrame"/>, or <see cref="RecordOnShow"/> when the HUD is shown after a skipped recording).</summary>
    void Record()
    {
        if (_segs is null || _segNodes is null || !IsInsideTree() || !IsVisibleInTree())
        {
            // As the old redraw: nothing is drawn (nor run) while the HUD is hidden. Fable review M1: remembered, so that when the HUD is shown again its own redraw (the engine
            // queues one on the hidden -> visible change, before the segments' redraws) records the current state first and the segments never replay the pre-hide frame.
            _recordSkippedHidden = true;
            return;
        }
        _recordSkippedHidden = false;
        _recording = true;
        try { RecordBody(); }
        finally { _recording = false; }
    }

    /// <summary>
    /// Fable review M1, from <see cref="_Draw"/> on the new path: the engine redraws the HUD's own item when it is shown (hidden -> visible), and queues that redraw before the
    /// segments' redraws. If the last recording was skipped because the HUD was hidden, the current state is recorded now (synchronously; the segments then replay it), as the old
    /// path drew the current state in that redraw. A recording already queued (it runs later in the flush) then does nothing: on the old path that request found the redraw
    /// pending and drew nothing more. A recording queued after this one runs as usual (the old path drew again then).
    /// </summary>
    void RecordOnShow()
    {
        if (!_recordSkippedHidden || _recording || _segs is null) return;   // re-entry guard: never from inside a recording
        Record();
        if (!_recordSkippedHidden && _recordQueued) _skipQueuedRecord = true;
    }

    void RecordBody()
    { long __hud = PresentTrace.HudT0(); try {
        _segs!.BeginFrame();
        _addsRec.Clear(); _addsSnapshot.Clear(); _addsRecorded = false;
        _seg = 0; _recXf = Transform2D.Identity; _rec = _segs.Recording(0);
        // Review NIT 7: an exception in the draw code is logged and what was recorded up to it is shown, as the old path showed the HUD drawn up to the exception.
        try { DrawHud(); }
        catch (Exception e) when (e is not (StackOverflowException or AccessViolationException or OutOfMemoryException)) { GD.PrintErr($"hud redraw: the HUD's draw failed ({e.GetType().Name}: {e.Message}); the calls before it are shown"); }
        finally { _rec = null; }
        int changed = _segs.Commit();
        for (int i = 0; i < SegCount; i++) if ((changed & (1 << i)) != 0) _segNodes![i].QueueRedraw();
        if (_addsRecorded && (!_addsEverShown || !_addsRec.SameAs(_addsShown)))
        {
            (_addsRec, _addsShown) = (_addsShown, _addsRec);
            (_addsSnapshot, _addsShownSnapshot) = (_addsShownSnapshot, _addsSnapshot);
            _addsEverShown = true;
            _addsRedraws++;
            WriteAdditive(_addsShownSnapshot);
        }
        VerifyAfterRecord();
        if (RedrawStats && _time - _statsAt >= 10.0) { _statsAt = _time; PrintRedrawStats(); }
    } finally { PresentTrace.HudLap(__hud); } }

    void PrintRedrawStats()
    {
        if (_segs is null) return;
        var parts = new string[SegCount];
        for (int i = 0; i < SegCount; i++) parts[i] = _segs.Redraws(i).ToString(CultureInfo.InvariantCulture);
        int ops = 0;
        for (int i = 0; i < SegCount; i++) ops += _segs.Shown(i).Ops;
        GD.Print($"hud redraw: {_segs.Frames} frames recorded; redraws per segment (status, world, tags, vitals, feed, panels, markers, crosshair, centre, top) {string.Join("/", parts)}; add layer {_addsRedraws}; {ops} draw calls shown");
    }

    /// <summary>In record mode the movies' added pieces are recorded (and kept for the rewrite) instead of written; false on the old path, which writes them at once.</summary>
    bool RecordAdditive()
    {
        if (_rec is null) return false;
        _addsRecorded = true;
        foreach (var (tex, xf, mod) in _adds)
        {
            _addsRec.Op(OpTex);
            _addsRec.Ref(tex);
            V(_addsRec, TexSize(tex));
            X(_addsRec, xf);
            C(_addsRec, mod);
            _addsSnapshot.Add((tex, xf, mod));
        }
        return true;
    }

    /// <summary>The add layer was redrawn by the engine (its commands cleared): the shown pieces are written again (new path only).</summary>
    internal void AddLayerRedrawn()
    {
        if (OldHudRedraw || _segs is null || !_addsEverShown) return;
        WriteAdditive(_addsShownSnapshot);
    }

    /// <summary>Replays segment <paramref name="index"/>'s shown calls into its canvas item (<see cref="HudSegment._Draw"/>).</summary>
    internal void ReplaySegment(CanvasItem item, int index)
    {
        if (_segs is null || (_liveDraw && VerifyHidesSegments)) return;
        Replay(item, _segs.Shown(index));
    }

    static void Replay(CanvasItem n, HudDrawList list)
    {
        var r = list.Read();
        while (r.More)
        {
            switch (r.Op())
            {
                case OpRect: n.DrawRect(RR(ref r), RC(ref r), r.B(), r.F(), r.B()); break;
                case OpLine: n.DrawLine(RV(ref r), RV(ref r), RC(ref r), r.F(), r.B()); break;
                case OpXf: n.DrawSetTransformMatrix(RX(ref r)); break;
                case OpCircle: n.DrawCircle(RV(ref r), r.F(), RC(ref r), r.B(), r.F(), r.B()); break;
                case OpTexRect: n.DrawTextureRect(r.Ref<Texture2D>(), RR(ref r), r.B(), RNC(ref r), r.B()); break;
                case OpTexRegion: n.DrawTextureRectRegion(r.Ref<Texture2D>(), RR(ref r), RR(ref r), RNC(ref r), r.B(), r.B()); break;
                case OpTex: { var tex = r.Ref<Texture2D>(); RV(ref r); n.DrawTexture(tex, RV(ref r), RNC(ref r)); break; }
                case OpPolyline: n.DrawPolyline(RVs(ref r)!, RC(ref r), r.F(), r.B()); break;
                case OpPolygon: n.DrawPolygon(RVs(ref r)!, RCs(ref r)!, RVs(ref r), r.Ref<Texture2D>()); break;
                case OpColoredPolygon: n.DrawColoredPolygon(RVs(ref r)!, RC(ref r), RVs(ref r), r.Ref<Texture2D>()); break;
                case OpArc: n.DrawArc(RV(ref r), r.F(), r.F(), r.F(), r.I(), RC(ref r), r.F(), r.B()); break;
                case OpStyleBox:
                {
                    var box = r.Ref<StyleBox>()!;
                    var rect = RR(ref r);
                    if (r.B())
                    {
                        // The recorded state of a texture box; its modulate is set back (the HUD sets it just before each draw), the rest is compared only.
                        r.Ref<Texture2D>(); RV(ref r); RR(ref r);
                        var mod = RC(ref r);
                        r.B(); r.I(); r.I();
                        for (int k = 0; k < 8; k++) r.F();
                        if (box is StyleBoxTexture t && t.ModulateColor != mod) t.ModulateColor = mod;
                    }
                    n.DrawStyleBox(box, rect);
                    break;
                }
                case OpString:
                    n.DrawString(r.Ref<Font>(), RV(ref r), r.Ref<string>(), (HorizontalAlignment)r.I(), r.F(), r.I(), RNC(ref r), (TextServer.JustificationFlag)r.I(), (TextServer.Direction)r.I(), (TextServer.Orientation)r.I(), r.F());
                    break;
                case OpStringOutline:
                    n.DrawStringOutline(r.Ref<Font>(), RV(ref r), r.Ref<string>(), (HorizontalAlignment)r.I(), r.F(), r.I(), r.I(), RNC(ref r), (TextServer.JustificationFlag)r.I(), (TextServer.Direction)r.I(), (TextServer.Orientation)r.I(), r.F());
                    break;
                default: throw new InvalidOperationException("hud redraw: unknown recorded operation");
            }
        }
    }

    // ---- writing and reading the Godot values (exact float bits) ----

    /// <summary>
    /// Fable review N1: a texture's size, read from the engine once per texture (not once per piece per frame). The HUD's textures are ImageTextures made from an image once and never
    /// given another image (HudArt, HudMovieArt, the font atlas, the scope pieces make a new texture instead), so their size never changes. Weak keys: a dropped texture is not kept.
    /// </summary>
    static Vector2 TexSize(Texture2D tex)
    {
        if (TexSizes.TryGetValue(tex, out var box)) return box.Value;
        var size = tex.GetSize();
        TexSizes.AddOrUpdate(tex, new System.Runtime.CompilerServices.StrongBox<Vector2>(size));
        return size;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Texture2D, System.Runtime.CompilerServices.StrongBox<Vector2>> TexSizes = new();

    static void V(HudDrawList r, Vector2 v) { r.F(v.X); r.F(v.Y); }
    static void C(HudDrawList r, Color c) { r.F(c.R); r.F(c.G); r.F(c.B); r.F(c.A); }
    static void NC(HudDrawList r, Color? c) { r.B(c.HasValue); C(r, c ?? default); }
    static void R(HudDrawList r, Rect2 x) { V(r, x.Position); V(r, x.Size); }
    static void X(HudDrawList r, Transform2D x) { V(r, x.X); V(r, x.Y); V(r, x.Origin); }
    static void Vs(HudDrawList r, Vector2[]? a)
    {
        r.I(a?.Length ?? -1);
        if (a is not null) foreach (var v in a) V(r, v);
    }
    static void Cs(HudDrawList r, Color[]? a)
    {
        r.I(a?.Length ?? -1);
        if (a is not null) foreach (var c in a) C(r, c);
    }

    static Vector2 RV(ref HudDrawList.Reader r) => new(r.F(), r.F());
    static Color RC(ref HudDrawList.Reader r) => new(r.F(), r.F(), r.F(), r.F());
    static Color? RNC(ref HudDrawList.Reader r) { bool has = r.B(); var c = RC(ref r); return has ? c : null; }
    static Rect2 RR(ref HudDrawList.Reader r) => new(RV(ref r), RV(ref r));
    static Transform2D RX(ref HudDrawList.Reader r) => new(RV(ref r), RV(ref r), RV(ref r));
    static Vector2[]? RVs(ref HudDrawList.Reader r)
    {
        int n = r.I();
        if (n < 0) return null;
        var a = new Vector2[n];
        for (int i = 0; i < n; i++) a[i] = RV(ref r);
        return a;
    }
    static Color[]? RCs(ref HudDrawList.Reader r)
    {
        int n = r.I();
        if (n < 0) return null;
        var a = new Color[n];
        for (int i = 0; i < n; i++) a[i] = RC(ref r);
        return a;
    }

    // ---- the draw methods the HUD uses, hidden here: recorded in record mode, else drawn as before (same signatures and defaults as CanvasItem's) ----

    new void DrawRect(Rect2 rect, Color color, bool filled = true, float width = -1f, bool antialiased = false)
    {
        if (_rec is not { } r) { base.DrawRect(rect, color, filled, width, antialiased); return; }
        r.Op(OpRect); R(r, rect); C(r, color); r.B(filled); r.F(width); r.B(antialiased);
    }

    new void DrawLine(Vector2 from, Vector2 to, Color color, float width = -1f, bool antialiased = false)
    {
        if (_rec is not { } r) { base.DrawLine(from, to, color, width, antialiased); return; }
        r.Op(OpLine); V(r, from); V(r, to); C(r, color); r.F(width); r.B(antialiased);
    }

    new void DrawSetTransformMatrix(Transform2D xform)
    {
        if (_rec is not { } r) { base.DrawSetTransformMatrix(xform); return; }
        r.Op(OpXf); X(r, xform);
        _recXf = xform;
    }

    new void DrawCircle(Vector2 position, float radius, Color color, bool filled = true, float width = -1f, bool antialiased = false)
    {
        if (_rec is not { } r) { base.DrawCircle(position, radius, color, filled, width, antialiased); return; }
        r.Op(OpCircle); V(r, position); r.F(radius); C(r, color); r.B(filled); r.F(width); r.B(antialiased);
    }

    new void DrawTextureRect(Texture2D texture, Rect2 rect, bool tile, Color? modulate = null, bool transpose = false)
    {
        if (_rec is not { } r) { base.DrawTextureRect(texture, rect, tile, modulate, transpose); return; }
        r.Op(OpTexRect); r.Ref(texture); R(r, rect); r.B(tile); NC(r, modulate); r.B(transpose);
    }

    new void DrawTextureRectRegion(Texture2D texture, Rect2 rect, Rect2 srcRect, Color? modulate = null, bool transpose = false, bool clipUV = true)
    {
        if (_rec is not { } r) { base.DrawTextureRectRegion(texture, rect, srcRect, modulate, transpose, clipUV); return; }
        r.Op(OpTexRegion); r.Ref(texture); R(r, rect); R(r, srcRect); NC(r, modulate); r.B(transpose); r.B(clipUV);
    }

    /// <summary>The texture's size is recorded too: the command takes the texture's size when it is made.</summary>
    new void DrawTexture(Texture2D texture, Vector2 position, Color? modulate = null)
    {
        if (_rec is not { } r) { base.DrawTexture(texture, position, modulate); return; }
        r.Op(OpTex); r.Ref(texture); V(r, TexSize(texture)); V(r, position); NC(r, modulate);
    }

    new void DrawPolyline(Vector2[] points, Color color, float width = -1f, bool antialiased = false)
    {
        if (_rec is not { } r) { base.DrawPolyline(points, color, width, antialiased); return; }
        r.Op(OpPolyline); Vs(r, points); C(r, color); r.F(width); r.B(antialiased);
    }

    new void DrawPolygon(Vector2[] points, Color[] colors, Vector2[]? uvs = null, Texture2D? texture = null)
    {
        if (_rec is not { } r) { base.DrawPolygon(points, colors, uvs, texture); return; }
        r.Op(OpPolygon); Vs(r, points); Cs(r, colors); Vs(r, uvs); r.Ref(texture);
    }

    new void DrawColoredPolygon(Vector2[] points, Color color, Vector2[]? uvs = null, Texture2D? texture = null)
    {
        if (_rec is not { } r) { base.DrawColoredPolygon(points, color, uvs, texture); return; }
        r.Op(OpColoredPolygon); Vs(r, points); C(r, color); Vs(r, uvs); r.Ref(texture);
    }

    new void DrawArc(Vector2 center, float radius, float startAngle, float endAngle, int pointCount, Color color, float width = -1f, bool antialiased = false)
    {
        if (_rec is not { } r) { base.DrawArc(center, radius, startAngle, endAngle, pointCount, color, width, antialiased); return; }
        r.Op(OpArc); V(r, center); r.F(radius); r.F(startAngle); r.F(endAngle); r.I(pointCount); C(r, color); r.F(width); r.B(antialiased);
    }

    /// <summary>A style box draws from its own state when the call is made: a texture box's whole drawing state is recorded (the HUD changes its modulate per frame); any other kind always redraws.</summary>
    new void DrawStyleBox(StyleBox styleBox, Rect2 rect)
    {
        if (_rec is not { } r) { base.DrawStyleBox(styleBox, rect); return; }
        r.Op(OpStyleBox); r.Ref(styleBox); R(r, rect);
        if (styleBox is StyleBoxTexture t)
        {
            r.B(true);
            var tex = t.Texture;
            r.Ref(tex); V(r, tex is null ? Vector2.Zero : TexSize(tex)); R(r, t.RegionRect); C(r, t.ModulateColor);
            r.B(t.DrawCenter); r.I((int)t.AxisStretchHorizontal); r.I((int)t.AxisStretchVertical);
            r.F(t.TextureMarginLeft); r.F(t.TextureMarginTop); r.F(t.TextureMarginRight); r.F(t.TextureMarginBottom);
            r.F(t.ExpandMarginLeft); r.F(t.ExpandMarginTop); r.F(t.ExpandMarginRight); r.F(t.ExpandMarginBottom);
        }
        else { r.B(false); r.Poison(); }
    }

    new void DrawString(Font font, Vector2 pos, string text, HorizontalAlignment alignment = HorizontalAlignment.Left, float width = -1f, int fontSize = 16, Color? modulate = null,
        TextServer.JustificationFlag justificationFlags = TextServer.JustificationFlag.Kashida | TextServer.JustificationFlag.WordBound, TextServer.Direction direction = TextServer.Direction.Auto,
        TextServer.Orientation orientation = TextServer.Orientation.Horizontal, float oversampling = 0f)
    {
        if (_rec is not { } r) { base.DrawString(font, pos, text, alignment, width, fontSize, modulate, justificationFlags, direction, orientation, oversampling); return; }
        r.Op(OpString); r.Ref(font); V(r, pos); r.Ref(text); r.I((int)alignment); r.F(width); r.I(fontSize); NC(r, modulate); r.I((int)justificationFlags); r.I((int)direction); r.I((int)orientation); r.F(oversampling);
    }

    new void DrawStringOutline(Font font, Vector2 pos, string text, HorizontalAlignment alignment = HorizontalAlignment.Left, float width = -1f, int fontSize = 16, int size = 1, Color? modulate = null,
        TextServer.JustificationFlag justificationFlags = TextServer.JustificationFlag.Kashida | TextServer.JustificationFlag.WordBound, TextServer.Direction direction = TextServer.Direction.Auto,
        TextServer.Orientation orientation = TextServer.Orientation.Horizontal, float oversampling = 0f)
    {
        if (_rec is not { } r) { base.DrawStringOutline(font, pos, text, alignment, width, fontSize, size, modulate, justificationFlags, direction, orientation, oversampling); return; }
        r.Op(OpStringOutline); r.Ref(font); V(r, pos); r.Ref(text); r.I((int)alignment); r.F(width); r.I(fontSize); r.I(size); NC(r, modulate); r.I((int)justificationFlags); r.I((int)direction); r.I((int)orientation); r.F(oversampling);
    }

    // ---- the verify aid (windowed): the new path's frame against the old path's frame of the same state ----

    /// <summary><c>--hud-redraw-verify [frames]</c>: compare every that many frames (default 30; 0: off).</summary>
    static readonly int VerifyEvery = VerifyArg();

    static int VerifyArg()
    {
        var a = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(a, "--hud-redraw-verify");
        if (at < 0) return 0;
        return at + 1 < a.Length && int.TryParse(a[at + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n > 0 ? Math.Max(4, n) : 30;
    }

    /// <summary>While the verify's old-path frame is drawn: the segments are hidden (and replay nothing) and the HUD draws itself live.</summary>
    bool VerifyHidesSegments => _verifyEvery > 0;

    /// <summary>The verify's period in this HUD (0: off; also off in a headless run, where nothing is drawn to read back).</summary>
    int _verifyEvery;

    long _verifyFrames;
    bool _verifyPending;
    /// <summary>Fable review N2: the viewport whose 3D drawing the verify turned off (null: none, or already given back).</summary>
    Viewport? _verifyDisabled3D;

    /// <summary>Fable review N2: the verifier leaves (the HUD leaves the tree at the match's end): the viewport draws its 3D world again (the front end and the next match need it).</summary>
    internal void VerifyEnded()
    {
        if (_verifyDisabled3D is { } vp && IsInstanceValid(vp)) vp.Disable3D = false;
        _verifyDisabled3D = null;
    }

    /// <summary>After a recording: on every <see cref="_verifyEvery"/>th frame in a match, the tree is paused at the end of this frame (the verifier then reads it back).</summary>
    void VerifyAfterRecord()
    {
        if (_verifyEvery <= 0) return;
        if (GetViewport() is { } vp && !vp.Disable3D)
        {
            vp.Disable3D = true;   // only the 2D layers are compared: the 3D world moves between two paused frames (shader time, temporal filters)
            _verifyDisabled3D = vp;   // Fable review N2: given back when the verify ends (VerifyEnded)
        }
        // Not while the screen blink runs: it fades the whole window while the tree is paused (it always processes), so its two frames differ everywhere (seen at the join).
        if (!Data.InGame || _verifyPending || ScreenBlink.Current is { Busy: true } || ++_verifyFrames % _verifyEvery != 0) return;
        _verifyPending = true;
        GetTree().Paused = true;
    }

    /// <summary>The verifier's switch between the two paths for the paused frame (true: the HUD's own item draws live, the segments are hidden).</summary>
    internal void VerifyLive(bool live)
    {
        _liveDraw = live;
        if (_segNodes is not null) foreach (var n in _segNodes) n.Visible = !live;
        QueueRedraw();
        if (!live) _verifyPending = false;
    }
}

/// <summary>perf-variants-1130: one segment of the HUD's recorded draw calls, in its own canvas item (a full-window child of the HUD, drawing nothing of its own).</summary>
public sealed partial class HudSegment : Control
{
    readonly Hud _owner;
    readonly int _index;

    public HudSegment() { _owner = null!; }

    public HudSegment(Hud owner, int index)
    {
        _owner = owner; _index = index;
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
    }

    public override void _Draw() { long __hud = PresentTrace.HudT0(); try { if (_owner is not null) _owner.ReplaySegment(this, _index); } finally { PresentTrace.HudLap(__hud); } }
}

/// <summary>
/// perf-variants-1130, the <c>--hud-redraw-verify</c> aid (runs while the tree is paused): frame 1 of a pause reads back the new path's frame and switches the HUD to the old path
/// (its own item drawn live from the same state); frame 2 reads that back, compares the two pictures, switches back and lets the tree go on.
/// </summary>
public sealed partial class HudRedrawVerifier : Node
{
    readonly Hud _hud;
    int _step;
    byte[]? _first;
    Image? _firstImage;
    long _checks, _differing, _worstPixels;
    bool _saved;
    readonly string _dir;

    public HudRedrawVerifier() { _hud = null!; _dir = ""; }

    public HudRedrawVerifier(Hud hud)
    {
        _hud = hud; Name = "HudRedrawVerifier";
        ProcessMode = ProcessModeEnum.Always;
        var a = OS.GetCmdlineUserArgs();
        int at = Array.IndexOf(a, "--hud-redraw-verify-dir");
        _dir = at >= 0 && at + 1 < a.Length ? a[at + 1] : System.IO.Path.Combine(OS.GetEnvironment("LOCALAPPDATA"), "sm-reimpl", "tmp", "hud-redraw-verify");
    }

    public override void _Process(double delta)
    {
        if (_hud is null || !GetTree().Paused) { _step = 0; return; }
        var image = GetViewport().GetTexture().GetImage();
        if (_step == 0)
        {
            _firstImage = image; _first = image?.GetData();
            _hud.VerifyLive(true);
            _step = 1;
            return;
        }
        var second = image?.GetData();
        _checks++;
        if (_first is null || second is null || _first.Length != second.Length) { _differing++; GD.Print($"hud redraw verify: check {_checks}: the frames could not be read back alike"); }
        else
        {
            int bpp = Math.Max(1, _first.Length / Math.Max(1, image!.GetWidth() * image.GetHeight()));
            long pixels = 0;
            for (int i = 0; i < _first.Length; i += bpp)
                for (int k = 0; k < bpp; k++) if (_first[i + k] != second[i + k]) { pixels++; break; }
            if (pixels > 0)
            {
                _differing++;
                _worstPixels = Math.Max(_worstPixels, pixels);
                GD.Print($"hud redraw verify: check {_checks} at frame {Engine.GetProcessFrames()}: {pixels} pixels differ");
                if (!_saved && _firstImage is not null)
                {
                    _saved = true;
                    System.IO.Directory.CreateDirectory(_dir);
                    _firstImage.SavePng(System.IO.Path.Combine(_dir, "new-path.png"));
                    image.SavePng(System.IO.Path.Combine(_dir, "old-path.png"));
                    GD.Print($"hud redraw verify: the first differing pair is in {_dir}");
                }
            }
        }
        if (_checks % 20 == 0) PrintSummary();
        _first = null; _firstImage = null; _step = 0;
        _hud.VerifyLive(false);
        Callable.From(() => GetTree().Paused = false).CallDeferred();
    }

    void PrintSummary() => GD.Print($"hud redraw verify: {_checks} checks, {_differing} with differing pixels (most {_worstPixels})");

    public override void _ExitTree()
    {
        if (_checks > 0) PrintSummary();
        if (_hud is not null) _hud.VerifyEnded();
    }
}
