using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;
using SmSim;

namespace SmClient.FrontEnd;

// batch 11 (owner cards 38 and 39, 2026-12-09, plates 1 to 3): OPTIONS, INTERFACE's NICKNAME row (first, full width; edit, Esc restores, Enter keeps and saves, REVERT puts it back) and the first-start prompt
// (not shown in this run; opened here directly, as --nickname-prompt does; asked once; SKIP and CONFIRM).
public sealed partial class UiSelfTest
{
    async Task PressKey(Key key)
    {
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true });
        await Frames(2);
        Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = false });
        await Frames(2);
    }

    /// <summary>Types <paramref name="text"/> as key events with their characters (what a keyboard sends to the focused field).</summary>
    async Task TypeText(string text)
    {
        foreach (char c in text)
        {
            Input.ParseInputEvent(new InputEventKey { Unicode = c, Pressed = true });
            Input.ParseInputEvent(new InputEventKey { Unicode = c, Pressed = false });
        }
        await Frames(2);
    }

    async Task NicknameChecks()
    {
        var kept = _services.Settings.Options;
        try
        {
            // The fonts draw every printable ASCII character a name may hold.
            var missing = new[] { ("concept", (Font)UiKit.ConceptFont()), ("menu", UiKit.Font), ("fallback", ThemeDB.FallbackFont) }
                .SelectMany(f => Enumerable.Range(0x20, 0x7F - 0x20).Where(c => !f.Item2.HasChar(c)).Select(c => $"{f.Item1}:{(char)c}")).ToList();
            Check("nickname: the menu and fallback fonts draw every printable ASCII character", missing.Count == 0, string.Join(" ", missing));

            _services.UpdateSettings(x => x with { Options = x.Options with { Nickname = "Kept Name" } });
            _front.ShowOptions(OptionsView.Interface);
            await Frames(6);
            var options = _front.Options!;
            var row = options.Nickname;
            Check("nickname: OPTIONS, INTERFACE has the NICKNAME row", row is not null && row.IsVisibleInTree());
            if (row is null) return;
            var firstGrid = options.Grid.GetChildren().OfType<Control>().FirstOrDefault(c => c.Visible);
            Check("nickname: NICKNAME is the first row, full width above the two columns", options.TopRows.GetChild(0) == row && firstGrid is not null && row.GetGlobalRect().End.Y <= firstGrid.GlobalPosition.Y + 1f
                && row.Size.X >= options.Grid.Size.X - 2f, $"row {row.GetGlobalRect()} first {firstGrid?.GetGlobalRect()} grid {options.Grid.Size}");
            Check("nickname: the other INTERFACE rows keep their order", options.Grid.GetChildren().OfType<UiKit.MenuChoice>().FirstOrDefault()?.Text.Equals("REDUCE MOTION", StringComparison.OrdinalIgnoreCase) == true);
            var field = row.Field;
            Check("nickname: the field shows the saved name, at rest (no caret, no count, no hint)", field.Text == "Kept Name" && !field.Editing && !field.Count.Visible && !row.Hint.Visible);
            Check("nickname: the field starts at the first column's control x", firstGrid is UiKit.MenuChoice mc && Mathf.Abs(field.GlobalPosition.X - (mc.GlobalPosition.X + mc.ConceptControlRect.Position.X)) <= 1.5f,
                $"field {field.GlobalPosition.X:0.#} pill {(firstGrid is UiKit.MenuChoice m2 ? m2.GlobalPosition.X + m2.ConceptControlRect.Position.X : -1):0.#}");
            Check("nickname: the field is the recessed Options field and holds 24 characters", field.HasMeta("ui_slice1_recess") && field.MaxLength == PlayerNameText.MaxLength);

            string Owner() => GetViewport().GuiGetFocusOwner() is { } o ? $"{o.Name} ({o.GetType().Name})" : "none";
            // The pad reaches the field from the tab row and leaves it again, both ways, without starting an edit (batch 11 review repair, finding 9).
            if (FindButton(options, b => b.Text.Equals("INTERFACE", StringComparison.OrdinalIgnoreCase)) is { } interfaceTab)
            {
                interfaceTab.GrabFocus(); await Frames(2);
                await SendPad(JoyButton.DpadDown); await Frames(2);
                Check("nickname: the pad's Down from the INTERFACE tab reaches the field, at rest", field.HasFocus() && !field.Editing, Owner());
                await SendPad(JoyButton.DpadDown); await Frames(2);
                Check("nickname: the pad's Down leaves the field for the rows below", GetViewport().GuiGetFocusOwner() is { } below && options.Grid.IsAncestorOf(below) && !field.Editing, Owner());
                await SendPad(JoyButton.DpadUp); await Frames(2);
                Check("nickname: the pad's Up comes back to the field", field.HasFocus() && !field.Editing, Owner());
                await SendPad(JoyButton.DpadUp); await Frames(2);
                string[] tabNames = ["GRAPHICS", "SOUND", "CONTROLS", "INTERFACE", "HUD", "CROSSHAIR"];   // the wide field's Up lands on the tab above its middle (CONTROLS on a wide window)
                Check("nickname: the pad's Up leaves the field for the tab row", GetViewport().GuiGetFocusOwner() is Button { Text: var tabText } && tabNames.Contains(tabText.ToUpperInvariant()) && !field.Editing, Owner());
            }
            else Check("nickname: the INTERFACE tab is there for the pad check", false);

            // Editing: the rim, the caret, the count and the hint; Esc puts the name back and stays on the page. Typing is real key events (what a keyboard sends).
            field.GrabFocus(); await Frames(2);
            Check("nickname: the field takes the focus", field.HasFocus(), Owner());
            if (field.Editing) { field.KeepEdit(); await Frames(2); }   // focus given from code starts editing (as a click); the pad reaches the field at rest by navigation
            Check("nickname: the field rests with the focus (the ring, no caret)", field.HasFocus() && !field.Editing && !field.IsEditing());
            await SendPad(JoyButton.A); await Frames(2);
            Check("nickname: pad A on the field starts editing", field.Editing && field.IsEditing(), $"focus {Owner()}");
            if (!field.Editing) { field.StartEdit(); await Frames(2); }
            field.SelectAll(); await TypeText("Brother Example");
            Check("nickname: editing shows the count inside the field (15/24)", field.Count.Visible && field.Count.Text == "15/24" && field.Text == "Brother Example", $"{field.Count.Text} '{field.Text}' focus {Owner()}");
            Check("nickname: editing shows the hint beside the field", row.Hint.Visible && (row.HintText.Contains("ENTER KEEP", StringComparison.Ordinal) && row.HintText.Contains("ESC CANCEL", StringComparison.Ordinal) || row.HintText.Contains("KEEP", StringComparison.Ordinal)), row.HintText);
            Check("nickname: the hint stands right of the field", row.Hint.GlobalPosition.X >= field.GetGlobalRect().End.X);
            await TypeText("é ~");
            Check("nickname: only printable ASCII can be typed", field.Text == "Brother Example~", field.Text);
            await PressKey(Godot.Key.Escape);
            Check("nickname: Esc cancels the edit and puts the name back", !field.Editing && field.Text == "Kept Name" && _services.Settings.Options.Nickname == "Kept Name", $"'{field.Text}' saved '{_services.Settings.Options.Nickname}'");
            Check("nickname: Esc while editing stays on OPTIONS", options.Visible);

            // Enter keeps and saves (trimmed); REVERT puts it back like any row.
            options.Apply(); await Frames(2);   // the point REVERT goes back to: "Kept Name"
            field.GrabFocus(); await Frames(1);
            await PressKey(Godot.Key.Enter);   // Enter at rest starts editing
            Check("nickname: Enter on the field starts editing", field.Editing, $"focus {Owner()}");
            field.SelectAll(); await TypeText("  [Ty] Grim~7  ");
            await PressKey(Godot.Key.Enter);
            Check("nickname: Enter keeps the name, trimmed, and saves it with the options", !field.Editing && _services.Settings.Options.Nickname == "[Ty] Grim~7"
                && FrontEndSettings.Load(_services.SettingsDirectory).Options.Nickname == "[Ty] Grim~7", $"'{_services.Settings.Options.Nickname}' field '{field.Text}' editing {field.Editing} focus {Owner()}");
            if (_services.PlanFor() is { } plan)
                Check("nickname: the next join's Hello carries it", FrontEndLaunch.Apply(new SmNet.ClientOptions(), new JoinRequest("127.0.0.1:27000", plan, _services, ContentExtras.None)).Nickname == "[Ty] Grim~7");
            bool askedBefore = _services.Settings.Options.NicknameAsked;
            options.Revert(); await Frames(3);
            Check("nickname: REVERT puts the name back and leaves the asked flag", _services.Settings.Options.Nickname == "Kept Name" && options.Nickname?.Field.Text == "Kept Name" && _services.Settings.Options.NicknameAsked == askedBefore);

            // The first-start prompt: never in this run (the self-test), opened here as --nickname-prompt does.
            _front.ShowMainMenu(); await Frames(3);
            Check("nickname prompt: not shown in a self-test run", _front.NicknamePrompt is null && !NicknamePromptRule.ShouldAsk(false, false, ["ui-selftest"]) && NicknamePromptRule.ShouldAsk(true, true, [NicknamePromptRule.ForceFlag]));
            _services.UpdateSettings(x => x with { Options = x.Options with { Nickname = "", NicknameAsked = false } });
            _front.ShowNicknamePrompt();
            await Frames(6);
            var prompt = _front.NicknamePrompt;
            Check("nickname prompt: opens over the main menu", prompt is not null && prompt.IsVisibleInTree() && _front.ShowsMainMenu);
            if (prompt is null) return;
            Check("nickname prompt: the asked flag is saved when it opens", _services.Settings.Options.NicknameAsked && FrontEndSettings.Load(_services.SettingsDirectory).Options.NicknameAsked);
            Check("nickname prompt: NICKNAME on the plate, ENTER NICKNAME, CONFIRM and SKIP, no small line (plate 3; owner 2026-12-12)", SmClient.Customizer.UiText.SameText(prompt.TitleLabel.Text, "NICKNAME") && prompt.InfoLabel.Text == NicknamePromptView.Info && NicknamePromptView.Info == "ENTER NICKNAME" && prompt.FindChild("NicknamePromptNote", true, false) is null
                && SmClient.Customizer.UiText.SameText(prompt.ConfirmButton.Text, "CONFIRM") && SmClient.Customizer.UiText.SameText(prompt.SkipButton.Text, "SKIP"));
            // Nickname re-review note D: the title plate and skull are a cut of overlay-panel at fixed pixels; if that art changes layout the crest would drift silently.
            var crest = prompt.Crest.GetGlobalRect();
            var titleCentre = prompt.TitleLabel.GetGlobalRect().GetCenter();
            Check("nickname prompt: the title plate and skull are drawn and the title sits centred on them", prompt.Crest.Visible && prompt.Crest.Texture is not null && crest.HasPoint(titleCentre)
                && Mathf.Abs(titleCentre.X - crest.GetCenter().X) <= 2f && prompt.TitleLabel.GetGlobalRect().Size.X <= crest.Size.X + 1f,
                $"crest {crest} visible {prompt.Crest.Visible} texture {prompt.Crest.Texture is not null} title {prompt.TitleLabel.GetGlobalRect()}");
            var frame = prompt.FrameRect.GetGlobalRect();
            bool inside(Control c) => frame.Encloses(c.GetGlobalRect());
            Check("nickname prompt: everything sits inside the frame, the plates equal and symmetric", new Control[] { prompt.InfoLabel, prompt.Field, prompt.ConfirmButton, prompt.SkipButton }.All(inside)
                && Mathf.Abs(prompt.ConfirmButton.Size.X - prompt.SkipButton.Size.X) <= 1f
                && Mathf.Abs((prompt.ConfirmButton.GetGlobalRect().Position.X - frame.Position.X) - (frame.End.X - prompt.SkipButton.GetGlobalRect().End.X)) <= 2f,
                $"frame {frame} confirm {prompt.ConfirmButton.GetGlobalRect()} skip {prompt.SkipButton.GetGlobalRect()}");
            // ui-polish-1212 (plan item 6): the drawn text as well as the boxes: the line and the plates' words inside the frame, the title inside its plate and skull (a wrapping control's long word included).
            // A real window only (as the CHOOSE LOADOUT footer's frame check): in the headless self-test window the frame is about 136 px wide, far under the window's least scale, and text has a least size.
            const string infoRow = "nickname prompt: the drawn text of ENTER NICKNAME, CONFIRM and SKIP lies inside the frame", titleRow = "nickname prompt: the drawn title lies inside its plate and skull";
            if (frame.Size.X >= 400f)
            {
                TextInFrame(infoRow, frame, prompt.InfoLabel, prompt.ConfirmButton, prompt.SkipButton);
                TextInFrame(titleRow, crest, prompt.TitleLabel);
            }
            else { SkipRow(infoRow, $"frame {frame.Size.X:F0} px wide: a real window only"); SkipRow(titleRow, $"frame {frame.Size.X:F0} px wide: a real window only"); }
            await TextFitSelfChecks();
            Check("nickname prompt: the field has the focus and the caret", prompt.Field.HasFocus() && prompt.Field.Editing);
            await TypeText("Abc");
            await PressKey(Godot.Key.Escape);
            Check("nickname prompt: Esc while typing puts the field back and stays open", _front.NicknamePrompt is not null && prompt.Field.Text == "" && !prompt.Field.Editing);
            Check("nickname prompt: the main menu keeps no focus behind it", _front.MainPage!.FocusBehaviorRecursive == Control.FocusBehaviorRecursiveEnum.Disabled);
            await PressKey(Godot.Key.Escape);
            Check("nickname prompt: Esc again skips: closed, the player number stays", _front.NicknamePrompt is null && prompt.Answer == "skip" && _services.Settings.Options.Nickname == "");
            await Frames(2);
            Check("nickname prompt: the main menu has the focus back", _front.MainPage!.FocusBehaviorRecursive != Control.FocusBehaviorRecursiveEnum.Disabled);

            // CONFIRM with Enter in the field.
            _front.ShowNicknamePrompt(); await Frames(6);
            prompt = _front.NicknamePrompt!;
            await TypeText(" Brother Example ");
            await PressKey(Godot.Key.Enter);
            Check("nickname prompt: Enter confirms the typed name (trimmed) and saves it", _front.NicknamePrompt is null && prompt.Answer == "confirm" && _services.Settings.Options.Nickname == "Brother Example"
                && FrontEndSettings.Load(_services.SettingsDirectory).Options.Nickname == "Brother Example", $"'{_services.Settings.Options.Nickname}'");

            // The pad drives the prompt with its own events (nickname re-review note E): B while typing puts the field back, B again skips; A while typing confirms.
            _services.UpdateSettings(x => x with { Options = x.Options with { Nickname = "", NicknameAsked = false } });
            _front.ShowNicknamePrompt(); await Frames(6);
            prompt = _front.NicknamePrompt!;
            await TypeText("Pad");
            await SendPad(JoyButton.B); await Frames(2);
            Check("nickname prompt: pad B while typing puts the field back and stays open", _front.NicknamePrompt is not null && prompt.Field.Text == "" && !prompt.Field.Editing, $"'{prompt.Field.Text}' editing {prompt.Field.Editing}");
            await SendPad(JoyButton.B); await Frames(2);
            Check("nickname prompt: pad B again skips: closed, the player number stays", _front.NicknamePrompt is null && prompt.Answer == "skip" && _services.Settings.Options.Nickname == "", prompt.Answer ?? "open");
            _front.ShowNicknamePrompt(); await Frames(6);
            prompt = _front.NicknamePrompt!;
            if (!prompt.Field.Editing) { prompt.Field.StartEdit(); await Frames(2); }
            await TypeText("Pad Brother");
            await SendPad(JoyButton.A); await Frames(2);
            Check("nickname prompt: pad A while typing confirms the name and saves it", _front.NicknamePrompt is null && prompt.Answer == "confirm" && _services.Settings.Options.Nickname == "Pad Brother",
                  $"{prompt.Answer ?? "open"} '{_services.Settings.Options.Nickname}'");
        }
        finally
        {
            _front.NicknamePrompt?.Skip();
            _front.Options?.ShowTab(OptionsView.Graphics);   // the later checks open OPTIONS on GRAPHICS (Open keeps the last tab)
            _services.UpdateSettings(x => x with { Options = kept });
            _services.SaveNow();
            _front.ShowMainMenu();
            await Frames(2);
        }
    }
}
