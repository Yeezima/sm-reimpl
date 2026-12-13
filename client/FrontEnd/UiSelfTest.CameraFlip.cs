using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using SmClient.Customizer;
using SmClient.Customizer.Model;

namespace SmClient.FrontEnd;

// camera-flip-1213 (owner 2026-12-13): OPTIONS, GRAPHICS's FOV CAMERA SHIFT slider (range, rest state, live apply, persistence) and KEYBINDS' Flip camera shoulder row with its
// SHOULDER FLIP MODE pill (place, step, save, reset, the pad's neighbours) on both tabs.
public sealed partial class UiSelfTest
{
    async Task CameraFlipChecks()
    {
        var kept = _services.Settings;
        string dir = _services.SettingsDirectory;
        try
        {
            _services.UpdateSettings(x => x with { FovDegrees = 0f, FovCameraShift = FovMath.ShiftFactorDefault });
            _front.ShowOptions(OptionsView.Graphics);
            await Frames(4);
            var options = _front.Options!;
            var fov = options.FindChild("FovSlider", true, false) as HSlider;
            var shift = options.FindChild("FovShiftSlider", true, false) as HSlider;
            Check("camera shift: OPTIONS, GRAPHICS has FOV CAMERA SHIFT", shift is not null && shift.IsVisibleInTree() && fov is not null);
            if (shift is null || fov is null) return;
            var shiftRow = shift.GetParent() as Control;
            var fovRow = fov.GetParent() as Control;
            Check("camera shift: the row sits directly under FIELD OF VIEW", shiftRow is not null && fovRow is not null && shiftRow.GetParent() == fovRow.GetParent() && shiftRow.GetIndex() == fovRow.GetIndex() + 1,
                $"{fovRow?.GetIndex()} / {shiftRow?.GetIndex()}");
            Check("camera shift: range 0.00x to 3.00x, step 0.05, default 1.00x", Mathf.IsEqualApprox((float)shift.MinValue, 0f) && Mathf.IsEqualApprox((float)shift.MaxValue, 3f) && Mathf.IsEqualApprox((float)shift.Step, 0.05f) && Mathf.IsEqualApprox((float)shift.Value, 1f), $"value {shift.Value}");
            Check("camera shift: the readout is N.NNx", ((Label?)options.FindChild("FovShiftValue", true, false))?.Text == "1.00x", ((Label?)options.FindChild("FovShiftValue", true, false))?.Text ?? "none");
            Check("camera shift: it rests at the original field of view (greyed, not focusable)", !shift.Editable && shift.FocusMode == Control.FocusModeEnum.None && shiftRow!.Modulate.A < 0.9f);

            fov.Value = 100;
            await Frames(2);
            Check("camera shift: it wakes when the field of view moves off the original", shift.Editable && shift.FocusMode == Control.FocusModeEnum.All && shiftRow!.Modulate.A > 0.99f);
            shift.Value = 2.5;
            await Frames(2);
            Check("camera shift: moving it applies at once", Mathf.IsEqualApprox(FovMath.ShiftFactor, 2.5f), FovMath.ShiftFactor.ToString());
            Check("camera shift: it is saved as fovCameraShift", await Until(() => Mathf.IsEqualApprox(FrontEndSettings.Load(dir).FovCameraShift, 2.5f), 5, 2)
                && File.ReadAllText(Path.Combine(dir, FrontEndSettings.FileName)).Contains("\"fovCameraShift\""));
            Check("camera shift: the readout follows", ((Label?)options.FindChild("FovShiftValue", true, false))?.Text == "2.50x");
            fov.Value = fov.MinValue;
            await Frames(2);
            Check("camera shift: back at the original view it rests and keeps its value", !shift.Editable && Mathf.IsEqualApprox((float)shift.Value, 2.5f) && Mathf.IsEqualApprox(_services.Settings.FovCameraShift, 2.5f));
            Check("camera shift: 1.00x is the shift of before", FovMath.CameraShift(FovMath.Scale(120f, 16f / 9f), 1f) == FovMath.CameraShift(FovMath.Scale(120f, 16f / 9f)));
        }
        finally
        {
            _services.UpdateSettings(x => x with { FovDegrees = kept.FovDegrees, FovCameraShift = kept.FovCameraShift });
            _front.ShowMainMenu();
            await Frames(2);
        }

        var controls = _front.Controls;
        if (controls is null) { Check("shoulder flip: the KEYBINDS screen exists", false); return; }
        string file = Path.Combine(dir, BindingSet.FileName);
        ControlsInput.Use(BindingSet.Defaults());
        try
        {
            controls.Open(BindDevice.Keyboard);
            await Frames(4);
            var flip0 = controls.BindButton(GameAction.FlipShoulder, 0);
            var flip1 = controls.BindButton(GameAction.FlipShoulder, 1);
            var pill = controls.ModePill(GameAction.FlipShoulder);
            Check("shoulder flip: KEYBINDS lists FLIP CAMERA SHOULDER with C", flip0 is not null && UiText.SameText(flip0.Text, "C") && flip1?.Text == "-", flip0?.Text ?? "none");
            Check("shoulder flip: it comes right after AIM", flip0 is not null && controls.BindButton(GameAction.Aim, 0) is { } aim0 && aim0.GetParent().GetIndex() + 1 == flip0.GetParent().GetIndex());
            Check("shoulder flip: SHOULDER FLIP MODE sits on its own row under it, Toggle", pill is not null && flip0 is not null && pill.GetParent().GetIndex() == flip0.GetParent().GetIndex() + 1 && pill.Index == 0
                && UiText.SameText(pill.Value, "TOGGLE"));
            if (pill is null || flip0 is null || flip1 is null) return;
            await Frames(2);
            Check("shoulder flip: the pill is in the PRIMARY column at the plates' x and width", Mathf.Abs(pill.GlobalPosition.X - flip0.GlobalPosition.X) < 1.5f && Mathf.Abs(pill.Size.X - flip0.Size.X) < 1.5f,
                $"pill {pill.GlobalPosition.X:F0}+{pill.Size.X:F0}, plate {flip0.GlobalPosition.X:F0}+{flip0.Size.X:F0}");
            var melee0 = controls.BindButton(GameAction.Melee, 0)!; var melee1 = controls.BindButton(GameAction.Melee, 1)!;
            Check("shoulder flip: the pad's neighbours go plate -> pill -> Melee strike and back", flip0.GetNode(flip0.FocusNeighborBottom) == pill && flip1.GetNode(flip1.FocusNeighborBottom) == pill
                && pill.GetNode(pill.FocusNeighborBottom) == melee0 && pill.GetNode(pill.FocusNeighborTop) == flip0 && melee1.GetNode(melee1.FocusNeighborTop) == flip1 && melee0.GetNode(melee0.FocusNeighborTop) == pill);
            pill.GrabFocus();
            await Until(() => pill.HasFocus(), 5, 2);
            await SendKey(Key.Right);
            Check("shoulder flip: right steps the pill to Hold and saves it", pill.Index == 1 && controls.Working.Mode(GameAction.FlipShoulder) == ActionMode.Hold && ControlsInput.Bindings.Mode(GameAction.FlipShoulder) == ActionMode.Hold
                && File.Exists(file) && BindingSet.Load(dir, out _).Mode(GameAction.FlipShoulder) == ActionMode.Hold, controls.Status);
            Check("shoulder flip: left / right keep the focus on the pill", pill.HasFocus());
            await SendKey(Key.Delete);
            Check("shoulder flip: Delete does nothing on the pill", pill.Index == 1 && controls.Working.Get(BindDevice.Keyboard, GameAction.FlipShoulder, 0) == "Key:C");
            pill.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(2);
            Check("shoulder flip: a press steps on (back to Toggle)", pill.Index == 0 && ControlsInput.Bindings.Mode(GameAction.FlipShoulder) == ActionMode.Toggle && !File.Exists(file));

            controls.TabController.EmitSignal(BaseButton.SignalName.Pressed);
            await Frames(4);
            var padFlip = controls.BindButton(GameAction.FlipShoulder, 0);
            var padPill = controls.ModePill(GameAction.FlipShoulder);
            Check("shoulder flip: the CONTROLLER tab lists it with D-pad left and the same mode", padFlip is not null && UiText.SameText(padFlip.Text, "D-PAD LEFT") && padPill is not null && padPill.Index == 0, padFlip?.Text ?? "none");
            if (padPill is null) return;
            padPill.Step(1);
            await Frames(2);
            Check("shoulder flip: the mode is one setting for both tabs", ControlsInput.Bindings.Mode(GameAction.FlipShoulder) == ActionMode.Hold);
            controls.ResetDevice();
            await Frames(2);
            Check("shoulder flip: RESET TO DEFAULTS puts the mode back to Toggle", padPill.Index == 0 && ControlsInput.Bindings.Mode(GameAction.FlipShoulder) == ActionMode.Toggle && !File.Exists(file));
        }
        finally
        {
            ControlsInput.Use(BindingSet.Defaults());
            controls.Close();
            _front.ShowMainMenu();
            await Frames(2);
        }
    }
}
