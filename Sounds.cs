using System;
using System.Collections.Generic;

namespace BigDebuffAlert;

/// <summary>The sounds made inside the plugin. New ones go at the end, because settings store the number.</summary>
public enum BuiltInSound
{
    Chime = 0,
    SoftBell = 1,
    AlarmBeep = 2,
    RisingSweep = 3,
    LowThud = 4,
    RetroBlip = 5,
    Marimba = 6,
    Tick = 7,
}

/// <summary>
/// A sound picked in a list, stored as one number: -1 = no sound, 0 = the main warning sound,
/// 1-8 = a built-in sound, 101-116 = the game's &lt;se.1&gt;-&lt;se.16&gt;.
/// (200 was "your own sound file", removed in 0.4; old settings with it are moved to the chime.)
/// </summary>
public static class SoundCodes
{
    public const int None = -1;
    public const int Main = 0;
    public const int File = 200;
    private const int GameBase = 100;

    public static readonly string[] BuiltInNames =
    {
        "Chime", "Soft bell", "Alarm beep", "Rising sweep", "Low thud", "Retro blip", "Marimba", "Tick",
    };

    public static int FromBuiltIn(BuiltInSound s) => (int)s + 1;
    public static int FromGame(int se) => GameBase + Math.Clamp(se, 1, 16);

    public static bool IsBuiltIn(int code, out BuiltInSound sound)
    {
        sound = (BuiltInSound)(code - 1);
        return code >= 1 && code <= BuiltInNames.Length;
    }

    public static bool IsGame(int code, out int se)
    {
        se = code - GameBase;
        return se is >= 1 and <= 16;
    }

    /// <param name="mainName">What to call code 0 in this list ("Same as the main sound", "Same as the warning").</param>
    public static string Name(int code, string mainName = "Same as the main sound")
    {
        if (IsBuiltIn(code, out var b)) return BuiltInNames[(int)b];
        if (IsGame(code, out var se)) return $"Game sound <se.{se}>";
        return code switch
        {
            None => "No sound",
            _ => mainName,
        };
    }

    /// <summary>True for sounds the plugin plays itself, which follow its volume slider (not game sounds).</summary>
    public static bool UsesVolume(int code) => IsBuiltIn(code, out _);

    /// <summary>
    /// The sounds a list offers, in groups: the special choices first (if any), then the built-in sounds
    /// (without Tick, which is only for the countdown), then the game sounds.
    /// </summary>
    public static IEnumerable<int[]> Groups(params int[] special)
    {
        if (special.Length > 0) yield return special;
        var builtIn = new List<int>();
        for (var i = 0; i < BuiltInNames.Length; i++)
            if ((BuiltInSound)i != BuiltInSound.Tick) builtIn.Add(i + 1);
        yield return builtIn.ToArray();
        var game = new int[16];
        for (var se = 1; se <= 16; se++) game[se - 1] = GameBase + se;
        yield return game;
    }
}

/// <summary>Makes the built-in sounds as samples (44.1 kHz mono), so the plugin ships no sound files.</summary>
public static class Synth
{
    public const int Rate = 44100;
    private static readonly Dictionary<BuiltInSound, float[]> Cache = new();
    private static readonly object CacheLock = new();

    public static float[] Get(BuiltInSound sound)
    {
        lock (CacheLock)
        {
            if (!Cache.TryGetValue(sound, out var samples))
                Cache[sound] = samples = Normalize(Make(sound), Trim(sound));
            return samples;
        }
    }

    private static float[] Make(BuiltInSound sound) => sound switch
    {
        BuiltInSound.SoftBell => SoftBell(),
        BuiltInSound.AlarmBeep => AlarmBeep(),
        BuiltInSound.RisingSweep => RisingSweep(),
        BuiltInSound.LowThud => LowThud(),
        BuiltInSound.RetroBlip => RetroBlip(),
        BuiltInSound.Marimba => Marimba(),
        BuiltInSound.Tick => Tick(),
        _ => Chime(),
    };

    private const double Tau = 2 * Math.PI;

    private static float[] Buffer(double seconds) => new float[(int)(seconds * Rate)];

    /// <summary>Adds fn(t) to the buffer from start for length seconds (t counts from the note's start).</summary>
    private static void Add(float[] buf, double start, double length, Func<double, double> fn)
    {
        var from = (int)(start * Rate);
        var count = (int)(length * Rate);
        for (var i = 0; i < count && from + i < buf.Length; i++)
            buf[from + i] += (float)fn((double)i / Rate);
    }

    private static double Attack(double t, double seconds) => Math.Min(1.0, t / seconds);

    /// <summary>Fades in and out over a few milliseconds so a held tone doesn't click.</summary>
    private static double Gate(double t, double length, double fade = 0.005)
        => Math.Min(1.0, Math.Min(t / fade, (length - t) / fade));

    private static double Square(double phase)
        => Math.Sin(phase) + Math.Sin(3 * phase) / 3 + Math.Sin(5 * phase) / 5 + Math.Sin(7 * phase) / 7;

    // Three rising notes, bright: "ding-ding-ding".
    private static float[] Chime()
    {
        var buf = Buffer(0.85);
        foreach (var (f, start) in new[] { (1047.0, 0.0), (1319.0, 0.14), (1568.0, 0.28) })
            Add(buf, start, 0.55, t => Attack(t, 0.004) * Math.Exp(-t * 5)
                                       * (Math.Sin(Tau * f * t) + 0.35 * Math.Sin(2 * Tau * f * t)));
        return buf;
    }

    // One round note with the slightly "off" overtones that make a bell sound like a bell.
    private static float[] SoftBell()
    {
        var buf = Buffer(1.4);
        const double f = 880;
        Add(buf, 0, 1.4, t => Attack(t, 0.003) * Math.Exp(-t * 2.8)
                             * (Math.Sin(Tau * f * t)
                                + 0.45 * Math.Sin(Tau * f * 2.76 * t) * Math.Exp(-t * 4)
                                + 0.2 * Math.Sin(Tau * f * 5.4 * t) * Math.Exp(-t * 8)));
        return buf;
    }

    // Two short, hard beeps.
    private static float[] AlarmBeep()
    {
        var buf = Buffer(0.36);
        const double f = 1500, length = 0.13;
        foreach (var start in new[] { 0.0, 0.2 })
            Add(buf, start, length, t => Gate(t, length) * Square(Tau * f * t));
        return buf;
    }

    // A quick "bwoop" gliding up from 450 to 1500 Hz.
    private static float[] RisingSweep()
    {
        const double length = 0.4, glide = 0.32, f0 = 450, ratio = 1500.0 / 450;
        var k = Math.Log(ratio) / glide;
        var buf = Buffer(length);
        Add(buf, 0, length, t =>
        {
            // Phase of a tone whose pitch rises exponentially (it keeps rising a little after the glide).
            var phase = Tau * f0 * (Math.Exp(k * t) - 1) / k;
            var fadeOut = t < 0.25 ? 1.0 : Math.Max(0, (length - t) / (length - 0.25));
            return Attack(t, 0.01) * fadeOut * (Math.Sin(phase) + 0.25 * Math.Sin(2 * phase));
        });
        return buf;
    }

    // A deep knock: the pitch drops fast, like a drum.
    private static float[] LowThud()
    {
        var buf = Buffer(0.45);
        Add(buf, 0, 0.45, t =>
        {
            var phase = Tau * (60 * t + 140.0 / 7 * (1 - Math.Exp(-7 * t)));
            // The overtones keep it audible on small speakers that can't play low notes.
            return Attack(t, 0.002) * Math.Exp(-t * 9)
                   * (Math.Sin(phase) + 0.5 * Math.Sin(2 * phase) + 0.25 * Math.Sin(3 * phase));
        });
        return buf;
    }

    // 8-bit "pew-pew": square waves with coarse volume steps, like an old console.
    private static float[] RetroBlip()
    {
        var buf = Buffer(0.3);
        foreach (var (f, start, length) in new[] { (1319.0, 0.0, 0.07), (1760.0, 0.08, 0.07), (2637.0, 0.16, 0.12) })
            Add(buf, start, length, t => Gate(t, length, 0.002) * (Math.Sin(Tau * f * t) >= 0 ? 0.5 : -0.5));
        for (var i = 0; i < buf.Length; i++)
            buf[i] = MathF.Round(buf[i] * 8) / 8; // 4-bit-ish steps
        return buf;
    }

    // Two soft wooden notes.
    private static float[] Marimba()
    {
        var buf = Buffer(0.75);
        foreach (var (f, start) in new[] { (784.0, 0.0), (1175.0, 0.16) })
            Add(buf, start, 0.55, t => Attack(t, 0.001) * Math.Exp(-t * 6)
                                       * (Math.Sin(Tau * f * t) + 0.3 * Math.Sin(4 * Tau * f * t) * Math.Exp(-t * 30)));
        return buf;
    }

    // A short clock tick, used for the countdown.
    private static float[] Tick()
    {
        var buf = Buffer(0.06);
        var noise = new Random(7);
        Add(buf, 0, 0.06, t => Math.Exp(-t * 110)
                               * (0.7 * Math.Sin(Tau * 2400 * t) + 0.3 * (noise.NextDouble() * 2 - 1)));
        return buf;
    }

    /// <summary>
    /// Square waves and held tones sound much louder than a ringing bell at the same peak,
    /// so these bring them down to about the same loudness.
    /// </summary>
    private static float Trim(BuiltInSound sound) => sound switch
    {
        BuiltInSound.RetroBlip => 0.42f,
        BuiltInSound.AlarmBeep => 0.55f,
        BuiltInSound.RisingSweep => 0.62f,
        _ => 1f,
    };

    /// <summary>Brings every sound to the same loudest point (times trim), so the volume slider means the same for each.</summary>
    private static float[] Normalize(float[] buf, float trim)
    {
        var peak = 0f;
        foreach (var s in buf) peak = Math.Max(peak, Math.Abs(s));
        if (peak <= 0) return buf;
        var gain = 0.85f * trim / peak;
        for (var i = 0; i < buf.Length; i++) buf[i] *= gain;
        return buf;
    }
}
