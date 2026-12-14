using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using SmSim.Extras.Weather;

namespace SmClient.Extras.Weather;

/// <summary>
/// The Thunderstorm's rolling thunder (weather-ground-1213, the owner's approved recipe, <see cref="WeatherThunderSynth"/>; client only, presentation only, **ours**): each strike's roll is rendered from its seed and delay on a worker
/// thread as soon as the strike is a few seconds ahead (<see cref="PrefetchThunder"/>), and played when its sound arrives (<see cref="PlayThunder"/>): a near one with its crack, a far one later, quieter and duller, each with its
/// own length, rumble, level and pitch. A roll that starts while others still sound is 3 dB lower for each (at most -9 dB), so a burst's overlapping rolls stay near one roll's level (typically +2.7 dB over one, at worst about +8 dB, still under -6 dBFS). All on the weather bus (the shelter's muffle applies).
/// Recheck 3: one render at a time on one worker (the soonest sound first), a bounded cache with stale rolls evicted. The install's <c>play_distant_explosions</c> stand-in is no longer layered under it (dropped: an explosion, not thunder, and the owner approved the generated rolls on their own).
/// </summary>
public sealed partial class WeatherRig
{
    /// <summary>A roll asked for: its strike, its render (null until the worker takes it), the render's time (ms) and how long a due roll has waited (s).</summary>
    sealed class Roll { public WeatherStrike Strike; public Task<byte[]>? Render; public double RenderMs; public bool Due; public double Waited; }
    readonly Dictionary<uint, Roll> _rolls = new();
    Task? _thunderWorker;
    /// <summary>
    /// The most rolls held at once (rendered, rendering or waiting), how long (s) a due roll may wait for its render before it is dropped, and how far (s) behind the clock a roll that never came due is evicted (recheck 3, T1: a
    /// preset change, a clock jump or the 2 s snap must not fill the cache and silence later thunder).
    /// </summary>
    public const int ThunderPrefetchMax = 12;
    public const double ThunderLateSeconds = 1.5, ThunderStaleSeconds = 2.0;

    /// <summary>
    /// Thunder really lost (recheck 4, P5): a due roll whose render came too late or failed, or a strike whose sound arrived while the cache was full. A prefetch the full cache refuses is not counted (the strike is asked for
    /// again every frame and may still fit when its sound arrives), and neither is a roll evicted unplayed (<see cref="ThunderEvicted"/>: a preset change, a clock jump or a roll rendered again after the 2 s snap; nothing audible lost).
    /// Also the last render's time (ms) and size (bytes; the log, the selftest).
    /// </summary>
    public int ThunderDropped { get; private set; }
    /// <summary>Rolls evicted unplayed, more than <see cref="ThunderStaleSeconds"/> behind the clock (recheck 3 T1; the selftest).</summary>
    public int ThunderEvicted { get; private set; }
    /// <summary>Rolls started, and rolls held now (rendered, rendering or waiting; the selftest).</summary>
    public int ThunderStarted { get; private set; }
    public int ThunderHeld => _rolls.Count;
    public double LastRenderMs { get; private set; }
    public int LastRenderBytes { get; private set; }
    /// <summary>The level (dB) of the last roll started, before the shelter and fade (the selftest).</summary>
    public float LastRollDb { get; private set; } = SilentDb;

    /// <summary>Asks for a strike's roll (once per seed); the renders run one at a time on one worker, the soonest sound first (recheck 3, T2).</summary>
    public void PrefetchThunder(WeatherStrike s)
    {
        if (_rolls.ContainsKey(s.Seed)) return;
        if (_rolls.Count >= ThunderPrefetchMax) return;   // refused, not counted (P5): PlayThunder counts it if the sound arrives and it still does not fit
        _rolls[s.Seed] = new Roll { Strike = s };
        StartNextRender();
    }

    /// <summary>A strike's sound has arrived: its roll plays as soon as its render is ready.</summary>
    public void PlayThunder(WeatherStrike s)
    {
        PrefetchThunder(s);
        if (_rolls.TryGetValue(s.Seed, out var r)) r.Due = true;
        else ThunderDropped++;   // the sound arrived and the full cache still refused it: lost
        PumpThunder(0);
    }

    void StartNextRender()
    {
        if (_thunderWorker is { IsCompleted: false }) return;
        Roll? next = null;
        foreach (var r in _rolls.Values) if (r.Render is null && (next is null || r.Strike.SoundTime < next.Strike.SoundTime)) next = r;
        if (next is null) return;
        uint seed = next.Strike.Seed; double distance = WeatherThunderSynth.DistanceOf(next.Strike.SoundDelay);
        var roll = next;
        next.Render = Task.Run(() =>
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var pcm = ToPcm(WeatherThunderSynth.Render(seed, distance));
            roll.RenderMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            return pcm;
        });
        _thunderWorker = next.Render;
    }

    /// <summary>Once a frame: due rolls whose render finished play; a due roll waiting past <see cref="ThunderLateSeconds"/> is dropped; a roll more than <see cref="ThunderStaleSeconds"/> behind the clock <paramref name="now"/> that never came due is evicted; the next render starts.</summary>
    void PumpThunder(double dt, double now = double.NaN)
    {
        List<uint>? gone = null;
        foreach (var (seed, r) in _rolls)
        {
            if (r.Due && r.Render is { IsCompleted: true } t)
            {
                (gone ??= new()).Add(seed);
                if (t.IsCompletedSuccessfully) { LastRenderMs = r.RenderMs; LastRenderBytes = t.Result.Length; StartRoll(r.Strike, t.Result); }
                else ThunderDropped++;   // P8: a failed render of a due roll is a loss too
                continue;
            }
            if (r.Due) { r.Waited += dt; if (r.Waited > ThunderLateSeconds) { (gone ??= new()).Add(seed); ThunderDropped++; } continue; }
            if (double.IsFinite(now) && r.Strike.SoundTime < now - ThunderStaleSeconds) { (gone ??= new()).Add(seed); ThunderEvicted++; }
        }
        if (gone is not null) foreach (var g in gone) _rolls.Remove(g);
        StartNextRender();
    }

    /// <summary>Evicts the rolls left behind the storm clock <paramref name="now"/> (called by the view each frame with the clock it plays thunder by).</summary>
    public void PruneThunder(double now) => PumpThunder(0, now);

    /// <summary>Every roll asked for and not started is forgotten (a preset change, the stop of the thunder); a render under way finishes on its worker and is dropped.</summary>
    public void ClearThunder() => _rolls.Clear();

    /// <summary>Rolls asked for and not yet started (the rig stays while any is due).</summary>
    bool ThunderPending { get { foreach (var r in _rolls.Values) if (r.Due) return true; return false; } }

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
        ThunderStarted++;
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

    /// <summary>Test seam (selftest): pumps the queue until no roll is waiting for a render, up to <paramref name="ms"/>.</summary>
    public bool WaitThunderRenders(int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until)
        {
            bool busy = false;
            foreach (var r in _rolls.Values) if (r.Render is null || !r.Render.IsCompleted) busy = true;
            if (!busy) return true;
            _thunderWorker?.Wait(50);
            StartNextRender();
        }
        return false;
    }
}
