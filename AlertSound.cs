using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using FFXIVClientStructs.FFXIV.Client.UI;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace BigDebuffAlert;

/// <summary>What a sound is for. Each kind is spaced and grouped on its own, so a tick never swallows a warning.</summary>
public enum SoundKind
{
    Warning,
    Tick,
    Gone,
}

/// <summary>
/// Plays the warning sounds: built-in ones or the game's chat sounds (&lt;se.1&gt;-&lt;se.16&gt;).
/// Sounds asked for at the same moment are spaced out, not played on top of each other.
/// </summary>
public sealed class AlertSound : IDisposable
{
    /// <summary>Gap between sounds asked for at the same moment.</summary>
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(350);
    /// <summary>Sounds that would have to wait longer than this are dropped instead of trailing behind.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromMilliseconds(1100);
    /// <summary>With "one sound for several", how close together repeats of the same sound count as one.</summary>
    private static readonly TimeSpan GroupWindow = TimeSpan.FromMilliseconds(1500);
    private static readonly TimeSpan TickGroupWindow = TimeSpan.FromMilliseconds(500);

    private readonly object gate = new();
    private readonly HashSet<WaveOutEvent> playing = new();
    private readonly Dictionary<SoundKind, DateTime> nextFree = new();
    /// <summary>When each sound last started, per kind, for "one sound for several".</summary>
    private readonly Dictionary<(SoundKind Kind, int Code), DateTime> lastStart = new();

    public string? LastError { get; private set; }
    /// <summary>What played last and when, shown in the settings window.</summary>
    public string? LastPlayed { get; private set; }

    /// <summary>Plays a sound for something that happened in game.</summary>
    /// <param name="code">A SoundCodes number; 0 means the main sound.</param>
    public void Play(Configuration config, SoundKind kind, int code, string reason)
    {
        if (code == SoundCodes.None) return;
        if (code == SoundCodes.Main) code = config.MainSound;

        var now = DateTime.UtcNow;
        TimeSpan delay;
        lock (gate)
        {
            // Only repeats of the same sound are grouped, so DoTs with their own sounds are all still heard.
            // Ticks group over a shorter time, so one DoT's next tick a second later still plays.
            var window = kind == SoundKind.Tick ? TickGroupWindow : GroupWindow;
            if (config.OneSoundForSeveral && lastStart.TryGetValue((kind, code), out var last) && now - last < window)
                return;

            var start = nextFree.TryGetValue(kind, out var free) && free > now ? free : now;
            delay = start - now;
            if (delay > MaxWait) return;
            nextFree[kind] = start + Spacing;
            lastStart[(kind, code)] = start;
        }

        var label = kind == SoundKind.Tick ? $"tick: {reason}" : reason;
        if (kind != SoundKind.Tick)
            Plugin.Log.Information($"Warning sound ({SoundCodes.Name(code)}): {reason}");

        if (delay <= TimeSpan.Zero)
            Start(config, code, label);
        else
            Task.Delay(delay).ContinueWith(_ => Start(config, code, label));
    }

    /// <summary>Plays a sound right away, for the preview buttons.</summary>
    public void Preview(Configuration config, int code)
    {
        if (code == SoundCodes.None) return;
        if (code == SoundCodes.Main) code = config.MainSound;
        Start(config, code, $"preview of {SoundCodes.Name(code)}");
    }

    /// <param name="code">A SoundCodes number that is a real sound (not None or Main).</param>
    private void Start(Configuration config, int code, string label)
    {
        var volume = Math.Clamp(config.Volume, 0f, 1f);
        LastPlayed = $"{DateTime.Now:HH:mm:ss}, {label}";

        if (SoundCodes.IsGame(code, out var se))
        {
            // The game wants this on its own thread.
            Plugin.Framework.RunOnFrameworkThread(() => UIGlobals.PlayChatSoundEffect((uint)se));
            LastError = null;
            return;
        }

        // Opening the sound device can take ~200 ms, so it's done off the game's thread to avoid a hitch.
        Task.Run(() =>
        {
            try
            {
                var sound = SoundCodes.IsBuiltIn(code, out var b) ? b : BuiltInSound.Chime;
                Output(new VolumeSampleProvider(new SampleBuffer(Synth.Get(sound))) { Volume = volume });
                LastError = null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Plugin.Log.Warning(ex, "Couldn't play the warning sound");
            }
        });
    }

    /// <summary>Starts one sound on its own output, so sounds can overlap instead of cutting each other off.</summary>
    private void Output(ISampleProvider provider)
    {
        var device = new WaveOutEvent();
        device.Init(provider);
        device.PlaybackStopped += (_, e) =>
        {
            if (e.Exception != null)
            {
                LastError = e.Exception.Message;
                Plugin.Log.Warning(e.Exception, "Warning sound stopped with an error");
            }
            lock (gate) playing.Remove(device);
            device.Dispose();
        };
        lock (gate) playing.Add(device);
        device.Play();
    }

    private sealed class SampleBuffer : ISampleProvider
    {
        private readonly float[] samples;
        private int position;

        public SampleBuffer(float[] samples) => this.samples = samples;

        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(Synth.Rate, 1);

        public int Read(float[] buffer, int offset, int count)
        {
            var n = Math.Min(count, samples.Length - position);
            // A plain loop, not Array.Copy: NAudio's buffer is really a byte[] seen as float[], and
            // Array.Copy's type check throws on it (that's why the chime never played in 0.1.0).
            for (var i = 0; i < n; i++)
                buffer[offset + i] = samples[position + i];
            position += n;
            return n;
        }
    }

    public void Dispose()
    {
        WaveOutEvent[] devices;
        lock (gate)
        {
            devices = new WaveOutEvent[playing.Count];
            playing.CopyTo(devices);
            playing.Clear();
        }
        foreach (var device in devices) device.Dispose();
    }
}
