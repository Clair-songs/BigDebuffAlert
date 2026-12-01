using System;
using System.Linq;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;

namespace BigDebuffAlert;

public sealed class ConfigWindow : Window
{
    private static readonly string[] ScopeNames = { "Your target", "Your target and focus target", "Every enemy you've hit" };

    private readonly Plugin plugin;

    public ConfigWindow(Plugin plugin) : base("BigDebuffAlert###BigDebuffAlertConfig")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints { MinimumSize = new Vector2(420, 360), MaximumSize = new Vector2(900, 1200) };
        Size = new Vector2(500, 620);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void Draw()
    {
        var c = plugin.Config;
        var changed = false;

        if (plugin.OtherScalerLoaded)
        {
            using (ImRaii.TextWrapPos(0))
                ImGui.TextColored(new Vector4(1f, 0.75f, 0.4f, 1f),
                    "BigPlayerDebuffs is also running. \"Bigger icons\" is paused so the two plugins don't fight over the target bar. Turn BigPlayerDebuffs off to use it here.");
            ImGui.Spacing();
        }

        if (ImGui.CollapsingHeader("Bigger icons", ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= ImGui.Checkbox("Make your own buffs and debuffs bigger on the target bar", ref c.ScaleIcons);
            using (ImRaii.Disabled(!c.ScaleIcons))
                changed |= ImGui.SliderFloat("Size", ref c.IconScale, 1f, 3f, "%.1fx");
        }

        if (ImGui.CollapsingHeader("Warning sound", ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= ImGui.Checkbox("Warn before your DoTs run out", ref c.WarnEnabled);
            using (ImRaii.Disabled(!c.WarnEnabled))
            {
                // "###MainSound" keeps the list's ID unique even if a header is ever called "Sound" again:
                // two widgets with one ID made the list impossible to open.
                changed |= SoundPicker("Sound###MainSound", ref c.MainSound, "", 0);
                if (SoundCodes.IsGame(c.MainSound, out _))
                    ImGui.TextDisabled("Game sounds use the game's own volume for system sounds.");

                // Game sounds follow the game's volume, so the slider only shows while another sound is in use.
                if (UsesVolume(c))
                    changed |= ImGui.SliderFloat("Volume", ref c.Volume, 0f, 1f, "%.2f");

                changed |= ImGui.SliderFloat("Seconds before it runs out", ref c.WarnSeconds, 0.5f, 10f, "%.1f s");
                if (c.WarnSeconds < 2f)
                    ImGui.TextDisabled("Under 2 s, you may hear the sound even though you just refreshed, because the server confirms the refresh a moment later.");

                var scope = (int)c.Scope;
                if (ImGui.Combo("Watch", ref scope, ScopeNames, ScopeNames.Length)) { c.Scope = (WatchScope)scope; changed = true; }

                changed |= SoundPicker("When a DoT falls off###FellOff", ref c.FellOffSound, "Same as the warning", 0,
                                       SoundCodes.None, SoundCodes.Main);
                changed |= ImGui.Checkbox("Off in PvP", ref c.OffInPvP);
            }
            ImGui.TextDisabled(plugin.Watcher.Paused is { } why ? $"Right now: paused ({why})" : "Right now: watching your DoTs");
            if (plugin.Sound.LastPlayed is { } last)
                ImGui.TextDisabled($"Last played: {last}");
            if (plugin.Sound.LastError is { } error)
                ImGui.TextColored(new Vector4(1f, 0.45f, 0.45f, 1f), error);
        }

        if (ImGui.CollapsingHeader("Extras (all optional)", ImGuiTreeNodeFlags.DefaultOpen))
        {
            changed |= ImGui.Checkbox("Countdown: a tick every second until it runs out", ref c.CountdownTicks);
            ImGui.SameLine();
            PreviewButton("tick", SoundCodes.FromBuiltIn(BuiltInSound.Tick));

            changed |= ImGui.Checkbox("Only one sound when several DoTs run low together", ref c.OneSoundForSeveral);
            ImGui.TextDisabled(c.OneSoundForSeveral
                ? "   Each different sound plays once, so DoTs with their own sounds are all still heard."
                : "   Off: each DoT gets its own sound, a moment apart.");
        }

        if (ImGui.CollapsingHeader("Which debuffs", ImGuiTreeNodeFlags.DefaultOpen))
        {
            ImGui.TextWrapped("Every debuff you put on an enemy shows up here after you use it once. "
                              + "Untick the ones you don't want a warning for, and give any of them its own sound. "
                              + $"Debuffs shorter than {Configuration.AutoMuteBelow:0} s start unticked.");

            if (c.LongestSeen.Count == 0)
                ImGui.TextDisabled("Nothing yet. Hit an enemy with your DoTs and they'll appear.");

            var rows = c.LongestSeen
                .Where(kv => Statuses.IsHarmful(kv.Key))
                .OrderBy(kv => Statuses.Name(kv.Key), StringComparer.CurrentCultureIgnoreCase);
            foreach (var (id, longest) in rows)
            {
                using var rowId = ImRaii.PushId((int)id);
                var on = !c.Muted.Contains(id);
                if (ImGui.Checkbox("##on", ref on))
                {
                    if (on) c.Muted.Remove(id); else c.Muted.Add(id);
                    c.AutoMuted.Remove(id); // the user decided, so it's no longer automatic
                    changed = true;
                }
                ImGui.SameLine();
                var icon = Statuses.Icon(id);
                if (icon != 0)
                {
                    var wrap = Plugin.TextureProvider.GetFromGameIcon(new GameIconLookup(icon)).GetWrapOrEmpty();
                    var h = ImGui.GetFrameHeight();
                    ImGui.Image(wrap.Handle, new Vector2(h * 0.75f, h));
                    ImGui.SameLine();
                }
                ImGui.AlignTextToFramePadding();
                ImGui.TextUnformatted(Statuses.Name(id));
                ImGui.SameLine();
                ImGui.TextDisabled($"{longest:0} s");
                if (on)
                {
                    var code = c.WarningSoundFor(id);
                    ImGui.SameLine();
                    if (SoundPicker("##dot", ref code, "Same as the main sound", 190, SoundCodes.Main))
                    {
                        if (code == SoundCodes.Main) c.DebuffSounds.Remove(id); else c.DebuffSounds[id] = code;
                        changed = true;
                    }
                }
            }

            if (c.LongestSeen.Count > 0 && ImGui.SmallButton("Forget this list"))
            {
                c.LongestSeen.Clear();
                c.Muted.Clear();
                c.AutoMuted.Clear();
                c.DebuffSounds.Clear();
                changed = true;
            }
        }

        if (changed)
            c.Save();
    }

    /// <summary>True while any sound the plugin plays itself is in use, so the volume slider does something.</summary>
    private static bool UsesVolume(Configuration c)
    {
        if (SoundCodes.UsesVolume(c.MainSound) || c.CountdownTicks || SoundCodes.UsesVolume(c.FellOffSound))
            return true;
        foreach (var (id, code) in c.DebuffSounds)
            if (!c.Muted.Contains(id) && SoundCodes.UsesVolume(code)) return true;
        return false;
    }

    /// <summary>
    /// One list of sounds in groups (special choices, built-in, game), with a play button.
    /// Picking a sound plays it. A width of 0 keeps the normal width.
    /// </summary>
    private bool SoundPicker(string label, ref int code, string mainName, float width, params int[] special)
    {
        var changed = false;
        if (width > 0) ImGui.SetNextItemWidth(width * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo(label, SoundCodes.Name(code, mainName)))
        {
            var first = true;
            foreach (var group in SoundCodes.Groups(special))
            {
                if (!first) ImGui.Separator();
                first = false;
                foreach (var option in group)
                {
                    if (ImGui.Selectable(SoundCodes.Name(option, mainName), option == code))
                    {
                        code = option;
                        changed = true;
                        plugin.Sound.Preview(plugin.Config, option);
                    }
                }
            }
            ImGui.EndCombo();
        }
        ImGui.SameLine();
        using (ImRaii.Disabled(code == SoundCodes.None))
            PreviewButton(label.Replace("#", ""), code); // without the #s, so it can't take the list's ID
        return changed;
    }

    private void PreviewButton(string id, int code)
    {
        if (ImGui.ArrowButton($"##play{id}", ImGuiDir.Right))
            plugin.Sound.Preview(plugin.Config, code);
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Play it");
    }
}
