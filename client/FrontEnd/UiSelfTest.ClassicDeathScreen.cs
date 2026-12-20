using System.Linq;
using System.Threading.Tasks;
using SmClient.Looks;
using SmSim;

namespace SmClient.FrontEnd;

// Death screen M3b: the Classic death screen (the original's layout) laid out with the real menu face at this window's size (batch 4: at the HUD scales 75, 100 and 125 %): every piece inside the window, the three groups apart and clear of the
// HUD's zones and the reward zone, text on its plate, each text at a table level and at least 12 window pixels, the longest error on at most two lines. Made-up lists and cards; nothing is connected.
public sealed partial class UiSelfTest
{
    async Task ClassicDeathScreenChecks()
    {
        var view = new ClassicDeathScreenView();
        AddChild(view);
        try
        {
            await Frames(2);
            SmNet.ControlPointView P(Team owner) => new(owner, owner, 1f, false);
            var points = new[] { P(Team.SpaceMarines), P(Team.Chaos), P(Team.SpaceMarines), P(Team.None), P(Team.SpaceMarines), P(Team.Chaos) };
            var options = new System.Collections.Generic.List<SpawnChoice> { SpawnChoice.SpawnRoom, new(SpawnChoiceKind.ControlPoint, 0), new(SpawnChoiceKind.ControlPoint, 2), new(SpawnChoiceKind.ControlPoint, 4) };
            for (int i = 0; i < 7; i++) options.Add(new SpawnChoice(SpawnChoiceKind.Homer, 10 + i));
            var lists = new[]
            {
                SpawnListRules.Build(options.Take(1).ToList(), false, [], id => "", SpawnChoice.SpawnRoom, 3f, 0f, TuneScoringConstants.Default.PointExtraSeconds),
                SpawnListRules.Build(options.Take(4).ToList(), true, points.Take(4).ToList(), id => "", options[2], 1f, 0f, TuneScoringConstants.Default.PointExtraSeconds),
                SpawnListRules.Build(options, true, points, id => "XxGRIMDARK WARMASTER OF THE EYExX", options[^1], 0f, 2f, TuneScoringConstants.Default.PointExtraSeconds),
            };
            var killer = DeathCardRules.WithEquipment(DeathCardRules.WithKillInfo(new DeathCard(DeathCardKind.Killer, DeathCardRules.SlainBy, "XxGRIMDARK WARMASTER OF THE EYExX", "CHAOS RAPTOR", Team.Chaos, 3, "HEAVY BOLTER", "", true, 1),
                1, 3, 62f, 140f, 100f, 200f, true, 23f, ("Power Swordsman's Zeal of the Long Name", ""), null), ("Frag Grenades", ""));
            var cards = new DeathCard?[] { killer, new(DeathCardKind.Ally, DeathCardRules.SlainByAlly, "Brother Castor", "", Team.SpaceMarines, 3, "", "", false, 1),
                new(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 1), null };
            string error = "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE";
            int problems = 0, layouts = 0;
            string first = "";
            foreach (float hudScale in new[] { 0.75f, 1f, 1.25f })   // batch 4: the Options' HUD scale at its ends and default
            foreach (var list in lists)
                foreach (var card in cards)
                    foreach (var err in new[] { "", error })
                    {
                        view.HudScale = hudScale;
                        var r = view.LayoutFor(new ClassicDeathInputs { List = list, Card = card, Error = err, PickKey = "E", ArmoryKey = "ESC" });
                        if (r is null) continue;
                        layouts++;
                        void Problem(string what) { problems++; if (first.Length == 0) first = what; }
                        foreach (var i in r.Items) if (!i.Box.Inside(r.Virtual)) Problem($"{i.Kind} outside the window");
                        if (!ClassicDeathLayout.GroupsApart(r)) Problem($"groups too near at HUD {r.HudScale:P0}: {r.List}, {r.Card}, {r.ArmoryZone}");
                        // Review fix (M2): every piece against the HUD's zones, as ClassicDeathLayoutTests does (a group's outline meets the vitals bar's zone in an empty corner at 16:9 and wider).
                        foreach (var i in r.Items)
                            foreach (var zone in new[] { r.VitalsBar, r.Feed, r.ScoreBox, r.Rewards }) if (i.Box.Near(zone, 8f)) Problem($"{i.Kind}#{i.Index} {i.Box} too near zone {zone}");
                        foreach (var t in r.Of(ClassicItemKind.RowText)) foreach (var bar in r.Of(ClassicItemKind.Row)) if (bar.Index == t.Index && !t.Box.Inside(bar.Box, 0.5f)) Problem($"row text '{t.Text}' leaves its bar");
                        foreach (var t in r.Of(ClassicItemKind.BannerText)) foreach (var bn in r.Of(ClassicItemKind.Banner)) if (!t.Box.Inside(bn.Box, 0.5f)) Problem("banner text leaves the banner");
                        if (err.Length > 0 && r.Of(ClassicItemKind.ErrorLine).Count() > 2) Problem("the error takes more than two lines");
                        foreach (var i in r.Items.Where(i => i.Text.Length > 0)) if (Customizer.UiType.Px(i.Level) * r.HudScale < 12f * System.MathF.Min(1f, r.HudScale) - 0.5f || !DeathScreenLayout.Levels.Contains(i.Level)) Problem($"{i.Kind} at level {i.Level}");
                    }
            var size = view.GetViewportRect().Size;
            view.HudScale = 1.25f;
            float drawn = view.FittedScale(size);
            view.HudScale = 1f;
            Check($"classic death screen: {layouts} layouts at {size.X:F0} x {size.Y:F0} with the real face at HUD 75/100/125 % (125 % drawn at {drawn:P0}): all inside, groups apart and clear of the HUD, text on its plates, table sizes", layouts > 0 && problems == 0 && drawn >= 1f, $"{problems} problems; first: {first}");
            view.Inputs = new ClassicDeathInputs { List = lists[1], Card = killer, Error = error, PickKey = "E", ArmoryKey = "ESC" };
            view.Visible = true;
            await Frames(3);
            Check("classic death screen: the view draws its layout", view.LastLayout is { Items.Count: > 0 }, "no layout drawn");
        }
        finally { view.QueueFree(); }
        RespawnFadeLayerChecks();
    }

    /// <summary>
    /// Bug batch 10 (owner 2026-12-09: "the picker and other Ui elements like menu, armoury, options stay on top"): the respawn fade's layer (a real <see cref="DeathFade"/>) is over the HUD's layer and
    /// the prompts, and under the death screen, the Tab scoreboard's layer, the loadout picker (Esc menu, Armoury, Options), the loading screen, the focus glow, the brightness pass and the blink.
    /// </summary>
    void RespawnFadeLayerChecks()
    {
        var fade = new DeathFade();
        int f = fade.Layer;
        fade.Free();
        var above = new (string Name, int Layer)[]
        {
            ("death screen", DeathFadeLayers.DeathScreen), ("Tab scoreboard and match flow", DeathFadeLayers.MatchUi), ("loadout picker (Esc menu, Armoury, Options)", NetworkView.PickerLayer),
            ("loading screen", NetworkView.LoadingLayer), ("focus glow", SmClient.Customizer.FocusGlow.GlowLayer), ("brightness pass", OptionsHost.BrightnessLayer), ("screen blink", ScreenBlink.BlinkLayer),
        };
        var under = above.Where(a => a.Layer <= f).Select(a => $"{a.Name} {a.Layer}").ToList();
        bool covers = DeathFadeLayers.Covers(DeathFadeLayers.Hud) && DeathFadeLayers.Covers(DeathFadeLayers.TopPresentation) && f == DeathFadeLayers.Fade;
        Check($"respawn fade layer {f}: over the HUD ({DeathFadeLayers.Hud}) and the prompts (up to {DeathFadeLayers.TopPresentation}); the death screen, the scoreboard, the picker {NetworkView.PickerLayer} and every menu over it",
            covers && under.Count == 0 && DeathFadeLayers.DeathScreen < DeathFadeLayers.LowestMenu, under.Count > 0 ? "under the fade: " + string.Join(", ", under) : $"fade {f}");
    }
}
