namespace AmbilightControl.Models;

/// <summary>一个页面预设：名字 + 该页参数的数值快照。</summary>
public sealed class PresetEntry
{
    public string Name { get; set; } = string.Empty;

    /// <summary>参数名 → 数值（布尔用 0/1）。</summary>
    public Dictionary<string, double> Values { get; set; } = new();
}
