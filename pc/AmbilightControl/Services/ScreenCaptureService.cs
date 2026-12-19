using System.Diagnostics;
using SharpGen.Runtime;
using AmbilightControl.Models;
using Vortice.D3DCompiler;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace AmbilightControl.Services;

/// <summary>一帧屏幕取色结果。</summary>
public sealed class ScreenFrameEventArgs : EventArgs
{
    public ScreenFrameEventArgs(ColorFrame frame, int width, int height)
    {
        Frame = frame;
        DesktopWidth = width;
        DesktopHeight = height;
    }

    public ColorFrame Frame { get; }

    public int DesktopWidth { get; }

    public int DesktopHeight { get; }
}

/// <summary>
/// DXGI Desktop Duplication 屏幕采样：
/// 抓取主显示器 → GPU 着色器降采样到 160×90 → CPU 读回 → 按灯珠布局取平均色。
/// </summary>
public sealed class ScreenCaptureService : IDisposable
{
    private const int TargetWidth = LedSampler.SampleWidth;
    private const int TargetHeight = LedSampler.SampleHeight;

    private static readonly string ShaderSource = """
        struct VSOutput
        {
            float4 Position : SV_Position;
            float2 Uv : TEXCOORD0;
        };

        VSOutput VSMain(uint vertexId : SV_VertexID)
        {
            // Fullscreen triangle, no vertex buffer needed.
            float2 uv = float2((vertexId << 1) & 2, vertexId & 2);
            VSOutput output;
            output.Position = float4(uv * float2(2.0, -2.0) + float2(-1.0, 1.0), 0.0, 1.0);
            output.Uv = uv;
            return output;
        }

        Texture2D<float4> SourceTexture : register(t0);
        SamplerState SourceSampler : register(s0);

        float4 PSMain(VSOutput input) : SV_Target
        {
            // 8x8 box average over the source footprint to reduce downscale shimmer.
            float2 dx = ddx(input.Uv);
            float2 dy = ddy(input.Uv);
            float3 color = float3(0.0, 0.0, 0.0);

            [unroll]
            for (int y = 0; y < 8; y++)
            {
                [unroll]
                for (int x = 0; x < 8; x++)
                {
                    float2 offset = (float2(x, y) + 0.5) / 8.0 - 0.5;
                    color += SourceTexture.SampleLevel(SourceSampler, input.Uv + offset.x * dx + offset.y * dy, 0).rgb;
                }
            }

            return float4(color / 64.0, 1.0);
        }
        """;

    private static readonly Viewport[] Viewport = { new(0, 0, TargetWidth, TargetHeight, 0, 1) };

    private readonly object _dataLock = new();
    private readonly byte[] _bgra = new byte[TargetWidth * TargetHeight * 4];
    private readonly byte[] _bgraPrev = new byte[TargetWidth * TargetHeight * 4];
    private readonly byte[] _preview = new byte[TargetWidth * TargetHeight * 4];
    private double _motionScore;

    private CancellationTokenSource? _cancellation;
    private Thread? _thread;
    private volatile bool _running;
    private volatile string _status = "未启动";
    private string? _lastError;

    private ID3D11Device? _device;
    private ID3D11DeviceContext? _context;
    private ID3D11VertexShader? _vertexShader;
    private ID3D11PixelShader? _pixelShader;
    private ID3D11SamplerState? _sampler;
    private ID3D11Texture2D? _target;
    private ID3D11Texture2D? _staging;
    private ID3D11ShaderResourceView? _targetView;
    private ID3D11RenderTargetView? _renderTargetView;
    private IDXGIOutputDuplication? _duplication;

    private ColorFrame? _latest;
    private bool _hasFrame;
    private int _desktopWidth;
    private int _desktopHeight;
    private double _captureFps;

    public event EventHandler<ScreenFrameEventArgs>? FrameReady;

    public string Status
    {
        get => _status;
        private set => _status = value;
    }

    public bool IsRunning => _running;

    public bool HasFrame
    {
        get
        {
            lock (_dataLock)
            {
                return _hasFrame;
            }
        }
    }

    public int DesktopWidth
    {
        get
        {
            lock (_dataLock)
            {
                return _desktopWidth;
            }
        }
    }

    public int DesktopHeight
    {
        get
        {
            lock (_dataLock)
            {
                return _desktopHeight;
            }
        }
    }

    /// <summary>画面变化强度 0–1（与上一帧的平均绝对差），自动模式用来判断“在放视频”。</summary>
    public double MotionScore
    {
        get
        {
            lock (_dataLock)
            {
                return _motionScore;
            }
        }
    }

    public double CaptureFps
    {
        get
        {
            lock (_dataLock)
            {
                return _captureFps;
            }
        }
    }

    /// <summary>上下采样带厚度（占屏幕高度）。</summary>
    public double HorizontalBandRatio { get; set; } = 0.075;

    /// <summary>左右采样带厚度（占屏幕宽度）。</summary>
    public double VerticalBandRatio { get; set; } = 0.075;

    /// <summary>上下黑边跳过比例（占屏幕高度）。</summary>
    public double BandInset { get; set; } = 0.0;

    public string? LastError => _lastError;

    public void Start()
    {
        if (_running)
        {
            return;
        }

        _cancellation = new CancellationTokenSource();
        _running = true;
        _thread = new Thread(CaptureLoop)
        {
            IsBackground = true,
            Name = "DXGI Screen Capture",
        };
        _thread.Start();
    }

    public void Stop()
    {
        if (!_running)
        {
            return;
        }

        _running = false;
        _cancellation?.Cancel();
        _thread?.Join(2000);
        _thread = null;
        _cancellation?.Dispose();
        _cancellation = null;
        DisposeGraphics();
        Status = "已停止";
    }

    public bool TryGetLatestFrame(out ColorFrame? frame)
    {
        lock (_dataLock)
        {
            frame = _latest?.Clone();
            return frame is not null;
        }
    }

    public bool TryCopyPreview(Span<byte> destination)
    {
        lock (_dataLock)
        {
            if (!_hasFrame || destination.Length < _preview.Length)
            {
                return false;
            }

            _preview.CopyTo(destination);
            return true;
        }
    }

    private void CaptureLoop()
    {
        CancellationToken token = _cancellation?.Token ?? CancellationToken.None;
        var frame = new ColorFrame();
        var fpsClock = Stopwatch.StartNew();
        long frames = 0;

        while (!token.IsCancellationRequested)
        {
            if (_duplication is null)
            {
                try
                {
                    InitializeGraphics();
                    Status = $"正在捕获 {_desktopWidth}×{_desktopHeight}";
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    Status = "屏幕捕获不可用：" + ex.Message;
                    Thread.Sleep(2000);
                    continue;
                }
            }

            bool acquired = false;
            try
            {
                Result result = _duplication!.AcquireNextFrame(50, out _, out IDXGIResource resource);
                if (result.Code == Vortice.DXGI.ResultCode.WaitTimeout.Code)
                {
                    lock (_dataLock)
                    {
                        _motionScore = 0.0;
                    }

                    continue;
                }

                if (result.Failure)
                {
                    if (result.Code == Vortice.DXGI.ResultCode.AccessLost.Code)
                    {
                        Reinitialize("桌面会话切换，正在重新初始化");
                    }
                    else
                    {
                        Reinitialize("捕获失败：0x" + result.Code.ToString("X8"));
                    }

                    continue;
                }

                acquired = true;
                try
                {
                    using ID3D11Texture2D texture = resource.QueryInterface<ID3D11Texture2D>();
                    ProcessFrame(texture, frame);
                }
                finally
                {
                    resource.Dispose();
                }

                lock (_dataLock)
                {
                    _latest = frame.Clone();
                    _hasFrame = true;
                    _bgra.CopyTo(_preview, 0);
                }

                frames++;
                double elapsed = fpsClock.Elapsed.TotalSeconds;
                if (elapsed >= 1.0)
                {
                    lock (_dataLock)
                    {
                        _captureFps = frames / elapsed;
                    }

                    frames = 0;
                    fpsClock.Restart();
                }

                FrameReady?.Invoke(this, new ScreenFrameEventArgs(frame.Clone(), DesktopWidth, DesktopHeight));
            }
            catch (Exception ex)
            {
                _lastError = ex.Message;
                Status = "捕获异常：" + ex.Message;
                Reinitialize("捕获异常，重建桌面复制");
                Thread.Sleep(300);
            }
            finally
            {
                if (acquired)
                {
                    try
                    {
                        _duplication?.ReleaseFrame();
                    }
                    catch (Exception)
                    {
                        // 帧已经被系统回收时忽略。
                    }
                }
            }
        }
    }

    private void ProcessFrame(ID3D11Texture2D texture, ColorFrame frame)
    {
        ID3D11Device device = _device!;
        ID3D11DeviceContext context = _context!;

        using ID3D11ShaderResourceView sourceView = device.CreateShaderResourceView(texture, null);

        context.OMSetRenderTargets(_renderTargetView!, null);
        context.RSSetViewports(Viewport);
        context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        context.VSSetShader(_vertexShader);
        context.PSSetShader(_pixelShader);
        context.PSSetShaderResources(0, new[] { sourceView });
        context.PSSetSamplers(0, new[] { _sampler! });
        context.Draw(3, 0);

        context.CopyResource(_staging, _target);
        MappedSubresource mapped = context.Map(_staging!, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.None);
        try
        {
            unsafe
            {
                byte* source = (byte*)mapped.DataPointer;
                int sourcePitch = (int)mapped.RowPitch;
                int rowBytes = TargetWidth * 4;
                for (int y = 0; y < TargetHeight; y++)
                {
                    new ReadOnlySpan<byte>(source + (y * sourcePitch), rowBytes)
                        .CopyTo(_bgra.AsSpan(y * rowBytes, rowBytes));
                }
            }
        }
        finally
        {
            context.Unmap(_staging, 0);
        }

        long motionDiff = 0;
        for (int i = 0; i < _bgra.Length; i++)
        {
            int d = _bgra[i] - _bgraPrev[i];
            motionDiff += d < 0 ? -d : d;
        }

        _bgra.CopyTo(_bgraPrev, 0);
        double motion = motionDiff / (double)(_bgra.Length * 255);

        lock (_dataLock)
        {
            _motionScore = motion;
        }

        LedSampler.Sample(_bgra, TargetWidth, TargetHeight, HorizontalBandRatio, VerticalBandRatio, BandInset, frame);
    }

    private void InitializeGraphics()
    {
        DisposeGraphics();

        using IDXGIFactory1 factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        IDXGIAdapter1? adapter = null;
        IDXGIOutput? output = null;

        for (uint index = 0; ; index++)
        {
            Result adapters = factory.EnumAdapters1(index, out IDXGIAdapter1 candidate);
            if (adapters.Failure)
            {
                break;
            }

            Result outputs = candidate.EnumOutputs(0, out IDXGIOutput candidateOutput);
            if (outputs.Success)
            {
                adapter = candidate;
                output = candidateOutput;
                break;
            }

            candidate.Dispose();
        }

        if (adapter is null || output is null)
        {
            throw new InvalidOperationException("没有找到可用的显示输出");
        }

        try
        {
            FeatureLevel[] levels = { FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1 };
            Result deviceResult = D3D11.D3D11CreateDevice(
                adapter,
                DriverType.Unknown,
                DeviceCreationFlags.BgraSupport,
                levels,
                out ID3D11Device device,
                out ID3D11DeviceContext context);

            if (deviceResult.Failure)
            {
                throw new InvalidOperationException("D3D11 设备创建失败：0x" + deviceResult.Code.ToString("X8"));
            }

            _device = device;
            _context = context;

            CompileShaders(device);

            var targetDescription = new Texture2DDescription
            {
                Width = TargetWidth,
                Height = TargetHeight,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
                CPUAccessFlags = CpuAccessFlags.None,
                MiscFlags = ResourceOptionFlags.None,
            };

            _target = device.CreateTexture2D(in targetDescription);
            _targetView = device.CreateShaderResourceView(_target, null);
            _renderTargetView = device.CreateRenderTargetView(_target, null);
            _sampler = device.CreateSamplerState(SamplerDescription.LinearClamp);

            var stagingDescription = targetDescription;
            stagingDescription.Usage = ResourceUsage.Staging;
            stagingDescription.BindFlags = BindFlags.None;
            stagingDescription.CPUAccessFlags = CpuAccessFlags.Read;
            _staging = device.CreateTexture2D(in stagingDescription);

            using IDXGIOutput1 output1 = output.QueryInterface<IDXGIOutput1>();
            _duplication = output1.DuplicateOutput(device);

            OutduplDescription description = _duplication.Description;

            lock (_dataLock)
            {
                _desktopWidth = (int)description.ModeDescription.Width;
                _desktopHeight = (int)description.ModeDescription.Height;
            }

            _lastError = null;
        }
        finally
        {
            output.Dispose();
            adapter.Dispose();
        }
    }

    private void CompileShaders(ID3D11Device device)
    {
        Result vertexResult = Compiler.Compile(ShaderSource, "VSMain", "Ambilight.hlsl", "vs_5_0", out Blob vertexBlob, out Blob vertexError);
        try
        {
            if (vertexResult.Failure)
            {
                throw new InvalidOperationException("顶点着色器编译失败：" + (vertexError?.AsString() ?? ""));
            }

            _vertexShader = device.CreateVertexShader(vertexBlob.AsSpan(), null);
        }
        finally
        {
            vertexError?.Dispose();
            vertexBlob?.Dispose();
        }

        Result pixelResult = Compiler.Compile(ShaderSource, "PSMain", "Ambilight.hlsl", "ps_5_0", out Blob pixelBlob, out Blob pixelError);
        try
        {
            if (pixelResult.Failure)
            {
                throw new InvalidOperationException("像素着色器编译失败：" + (pixelError?.AsString() ?? ""));
            }

            _pixelShader = device.CreatePixelShader(pixelBlob.AsSpan(), null);
        }
        finally
        {
            pixelError?.Dispose();
            pixelBlob?.Dispose();
        }
    }

    private void Reinitialize(string reason)
    {
        Status = reason;
        DisposeGraphics();
        Thread.Sleep(200);
    }

    private void DisposeGraphics()
    {
        _duplication?.Dispose();
        _duplication = null;
        _staging?.Dispose();
        _staging = null;
        _renderTargetView?.Dispose();
        _renderTargetView = null;
        _targetView?.Dispose();
        _targetView = null;
        _target?.Dispose();
        _target = null;
        _sampler?.Dispose();
        _sampler = null;
        _pixelShader?.Dispose();
        _pixelShader = null;
        _vertexShader?.Dispose();
        _vertexShader = null;
        _context?.Dispose();
        _context = null;
        _device?.Dispose();
        _device = null;
        lock (_dataLock)
        {
            _hasFrame = false;
        }
    }

    public void Dispose()
    {
        Stop();
        DisposeGraphics();
    }
}
