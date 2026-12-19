namespace AmbilightControl.Models;

/// <summary>声音设备下拉框的一项：Id 为空表示“系统默认/自动选择”。</summary>
public sealed class AudioDeviceOption
{
    public AudioDeviceOption(string id, string name)
    {
        Id = id ?? string.Empty;
        Name = string.IsNullOrWhiteSpace(name) ? "未命名音频设备" : name;
    }

    /// <summary>设备的 MMDevice.Id；空串表示跟随系统默认设备。</summary>
    public string Id { get; }

    public string Name { get; }

    public override string ToString() => Name;
}
