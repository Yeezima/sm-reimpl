namespace SmContent;

/// <summary>
/// survey-extras (2026-12-08; the SM1 survey's items 64 and 65): the original's front-end music and in-game stingers, by the event names the install's banks and movies
/// carry (spec/behavior.md "Menu music and stingers"; docs/discovery.md "Menu music and stingers"). The banks name almost none of these events; the names were recovered
/// by hashing (FNV-1 of the lower-cased name = the event ID): <see cref="MenuMusicStart"/> is posted by the front end's intro movie (<c>Intro.gfx</c>), the rest were found
/// by trying candidate names against the unnamed event IDs. Read-only investigation; the events and their media are read from the player's install at runtime.
/// </summary>
public static class MusicCues
{
    /// <summary>
    /// <c>Play_FE_Music</c> (0x5959cb81, posted by <c>Intro.gfx</c>): stops everything, then after 300 ms plays the front end's music container (the <c>FE_UI</c> bank's one
    /// music random/sequence container, three segments of one streamed track each), and sets a volume and two mutes the client does not reproduce (bus actions).
    /// </summary>
    public const string MenuMusicStart = "Play_FE_Music";

    /// <summary><c>play_menu_music</c> (0x84ceee2b): plays the same container, nothing else. Posted again when a segment ends (the container's own playlist is not read; ours).</summary>
    public const string MenuMusicLoop = "play_menu_music";

    /// <summary><c>stop_fe_music</c> (0x11f1c0ef): stops the container (and unmutes what the start muted).</summary>
    public const string MenuMusicStop = "stop_fe_music";

    /// <summary><c>play_mp_point_captured_friendly</c> (0x3f7600ef): the capture layer of <c>play_mp_point_captured</c> and a music segment of <c>UI_In_Game</c> (-14 dB).</summary>
    public const string PointCapturedFriendly = "play_mp_point_captured_friendly";

    /// <summary><c>play_mp_point_captured_enemy</c> (0x2a746caa): the same capture layer and two music segments of <c>UI_In_Game</c> (-14 and -12 dB).</summary>
    public const string PointCapturedEnemy = "play_mp_point_captured_enemy";

    /// <summary>
    /// <c>play_level_up</c> (0xe2be972c): a music segment of <c>UI_In_Game</c> and a short click. The multiplayer HUD movie (<c>HudText.gfx</c>) posts
    /// <c>Play_MP_Level_Up</c> instead, which no bank of the install has (so the original's own level-up post was silent; interpretation).
    /// </summary>
    public const string LevelUp = "play_level_up";

    /// <summary>The name the multiplayer HUD movie posts at a level-up; not in any bank (kept for the record and the tests).</summary>
    public const string HudLevelUpName = "Play_MP_Level_Up";

    /// <summary>The music events, for the music volume slider (<c>GameOptions.CategoryOf</c>).</summary>
    public static readonly IReadOnlyList<string> MusicEvents = [MenuMusicStart, MenuMusicLoop, MenuMusicStop, PointCapturedFriendly, PointCapturedEnemy, LevelUp];

    /// <summary>The stinger a change of a point's owner plays for the local side: friendly when it became <paramref name="own"/>'s, enemy when it became another side's; none for a point that went neutral or a spectator.</summary>
    public static string? PointCaptured(SmSim.Team own, SmSim.Team newOwner) =>
        own == SmSim.Team.None || newOwner == SmSim.Team.None ? null : newOwner == own ? PointCapturedFriendly : PointCapturedEnemy;
}

/// <summary>
/// survey-extras: the Seize Ground capture stingers (<see cref="MusicCues.PointCapturedFriendly"/>, <see cref="MusicCues.PointCapturedEnemy"/>) from the points' owners seen each
/// frame: one stinger per point whose owner changed to a side (the moment is an interpretation: the scripts that post them are compiled). The first step and a change of the
/// point count only note the owners. Pure; the returned list is a buffer the next step clears.
/// </summary>
public sealed class PointCaptureStingers
{
    readonly List<string> _posts = new();
    SmSim.Team[] _owners = [];
    bool _primed;

    public IReadOnlyList<string> Step(IReadOnlyList<SmSim.Team> owners, SmSim.Team own)
    {
        _posts.Clear();
        if (!_primed || _owners.Length != owners.Count)
        {
            _owners = owners.ToArray();
            _primed = true;
            return _posts;
        }
        for (int i = 0; i < owners.Count; i++)
        {
            if (owners[i] == _owners[i]) continue;
            if (MusicCues.PointCaptured(own, owners[i]) is { } post) _posts.Add(post);
            _owners[i] = owners[i];
        }
        return _posts;
    }

    /// <summary>Forgets the owners (a match left or a mode without points): the next step only notes them.</summary>
    public void Reset() { _primed = false; _owners = []; }
}
