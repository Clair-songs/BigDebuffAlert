using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.Types;

namespace BigDebuffAlert;

/// <summary>
/// Watches your own debuffs on enemies and plays the warning sound once when one drops
/// below the set time. A refresh (the time left jumps back up) arms it again. Optional extras:
/// a tick each second after that, and a sound when it falls off.
/// </summary>
public sealed class DotWatcher
{
    private readonly record struct Key(ulong Target, uint Status);

    private sealed class Tracked
    {
        public bool Warned;
        public float Remaining;
        /// <summary>The whole second the last warning or tick was for (3, 2, 1), so each second ticks once.</summary>
        public int LastSecond;
    }

    private readonly Dictionary<Key, Tracked> tracked = new();
    private readonly HashSet<Key> seenThisScan = new();
    private readonly HashSet<ulong> scannedTargets = new();
    private readonly List<IBattleChara> targets = new();
    private DateTime nextScan = DateTime.MinValue;
    private DateTime nextSave = DateTime.MinValue;
    private bool configDirty;
    private string? lastPause = "";

    /// <summary>Why watching is paused right now (null while watching), shown in the settings window.</summary>
    public string? Paused => lastPause;

    public void Update(Configuration config, AlertSound sound)
    {
        var now = DateTime.UtcNow;
        if (now < nextScan) return;
        nextScan = now.AddMilliseconds(100);

        if (configDirty && now >= nextSave)
        {
            config.Save();
            configDirty = false;
            nextSave = now.AddSeconds(10);
        }

        var pause = PauseReason(config);
        if (pause != lastPause)
        {
            Plugin.Log.Information(pause == null ? "Watching DoTs" : $"Not watching DoTs: {pause}");
            lastPause = pause;
        }
        if (pause != null)
        {
            tracked.Clear();
            return;
        }

        var me = Plugin.PlayerState.EntityId;
        if (me == 0) return;

        CollectTargets(config.Scope, me);

        seenThisScan.Clear();
        scannedTargets.Clear();
        var sounds = new List<(SoundKind Kind, int Code, string Reason)>();
        var warnSeconds = Math.Clamp(config.WarnSeconds, 0.5f, 15f);

        foreach (var target in targets)
        {
            scannedTargets.Add(target.GameObjectId);
            foreach (var status in target.StatusList)
            {
                if (status.StatusId == 0 || status.SourceId != me) continue;
                if (!Statuses.IsHarmful(status.StatusId)) continue;
                var remaining = status.RemainingTime;
                if (remaining <= 0) continue; // permanent or not ticking

                Learn(config, status.StatusId, remaining);
                if (!config.Watches(status.StatusId)) continue;

                var key = new Key(target.GameObjectId, status.StatusId);
                seenThisScan.Add(key);
                if (!tracked.TryGetValue(key, out var t))
                    tracked[key] = t = new Tracked();

                if (remaining > warnSeconds + 0.5f)
                {
                    t.Warned = false; // fresh or refreshed
                }
                else if (remaining <= warnSeconds)
                {
                    var second = (int)MathF.Ceiling(remaining);
                    var what = $"{Statuses.Name(status.StatusId)} on {target.Name.TextValue}, {remaining:0.0} s left";
                    if (!t.Warned)
                    {
                        t.Warned = true;
                        t.LastSecond = second;
                        sounds.Add((SoundKind.Warning, config.WarningSoundFor(status.StatusId), what));
                    }
                    else if (config.CountdownTicks && second < t.LastSecond)
                    {
                        t.LastSecond = second;
                        sounds.Add((SoundKind.Tick, SoundCodes.FromBuiltIn(BuiltInSound.Tick), what));
                    }
                }
                t.Remaining = remaining;
            }
        }

        // Debuffs that were there last time and are gone now, on a target we still see alive.
        List<Key>? drop = null;
        foreach (var (key, t) in tracked)
        {
            if (seenThisScan.Contains(key)) continue;
            if (config.FellOffSound != SoundCodes.None && scannedTargets.Contains(key.Target) && t.Remaining < 2f)
            {
                // "Same as the warning" means this DoT's own warning sound.
                var code = config.FellOffSound == SoundCodes.Main ? config.WarningSoundFor(key.Status) : config.FellOffSound;
                sounds.Add((SoundKind.Gone, code, $"{Statuses.Name(key.Status)} fell off"));
            }
            (drop ??= new()).Add(key);
        }
        if (drop != null)
            foreach (var key in drop) tracked.Remove(key);

        foreach (var (kind, code, reason) in sounds)
            sound.Play(config, kind, code, reason);
    }

    /// <returns>Why the warning is paused right now, or null while it's watching.</returns>
    private static string? PauseReason(Configuration config)
    {
        if (!config.WarnEnabled) return "the warning is turned off";
        if (config.OffInPvP && Plugin.ClientState.IsPvP) return "in PvP";
        return null;
    }

    private void CollectTargets(WatchScope scope, uint me)
    {
        targets.Clear();
        if (scope == WatchScope.AllEnemies)
        {
            foreach (var obj in Plugin.ObjectTable)
                if (obj is IBattleNpc npc && IsLiveEnemy(npc) && HasOwnStatus(npc, me))
                    targets.Add(npc);
            return;
        }

        AddIfEnemy(Plugin.TargetManager.Target);
        if (scope == WatchScope.TargetAndFocus)
            AddIfEnemy(Plugin.TargetManager.FocusTarget);
    }

    private void AddIfEnemy(IGameObject? obj)
    {
        if (obj is IBattleNpc npc && IsLiveEnemy(npc) && !targets.Contains(npc))
            targets.Add(npc);
    }

    private static bool IsLiveEnemy(IBattleNpc npc)
        => npc.BattleNpcKind is BattleNpcSubKind.Combatant or BattleNpcSubKind.BNpcPart
           && npc.CurrentHp > 0 && !npc.IsDead;

    private static bool HasOwnStatus(IBattleChara chara, uint me)
    {
        foreach (var status in chara.StatusList)
            if (status.StatusId != 0 && status.SourceId == me) return true;
        return false;
    }

    /// <summary>
    /// Remembers how long each of your debuffs lasts, for the debuff list. A new one shorter than
    /// Configuration.AutoMuteBelow starts unticked, and is ticked again if it later turns out longer
    /// (first seen part-way through), unless the user changed its box.
    /// </summary>
    private void Learn(Configuration config, uint statusId, float remaining)
    {
        var known = config.LongestSeen.TryGetValue(statusId, out var longest);
        if (known && remaining <= longest + 0.5f)
            return;
        config.LongestSeen[statusId] = MathF.Round(remaining);
        if (!known && remaining < Configuration.AutoMuteBelow)
        {
            config.Muted.Add(statusId);
            config.AutoMuted.Add(statusId);
        }
        else if (known && remaining >= Configuration.AutoMuteBelow && config.AutoMuted.Remove(statusId))
        {
            config.Muted.Remove(statusId);
        }
        configDirty = true;
    }
}
