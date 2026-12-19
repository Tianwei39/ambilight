using System.Collections.ObjectModel;
using AmbilightControl.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AmbilightControl.ViewModels;

/// <summary>页面顶部的预设条：下拉选 5 个槽之一、可改名、可设为默认。</summary>
public partial class PresetViewModel : ObservableObject
{
    private readonly AppHost _host;
    private readonly string _pageId;
    private readonly Func<Dictionary<string, double>> _capture;
    private readonly Action<Dictionary<string, double>> _apply;
    private bool _loading = true;

    public PresetViewModel(
        AppHost host,
        string pageId,
        Func<Dictionary<string, double>> capture,
        Action<Dictionary<string, double>> apply)
    {
        _host = host;
        _pageId = pageId;
        _capture = capture;
        _apply = apply;

        host.Presets.Ensure(pageId, capture);
        ReloadNames();

        int index = Math.Clamp(host.Presets.ActiveIndex(pageId), 0, Names.Count - 1);
        _index = index;
        _name = Names[index];
        _isDefault = host.Presets.DefaultIndex(pageId) == index;
        _defaultText = _isDefault ? "默认" : string.Empty;
        _loading = false;
    }

    public ObservableCollection<string> Names { get; } = new();

    [ObservableProperty]
    private int _index;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private bool _isDefault;

    [ObservableProperty]
    private string _defaultText = string.Empty;

    /// <summary>把当前参数写进当前槽（页面参数一变就调）。</summary>
    public void Store()
    {
        if (_loading)
        {
            return;
        }

        _host.Presets.Store(_pageId, _index, _capture());
    }

    /// <summary>外部改完配置后（比如重新加载配置）刷新名字与选中状态。</summary>
    public void Reload()
    {
        _loading = true;
        try
        {
            ReloadNames();
            _name = Names.Count > _index ? Names[_index] : string.Empty;
            _isDefault = _host.Presets.DefaultIndex(_pageId) == _index;
            _defaultText = _isDefault ? "默认" : string.Empty;
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnIndexChanged(int value)
    {
        if (_loading || value < 0 || value >= Names.Count)
        {
            return;
        }

        _loading = true;
        try
        {
            _host.Presets.SetActiveIndex(_pageId, value);
            _apply(_host.Presets.Load(_pageId, value));
            _name = Names[value];
            _isDefault = _host.Presets.DefaultIndex(_pageId) == value;
            _defaultText = _isDefault ? "默认" : string.Empty;
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnNameChanged(string value)
    {
        if (_loading || _index < 0 || _index >= Names.Count)
        {
            return;
        }

        _host.Presets.Rename(_pageId, _index, value);
        string display = string.IsNullOrWhiteSpace(value) ? $"预设 {_index + 1}" : value.Trim();
        _loading = true;
        try
        {
            Names[_index] = display;
        }
        finally
        {
            _loading = false;
        }
    }

    [RelayCommand]
    private void SetDefault()
    {
        _host.Presets.SetDefaultIndex(_pageId, _index);
        IsDefault = true;
        DefaultText = "默认";
    }

    partial void OnIsDefaultChanged(bool value)
    {
        DefaultText = value ? "默认" : string.Empty;
    }

    private void ReloadNames()
    {
        Names.Clear();
        foreach (var item in _host.Presets.Items(_pageId))
        {
            Names.Add(item.Name);
        }
    }
}
