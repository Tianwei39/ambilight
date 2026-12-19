using System.Diagnostics;
using AmbilightControl.Models;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace AmbilightControl.Services;

/// <summary>
/// 统一音频采集：WASAPI 系统回环 / 麦克风（未指定设备时优先名称含 EM-01 的录音设备，找不到再退回默认）
/// / 回环与麦克风按时间对齐混合。声道与采样率都取设备实际格式，单声道/立体声都可处理；
/// FFT 分析在 AudioSpectrumAnalyzer 中完成，并按实际采样率换算 bin。
/// </summary>
public sealed class AudioAnalysisService : IDisposable
{
    /// <summary>测量麦克风名字里优先匹配的关键字。</summary>
    public const string PreferredMicrophoneName = "EM-01";

    // 初始容量与异常上限：WASAPI 回调块可能远大于 100ms（如设备卡顿后的 500ms 块），
    // 缓冲区按需增长；超过上限才视为异常并报告原因，而不是常态报错。
    private const int DefaultDecodeFrames = 16384;
    private const int MaxDecodeFrames = 2_000_000;
    private const int DefaultResampleFrames = DefaultDecodeFrames * 4;
    private const int MaxResampleFrames = MaxDecodeFrames * 4;
    private const int DefaultPendingFrames = 65536;
    private const int MaxPendingFrames = 2_000_000;
    private const int MixChunkSamples = 480;

    private readonly object _lifecycleSync = new();
    private readonly object _sourceSync = new();
    private readonly object _mixSync = new();
    private readonly AudioSpectrumAnalyzer _analyzer;
    private readonly List<SourceState> _sources = new();
    private readonly float[] _mixScratch = new float[MixChunkSamples];

    private volatile string _status = "未启动";
    private volatile string _deviceName = "—";
    private volatile int _sampleRate = 48000;
    private volatile int _channels;
    private volatile AudioSourceKind _source = AudioSourceKind.Loopback;
    private volatile string _loopbackDeviceId = string.Empty;
    private volatile string _microphoneDeviceId = string.Empty;
    private bool _mixMode;
    private bool _disposed;

    public AudioAnalysisService(LatencyTracker latency)
    {
        _analyzer = new AudioSpectrumAnalyzer(latency);
        _analyzer.SpectrumUpdated += OnAnalyzerSpectrumUpdated;
    }

    /// <summary>频谱更新（在采集线程触发）。</summary>
    public event EventHandler<AudioSpectrum>? SpectrumUpdated;

    /// <summary>音源：回环 / 麦克风 / 混合。修改后需要 Restart 才生效。</summary>
    public AudioSourceKind Source
    {
        get => _source;
        set => _source = value;
    }

    /// <summary>回环设备 Id；空串表示跟随系统默认播放设备。</summary>
    public string LoopbackDeviceId
    {
        get => _loopbackDeviceId;
        set => _loopbackDeviceId = value ?? string.Empty;
    }

    /// <summary>录音设备 Id；空串表示自动选择（优先名称含 EM-01 的设备，否则系统默认录音设备）。</summary>
    public string MicrophoneDeviceId
    {
        get => _microphoneDeviceId;
        set => _microphoneDeviceId = value ?? string.Empty;
    }

    /// <summary>FFT 点数（512/1024/2048），修改立即生效。</summary>
    public int FftSize
    {
        get => _analyzer.FftSize;
        set => _analyzer.FftSize = value;
    }

    /// <summary>设置总电平显示的平均时长（秒）与参考点（0–1）。</summary>
    public void ConfigureLevel(double averageSeconds, double reference)
        => _analyzer.ConfigureLevel(averageSeconds, reference);

    /// <summary>一次性设置频谱范围/分布/频段数/平滑时间常数，修改立即生效。</summary>
    public void ConfigureSpectrum(
        double minFrequency,
        double maxFrequency,
        SpectrumScale scale,
        int bandCount,
        double attackMs,
        double releaseMs)
        => _analyzer.ConfigureSpectrum(minFrequency, maxFrequency, scale, bandCount, attackMs, releaseMs);

    /// <summary>实际生效的频段数（分辨率不足时可能小于配置值）。</summary>
    public int BandCount => _analyzer.BandCount;

    /// <summary>配置请求的频段数（16/32/64）。</summary>
    public int RequestedBandCount => _analyzer.RequestedBandCount;

    public double MinFrequency => _analyzer.MinFrequency;

    public double MaxFrequency => _analyzer.MaxFrequency;

    public SpectrumScale Scale => _analyzer.Scale;

    public double AttackMs => _analyzer.AttackMs;

    public double ReleaseMs => _analyzer.ReleaseMs;

    /// <summary>当前 FFT 频率分辨率（Hz/bin）。</summary>
    public double BinWidthHz => _analyzer.BinWidthHz;

    /// <summary>当前采样率/FFT 点数下最高可用 bin 的中心频率。</summary>
    public double MaxUsableFrequency => _analyzer.MaxUsableFrequency;

    public double EffectiveMinFrequency => _analyzer.EffectiveMinFrequency;

    public double EffectiveMaxFrequency => _analyzer.EffectiveMaxFrequency;

    public double BeatThreshold
    {
        get => _analyzer.BeatThreshold;
        set => _analyzer.BeatThreshold = value;
    }

    /// <summary>实际分析采样率（混合模式取两路中较高者）。</summary>
    public int SampleRate => _sampleRate;

    /// <summary>采集声道数（混合模式取两路中较高者）。</summary>
    public int Channels => _channels;

    /// <summary>分析流的状态/原因（无设备、无权限、不支持格式等）。</summary>
    public string Status
    {
        get => _status;
        private set => _status = value;
    }

    /// <summary>当前使用的设备友好名（多路用 + 连接）。</summary>
    public string DeviceName => _deviceName;

    public bool IsRunning
    {
        get
        {
            lock (_sourceSync)
            {
                for (int i = 0; i < _sources.Count; i++)
                {
                    if (_sources[i].Active)
                    {
                        return true;
                    }
                }

                return false;
            }
        }
    }

    public double Level => _analyzer.Level;

    /// <summary>压制底噪并平滑过的总电平（0–1）。</summary>
    public double SuppressedLevel => _analyzer.SuppressedLevel;

    /// <summary>FFT 跳步（窗长一半），单位样本。</summary>
    public int FftHopSize => _analyzer.FftSize / 2;

    public void Start()
    {
        lock (_lifecycleSync)
        {
            if (_disposed || IsRunning)
            {
                return;
            }

            StartLocked();
        }
    }

    public void Stop()
    {
        lock (_lifecycleSync)
        {
            StopLocked();
        }
    }

    public void Restart()
    {
        lock (_lifecycleSync)
        {
            if (_disposed)
            {
                return;
            }

            StopLocked();
            StartLocked();
        }
    }

    public bool TryGetSpectrum(out AudioSpectrum? spectrum) => _analyzer.TryGetLatest(out spectrum);

    private void StartLocked()
    {
        StopLocked();

        var started = new List<SourceState>();
        var failures = new List<string>();
        MMDeviceEnumerator? enumerator = null;

        try
        {
            enumerator = new MMDeviceEnumerator();
            foreach (SourceRequest request in BuildRequests())
            {
                SourceState? state;
                try
                {
                    state = CreateSource(enumerator, request);
                }
                catch (Exception ex)
                {
                    failures.Add(request.Label + "不可用：" + ex.Message);
                    continue;
                }

                try
                {
                    state.Capture.StartRecording();
                    state.Active = true;
                    started.Add(state);
                }
                catch (Exception ex)
                {
                    failures.Add(request.Label + "启动失败：" + ex.Message);
                    state.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            failures.Add("音频设备枚举失败：" + ex.Message);
        }
        finally
        {
            enumerator?.Dispose();
        }

        if (started.Count == 0)
        {
            _sampleRate = 0;
            _channels = 0;
            _deviceName = "—";
            Status = "音频采集不可用：" + (failures.Count > 0 ? string.Join("；", failures) : "未找到可用设备");
            return;
        }

        int processingRate = started.Max(s => s.Format.SampleRate);
        _analyzer.ConfigureStream(processingRate);
        _sampleRate = processingRate;
        _channels = started.Max(s => s.Format.Channels);
        _mixMode = started.Count > 1;
        _deviceName = string.Join(" + ", started.Select(s => s.DeviceName));

        lock (_sourceSync)
        {
            _sources.Clear();
            _sources.AddRange(started);
        }

        foreach (SourceState state in started)
        {
            state.Capture.DataAvailable += OnDataAvailable;
            state.Capture.RecordingStopped += OnRecordingStopped;
        }

        string status = $"{string.Join(" + ", started.Select(s => s.Label))}采集中 · {processingRate} Hz · {_channels} ch";
        if (failures.Count > 0)
        {
            status += "（" + string.Join("；", failures) + "）";
        }

        Status = status;
    }

    private void StopLocked()
    {
        List<SourceState> toStop;
        lock (_sourceSync)
        {
            toStop = _sources.ToList();
            _sources.Clear();
        }

        foreach (SourceState state in toStop)
        {
            state.Active = false;
            try
            {
                state.Capture.DataAvailable -= OnDataAvailable;
            }
            catch (Exception)
            {
                // 忽略取消订阅异常。
            }

            try
            {
                state.Capture.RecordingStopped -= OnRecordingStopped;
            }
            catch (Exception)
            {
                // 忽略取消订阅异常。
            }

            try
            {
                state.Capture.StopRecording();
            }
            catch (Exception)
            {
                // 设备已移除时忽略停止异常。
            }

            state.Dispose();
        }

        if (toStop.Count > 0)
        {
            Status = "已停止";
        }

        _mixMode = false;
    }

    private List<SourceRequest> BuildRequests()
    {
        var requests = new List<SourceRequest>();
        switch (Source)
        {
            case AudioSourceKind.Microphone:
                requests.Add(new SourceRequest(DataFlow.Capture, MicrophoneDeviceId, true, "麦克风"));
                break;
            case AudioSourceKind.Mix:
                requests.Add(new SourceRequest(DataFlow.Render, LoopbackDeviceId, false, "回环"));
                requests.Add(new SourceRequest(DataFlow.Capture, MicrophoneDeviceId, true, "麦克风"));
                break;
            default:
                requests.Add(new SourceRequest(DataFlow.Render, LoopbackDeviceId, false, "回环"));
                break;
        }

        return requests;
    }

    private static SourceState CreateSource(MMDeviceEnumerator enumerator, SourceRequest request)
    {
        MMDevice device = ResolveDevice(enumerator, request.Flow, request.DeviceId, request.IsMicrophone);
        string deviceName;
        try
        {
            deviceName = device.FriendlyName;
        }
        catch (Exception)
        {
            deviceName = request.IsMicrophone ? "录音设备" : "播放设备";
        }

        IWaveIn capture;
        try
        {
            capture = request.Flow == DataFlow.Render
                ? new WasapiLoopbackCapture(device)
                : new WasapiCapture(device);
        }
        catch (Exception)
        {
            device.Dispose();
            throw;
        }

        WaveFormat? format = capture.WaveFormat;
        if (format is null || format.SampleRate <= 0 || format.Channels <= 0)
        {
            capture.Dispose();
            throw new InvalidOperationException("无法读取设备音频格式");
        }

        return new SourceState(capture, format, request.IsMicrophone, deviceName, request.Label);
    }

    private static MMDevice ResolveDevice(
        MMDeviceEnumerator enumerator,
        DataFlow flow,
        string deviceId,
        bool preferMeasurementMicrophone)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            MMDevice chosen;
            try
            {
                chosen = enumerator.GetDevice(deviceId);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("找不到所选设备：" + ex.Message);
            }

            DeviceState chosenState;
            try
            {
                chosenState = chosen.State;
            }
            catch (Exception)
            {
                chosenState = DeviceState.NotPresent;
            }

            if (chosenState != DeviceState.Active)
            {
                chosen.Dispose();
                throw new InvalidOperationException("所选设备当前不可用（状态 " + FormatDeviceState(chosenState) + "）");
            }

            return chosen;
        }

        if (flow == DataFlow.Capture && preferMeasurementMicrophone)
        {
            return ResolveDefaultRecordingDevice(enumerator);
        }

        return GetDefaultEndpoint(enumerator, flow);
    }

    /// <summary>
    /// 录音设备自动选择：优先所有状态端点中处于 Active 的 EM-01；
    /// 找到 EM-01 但状态不对时报明状态；找不到时列出全部录音端点再回退默认录音设备。
    /// </summary>
    private static MMDevice ResolveDefaultRecordingDevice(MMDeviceEnumerator enumerator)
    {
        var endpoints = new List<AudioEndpoint>();
        string? enumerateError = null;

        try
        {
            // NAudio 2.2.1 的“全部状态”成员名为 DeviceState.All（= Active|Disabled|NotPresent|Unplugged = 15）。
            MMDeviceCollection collection = enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.All);
            foreach (MMDevice device in collection)
            {
                string name;
                try
                {
                    name = device.FriendlyName;
                }
                catch (Exception)
                {
                    name = "(无法读取设备名)";
                }

                DeviceState? state;
                try
                {
                    state = device.State;
                }
                catch (Exception)
                {
                    state = null;
                }

                endpoints.Add(new AudioEndpoint(device, name, state));
            }
        }
        catch (Exception ex)
        {
            enumerateError = ex.Message;
        }

        // 先找处于 Active 的 EM-01。
        for (int i = 0; i < endpoints.Count; i++)
        {
            AudioEndpoint endpoint = endpoints[i];
            if (MatchesPreferredMicrophone(endpoint.Name) && endpoint.State == DeviceState.Active)
            {
                MMDevice chosen = endpoint.Device;
                endpoints.RemoveAt(i);
                DisposeEndpoints(endpoints);
                return chosen;
            }
        }

        // 找到了 EM-01 但没有一个处于 Active：明确报状态。
        List<AudioEndpoint> matched = endpoints.Where(e => MatchesPreferredMicrophone(e.Name)).ToList();
        if (matched.Count > 0)
        {
            string states = string.Join("；", matched.Select(e => e.Name + ": " + FormatDeviceState(e.State)));
            string list = DescribeEndpoints(endpoints, enumerateError);
            DisposeEndpoints(endpoints);
            throw new InvalidOperationException(
                $"找到 EM-01，但设备未启用/未插入（状态 {states}）。当前录音端点：{list}");
        }

        // 没有 EM-01：回退到系统默认录音设备；没有默认设备时给出可操作的提示。
        MMDevice? fallback = null;
        Exception? defaultError = null;
        try
        {
            fallback = enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia);
        }
        catch (Exception ex)
        {
            defaultError = ex;
        }

        if (fallback is not null)
        {
            DisposeEndpoints(endpoints);
            return fallback;
        }

        string endpointList = DescribeEndpoints(endpoints, enumerateError);
        DisposeEndpoints(endpoints);
        string message =
            "未找到默认录音设备。请检查 Windows“声音 → 输入”是否有已启用并设为默认的设备，以及“设置 → 隐私和安全性 → 麦克风”是否允许桌面应用访问。" +
            $"当前录音端点：{endpointList}";
        if (defaultError is not null)
        {
            message += "；系统返回：" + defaultError.Message;
        }

        throw new InvalidOperationException(message, defaultError);
    }

    private static MMDevice GetDefaultEndpoint(MMDeviceEnumerator enumerator, DataFlow flow)
    {
        try
        {
            return enumerator.GetDefaultAudioEndpoint(flow, Role.Multimedia);
        }
        catch (Exception ex)
        {
            string kind = flow == DataFlow.Capture ? "录音" : "播放";
            string hint = flow == DataFlow.Capture
                ? "请检查 Windows“声音 → 输入”设备以及“隐私 → 麦克风”权限"
                : "请检查 Windows“声音 → 输出”设备是否已启用";
            throw new InvalidOperationException($"未找到默认{kind}设备。{hint}。系统返回：{ex.Message}", ex);
        }
    }

    private static bool MatchesPreferredMicrophone(string name)
        => !string.IsNullOrEmpty(name)
           && name.Contains(PreferredMicrophoneName, StringComparison.OrdinalIgnoreCase);

    private static string DescribeEndpoints(List<AudioEndpoint> endpoints, string? enumerateError)
    {
        if (endpoints.Count == 0)
        {
            return enumerateError is null ? "（无）" : "（枚举失败：" + enumerateError + "）";
        }

        return string.Join("；", endpoints.Select(e => e.Name + ": " + FormatDeviceState(e.State)));
    }

    private static string FormatDeviceState(DeviceState? state)
    {
        if (state is null)
        {
            return "Unknown（状态未知）";
        }

        return state.Value switch
        {
            DeviceState.Active => "Active（已启用）",
            DeviceState.Disabled => "Disabled（已禁用）",
            DeviceState.Unplugged => "Unplugged（未插入）",
            DeviceState.NotPresent => "NotPresent（不存在）",
            _ => state.Value.ToString(),
        };
    }

    private static void DisposeEndpoints(List<AudioEndpoint> endpoints)
    {
        for (int i = 0; i < endpoints.Count; i++)
        {
            try
            {
                endpoints[i].Device.Dispose();
            }
            catch (Exception)
            {
                // 忽略释放异常。
            }
        }

        endpoints.Clear();
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (sender is not IWaveIn capture)
        {
            return;
        }

        SourceState? state = FindSource(capture);
        if (state is null || !state.Active)
        {
            return;
        }

        long t1 = Stopwatch.GetTimestamp();
        int blockAlign = state.Format.BlockAlign;
        int frames = blockAlign > 0 ? e.BytesRecorded / blockAlign : 0;
        if (frames <= 0)
        {
            return;
        }

        // 每个 SourceState 的 Mono/Resample/Pending 只在该音源自己的回调线程使用；
        // 这里仍用 per-source 锁包住解码+消费过程，避免未来采集实现重入时踩缓冲区。
        lock (state.BufferSync)
        {
            if (frames > MaxDecodeFrames)
            {
                Status = $"{state.Label}音频回调块异常过大：{frames} 帧（{e.BytesRecorded} 字节）超过上限 {MaxDecodeFrames} 帧，已丢弃本块";
                return;
            }

            if (state.Mono.Length < frames)
            {
                state.Mono = new float[GrowCapacity(state.Mono.Length, frames, MaxDecodeFrames)];
            }

            if (!AudioSampleConverter.TryConvertToMono(e.Buffer, e.BytesRecorded, state.Format, state.Mono, out int count, out string? error))
            {
                if (error is not null)
                {
                    Status = error;
                }

                return;
            }

            if (count <= 0)
            {
                return;
            }

            if (!_mixMode)
            {
                _analyzer.Push(state.Mono.AsSpan(0, count), t1);
                return;
            }

            MixAndPush(state, count);
        }
    }

    private SourceState? FindSource(IWaveIn capture)
    {
        lock (_sourceSync)
        {
            for (int i = 0; i < _sources.Count; i++)
            {
                if (ReferenceEquals(_sources[i].Capture, capture))
                {
                    return _sources[i];
                }
            }
        }

        return null;
    }

    private void MixAndPush(SourceState state, int count)
    {
        lock (_mixSync)
        {
            ReadOnlySpan<float> samples = state.Mono.AsSpan(0, count);
            if (state.Format.SampleRate != _sampleRate)
            {
                int resampled = ResampleSource(state, count);
                if (resampled <= 0)
                {
                    return;
                }

                samples = state.Resample.AsSpan(0, resampled);
            }

            AppendPending(state, samples);

            while (true)
            {
                List<SourceState> mixSources = GetActiveSources();
                if (mixSources.Count == 0)
                {
                    break;
                }

                bool ready = true;
                for (int i = 0; i < mixSources.Count; i++)
                {
                    if (mixSources[i].PendingCount < MixChunkSamples)
                    {
                        ready = false;
                        break;
                    }
                }

                if (!ready)
                {
                    break;
                }

                for (int i = 0; i < MixChunkSamples; i++)
                {
                    float sum = 0;
                    for (int s = 0; s < mixSources.Count; s++)
                    {
                        sum += mixSources[s].Pending[i];
                    }

                    _mixScratch[i] = Math.Clamp(sum / mixSources.Count, -1f, 1f);
                }

                for (int s = 0; s < mixSources.Count; s++)
                {
                    ConsumePending(mixSources[s], MixChunkSamples);
                }

                // 混合模式下 T1 取“两路数据都到齐、可以进入分析”的时刻。
                _analyzer.Push(_mixScratch.AsSpan(0, MixChunkSamples), Stopwatch.GetTimestamp());
            }
        }
    }

    private List<SourceState> GetActiveSources()
    {
        var result = new List<SourceState>(_sources.Count);
        lock (_sourceSync)
        {
            for (int i = 0; i < _sources.Count; i++)
            {
                if (_sources[i].Active)
                {
                    result.Add(_sources[i]);
                }
            }
        }

        return result;
    }

    private int ResampleSource(SourceState state, int count)
    {
        double step = (double)state.Format.SampleRate / _sampleRate;
        if (step <= 0)
        {
            return 0;
        }

        long requiredLong = (long)Math.Ceiling(count / step) + 2;
        if (requiredLong > MaxResampleFrames)
        {
            state.ResamplePhase = 0;
            state.ResampleLast = 0;
            Status = $"{state.Label}重采样缓冲超限：本块需要约 {requiredLong} 帧，超过上限 {MaxResampleFrames}，已丢弃本块";
            return 0;
        }

        int required = (int)requiredLong;
        if (state.Resample.Length < required)
        {
            state.Resample = new float[GrowCapacity(state.Resample.Length, required, MaxResampleFrames)];
        }

        int written = 0;
        double position = state.ResamplePhase;
        while (position < count && written < state.Resample.Length)
        {
            int index = (int)position;
            double fraction = position - index;
            float a = index == 0 ? state.ResampleLast : state.Mono[index - 1];
            float b = state.Mono[index];
            state.Resample[written++] = (float)(a + ((b - a) * fraction));
            position += step;
        }

        state.ResamplePhase = position - count;
        state.ResampleLast = state.Mono[count - 1];
        return written;
    }

    private void AppendPending(SourceState state, ReadOnlySpan<float> samples)
    {
        int count = samples.Length;
        if (count == 0)
        {
            return;
        }

        if (count > MaxPendingFrames)
        {
            samples = samples.Slice(count - MaxPendingFrames);
            count = samples.Length;
            state.PendingCount = 0;
            Status = $"{state.Label}混合缓冲超限：本块超过上限 {MaxPendingFrames} 帧，已只保留最新数据";
        }

        long required = (long)state.PendingCount + count;
        if (required > MaxPendingFrames)
        {
            int drop = (int)(required - MaxPendingFrames);
            int keep = Math.Max(0, state.PendingCount - drop);
            if (keep > 0)
            {
                Array.Copy(state.Pending, drop, state.Pending, 0, keep);
            }

            state.PendingCount = keep;
            Status = $"{state.Label}混合缓冲超限：超过上限 {MaxPendingFrames} 帧，已丢弃最旧数据";
            required = (long)state.PendingCount + count;
        }

        if (state.Pending.Length < required)
        {
            state.Pending = new float[GrowCapacity(state.Pending.Length, (int)required, MaxPendingFrames)];
        }

        samples.CopyTo(state.Pending.AsSpan(state.PendingCount, count));
        state.PendingCount += count;
    }

    private static int GrowCapacity(int current, int required, int maximum)
    {
        long target = Math.Max((long)required, (long)current * 2);
        if (target > maximum)
        {
            target = maximum;
        }

        return (int)target;
    }

    private static void ConsumePending(SourceState state, int count)
    {
        int remaining = state.PendingCount - count;
        if (remaining > 0)
        {
            Array.Copy(state.Pending, count, state.Pending, 0, remaining);
        }

        state.PendingCount = Math.Max(0, remaining);
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (sender is not IWaveIn capture)
        {
            return;
        }

        SourceState? state;
        lock (_sourceSync)
        {
            state = null;
            for (int i = 0; i < _sources.Count; i++)
            {
                if (ReferenceEquals(_sources[i].Capture, capture))
                {
                    state = _sources[i];
                    break;
                }
            }

            if (state is null)
            {
                return;
            }

            state.Active = false;
            _sources.Remove(state);
        }

        if (e.Exception is not null)
        {
            Status = state.Label + "采集中断：" + e.Exception.Message;
        }
        else
        {
            bool any;
            lock (_sourceSync)
            {
                any = _sources.Count > 0;
            }

            Status = any ? state.Label + "已停止，其他音源仍在采集" : "音频采集已停止";
        }

        // 不在采集线程的 Stopped 回调里直接 Dispose，避免自等待。
        ThreadPool.QueueUserWorkItem(_ => state.Dispose());
    }

    private void OnAnalyzerSpectrumUpdated(object? sender, AudioSpectrum spectrum)
        => SpectrumUpdated?.Invoke(this, spectrum);

    public void Dispose()
    {
        lock (_lifecycleSync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            StopLocked();
            _analyzer.SpectrumUpdated -= OnAnalyzerSpectrumUpdated;
        }
    }

    private readonly record struct SourceRequest(DataFlow Flow, string DeviceId, bool IsMicrophone, string Label);

    private sealed record AudioEndpoint(MMDevice Device, string Name, DeviceState? State);

    private sealed class SourceState : IDisposable
    {
        private int _disposed;

        public SourceState(IWaveIn capture, WaveFormat format, bool isMicrophone, string deviceName, string label)
        {
            Capture = capture;
            Format = format;
            IsMicrophone = isMicrophone;
            DeviceName = deviceName;
            Label = label;
        }

        public IWaveIn Capture { get; }

        public WaveFormat Format { get; }

        public bool IsMicrophone { get; }

        public string DeviceName { get; }

        public string Label { get; }

        /// <summary>保护本音源回调缓冲区（Mono/Resample/Pending）的锁。</summary>
        public object BufferSync { get; } = new();

        public float[] Mono { get; set; } = new float[DefaultDecodeFrames];

        public float[] Resample { get; set; } = new float[DefaultResampleFrames];

        public float[] Pending { get; set; } = new float[DefaultPendingFrames];

        public int PendingCount { get; set; }

        public double ResamplePhase { get; set; }

        public float ResampleLast { get; set; }

        public volatile bool Active;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                Capture.Dispose();
            }
            catch (Exception)
            {
                // 忽略释放异常。
            }
        }
    }
}
