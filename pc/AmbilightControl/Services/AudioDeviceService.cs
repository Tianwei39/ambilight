using AmbilightControl.Models;
using NAudio.CoreAudioApi;

namespace AmbilightControl.Services;

/// <summary>枚举本机活动的音频端点（播放设备 / 录音设备），失败时返回空列表和原因。</summary>
public static class AudioDeviceService
{
    public static IReadOnlyList<AudioDeviceOption> GetPlaybackDevices(out string? error)
        => Enumerate(DataFlow.Render, out error);

    public static IReadOnlyList<AudioDeviceOption> GetRecordingDevices(out string? error)
        => Enumerate(DataFlow.Capture, out error);

    private static IReadOnlyList<AudioDeviceOption> Enumerate(DataFlow flow, out string? error)
    {
        error = null;
        var devices = new List<AudioDeviceOption>();

        try
        {
            using var enumerator = new MMDeviceEnumerator();
            MMDeviceCollection collection = enumerator.EnumerateAudioEndPoints(flow, DeviceState.Active);
            foreach (MMDevice device in collection)
            {
                try
                {
                    string name = device.FriendlyName;
                    string id = device.ID;
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        devices.Add(new AudioDeviceOption(id, name));
                    }
                }
                catch (Exception)
                {
                    // 单个设备读取失败不影响其他设备。
                }
                finally
                {
                    device.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        return devices;
    }
}
