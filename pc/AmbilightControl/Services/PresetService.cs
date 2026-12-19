using AmbilightControl.Models;

namespace AmbilightControl.Services;

/// <summary>
/// 页面参数预设：每个页面 5 个槽（名字 + 参数快照）。
/// 选中某个槽 → 应用它的参数；改参数 → 写回当前槽；可改名、可设为默认。
/// </summary>
public sealed class PresetService
{
    public const int SlotCount = 5;

    private readonly AppHost _host;

    public PresetService(AppHost host)
    {
        _host = host;
    }

    /// <summary>页面第一次打开时补齐 5 个槽（用当前参数做初始值）。</summary>
    public void Ensure(string pageId, Func<Dictionary<string, double>> capture)
    {
        AppConfig config = _host.Config;
        if (config.Presets.TryGetValue(pageId, out List<PresetEntry>? items) && items.Count == SlotCount)
        {
            return;
        }

        Dictionary<string, double> defaults = capture();
        items = new List<PresetEntry>();
        for (int i = 0; i < SlotCount; i++)
        {
            items.Add(new PresetEntry { Name = $"预设 {i + 1}", Values = new Dictionary<string, double>(defaults) });
        }

        config.Presets[pageId] = items;
        config.PresetActive[pageId] = 0;
        config.PresetDefault[pageId] = 0;
        _host.ScheduleSave();
    }

    public IReadOnlyList<PresetEntry> Items(string pageId)
        => _host.Config.Presets.TryGetValue(pageId, out List<PresetEntry>? items) ? items : Array.Empty<PresetEntry>();

    public int ActiveIndex(string pageId)
        => _host.Config.PresetActive.TryGetValue(pageId, out int index) ? Math.Clamp(index, 0, SlotCount - 1) : 0;

    public int DefaultIndex(string pageId)
        => _host.Config.PresetDefault.TryGetValue(pageId, out int index) ? Math.Clamp(index, 0, SlotCount - 1) : 0;

    public void SetActiveIndex(string pageId, int index)
    {
        _host.Config.PresetActive[pageId] = Math.Clamp(index, 0, SlotCount - 1);
        _host.ScheduleSave();
    }

    public void SetDefaultIndex(string pageId, int index)
    {
        _host.Config.PresetDefault[pageId] = Math.Clamp(index, 0, SlotCount - 1);
        _host.ScheduleSave();
    }

    public void Rename(string pageId, int index, string name)
    {
        IReadOnlyList<PresetEntry> items = Items(pageId);
        if (index >= 0 && index < items.Count)
        {
            items[index].Name = string.IsNullOrWhiteSpace(name) ? $"预设 {index + 1}" : name.Trim();
            _host.ScheduleSave();
        }
    }

    /// <summary>把当前参数写进某个槽。</summary>
    public void Store(string pageId, int index, Dictionary<string, double> values)
    {
        IReadOnlyList<PresetEntry> items = Items(pageId);
        if (index >= 0 && index < items.Count)
        {
            items[index].Values = new Dictionary<string, double>(values);
            _host.ScheduleSave();
        }
    }

    public Dictionary<string, double> Load(string pageId, int index)
    {
        IReadOnlyList<PresetEntry> items = Items(pageId);
        if (index >= 0 && index < items.Count)
        {
            return new Dictionary<string, double>(items[index].Values);
        }

        return new Dictionary<string, double>();
    }
}
