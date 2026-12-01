using System;
using System.Collections.Generic;
using Dalamud.Configuration;
using Newtonsoft.Json;

namespace BigDebuffAlert;

public enum WatchScope
{
    Target = 0,
    TargetAndFocus = 1,
    AllEnemies = 2,
}

[Serializable]
public class Configuration : IPluginConfiguration
{
    /// <summary>Debuffs shorter than this start unticked in the debuff list.</summary>
    public const float AutoMuteBelow = 10f;

    public int Version { get; set; } = 3;

    // Bigger icons
    public bool ScaleIcons = true;
    public float IconScale = 1.4f;

    // Warning
    public bool WarnEnabled = true;
    public float WarnSeconds = 3f;
    public WatchScope Scope = WatchScope.Target;
    public bool OffInPvP = true;

    // Sounds, each a SoundCodes number
    public int MainSound = SoundCodes.FromBuiltIn(BuiltInSound.Chime);
    /// <summary>When a DoT falls off: SoundCodes.None, SoundCodes.Main (the DoT's warning sound) or a sound.</summary>
    public int FellOffSound = SoundCodes.None;
    public float Volume = 0.6f;

    // Watched debuffs
    /// <summary>Unticked debuffs: no warning for these.</summary>
    public HashSet<uint> Muted = new();
    /// <summary>The part of Muted that was unticked automatically for being short, not by the user.</summary>
    public HashSet<uint> AutoMuted = new();
    /// <summary>The longest time left seen for each of your own debuffs, by status ID.</summary>
    public Dictionary<uint, float> LongestSeen = new();
    /// <summary>Sound per status ID. Missing means the main sound.</summary>
    public Dictionary<uint, int> DebuffSounds = new();

    // Extras, off by default
    /// <summary>A tick each second after the warning, until the DoT runs out.</summary>
    public bool CountdownTicks = false;
    /// <summary>When several DoTs run low at once, play each different sound once instead of once per DoT.</summary>
    public bool OneSoundForSeveral = false;

    // Settings from older versions. They're read once, moved to the fields above, and then no longer saved.
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public string? CustomFile;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? Sound;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? BuiltIn;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? GameSoundId;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? WarnWhenGone;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? SeparateGoneSound;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public int? GoneSound;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? PerDebuffSounds;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? MinDuration;
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public bool? OnlyInCombat;

    public bool Watches(uint statusId) => LongestSeen.ContainsKey(statusId) && !Muted.Contains(statusId);

    /// <summary>The sound for a DoT's warning, as a SoundCodes number (0 = the main sound).</summary>
    public int WarningSoundFor(uint statusId)
        => DebuffSounds.TryGetValue(statusId, out var code) ? code : SoundCodes.Main;

    /// <summary>Moves settings saved by older versions to the current fields. Returns true if anything moved.</summary>
    public bool Migrate()
    {
        if (Version >= 3) return false;
        if (Version < 2) MigrateFrom1();

        // 0.4 removed "Your own sound file": anything set to it plays the chime instead.
        var chime = SoundCodes.FromBuiltIn(BuiltInSound.Chime);
        if (MainSound == SoundCodes.File) MainSound = chime;
        if (FellOffSound == SoundCodes.File) FellOffSound = chime;
        foreach (var id in new List<uint>(DebuffSounds.Keys))
            if (DebuffSounds[id] == SoundCodes.File) DebuffSounds[id] = chime;
        CustomFile = null;

        Version = 3;
        return true;
    }

    /// <summary>0.2 and older to 0.3.</summary>
    private void MigrateFrom1()
    {

        // The main sound was four fields; now it's one number.
        MainSound = Sound switch
        {
            1 => SoundCodes.FromGame(GameSoundId ?? 1),
            2 => SoundCodes.File,
            _ => SoundCodes.FromBuiltIn((BuiltInSound)(BuiltIn ?? 0)),
        };
        // Tick is only for the countdown now.
        if (MainSound == SoundCodes.FromBuiltIn(BuiltInSound.Tick))
            MainSound = SoundCodes.FromBuiltIn(BuiltInSound.Chime);

        // "Also play it when a DoT falls off" + "A different sound when a DoT falls off" became one list.
        FellOffSound = WarnWhenGone != true ? SoundCodes.None
            : SeparateGoneSound == true && GoneSound is { } gone ? gone
            : SoundCodes.Main;

        // Per-DoT lists are always there now; with the old checkbox off they weren't used.
        if (PerDebuffSounds != true) DebuffSounds.Clear();

        // The "Skip debuffs shorter than" slider became unticked boxes.
        var minDuration = MinDuration ?? AutoMuteBelow;
        foreach (var (id, longest) in LongestSeen)
        {
            if (longest < minDuration && Muted.Add(id))
                AutoMuted.Add(id);
        }

        Sound = BuiltIn = GameSoundId = GoneSound = null;
        WarnWhenGone = SeparateGoneSound = PerDebuffSounds = OnlyInCombat = null;
        MinDuration = null;
    }

    public void Save() => Plugin.PluginInterface.SavePluginConfig(this);
}
