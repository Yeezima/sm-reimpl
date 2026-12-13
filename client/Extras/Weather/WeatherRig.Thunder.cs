using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SmSim.Extras.Weather;

namespace SmClient.Extras.Weather;

/// <summary>
/// The Thunderstorm's rolling thunder (weather-ground-1213, the owner's approved recipe, <see cref="WeatherThunderSynth"/>; client only, presentation only, **ours**): each strike's roll is rendered from its seed and delay on a worker
/// thread as soon as the strike is a few seconds ahead (<see cref="PrefetchThunder"/>), and played when its sound arrives (<see cref="PlayThunder"/>): a near one with its crack, a far one later, quieter and duller, each with its
/// own length, rumble, level and pitch. A roll that starts while others still sound is 3 dB lower for each (at most -9 dB), so a burst never sums past the cap. All on the weather bus (the shelter's muffle applies).
/// The install's <c>play_distant_explosions</c> stand-in is no longer layered under it (dropped: an explosion, not thunder, and the owner approved the generated rolls on their own).
/// </summary>
public sealed partial class WeatherRig
{
    readonly Dictionary<uint, Task<byte[]>> _thunderRenders = new();
    readonly List<(WeatherStrike Strike, double Waited)> _thunderDue = new();
    /// <summary>The most rolls rendered ahead at once, and how long (s) a due roll may wait for its render before it is dropped.</summary>
    public const int ThunderPrefetchMax = 12;
    public const double ThunderLateSeconds = 1.5;

    /// <summary>Starts rendering a strike's roll on a worker (once per seed).</summary>
    public void PrefetchThunder(WeatherStrike s)
    {
        if (_thunderRenders.ContainsKey(s.Seed) || _thunderRenders.Count >= ThunderPrefetchMax) return;
        uint seed = s.Seed; double distance = WeatherThunderSynth.DistanceOf(s.SoundDelay);
        _thunderRenders[seed] = Task.Run(() => ToPcm(WeatherThunderSynth.Render(seed, distance)));
    }

    /// <summary>A strike's sound has arrived: its roll plays as soon as its render is ready (rendered now if it was not asked for ahead).</summary>
    public void PlayThunder(WeatherStrike s)
    {
        PrefetchThunder(s);
        _thunderDue.Add((s, 0));
        PumpThunder(0);
    }

    /// <summary>Rolls whose render finished play; one waiting past <see cref="ThunderLateSeconds"/> is dropped (and logged by the count).</summary>
    void PumpThunder(double dt)
    {
        for (int i = _thunderDue.Count - 1; i >= 0; i--)
        {
            var (s, waited) = _thunderDue[i];
            waited += dt;
            if (!_thunderRenders.TryGetValue(s.Seed, out var task)) { _thunderDue.RemoveAt(i); continue; }
            if (!task.IsCompleted) { if (waited > ThunderLateSeconds) { _thunderDue.RemoveAt(i); _thunderRenders.Remove(s.Seed); ThunderDropped++; } else _thunderDue[i] = (s, waited); continue; }
            _thunderDue.RemoveAt(i);
            _thunderRenders.Remove(s.Seed);
            if (!task.IsCompletedSuccessfully) continue;
            StartRoll(s, task.Result);
        }
    }

    /// <summary>Rolls dropped because their render came too late (the log).</summary>
    public int ThunderDropped { get; private set; }
    /// <summary>The level (dB) of the last roll started, before the shelter and fade (the selftest).</summary>
    public float LastRollDb { get; private set; } = SilentDb;

    void StartRoll(WeatherStrike s, byte[] pcm)
    {
        var stream = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = WeatherThunderSynth.Rate, Stereo = false, Data = pcm, LoopMode = AudioStreamWav.LoopModeEnum.Disabled };
        var (_, cents) = WeatherThunderSynth.Variation(s.Seed);
        float rollDb = NearThunderDb + WeatherThunderSynth.RollDb(s.Seed, s.SoundDelay, _thunderPlayers);
        LastRollDb = rollDb;
        float baseDb = rollDb + WeatherShelterMix.ThunderDb(Shelter);
        var player = new AudioStreamPlayer { Name = s.Near ? "ThunderNear" : "ThunderFar", Stream = stream, VolumeDb = baseDb + _thunderFadeDb, Bus = AcquireBus(), PitchScale = MathF.Pow(2f, cents / 1200f) };
        AddChild(player);
        _thunderPlayers++;
        _rumbles.Add((player, baseDb));
        player.Finished += () => { _thunderPlayers = Math.Max(0, _thunderPlayers - 1); _rumbles.RemoveAll(r => r.Item1 == player); player.QueueFree(); };
        player.Play();
    }

    static byte[] ToPcm(float[] samples)
    {
        var bytes = new byte[samples.Length * 2];
        for (int i = 0; i < samples.Length; i++)
        {
            short v = (short)Math.Clamp((int)(samples[i] * 32767f), short.MinValue, short.MaxValue);
            bytes[i * 2] = (byte)(v & 0xFF); bytes[i * 2 + 1] = (byte)((v >> 8) & 0xFF);
        }
        return bytes;
    }

    /// <summary>Test seam (selftest): waits up to <paramref name="ms"/> for the renders asked for so far.</summary>
    public bool WaitThunderRenders(int ms) { foreach (var t in _thunderRenders.Values) if (!t.Wait(ms)) return false; return true; }
}
