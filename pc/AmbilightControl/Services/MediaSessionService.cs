using Windows.Media;
using Windows.Media.Control;

namespace AmbilightControl.Services;

/// <summary>
/// 系统媒体状态（GSMTC / 全局媒体传输控制）：读当前有哪些播放器在放东西、放的是视频还是音乐。
/// 供自动模式判定：视频 → 屏幕取色；音乐 → 频谱；都没有 → 麦克风电平。
/// 系统不支持或没有会话时 Available=false，自动模式退回画面变化/回环电平的阈值判定。
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private Timer? _timer;
    private bool _disposed;
    private int _polling;

    /// <summary>GSMTC 是否可用（拿到 manager）。</summary>
    public bool Available => _manager is not null;

    /// <summary>有播放中的视频（PlaybackType = Video）。</summary>
    public bool IsVideoPlaying { get; private set; }

    /// <summary>有播放中的音频（PlaybackType = Music 或未标注类型）。</summary>
    public bool IsMusicPlaying { get; private set; }

    /// <summary>当前在放的应用名 + 标题，供界面显示。</summary>
    public string NowPlaying { get; private set; } = string.Empty;

    public async void Start()
    {
        if (_manager is not null || _disposed)
        {
            return;
        }

        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _timer = new Timer(_ => _ = PollAsync(), null, 0, 1000);
        }
        catch (Exception)
        {
            _manager = null;
        }
    }

    private async Task PollAsync()
    {
        if (_manager is null || _disposed)
        {
            return;
        }

        if (Interlocked.Exchange(ref _polling, 1) != 0)
        {
            return;
        }

        try
        {
            bool video = false;
            bool music = false;
            string now = string.Empty;

            foreach (GlobalSystemMediaTransportControlsSession session in _manager.GetSessions())
            {
                GlobalSystemMediaTransportControlsSessionPlaybackInfo info = session.GetPlaybackInfo();
                if (info.PlaybackStatus != GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
                {
                    continue;
                }

                MediaPlaybackType? type = null;
                string title = string.Empty;
                try
                {
                    GlobalSystemMediaTransportControlsSessionMediaProperties props = await session.TryGetMediaPropertiesAsync();
                    type = props.PlaybackType;
                    title = props.Title ?? string.Empty;
                }
                catch (Exception)
                {
                }

                if (type == MediaPlaybackType.Video)
                {
                    video = true;
                }
                else
                {
                    music = true;
                }

                now = string.IsNullOrEmpty(title) ? session.SourceAppUserModelId : $"{session.SourceAppUserModelId} · {title}";
            }

            IsVideoPlaying = video;
            IsMusicPlaying = music;
            NowPlaying = now;
        }
        catch (Exception)
        {
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer?.Dispose();
        _timer = null;
        _manager = null;
    }
}
