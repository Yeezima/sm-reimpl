using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using SmContent;
using SmFormats.Havok;

namespace SmClient;

/// <summary>
/// Item 7, P3 (lead 43, owner 2026-12-01): the Nob's own reaction clips. The Nob look draws the co-op set's <c>nob_melee</c> mesh on the Ork Boy's rig; the co-op Nob rig
/// (<c>havok_nob_coop__hkxx</c>, the same Exterminatus archive, no campaign dependency) has the same 51 bones with the same parents (checked 2026-12-01 with <c>smtool graph-dump --bones</c>; only
/// their order differs), so its additive flinches bind to the Boy rig by bone name. The rig is read once, off the main thread, from the archive opened for reading only; until it is read, or when it
/// cannot be, the Nob takes the Boy's flinches as before. <c>--musou-ork-react-nob-boy-clips</c> keeps the Boy's.
/// </summary>
public sealed partial class MusouLooks
{
    /// <summary>The co-op Nob rig's entry in the Ork rig's archive.</summary>
    public const string NobRigEntry = "havok_nob_coop__hkxx";
    /// <summary>The Nob rig's two-handed melee flinches: four light (0.5 s) and four big (0.767 s), High and Mid, left and right, and the headshot (0.833 s).</summary>
    public static readonly string[] NobMeleeFlinches =
    [
        "NOB_2HM_REC_flinchHigh_L", "NOB_2HM_REC_flinchHigh_R", "NOB_2HM_REC_flinchMid_L", "NOB_2HM_REC_flinchMid_R",
        "NOB_2HM_REC_BigflinchHigh_L", "NOB_2HM_REC_BigflinchHigh_R", "NOB_2HM_REC_Bigflinchmid_L", "NOB_2HM_REC_Bigflinchmid_R", "NOB_2HM_REC_Flinch_Headshot",
    ];

    Task<HavokCharacterFile?>? _nobRig;
    readonly Dictionary<string, HavokBoundAnimation?> _nobClips = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether the Nob rig has been read (or failed to be): false while it is being read; the first call starts the read.</summary>
    public bool NobRigReady
    {
        get
        {
            _nobRig ??= Task.Run<HavokCharacterFile?>(() =>
            {
                try { return new RigProfile("nob", RigProfiles.OrkArchive, NobRigEntry, "nob_melee").LoadCharacter(_gameDir); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or KeyNotFoundException or UnauthorizedAccessException) { return null; }
            });
            return _nobRig.IsCompleted;
        }
    }

    /// <summary>A Nob rig clip bound by bone name to the skeleton <paramref name="onto"/> (the Boy rig's bone names); null when the rig is not read yet, lacks the clip, or a bone has no match.</summary>
    public HavokBoundAnimation? NobRigAnimation(string name, IReadOnlyList<string> onto)
    {
        if (_nobClips.TryGetValue(name, out var known)) return known;
        if (!NobRigReady) return null;
        HavokBoundAnimation? bound = null;
        if (_nobRig!.Result is { } rig && IndexOf(rig.AnimationNames, name) >= 0)
        {
            try
            {
                var clip = rig.LoadAnimation(name);
                var map = new short[clip.TrackToBone.Length];
                bool ok = true;
                for (int t = 0; t < map.Length && ok; t++)
                {
                    int src = clip.TrackToBone[t];
                    if (src < 0 || src >= rig.Skeleton.BoneNames.Count) { map[t] = -1; continue; }   // a track bound to no bone stays unbound (Play skips it), not a throw
                    int i = IndexOf(onto, rig.Skeleton.BoneNames[src]);
                    if (i < 0) ok = false; else map[t] = (short)i;
                }
                if (ok) bound = clip with { TrackToBone = map };
                else Notes.Add($"musou: Nob clip {name} binds a bone the Boy rig lacks; the Boy's flinches stay");
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or KeyNotFoundException) { Notes.Add($"musou: Nob clip {name}: {ex.Message}"); }
        }
        return _nobClips[name] = bound;
    }

    static int IndexOf(IReadOnlyList<string> names, string name)
    {
        for (int i = 0; i < names.Count; i++) if (string.Equals(names[i], name, StringComparison.Ordinal)) return i;
        return -1;
    }
}
