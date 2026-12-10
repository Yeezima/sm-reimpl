using SmContent;
using Xunit;

namespace SmFormats.Tests;

/// <summary>classic-ui-1210 M1: the case of menu text in the approved ramp (rows Title Case, values as written with lower-case units, hints sentence case; older all-capitals words put back into words).</summary>
public sealed class MenuCaseTests
{
    [Theory]
    [InlineData("GAME MODE", "Game Mode")]
    [InlineData("Who can join", "Who Can Join")]
    [InlineData("HOST A MATCH", "Host a Match")]
    [InlineData("PLAYERS' EMBLEMS", "Players' Emblems")]
    [InlineData("FIELD OF VIEW", "Field of View")]
    [InlineData("ANTI-ALIASING", "Anti-aliasing")]
    [InlineData("VSYNC MODE", "VSync Mode")]
    [InlineData("FPS CAP", "FPS Cap")]
    [InlineData("HUD", "HUD")]
    [InlineData("Classic PvP", "Classic PvP")]
    [InlineData("ARMOUR & PAINT", "Armour & Paint")]
    [InlineData("Player decorator HUD", "Player Decorator HUD")]
    [InlineData("Back (Esc)", "Back (Esc)")]
    [InlineData("SAVE AS", "Save As")]
    [InlineData("Save as", "Save As")]
    [InlineData("SWORD STAB (ON ITS OWN)", "Sword Stab (On Its Own)")]
    [InlineData("MK VII HELMET", "Mk VII Helmet")]
    [InlineData("MK IV", "Mk IV")]
    [InlineData("USE E TO PICK UP", "Use E to Pick Up")]
    [InlineData("LANE A", "Lane A")]
    [InlineData("SHIFT+F", "Shift+F")]
    [InlineData("CTRL+SHIFT+F10", "Ctrl+Shift+F10")]
    [InlineData("FORWARD+", "Forward+")]
    [InlineData("REFRESH RATE 60 HZ", "Refresh Rate 60 Hz")]
    [InlineData("30 FPS", "30 FPS")]
    [InlineData("AA AND HP", "AA and HP")]
    [InlineData("HQ DMG", "HQ DMG")]
    [InlineData("WASD", "WASD")]
    [InlineData("OPENGL RENDERER", "OpenGL Renderer")]
    [InlineData("SM PLAYERS", "SM Players")]
    [InlineData("ENEMY UNDER CROSSHAIR: OFF", "Enemy Under Crosshair: Off")]
    [InlineData("Game menu", "Game Menu")]
    [InlineData("SQUAD 3 OF 9", "Squad 3 of 9")]
    [InlineData("Squad 3 of 9", "Squad 3 of 9")]
    [InlineData("LOADOUTS 1, 3 AND 5", "Loadouts 1, 3 and 5")]
    [InlineData("WAVE 2 OF 3", "Wave 2 of 3")]
    [InlineData("MY EMBLEMS (3 OF 12)", "My Emblems (3 of 12)")]
    [InlineData("PRESS A TO JOIN", "Press A to Join")]
    [InlineData("HOLD A", "Hold A")]
    [InlineData("PRESS A KEY", "Press a Key")]
    [InlineData("PRESS A BUTTON", "Press a Button")]
    [InlineData("USE A WEAPON", "Use a Weapon")]
    [InlineData("HOLD A POSITION", "Hold a Position")]
    [InlineData("TEAM A 3", "Team A 3")]
    [InlineData("LANE A: 12", "Lane A: 12")]
    public void RowsAreTitleCase(string source, string expected) => Assert.Equal(expected, MenuCase.Title(source));

    [Theory]
    [InlineData("SEIZE GROUND", "Seize Ground")]
    [InlineData("THIS PC ONLY", "This PC Only")]
    [InlineData("LAN / INTERNET", "LAN / Internet")]
    [InlineData("1600 X 900", "1600 x 900")]
    [InlineData("4 S", "4 s")]
    [InlineData("EXACT (OVERLAY)", "Exact (Overlay)")]
    [InlineData("66° (ORIGINAL)", "66° (Original)")]
    [InlineData("100%", "100%")]
    [InlineData("1.00x", "1.00x")]
    [InlineData("5 seconds", "5 seconds")]
    [InlineData("ROTATION (ALL MAPS)", "Rotation (All Maps)")]
    public void ValuesAreAsWrittenWithLowerCaseUnits(string source, string expected) => Assert.Equal(expected, MenuCase.Value(source));

    [Theory]
    [InlineData("ONLY THIS PC CAN CONNECT (127.0.0.1). CHOOSE LAN / INTERNET TO LET OTHER PLAYERS IN.", "Only this PC can connect (127.0.0.1). Choose LAN / internet to let other players in.")]
    [InlineData("HOST OR HOST:PORT (DEFAULT PORT 27015)", "Host or host:port (default port 27015)")]
    [InlineData("Presets, share codes and advanced settings", "Presets, share codes and advanced settings")]
    [InlineData("THE CHAOS LORD FALLS", "The Chaos Lord falls")]
    [InlineData("SPACE MARINES WIN. SEIZE GROUND NEXT.", "Space Marines win. Seize Ground next.")]
    [InlineData("USE E TO PICK UP A WEAPON", "Use E to pick up a weapon")]
    [InlineData("PRESS SHIFT+F", "Press Shift+F")]
    [InlineData("RESPAWN IN 3", "Respawn in 3")]
    [InlineData("PRESS A TO JOIN", "Press A to join")]
    [InlineData("HOLD A OR B TO REVIVE", "Hold A or B to revive")]
    [InlineData("HOST A MATCH ON THIS PC", "Host a match on this PC")]
    [InlineData("PRESS A KEY TO CONTINUE", "Press a key to continue")]
    [InlineData("PRESS A OR B", "Press A or B")]
    [InlineData("TEAM A 3", "Team A 3")]
    [InlineData("HAS A 3 SECOND DELAY", "Has a 3 second delay")]
    public void HintsAreSentenceCase(string source, string expected) => Assert.Equal(expected, MenuCase.Sentence(source));

    [Fact]
    public void ANameOfMixedCaseIsKept()
    {
        Assert.Equal("xX_Slayer", MenuCase.Title("xX_Slayer"));
        Assert.Equal("McKay Squad", MenuCase.Title("McKay squad"));
        Assert.Equal("Brother Castus", MenuCase.TitleIfCaps("Brother Castus"));
    }

    [Fact]
    public void QuotedNamesAreKeptAsTyped()
    {
        Assert.Equal("Loadout 3 \"my heavy\" - Devastator", MenuCase.Title("Loadout 3 \"my heavy\" - devastator"));
        Assert.Equal("Custom 2 \"SNIPER\"", MenuCase.Title("CUSTOM 2 \"SNIPER\""));
        Assert.Equal("Custom 2 \"SNIPER\"", MenuCase.TitleIfCaps("CUSTOM 2 \"SNIPER\""));
        Assert.Equal("\"SNIPER\" is removed.", MenuCase.Sentence("\"SNIPER\" IS REMOVED."));
        Assert.Equal("Wearing \"x\"", MenuCase.Value("Wearing \"x\""));
    }
}
