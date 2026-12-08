using System;
using Godot;

namespace SmClient.Customizer;

/// <summary>
/// The UI overhaul slice 1 (ui-slice1-build-1208, owner-approved plates 2 to 4: the Classic Armoury, Options and the pause menu). <c>--old-ui-slice1</c> restores the look before it (before/after captures):
/// the Armoury cards' text on the old lines and the generic glyphs, the Options rows without the value column, recessed fields, dark EDIT LAYOUT, focus ring and painted scroll bar, the pause menu's thin rows.
/// The shorter SECOND PRIMARY (KEY 3) label and the Armoury controller flow are not switched. Ours.
/// </summary>
public static class UiSlice1
{
    static bool? _old;
    public static bool Old => _old ??= Array.IndexOf(OS.GetCmdlineUserArgs(), "--old-ui-slice1") >= 0;
}
