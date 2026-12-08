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

    /// <summary>
    /// Whether a post sounded: the event is in the loaded banks and at least one of its voices has its media in the catalogue <b>and</b> decoded to a stream that can play now (review 2026-12-08: a
    /// stinger that does not resolve must not silence the objective noise; batch 8, the survey re-review: catalogue media alone is not enough, a decode that failed or is still running, more than
    /// the 0.35 s a late voice may wait, would leave an own capture silent).
    /// </summary>
    public static bool Sounded(SoundPlay? play, Func<uint, bool> hasMedia, Func<uint, bool> playable) =>
        play is { Found: true } && play.Voices.Exists(v => hasMedia(v.WemId) && playable(v.WemId));

    /// <summary>
    /// Whether <c>Play_Objective_Complete</c> gives way for an own capture: only with the capture stingers on, without <c>--seize-objective-noise</c>, and only when the friendly
    /// stinger of the same step actually sounded (<see cref="Sounded"/>), so an own capture is never silent.
    /// </summary>
    public static bool SuppressObjectiveNoise(bool captureStingers, bool objectiveNoise, bool friendlyStingerSounded) =>
        captureStingers && !objectiveNoise && friendlyStingerSounded;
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

/// <summary>
/// survey-extras (review 2026-12-08): the front end's music pacing, engine-free (the client's <c>UiSounds.StepMusic</c> feeds it each frame). The first post,
/// <see cref="MusicCues.MenuMusicStart"/>, waits for every segment's track to be decoded; then, once no voice of the music is left and at least <see cref="RepostGap"/> seconds
/// after the last post, <see cref="MusicCues.MenuMusicLoop"/> plays the next segment. A post fails when it sounded nothing (no voice, or no decoded track) or when its segment was
/// over within <see cref="MinSegmentSeconds"/> (the tracks are minutes long); <see cref="MaxFailures"/> failures in a row stop the music until <see cref="Reset"/>. All ours.
/// </summary>
public sealed class MenuMusicPacer
{
    /// <summary>Least seconds between two posts (ours: longer than the start event's 300 ms delay, so a pending segment is not posted twice).</summary>
    public const double RepostGap = 1.0;
    /// <summary>A segment over sooner than this after its post counts as a failure (ours; the shortest segment is about a minute).</summary>
    public const double MinSegmentSeconds = 5.0;
    /// <summary>Failed posts in a row that stop the music.</summary>
    public const int MaxFailures = 3;

    double _postedAt = double.NegativeInfinity;
    bool _lastFailed;

    public bool Started { get; private set; }
    public int Failures { get; private set; }
    public bool Stopped => Failures >= MaxFailures;

    /// <summary>The event to post now, or null. <paramref name="decoded"/>: every segment's track is decoded (read before the start only); <paramref name="voicesLeft"/>: a voice of the music still plays or waits.</summary>
    public string? Step(double now, bool decoded, bool voicesLeft)
    {
        if (!Started)
        {
            if (!decoded) return null;
            Started = true;
            return MusicCues.MenuMusicStart;
        }
        if (Stopped || now - _postedAt < RepostGap || voicesLeft) return null;
        if (!_lastFailed)   // the last post's segment has ended: judge it (a post that sounded nothing was counted at its post)
        {
            if (now - _postedAt < MinSegmentSeconds) { if (++Failures >= MaxFailures) return null; }
            else Failures = 0;
        }
        return MusicCues.MenuMusicLoop;
    }

    /// <summary>The caller posted the event <see cref="Step"/> returned; <paramref name="sounded"/>: the post found the event and a voice with a playable track.</summary>
    public void Posted(double now, bool sounded)
    {
        _postedAt = now;
        _lastFailed = !sounded;
        if (!sounded) Failures++;
    }

    /// <summary>The music's sound system is gone: the next start waits for the decode again and plays from the top.</summary>
    public void Reset()
    {
        Started = false;
        Failures = 0;
        _lastFailed = false;
        _postedAt = double.NegativeInfinity;
    }
}
