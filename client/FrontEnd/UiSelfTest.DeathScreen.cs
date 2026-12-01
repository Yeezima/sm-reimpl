using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Looks;
using SmSim;

namespace SmClient.FrontEnd;

// Death screen redesign M1/M3: the death screen laid out with the real menu face at this window's size: every piece inside the window, nothing overlapping inside the panel, the zones
// apart, each text a whole number of window pixels at a table level, and the longest loadout error on at most two lines. Made-up cards; nothing is connected.
public sealed partial class UiSelfTest
{
    async Task DeathScreenChecks()
    {
        var view = new DeathScreenView();
        AddChild(view);
        try
        {
            await Frames(2);
            var cards = new DeathCard?[]
            {
                new(DeathCardKind.Killer, DeathCardRules.SlainBy, "XxGRIMDARK WARMASTER OF THE EYExX", "CHAOS RAPTOR", Team.Chaos, 3, "HEAVY BOLTER", "", true, 1),
                new(DeathCardKind.Killer, DeathCardRules.SlainBy, new string('W', 32), "CHAOS HAVOC", Team.Chaos, 3, "AUTOCANNON", "", false, 1),
                new(DeathCardKind.Ally, DeathCardRules.SlainByAlly, "Brother Castor", "TACTICAL MARINE", Team.SpaceMarines, 3, "POWER SWORD", "", false, 1),
                new(DeathCardKind.OwnHand, DeathCardRules.OwnHand, "", "", Team.None, 1, "FRAG GRENADE", "", false, 1),
                new(DeathCardKind.Fall, DeathCardRules.Fell, "", "", Team.None, 0, "", "", false, 1),
                DeathCardRules.Unknown(), null,
            };
            DeathHint[] hints = [new("START", "CHANGE LOADOUT"), new("D-PAD", "SPAWN AT", "CAPTURE POINT B")];
            string error = "TACTICAL MARINE IS NOT A CLASS OF THE SPACE MARINES: YOU RESPAWN AS ASSAULT MARINE";
            int problems = 0, layouts = 0;
            string first = "";
            foreach (var card in cards)
                foreach (var err in new[] { "", error })
                {
                    var r = view.LayoutFor(new DeathScreenInputs { Title = DeathCardRules.Title, Countdown = "RESPAWN IN 3", Card = card, Hints = hints, Error = err });
                    if (r is null) continue;
                    layouts++;
                    var inner = r.Items.Where(i => i.Kind is not (DeathItemKind.Title or DeathItemKind.Countdown)).ToList();
                    void Problem(string what) { problems++; if (first.Length == 0) first = $"{card?.Kind.ToString() ?? "no card"}: {what}"; }
                    foreach (var i in r.Items) if (!i.Box.Inside(r.Virtual)) Problem($"{i.Kind} outside the window");
                    foreach (var i in inner) if (!i.Box.Inside(r.PanelInterior)) Problem($"{i.Kind} '{i.Text}' {i.Box} outside the panel {r.PanelInterior}");
                    for (int a = 0; a < inner.Count; a++)
                        for (int b = a + 1; b < inner.Count; b++)
                            if (inner[a].Box.Near(inner[b].Box)) Problem($"{inner[a].Kind} overlaps {inner[b].Kind}");
                    if (!r.Panel.IsEmpty && (r.Panel.Near(r.CentreBox, 8f) || r.Panel.Near(r.ScoreBox, 24f) || r.Panel.Near(r.Rewards, 8f))) Problem($"panel {r.Panel} too near a zone");
                    if (err.Length > 0 && r.Of(DeathItemKind.ErrorLine).Count() > 2) Problem("the error takes more than two lines");
                    foreach (var i in r.Items.Where(i => i.Text.Length > 0)) if (UiType.Px(i.Level) < 12 || !DeathScreenLayout.Levels.Contains(i.Level)) Problem($"{i.Kind} at level {i.Level} ({UiType.Px(i.Level)} px)");
                }
            var size = view.GetViewportRect().Size;
            Check($"death screen: {layouts} layouts at {size.X:F0} x {size.Y:F0} with the real face: nothing overlaps, all inside, zones apart, table sizes", layouts > 0 && problems == 0, $"{problems} problems; first: {first}");
            // The error fits two lines with the real face (the unit test's estimate is wider).
            var lines = DeathScreenLayout.Wrap(error, DeathScreenLayout.ErrorWidth, DeathScreenLayout.Small, int.MaxValue, view.MeasureVirtual);
            Check("death screen: the longest loadout error is at most two lines", lines.Count <= 2, $"{lines.Count} lines");
            // The view draws a laid-out frame (the painted ring and its text) without throwing.
            view.Inputs = new DeathScreenInputs { Title = DeathCardRules.Title, Countdown = "RESPAWN IN 3", Card = cards[0], Hints = hints, Error = error };
            await Frames(3);
            Check("death screen: the view draws its layout", view.LastLayout is { Panel.IsEmpty: false }, "no layout drawn");
        }
        finally { view.QueueFree(); }
    }
}
