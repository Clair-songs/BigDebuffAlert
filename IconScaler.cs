using System;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace BigDebuffAlert;

/// <summary>
/// Makes the first status icons on the target bar bigger. The game always lists your own
/// statuses first, so scaling the first N icons (N = how many are yours) scales exactly yours.
/// </summary>
public sealed unsafe class IconScaler : IDisposable
{
    private const int SlotsPerRow = 15;
    private const int SlotWidth = 25;
    private const int RowHeight = 41;

    /// <summary>Where the status icon nodes sit in a target bar addon's node list.</summary>
    private readonly record struct Frame(string Addon, int MinNodes, int FirstSlot, int SecondRowFirstSlot, int Root);

    // The node lists hold the slots back to front: FirstSlot is the leftmost icon of the first row.
    private static readonly Frame[] Frames =
    {
        new("_TargetInfoBuffDebuff", 32, 31, 16, 1), // the separate status frame ("split" target bar)
        new("_TargetInfo", 53, 32, 17, 2),           // the merged target bar
    };

    private int appliedCount = -1;
    private float appliedScale = -1f;
    private DateTime nextRefresh = DateTime.MinValue;

    public void Update(Configuration config, bool blockedByOtherPlugin)
    {
        // BigPlayerDebuffs owns the target bar while it runs: don't touch it, and redo ours once it's gone.
        if (blockedByOtherPlugin)
        {
            appliedCount = -1;
            return;
        }

        var scale = config.ScaleIcons ? Math.Clamp(config.IconScale, 1f, 3f) : 1f;
        var count = scale > 1f ? CountOwnIcons() : 0;

        // Apply on change, and once a second in case the game rebuilt the frame (HUD layout change, zoning).
        var now = DateTime.UtcNow;
        if (count == appliedCount && Math.Abs(scale - appliedScale) < 0.001f && now < nextRefresh)
            return;
        // Nothing of ours is scaled and nothing needs to be: leave the game's layout alone.
        if (count == 0 && appliedCount == 0)
            return;

        if (Apply(count, scale))
        {
            appliedCount = count;
            appliedScale = scale;
        }
        nextRefresh = now.AddSeconds(1);
    }

    public void Dispose() => Apply(0, 1f);

    private static int CountOwnIcons()
    {
        if (Plugin.TargetManager.Target is not Dalamud.Game.ClientState.Objects.Types.IBattleChara target)
            return 0;

        var me = Plugin.PlayerState.EntityId;
        if (me == 0) return 0;

        var count = 0;
        foreach (var status in target.StatusList)
        {
            if (status.StatusId == 0 || status.SourceId != me) continue;
            // Statuses without an icon aren't drawn on the bar.
            if (Statuses.Icon(status.StatusId) == 0) continue;
            count++;
        }
        return Math.Min(count, SlotsPerRow);
    }

    /// <returns>false when no target bar is loaded yet (then it tries again next time).</returns>
    private static bool Apply(int ownCount, float scale)
    {
        var any = false;
        foreach (var frame in Frames)
        {
            var addon = (AtkUnitBase*)Plugin.GameGui.GetAddonByName(frame.Addon, 1).Address;
            if (addon == null) continue;
            ref var uld = ref addon->UldManager;
            if (uld.NodeList == null || uld.NodeListCount < frame.MinNodes) continue;

            var lift = ownCount > 0 ? -(int)Math.Round(RowHeight * (scale - 1f) * 0.22f) : 0;
            var extraWidth = (int)Math.Round(SlotWidth * (scale - 1f));
            var x = 0;
            for (var i = 0; i < SlotsPerRow; i++)
            {
                var node = uld.NodeList[frame.FirstSlot - i];
                if (node == null) continue;
                var mine = i < ownCount;
                node->ScaleX = mine ? scale : 1f;
                node->ScaleY = mine ? scale : 1f;
                node->X = x;
                node->Y = mine ? lift : 0;
                node->DrawFlags |= 0x1;
                x += SlotWidth + (mine ? extraWidth : 0);
            }

            // Push the second row down so the bigger icons don't cover it.
            var secondRowY = ownCount > 0 ? (int)Math.Round(RowHeight * scale) + lift : RowHeight;
            for (var i = 0; i < SlotsPerRow; i++)
            {
                var node = uld.NodeList[frame.SecondRowFirstSlot - i];
                if (node == null) continue;
                node->Y = secondRowY;
                node->DrawFlags |= 0x1;
            }

            // Ask the frame to recalculate its children's sizes.
            var root = uld.NodeList[frame.Root];
            if (root != null) root->DrawFlags |= 0x4 | 0x1;
            any = true;
        }
        return any;
    }
}
