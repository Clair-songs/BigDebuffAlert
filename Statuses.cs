using System.Collections.Generic;
using Lumina.Excel.Sheets;

namespace BigDebuffAlert;

/// <summary>Names, icons and kinds of statuses, read once from the game data.</summary>
public static class Statuses
{
    private readonly record struct Info(string Name, uint Icon, bool Harmful);

    private static readonly Dictionary<uint, Info> Cache = new();

    private static Info Get(uint id)
    {
        if (Cache.TryGetValue(id, out var info)) return info;
        var row = Plugin.DataManager.GetExcelSheet<Status>().GetRowOrDefault(id);
        info = row is { } r
            ? new Info(r.Name.ExtractText(), r.Icon, r.StatusCategory == 2)
            : new Info($"Status {id}", 0, false);
        if (string.IsNullOrWhiteSpace(info.Name)) info = info with { Name = $"Status {id}" };
        Cache[id] = info;
        return info;
    }

    public static string Name(uint id) => Get(id).Name;
    public static uint Icon(uint id) => Get(id).Icon;
    /// <summary>True for debuffs (the game's "detrimental" category).</summary>
    public static bool IsHarmful(uint id) => Get(id).Harmful;
}
