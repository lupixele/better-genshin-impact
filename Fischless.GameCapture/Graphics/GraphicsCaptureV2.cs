using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Fischless.GameCapture.Graphics.Helpers;
using SharpDX.Direct3D11;
using Vanara.PInvoke;
using Windows.Foundation.Metadata;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using OpenCvSharp;
using SharpDX;
using SharpDX.D3DCompiler;
using SharpDX.DXGI;

// Part of the design refers to FFmpeg's WGC capture implementation (libavfilter/vsrc_gfxcapture_winrt.cpp, LGPL-2.1-or-later)

namespace Fischless.GameCapture.Graphics;

public class GraphicsCaptureV2(bool captureHdr = false) : IGameCapture
{
    // BGR Mat Pool: Bounded ConcurrentQueue, FIFO recycling
    private const int MaxPoolSize = 16;

    // Frame pool capacity: In the grab-on-arrival mode (drain the latest + stash in FrameArrived), the pool does not save frames. A constant value of 2 is enough——
    // 1 buffer is occupied by the latest frame detection in stash, and 1 buffer is always reserved for DWM to write the next frame synthesis, regardless of refresh rate/consumption beat
    // (Same value as Sunshine display_wgc.cpp). Capacity 1 will cause DWM to push frames and other consumption releases, which is not advisable.
    private const int FramePoolCapacity = 2;
    private readonly ConcurrentQueue<Mat> _bgrQueue = new();
    private bool _bgrPoolClosed = true;
    private readonly HashSet<Mat> _bgrBorrowed = new();

    private nint _hWnd;

    private Direct3D11CaptureFramePool? _captureFramePool;
    private GraphicsCaptureItem? _captureItem;
    private GraphicsCaptureSession? _captureSession;
    private IDirect3DDevice? _d3dDevice;

    public bool IsCapturing { get; private set; }

    private ResourceRegion? _region;
    private RECT? _captureRect;

    // HDR related
    private bool _isHdrEnabled = captureHdr;
    private DirectXPixelFormat _pixelFormat;
    private Texture2D? _hdrOutputTexture;
    private ComputeShader? _hdrComputeShader;
    private UnorderedAccessView? _hdrOutputUav;

    private readonly object _lock = new();

    // Pick up on arrival (Sunshine on_frame_arrived / official sample BasicCapture same style):
    // Immediately drain the frame pool within the FrameArrived callback, and only retain the latest frame to be hung in _stashedFrame, when the consuming thread Capture()
    // Take away the rendering, check it in and return it immediately after reading. The callback only does frame checkout/checkin (WinRT lightweight operation) and does not touch the D3D11 device context.
    // Rendering/readback is still on the consuming thread - does not reopen the "callback thread holds device lock and freezes other threads" path.
    // _frameLock only protects stash itself; lock sequence: consumer _lock → _frameLock, callback/pump thread only takes _frameLock, no reverse path
    private readonly object _frameLock = new();
    private Direct3D11CaptureFrame? _stashedFrame; // The latest frame written by the arriving thread (checked out); returned by the consumer after consumption
    private long _stashedFrameGeneration;          // The frame pool generation to which the stash frame belongs (read and write in pairs with _stashedFrame)

    // Frame pool generation: incremented each time Recreate. Frames of the old size before Recreate may remain in stash.
    // Discard according to the generation when consuming, to avoid old size frames triggering reverse Recreate again (build the new pool back to the old size)
    private long _poolGeneration;

    // FFmpeg gfxcapture-style current limiting: MinUpdateInterval limits the DWM push frame rate to the consumption demand rate (26100+, interface QI call, see TryApplyMinUpdateInterval)
    private Windows.Graphics.SizeInt32 _capSize;
    private long _minUpdateIntervalHns;   // Default 0 = disable throttling, WinRT TimeSpan (100ns units)

    // IGraphicsCaptureSession5 {67C0EA62-1F85-5061-925A-239BE0AC09CB}
    private static readonly Guid GraphicsCaptureSession5Iid = new("67C0EA62-1F85-5061-925A-239BE0AC09CB");

    // vtable layout: IUnknown 0-2 + ​​IInspectable 3-5 + get_MinUpdateInterval 6 + put_MinUpdateInterval 7
    private const int PutMinUpdateIntervalVtableSlot = 7;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int PutMinUpdateIntervalDelegate(IntPtr pThis, long duration);

    // BGR24 packaged four-piece set, see the field above; consumption is serialized by _captureGate, and a single staging buffer is safe

    // Solo gate: concurrent consumers enter one by one
    private readonly object _captureGate = new();

    // Number of captures in progress (Mapping/reading out of lock). Stop and size Recreate must wait for it to return to zero before destroying staging; access only within lock
    private int _activeCaptures;

    // No new frames are skipped and read back: the stash is empty when consuming (the arrival callback has been drained and there are no updated frames), and the clone cache returns directly.
    // Avoid repeating GPU/PCIe readback spins on old content. The cache is always built: every time a new frame is consumed, it is written to the cache + cloned to the consumer
    private Mat? _cachedBgr;
    private long _cachedFrameTs;         // The frame timestamp corresponding to the cached content

    // BGR24 packaging (GPU completes color conversion and packaging, CPU does not need conversion; readback volume 8.3→6.2MB -25%)
    private ComputeShader? _packCs;
    private SharpDX.Direct3D11.Buffer? _packCb;           // uint4 dims（W,H,total,0），Dynamic
    private SharpDX.Direct3D11.Buffer? _packGpuBuf;       // Packed results (GPU), StructuredBuffer<uint>
    private UnorderedAccessView? _packUav;
    private SharpDX.Direct3D11.Buffer? _packStagingBuf;   // CPU readable copy (Staging)

    // Note: SharpDX Compile(string) uses StringToHGlobalAnsi + number of characters as the number of bytes, non-ASCII characters
    // (such as Chinese comments) will truncate the end of the source code, causing FXC compilation to fail - this string must remain pure ASCII
    private const string PackShaderSrc = @"
        cbuffer cb : register(b0) { uint4 dims; }   // x=W y=H z=total
        Texture2D<float4> src : register(t0);
        RWStructuredBuffer<uint> outBuf : register(u0);
        [numthreads(64,1,1)]
        void main_cs(uint3 dt : SV_DispatchThreadID)
        {
            uint p = dt.x * 4;                       // 4 pixels/thread = 12 bytes = 3 aligned dwords
            if (p >= dims.z) return;
            uint bc[4]; uint gc[4]; uint rc[4];
            [unroll]
            for (uint k = 0; k < 4; ++k)
            {
                uint idx = p + k;
                uint x = idx % dims.x;
                uint y = idx / dims.x;
                float4 px = src.Load(int3(x, y, 0)); // B8G8R8A8 auto-swizzled: px.x=R px.y=G px.z=B
                bc[k] = (uint)(saturate(px.z) * 255.0f + 0.5f);
                gc[k] = (uint)(saturate(px.y) * 255.0f + 0.5f);
                rc[k] = (uint)(saturate(px.x) * 255.0f + 0.5f);
            }
            uint o = p / 4 * 3;                      // group base (bytes) -> dword index, 4-byte aligned
            outBuf[o + 0] = bc[0] | (gc[0] << 8)  | (rc[0] << 16) | (bc[1] << 24);
            outBuf[o + 1] = gc[1] | (rc[1] << 8)  | (bc[2] << 16) | (gc[2] << 24);
            outBuf[o + 2] = rc[2] | (bc[3] << 8)  | (gc[3] << 16) | (rc[3] << 24);
        }
    ";

    // Single GPU broadcast source: FrameArrived (when the DWM is written and ownership has just been released), use the pixel shader to render and write in one draw
    // (Same as FFmpeg gfxcapture). Actual measurement: Reading back the consumption time directly from the cross-process surface will wait for a DWM cycle (~20ms/frame).
    // Writing on arrival means there is no such wait
    private Texture2D? _gpuTexture;
    private RenderTargetView? _gpuTextureRtv;
    private long _gpuFrameTs;            // _gpuTexture The timestamp of the frame corresponding to the current content (written in _lock)

    // draw writes resources (full-screen triangle + sampling of FFmpeg gfxcapture, client area cropped and folded into UV window)
    private VertexShader? _drawVs;
    private PixelShader? _drawPs;
    private SamplerState? _drawSampler;
    private SharpDX.Direct3D11.Buffer? _drawCb;

    private const string DrawShaderSrc = @"
        cbuffer cb : register(b0) { float4 uvWindow; }
        Texture2D t0 : register(t0);
        SamplerState s0 : register(s0);
        struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
        VSOut main_vs(uint id : SV_VertexID) {
            VSOut o;
            o.pos = float4(id == 2 ? 3.0 : -1.0, id == 1 ? 3.0 : -1.0, 0, 1);
            o.uv = lerp(uvWindow.xy, uvWindow.zw, float2((o.pos.x + 1) * 0.5, 1 - (o.pos.y + 1) * 0.5));
            return o;
        }
        float4 main_ps(VSOut i) : SV_Target { return t0.Sample(s0, i.uv); }
    ";

    // A/B switch: true = FFmpeg-style draw writing; false = legacy CopySubresourceRegion copy writing
    private bool _useDrawWrite = true;

    // A/B switch (settings key UseCpuConvert): true = old BGRA staging + CPU CvtColor; false = GPU packaging BGR24
    private bool _useCpuConvert;

    // CPU conversion fallback path (enabled when _useCpuConvert=true): BGRA whole frame staging, CvtColor after Map
    private Texture2D? _stagingTexture;

    // Diagnostic count (only accessible within _captureGate): Use DebugView to view when locating refresh/occupancy issues
    private long _diagTicks;
    private long _diagFrames;
    private long _diagCacheHits;
    private long _diagRecreates;

    // Recreate continuous failure count (accessed within consuming thread _captureGate): used to invalidate cache and log alarms when failure occurs
    private int _recreateFailures;

    // Capture returns an empty throttling log time point (Environment.TickCount64 milliseconds)
    private long _lastNullLogMs;

    // Frame arrival/drain count (incremented by callback thread only, used for diagnostics)
    private long _arrivalSeq;

    // WGC WinRT objects (framepool/session/capture items) have thread affinity: cross-thread Recreate throws on Win10
    // RPC_E_WRONG_THREAD. Pool creation/Recreate/Destruction is uniformly routed to the dedicated pump thread of this instance for execution.
    // (The same solution as wgc_thread of ffmpeg gfxcapture).
    // The pump thread is a session-level resource: it is completely rebuilt the next time it is dispatched after CompleteAdding (FFmpeg each time config_props
    // stop_wgc_thread + start_wgc_thread have the same semantics) and will never degenerate into inline execution in the calling thread.
    private Thread? _wgcPumpThread;
    private BlockingCollection<Action> _wgcActions = new();

    // The upper limit of waiting for pump thread synchronization dispatch (FFmpeg run_on_wgc_thread is 1s, slightly relaxed here to cover cold start device/session)
    private const int WgcDispatchTimeoutSeconds = 2;

    private void EnsureWgcPumpThread()
    {
        if (_wgcPumpThread is not null && _wgcPumpThread.IsAlive && !_wgcActions.IsAddingCompleted)
        {
            return;
        }

        // Old collections are not disposed: the old pump thread may still be draining the last action of disposing the collection in use
        // Will cause its enumeration to throw ObjectDisposedException to break down the pump loop (unhandled exceptions will crash the process)
        _wgcActions = new BlockingCollection<Action>();
        _wgcPumpThread = new Thread(WgcPumpLoop)
        {
            IsBackground = true,
            Name = "BGI-WgcCaptureV2"
        };
        _wgcPumpThread.Start();
    }

    private void WgcPumpLoop()
    {
        foreach (var action in _wgcActions.GetConsumingEnumerable())
        {
            action();
        }
    }

    /// <summary>
    /// Execute actions synchronously on the WGC dedicated pump thread (same as FFmpeg run_on_wgc_thread).
    /// Only the pump thread will be executed inline when it re-enters; the rest will be queued for dispatch. If the wait times out, it will be given up and thrown.
    /// Never degenerate into executing WinRT calls on the calling thread (throwing RPC_E_WRONG_THREAD across threads).
    /// All callers hold <see cref="_lock"/>, and the pump action does not take any locks.
    /// </summary>
    private void RunOnWgcThread(Action action)
    {
        if (Thread.CurrentThread == _wgcPumpThread)
        {
            action();
            return;
        }

        EnsureWgcPumpThread();
        // Cannot use: After giving up after timeout, the callback may still be executed by the pump and Set this event, handed over to GC for recycling
        var done = new ManualResetEventSlim(false);
        var cancelled = false;
        Exception? error = null;
        _wgcActions.Add(() =>
        {
            try
            {
                if (!cancelled)
                {
                    action();
                }
            }
            catch (Exception e)
            {
                error = e;
            }
            finally
            {
                done.Set();
            }
        });
        if (!done.Wait(TimeSpan.FromSeconds(WgcDispatchTimeoutSeconds)))
        {
            cancelled = true;
            throw new TimeoutException($"[WGC V2] Pump thread execution timeout ({WgcDispatchTimeoutSeconds}s), give up this operation");
        }

        if (error != null)
        {
            throw error;
        }
    }
    private double _sumPackMs;
    private double _sumCopyMs;
    private double _sumStageMs;
    private double _sumCvtMs;
    private double _sumMapMs;
    private double _sumCloneMs;

    public void Dispose()
    {
        // CompleteAdding must be consistent with the "IsAddingCompleted check → Add" sequence of RunOnWgcThread (both within _lock)
        // Mutually exclusive: Otherwise the Stop triggered by the Closed callback may throw an InvalidOperationException after the check passes.
        // Exception escapes from WinRT callback thread causing process crash
        lock (_lock)
        {
            Stop();
            _wgcActions.CompleteAdding();
        }

        GC.SuppressFinalize(this);
    }

    public void Start(nint hWnd, Dictionary<string, object>? settings = null)
    {
            // Hold the lock throughout the process to prevent concurrent double Start from leaking framepool/session (Monitor is reentrant, internal Stop is safe)
        lock (_lock)
        {
            StartCore(hWnd, settings);
        }
    }

    private void StartCore(nint hWnd, Dictionary<string, object>? settings = null)
    {
        Stop();
        try
        {
            _hWnd = hWnd;

            // Minimized window DWM does not synthesize content, WGC does not push frames; does not prevent startup (automatically recovers after restoring the window), only prompts for easy positioning
            if (User32.IsIconic(_hWnd))
            {
                Debug.WriteLine("[WGC V2] The target window is in a minimized state, and the screenshot will not take effect until the window is restored.");
            }

            // Identification beats can be passed in via settings (key MinUpdateIntervalMs, milliseconds); 0 = current limiting is not enabled
            if (settings?.TryGetValue("MinUpdateIntervalMs", out var intervalObj) == true)
            {
                try
                {
                    var ms = Convert.ToInt64(intervalObj);
                    _minUpdateIntervalHns = ms > 0 ? ms * 10_000L : 0;
                }
                catch
                {
                    // Illegal values ​​are ignored and kept as default.
                }
            }

            // Arrival side writing mode switch (for A/B comparison)
            if (settings?.TryGetValue("DisableDrawWrite", out var disableDrawWriteObj) == true)
            {
                try
                {
                    _useDrawWrite = !Convert.ToBoolean(disableDrawWriteObj);
                }
                catch
                {
                    // Illegal values ​​are ignored
                }
            }

            // Color conversion switch (for A/B comparison/fallback): true = old BGRA staging + CPU CvtColor; false = GPU packaging BGR24
            if (settings?.TryGetValue("UseCpuConvert", out var useCpuConvertObj) == true)
            {
                try
                {
                    _useCpuConvert = Convert.ToBoolean(useCpuConvertObj);
                }
                catch
                {
                    // Illegal values ​​are ignored
                }
            }

            (_region, _captureRect) = GetGameScreenInfo(hWnd);

            IsCapturing = true;

            // WGC WinRT objects have thread affinity (cross-thread Recreate throws RPC_E_WRONG_THREAD on Win10),
            // Pool creation/Recreate/destruction is uniformly routed to the dedicated pump thread of this instance for execution (the same solution as ffmpeg wgc_thread)
            RunOnWgcThread(() =>
            {
                try
                {
                    _captureItem = CaptureHelper.CreateItemForWindow(_hWnd);
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException(
                        $"Failed to create WGC catcher, hWnd=0x{_hWnd.ToInt64():X8}，可能原因：窗口句柄失效、游戏窗口被最小化/未启动、或被其他应用/系统不支持图形捕获", e);
                }

                if (_captureItem == null)
                {
                    throw new InvalidOperationException("Failed to create capture item.");
                }

                _capSize = _captureItem.Size;

                _d3dDevice = Direct3D11Helper.CreateDevice();

                // CreateFreeThreaded contract: the frame pool object can be accessed across threads and does not rely on DispatcherQueue/message pump;
                // TryGetNextFrame is called by the arrival callback thread (Sunshine/official sample has the same arrival and take model),
                // Recreate/destroy must return to the current pump thread for execution.
                try
                {
                    if (!_isHdrEnabled)
                    {
                        throw new Exception();
                    }

                    _pixelFormat = DirectXPixelFormat.R16G16B16A16Float;
                    _captureFramePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                        _d3dDevice,
                        _pixelFormat,
                        FramePoolCapacity,
                        _captureItem.Size);
                }
                catch (Exception)
                {
                    _pixelFormat = DirectXPixelFormat.B8G8R8A8UIntNormalized;
                    _captureFramePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
                        _d3dDevice,
                        _pixelFormat,
                        FramePoolCapacity,
                        _captureItem.Size);
                    _isHdrEnabled = false;
                }

                _captureItem.Closed += CaptureItemOnClosed;
                _captureFramePool.FrameArrived += OnFrameArrived;

                _captureSession = _captureFramePool.CreateCaptureSession(_captureItem);
                if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession",
                        nameof(GraphicsCaptureSession.IsCursorCaptureEnabled)))
                {
                    _captureSession.IsCursorCaptureEnabled = false;
                }

                if (ApiInformation.IsWriteablePropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession",
                        nameof(GraphicsCaptureSession.IsBorderRequired)))
                {
                    _captureSession.IsBorderRequired = false;
                }

                // Same as FFmpeg gfxcapture: Set the minimum update interval before StartCapture, and limit the push frame rate to the consumption demand rate
                TryApplyMinUpdateInterval(_captureSession);

                _captureSession.StartCapture();
            });
            Debug.WriteLine($"[WGC V2] Start done: hdr={_isHdrEnabled}, fmt={_pixelFormat}, minUpdateInterval={(_minUpdateIntervalHns > 0 ? $"{_minUpdateIntervalHns / 10000.0:0.##}ms" : "off")}, capSize={_capSize.Width}x{_capSize.Height}");
            IsCapturing = true;
            lock (_lock)
            {
                _bgrPoolClosed = false;
            }
        }
        catch
        {
            Stop();
            throw;
        }
    }

    private static (ResourceRegion? Region, RECT? CaptureRect) GetGameScreenInfo(nint hWnd)
    {
        var exStyle = User32.GetWindowLong(hWnd, User32.WindowLongFlags.GWL_EXSTYLE);
        if ((exStyle & (int)User32.WindowStylesEx.WS_EX_TOPMOST) != 0)
        {
            return (null, null);
        }

        ResourceRegion region = new();
        DwmApi.DwmGetWindowAttribute<RECT>(hWnd, DwmApi.DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS,
            out var windowRect);
        User32.GetClientRect(hWnd, out var clientRect);
        POINT point = default;
        User32.ClientToScreen(hWnd, ref point);

        region.Left = point.X > windowRect.Left ? point.X - windowRect.Left : 0;
        region.Top = point.Y > windowRect.Top ? point.Y - windowRect.Top : 0;
        region.Right = region.Left + clientRect.Width;
        region.Bottom = region.Top + clientRect.Height;
        region.Front = 0;
        region.Back = 1;

        var left = windowRect.Left;
        var top = windowRect.Top + windowRect.Height - clientRect.Height;
        var right = left + clientRect.Width;
        var bottom = top + clientRect.Height;

        return (region, new RECT(left, top, right, bottom));
    }

    private Texture2D ProcessHdrTexture(Texture2D hdrTexture)
    {
        var device = hdrTexture.Device;
        var context = device.ImmediateContext;

        var width = hdrTexture.Description.Width;
        var height = hdrTexture.Description.Height;

        // The V2 consumer side needs to read the original byte packaging from the output texture: UNORM resource + explicit view in the same format (floating point round trip to accurately restore bytes)
        _hdrOutputTexture ??= Direct3D11Helper.CreateOutputTexture(device, width, height);
        _hdrOutputUav ??= new UnorderedAccessView(device, _hdrOutputTexture);
        _hdrComputeShader ??= new ComputeShader(device, ShaderBytecode.Compile(HdrToSdrShader.Content, "CS_HDRtoSDR", "cs_5_0"));

        using var inputSrv = new ShaderResourceView(device, hdrTexture);

        context.ComputeShader.Set(_hdrComputeShader);
        context.ComputeShader.SetShaderResource(0, inputSrv);
        context.ComputeShader.SetUnorderedAccessView(0, _hdrOutputUav);

        var threadGroupCountX = (int)Math.Ceiling(width / 16.0);
        var threadGroupCountY = (int)Math.Ceiling(height / 16.0);

        context.Dispatch(threadGroupCountX, threadGroupCountY, 1);

        // Unbind to avoid subsequent CopyResource triggering read/write hazard
        context.ComputeShader.SetUnorderedAccessView(0, null);
        context.ComputeShader.SetShaderResource(0, null);
        context.ComputeShader.Set(null);

        return _hdrOutputTexture;
    }

    private void EnsureGpuTexture(SharpDX.Direct3D11.Device device, int width, int height, ResourceRegion? region)
    {
        var w = region == null ? width : region.Value.Right - region.Value.Left;
        var h = region == null ? height : region.Value.Bottom - region.Value.Top;

        if (_gpuTexture == null ||
            _gpuTexture.Description.Width != w ||
            _gpuTexture.Description.Height != h)
        {
            _gpuTextureRtv?.Dispose();
            _gpuTextureRtv = null;
            _gpuTexture?.Dispose();
            _gpuTexture = new Texture2D(device, new Texture2DDescription
            {
                Width = w,
                Height = h,
                MipLevels = 1,
                ArraySize = 1,
                Format = Format.B8G8R8A8_UNorm,
                SampleDescription = new SampleDescription(1, 0),
                Usage = ResourceUsage.Default,
                CpuAccessFlags = CpuAccessFlags.None,
                BindFlags = BindFlags.RenderTarget | BindFlags.ShaderResource,
                OptionFlags = ResourceOptionFlags.None,
            });
            _gpuTextureRtv = new RenderTargetView(device, _gpuTexture);
        }
    }

    private void EnsureDrawResources(SharpDX.Direct3D11.Device device)
    {
        if (_drawVs != null) return;

        using var vsBlob = ShaderBytecode.Compile(DrawShaderSrc, "main_vs", "vs_5_0");
        using var psBlob = ShaderBytecode.Compile(DrawShaderSrc, "main_ps", "ps_5_0");
        _drawVs = new VertexShader(device, vsBlob);
        _drawPs = new PixelShader(device, psBlob);
        _drawSampler = new SamplerState(device, new SamplerStateDescription
        {
            Filter = Filter.MinMagMipLinear,
            AddressU = TextureAddressMode.Clamp,
            AddressV = TextureAddressMode.Clamp,
            AddressW = TextureAddressMode.Clamp,
            // The structure default value 0 is an illegal enumeration for D3D11_COMPARISON_FUNC and must be set explicitly (otherwise CreateSamplerState E_INVALIDARG)
            ComparisonFunction = Comparison.Never,
            MinimumLod = 0,
            MaximumLod = float.MaxValue,
        });
        _drawCb = new SharpDX.Direct3D11.Buffer(device, 16, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
    }

    private void EnsurePackResourcesLocked(SharpDX.Direct3D11.Device device, int width, int height)
    {
        var bytes = ((width * height + 3) / 4) * 12; // Every 4 pixels are fixedly written with 3 dwords by the shader, rounded by group to avoid the last group of UAVs going out of bounds
        if (_packGpuBuf != null && _packGpuBuf.Description.SizeInBytes == bytes) return;

        _packUav?.Dispose();
        _packGpuBuf?.Dispose();
        _packStagingBuf?.Dispose();

        _packCs ??= new ComputeShader(device, ShaderBytecode.Compile(PackShaderSrc, "main_cs", "cs_5_0"));
        _packCb ??= new SharpDX.Direct3D11.Buffer(device, 16, ResourceUsage.Dynamic, BindFlags.ConstantBuffer, CpuAccessFlags.Write, ResourceOptionFlags.None, 0);
        _packGpuBuf = new SharpDX.Direct3D11.Buffer(device, bytes, ResourceUsage.Default, BindFlags.UnorderedAccess, CpuAccessFlags.None, ResourceOptionFlags.BufferStructured, 4);
        // The UAV description of the structured buffer must be given explicitly (Format=Unknown), otherwise the driver may reject it.
        _packUav = new UnorderedAccessView(device, _packGpuBuf, new UnorderedAccessViewDescription
        {
            Format = Format.Unknown,
            Dimension = UnorderedAccessViewDimension.Buffer,
            Buffer = new UnorderedAccessViewDescription.BufferResource
            {
                FirstElement = 0,
                ElementCount = bytes / 4,
                Flags = UnorderedAccessViewBufferFlags.None,
            },
        });
        _packStagingBuf = new SharpDX.Direct3D11.Buffer(device, bytes, ResourceUsage.Staging, BindFlags.None, CpuAccessFlags.Read, ResourceOptionFlags.BufferStructured, 4);
    }

    // CPU conversion fallback path: BGRA full frame staging texture (size change reconstruction)
    private void EnsureStagingTextureLocked(SharpDX.Direct3D11.Device device, int width, int height)
    {
        if (_stagingTexture == null || _stagingTexture.Description.Width != width ||
            _stagingTexture.Description.Height != height)
        {
            _stagingTexture?.Dispose();
            _stagingTexture = Direct3D11Helper.CreateStagingTexture(device, width, height, null);
        }
    }

    private static void HandleSharpDxError(SharpDXException e)
    {
        Debug.WriteLine($"SharpDXException: {e.Descriptor}");
        if (e.ResultCode == SharpDX.DXGI.ResultCode.DeviceRemoved || e.ResultCode == SharpDX.DXGI.ResultCode.DeviceReset)
        {
            Debug.WriteLine($"[WGC] D3D device missing ({e.ResultCode}), subsequent capture may fail, waiting for upper layer reconstruction");
        }
    }

    private void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        if (!IsCapturing)
        {
            return;
        }

        // Pick up on arrival (Sunshine on_frame_arrived / official sample BasicCapture same style):
        // Immediately drain the frame pool, retaining only the latest frame, and the replaced old frame is immediately checked in and returned——
        // DWM continuously pushes frames at a synthetic beat (~60fps) and is independent of content changes (the measured arrival interval is constant ~16.7ms),
        // Frame saving will fill up the small capacity pool and free buffers such as DWM. What the consumer reads will always be the picture a few frames ago.
        // (Actual measurement by three parties on the same screen: take the oldest p50 122ms/p95 147ms, and take the p50 40ms/p95 65ms when it reaches the end).
        // Only frame checkout/checkin is done here (WinRT lightweight operation), and the D3D11 device context is not touched;
        // Recreate, drawing, and readback are still completed by the consumer thread/pump thread, and the "callback thread holds device lock frozen" path is not reopened.
        Interlocked.Increment(ref _arrivalSeq);
        try
        {
            while (true)
            {
                // The algebra must be read before the frame is fetched: when Recreate is concurrent with this callback, the frame fetching across Recreate
                // The old generation will be covered and discarded by the consumer side (at most one frame will be lost, and the next frame will be restored), and will not be reversed Recreate
                var generation = Interlocked.Read(ref _poolGeneration);
                var next = sender.TryGetNextFrame();
                if (next == null)
                {
                    break;
                }

                Direct3D11CaptureFrame? replaced;
                lock (_frameLock)
                {
                    replaced = _stashedFrame;
                    _stashedFrame = next;
                    _stashedFrameGeneration = generation;
                }

                replaced?.Dispose();
            }
        }
        catch (Exception e)
        {
            // TryGetNextFrame may throw an exception the moment the session/pool is closed: stash retains the previous frame, and the consumer side works as usual.
            Debug.WriteLine($"[WGC V2] Arrival frame fetch exception (keep existing stash):{e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Draw the latest frame in stash to the broadcast texture (called by the consuming thread, must hold <see cref="_lock"/>).
    /// stash is kept up-to-date by draining the frame pool through the arrival callback (fetch-on-arrival model); the check-in and return of frames is completed on the caller.
    /// Returning false means there is no new frame or this frame is skipped (the cached frame is still valid); true means <see cref="_gpuFrameTs"/> has been drawn and updated.
    /// </summary>
    private bool TryRenderNewFrameLocked(Direct3D11CaptureFrame frame, long frameGeneration)
    {
        // Recreate race guard: legacy frames in the old frame pool (before Recreate) are directly discarded——
        // The new generation frames will be supplemented when they arrive later to prevent old size frames from triggering reverse Recreate to build the new pool back to the old size.
        if (frameGeneration != Interlocked.Read(ref _poolGeneration))
        {
            return false;
        }

        var frameTs = frame.SystemRelativeTime.Ticks;

        // ContentSize change → Recreate + refresh client area (same as FFmpeg gfxcapture, executed on the consumer side)
        var contentSize = frame.ContentSize;
        if (contentSize.Width != _capSize.Width || contentSize.Height != _capSize.Height)
        {
            // The ContentSize of the minimized window will be reduced to the icon size, and Recreate will not be performed at this time (aligned with V1's IsIconic protection):
            // Keep existing resources and cached frames to continue to provide images, and the window will naturally recover when its size changes again after restoration.
            if (User32.IsIconic(_hWnd))
            {
                return false;
            }

            _diagRecreates++;
            Debug.WriteLine($"[WGC V2] Recreate: {_capSize.Width}x{_capSize.Height} -> {contentSize.Width}x{contentSize.Height}");

            // Recreate must be executed on the creation thread of the frame pool (cross-thread throw RPC_E_WRONG_THREAD);
            // Failure exceptions are recorded in stage 0 of Capture() and this frame is skipped.
            // The pool must exist here: this frame is taken out from the current pool (and is mutually exclusive with Stop with _lock)
            var framePool = _captureFramePool!;
            try
            {
                RunOnWgcThread(() =>
                {
                    framePool.Recreate(_d3dDevice, _pixelFormat, FramePoolCapacity, contentSize);
                    // The pool generation increases automatically: frames arriving thereafter belong to the new pool; legacy frames from the old pool in stash are discarded by the consumer side according to the generation.
                    Interlocked.Increment(ref _poolGeneration);
                });
                _recreateFailures = 0;
            }
            catch (Exception e)
            {
                // FFmpeg gfxcapture Same philosophy: Recreate failure must be loud. _capSize retains the old value when the pool is not built,
                // Continue to retry subsequent frames; invalidate broadcast frames and cache timestamps at the same time, allowing Capture to return empty (the upper layer handles screenshot failure),
                // Instead of continuing to output the old picture before resizing (silent freezing)
                _recreateFailures++;
                _gpuFrameTs = 0;
                _cachedFrameTs = 0;
                Debug.WriteLine($"[WGC V2] Recreate failed (consecutive{_recreateFailures}Second-rate):{e.GetType().Name}: {e.Message}");
                return false;
            }

            _capSize = contentSize;
            (_region, _captureRect) = GetGameScreenInfo(_hWnd);

            // The solo flight gate ensures that only one Capture is executed at the same time, and there is no in-transit phase 2 consumption during Recreate.
            // Old size resources can be destroyed directly (Ensure* will lazily rebuild them to the new size)
            _packUav?.Dispose();
            _packUav = null;
            _packGpuBuf?.Dispose();
            _packGpuBuf = null;
            _packStagingBuf?.Dispose();
            _packStagingBuf = null;
            _stagingTexture?.Dispose();
            _stagingTexture = null;
            _gpuTexture?.Dispose();
            _gpuTexture = null;
            _cachedBgr?.Dispose();
            _cachedBgr = null;
            _cachedFrameTs = 0;
            _gpuFrameTs = 0;
            _hdrOutputTexture?.Dispose();
            _hdrOutputTexture = null;
            _hdrOutputUav?.Dispose();
            _hdrOutputUav = null;

            // The surface of this frame is still the old size before Recreate, which does not match the _region just refreshed according to the new window geometry:
            // CopySubresourceRegion source out of bounds (E_INVALIDARG)/draw sampling UV out of bounds when getting larger.
            // Skip this frame and wait until the new size frame after Recreate arrives before rendering.
            return false;
        }

        try
        {
            using var surface = Direct3D11Helper.CreateSharpDXTexture2D(frame.Surface);
            var source = _isHdrEnabled ? ProcessHdrTexture(surface) : surface;
            var d3dDevice = source.Device;
            EnsureGpuTexture(d3dDevice, contentSize.Width, contentSize.Height, _region);
            var context = d3dDevice.ImmediateContext;

            if (_useDrawWrite)
            {
                // FFmpeg gfxcapture-style draw writing: the client area is cropped and folded into the UV window, and one draw is rendered into its own texture.
                var drawStage = "EnsureDrawResources";
                try
                {
                    EnsureDrawResources(d3dDevice);

                    var srcW = source.Description.Width;
                    var srcH = source.Description.Height;
                    var region = _region;
                    var uvMinX = region == null ? 0f : region.Value.Left / (float)srcW;
                    var uvMinY = region == null ? 0f : region.Value.Top / (float)srcH;
                    var uvMaxX = region == null ? 1f : region.Value.Right / (float)srcW;
                    var uvMaxY = region == null ? 1f : region.Value.Bottom / (float)srcH;

                    drawStage = "MapConstantBuffer";
                    // Must WriteDiscard: cb is still bound to the PS slot of the previous frame draw, normal Write will be E_INVALIDARG.
                    // Note that WriteDiscard cannot be combined with DoNotWait (runtime verification is directly E_INVALIDARG);
                    // Blocking during GPU backlog only falls on the consuming thread itself (the callback thread does not touch the device), and there is no cross-thread freezing.
                    var cbMap = context.MapSubresource(_drawCb, 0, MapMode.WriteDiscard, SharpDX.Direct3D11.MapFlags.None);
                    Marshal.WriteInt32(cbMap.DataPointer, 0, BitConverter.SingleToInt32Bits(uvMinX));
                    Marshal.WriteInt32(cbMap.DataPointer, 4, BitConverter.SingleToInt32Bits(uvMinY));
                    Marshal.WriteInt32(cbMap.DataPointer, 8, BitConverter.SingleToInt32Bits(uvMaxX));
                    Marshal.WriteInt32(cbMap.DataPointer, 12, BitConverter.SingleToInt32Bits(uvMaxY));
                    context.UnmapSubresource(_drawCb, 0);

                    drawStage = "CreateSRV";
                    using var srv = new ShaderResourceView(d3dDevice, source);

                    drawStage = "Bind";
                    context.InputAssembler.PrimitiveTopology = SharpDX.Direct3D.PrimitiveTopology.TriangleList;
                    context.VertexShader.Set(_drawVs);
                    // uvWindow (cb register) is also read in VS and must be bound in the same way, otherwise uv will always be (0,0) and the entire screen will become monochrome.
                    context.VertexShader.SetConstantBuffer(0, _drawCb);
                    context.PixelShader.Set(_drawPs);
                    context.PixelShader.SetSampler(0, _drawSampler);
                    context.PixelShader.SetConstantBuffer(0, _drawCb);
                    context.PixelShader.SetShaderResource(0, srv);
                    var vpW = region == null ? srcW : region.Value.Right - region.Value.Left;
                    var vpH = region == null ? srcH : region.Value.Bottom - region.Value.Top;
                    context.Rasterizer.SetViewport(0f, 0f, vpW, vpH);
                    context.OutputMerger.SetTargets(_gpuTextureRtv);

                    drawStage = "Draw";
                    context.Draw(3, 0);
                    context.PixelShader.SetShaderResource(0, null);
                    context.OutputMerger.SetTargets((RenderTargetView)null!);
                }
                catch (SharpDXException e)
                {
                    HandleSharpDxError(e);
                    return false;
                }
                catch (Exception e)
                {
                    Debug.WriteLine($"[WGC V2][draw] failed with{drawStage}: {e.Message}");
                    return false;
                }
            }
            else
            {
                // Old version copy path (for A/B comparison)
                if (_region != null)
                {
                    context.CopySubresourceRegion(source, 0, _region, _gpuTexture, 0);
                }
                else
                {
                    context.CopyResource(source, _gpuTexture);
                }
            }

            _gpuFrameTs = frameTs;
            _diagFrames++;
            return true;
        }
        catch (SharpDXException e)
        {
            HandleSharpDxError(e);
            return false;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[WGC V2] Failed to render new frame:{e.Message}");
            return false;
        }
    }

    public GameCaptureFrame? Capture()
    {
        // Solo gate: concurrent consumers enter one by one
        lock (_captureGate)
        {
            // Phase 1 (with _lock): status verification, no new arrival determination, GPU packaging BGR24 + copy into staging buffer (same as tick).
            // Critical section only commands commit
            SharpDX.Direct3D11.Device? d3dDevice = null;
            RECT? rect;
            long frameTs;
            int gpuW = 0;
            int gpuH = 0;
            var isCacheHit = false;
            lock (_lock)
            {
                if (!IsCapturing)
                {
                    // Throttle the output reasons by seconds to avoid silent returns that lead to "continuous screenshot failure" that cannot be located.
                    var nowMs = Environment.TickCount64;
                    if (nowMs - _lastNullLogMs >= 1000)
                    {
                        _lastNullLogMs = nowMs;
                        Debug.WriteLine("[WGC V2] Capture returns null: session not started or stopped");
                    }

                    return null;
                }

                // Phase 0 (arrival driver): Get the latest frame from the stash of the arrival thread for rendering, and immediately check it into the return pool after rendering -
                // Buffer return is decoupled from the consumption rhythm. DWM always has a free buffer to write the next frame for synthesis.
                // Any exception is not allowed to escape Capture - the trigger thread will stop entirely
                Direct3D11CaptureFrame? stashedFrame = null;
                long stashedGeneration = 0;
                lock (_frameLock)
                {
                    stashedFrame = _stashedFrame;
                    _stashedFrame = null;
                    stashedGeneration = _stashedFrameGeneration;
                }

                try
                {
                    if (stashedFrame != null)
                    {
                        TryRenderNewFrameLocked(stashedFrame, stashedGeneration);
                    }
                }
                catch (Exception e)
                {
                    var nowMs = Environment.TickCount64;
                    if (nowMs - _lastNullLogMs >= 1000)
                    {
                        _lastNullLogMs = nowMs;
                        Debug.WriteLine($"[WGC V2] 取帧/绘制异常: {e.GetType().Name}: {e.Message}");
                    }
                }
                finally
                {
                    stashedFrame?.Dispose(); // Check in the return pool (rendering completed, buffer returned to DWM)
                }

                if (_gpuTexture == null || _gpuFrameTs == 0)
                {
                    var nowMs = Environment.TickCount64;
                    if (nowMs - _lastNullLogMs >= 1000)
                    {
                        _lastNullLogMs = nowMs;
                        Debug.WriteLine("[WGC V2] Capture returns null: no frames have been received yet (DWM is not pushing frames, target window may be minimized or not yet rendered)");
                    }

                    return null;
                }

                rect = _captureRect;
                frameTs = _gpuFrameTs;

                // No new arrivals (broadcast texture timestamp unchanged): Clone cache - zero GPU/PCIe/CvtColor path
                isCacheHit = _cachedBgr != null && _cachedFrameTs == frameTs;
                if (!isCacheHit)
                {
                    d3dDevice = _gpuTexture.Device;
                    gpuW = _gpuTexture.Description.Width;
                    gpuH = _gpuTexture.Description.Height;

                    var context = d3dDevice.ImmediateContext;

                    if (_useCpuConvert)
                    {
                        // CPU conversion fallback path: BGRA whole frame copy into staging texture (stage 2 Map + CvtColor)
                        EnsureStagingTextureLocked(d3dDevice, gpuW, gpuH);
                        var ts1 = Stopwatch.GetTimestamp();
                        context.CopyResource(_gpuTexture, _stagingTexture);
                        _sumStageMs += (Stopwatch.GetTimestamp() - ts1) * 1000.0 / Stopwatch.Frequency;
                    }
                    else
                    {
                        EnsurePackResourcesLocked(d3dDevice, gpuW, gpuH);
                        var total = gpuW * gpuH;

                        // dims constant (WriteDiscard: cb may still be bound to the previous frame's compute slot)
                        var ts1 = Stopwatch.GetTimestamp();
                        var cbMap = context.MapSubresource(_packCb, 0, MapMode.WriteDiscard, SharpDX.Direct3D11.MapFlags.None);
                        Marshal.WriteInt32(cbMap.DataPointer, 0, gpuW);
                        Marshal.WriteInt32(cbMap.DataPointer, 4, gpuH);
                        Marshal.WriteInt32(cbMap.DataPointer, 8, total);
                        context.UnmapSubresource(_packCb, 0);

                        // GPU packaging BGR24 → staging buffer (asynchronous queue, stage 2 Map waiting for completion)
                        var ts2 = Stopwatch.GetTimestamp();
                        using var srv = new ShaderResourceView(d3dDevice, _gpuTexture);
                        var pixelGroups = (total + 3) / 4;   // Rounded up to be consistent with buffer allocation for EnsurePackResourcesLocked
                        var groups = (pixelGroups + 63) / 64;
                        context.ComputeShader.Set(_packCs);
                        context.ComputeShader.SetShaderResource(0, srv);
                        context.ComputeShader.SetUnorderedAccessView(0, _packUav);
                        context.ComputeShader.SetConstantBuffer(0, _packCb);
                        context.Dispatch(groups, 1, 1);
                        context.ComputeShader.SetShaderResource(0, null);
                        context.ComputeShader.SetUnorderedAccessView(0, null);
                        context.ComputeShader.Set(null);
                        _sumPackMs += (Stopwatch.GetTimestamp() - ts2) * 1000.0 / Stopwatch.Frequency;

                        // Copy into CPU-readable staging buffer
                        var ts3 = Stopwatch.GetTimestamp();
                        context.CopyResource(_packGpuBuf, _packStagingBuf);
                        _sumCopyMs += (Stopwatch.GetTimestamp() - ts3) * 1000.0 / Stopwatch.Frequency;
                    }
                }

                // Both paths are counted as in-transit: Stop/size change must wait for staging/_cachedBgr to return to zero before destroying it.
                _activeCaptures++;

                _diagTicks++;
                if (isCacheHit) _diagCacheHits++;
                if (_diagTicks % 100 == 0)
                {
                    Debug.WriteLine(
                        $"[WGC V2][diag] ticks={_diagTicks} frames={_diagFrames} arrivals={Interlocked.Read(ref _arrivalSeq)} cacheHits={_diagCacheHits} recreates={_diagRecreates} " +
                        $"avgMs: pack={_sumPackMs / 100:0.00} copy={_sumCopyMs / 100:0.00} stage={_sumStageMs / 100:0.00} cvt={_sumCvtMs / 100:0.00} map={_sumMapMs / 100:0.00} clone={_sumCloneMs / 100:0.00}");
                    _sumPackMs = _sumCopyMs = _sumStageMs = _sumCvtMs = _sumMapMs = _sumCloneMs = 0;
                }
            }

            Mat? target = null;
            try
            {
                if (isCacheHit)
                {
                    // No new frames: clone cache to consumer private copy (zero GPU copies, zero PCIe readbacks, zero CvtColor)
                    var ts3 = Stopwatch.GetTimestamp();
                    target = AcquireBgrMat(_cachedBgr!.Rows, _cachedBgr.Cols);
                    _cachedBgr.CopyTo(target);
                    _sumCloneMs += (Stopwatch.GetTimestamp() - ts3) * 1000.0 / Stopwatch.Frequency;
                }
                else if (_useCpuConvert)
                {
                    // Phase 2 (out-of-lock, CPU conversion fallback path): Map BGRA staging texture → CvtColor write cache → clone to consumer.
                    // Ordinary blocking MAP_READ (same as ffmpeg hwcontext): Waiting for the sequential copy you just submitted, only blocking the consuming thread itself
                    var context = d3dDevice!.ImmediateContext;
                    var stagingDesc = _stagingTexture!.Description;
                    var ts2 = Stopwatch.GetTimestamp();
                    var dataBox = context.MapSubresource(_stagingTexture, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
                    _sumMapMs += (Stopwatch.GetTimestamp() - ts2) * 1000.0 / Stopwatch.Frequency;
                    try
                    {
                        var ts3 = Stopwatch.GetTimestamp();
                        using var bgra = Mat.FromPixelData(stagingDesc.Height, stagingDesc.Width, MatType.CV_8UC4, dataBox.DataPointer, dataBox.RowPitch);
                        EnsureCache(stagingDesc.Width, stagingDesc.Height);
                        Cv2.CvtColor(bgra, _cachedBgr!, ColorConversionCodes.BGRA2BGR);
                        _cachedFrameTs = frameTs;
                        _sumCvtMs += (Stopwatch.GetTimestamp() - ts3) * 1000.0 / Stopwatch.Frequency;

                        var ts4 = Stopwatch.GetTimestamp();
                        target = AcquireBgrMat(stagingDesc.Height, stagingDesc.Width);
                        _cachedBgr!.CopyTo(target);
                        _sumCloneMs += (Stopwatch.GetTimestamp() - ts4) * 1000.0 / Stopwatch.Frequency;
                    }
                    finally
                    {
                        context.UnmapSubresource(_stagingTexture, 0);
                    }
                }
                else
                {
                    // Stage 2 (outside lock): Map staging buffer - the content is already GPU packed BGR24 (= CV_8UC3 memory layout),
                    // Directly wrap read and write cache + clone to consumer (zero CPU conversion).
                    // Ordinary blocking MAP_READ (same as ffmpeg hwcontext)
                    var context = d3dDevice!.ImmediateContext;
                    var ts2 = Stopwatch.GetTimestamp();
                    var dataBox = context.MapSubresource(_packStagingBuf, 0, MapMode.Read, SharpDX.Direct3D11.MapFlags.None);
                    _sumMapMs += (Stopwatch.GetTimestamp() - ts2) * 1000.0 / Stopwatch.Frequency;
                    try
                    {
                        using var bgr = Mat.FromPixelData(gpuH, gpuW, MatType.CV_8UC3, dataBox.DataPointer, gpuW * 3);
                        EnsureCache(gpuW, gpuH);
                        bgr.CopyTo(_cachedBgr!);
                        _cachedFrameTs = frameTs;

                        var ts4 = Stopwatch.GetTimestamp();
                        target = AcquireBgrMat(gpuH, gpuW);
                        _cachedBgr!.CopyTo(target);
                        _sumCloneMs += (Stopwatch.GetTimestamp() - ts4) * 1000.0 / Stopwatch.Frequency;
                    }
                    finally
                    {
                        context.UnmapSubresource(_packStagingBuf, 0);
                    }
                }

                return new GameCaptureFrame(WgcBgrMat.CreateFrom(target, ReleaseBgrMat), rect);
            }
            catch (SharpDXException e)
            {
                if (target != null)
                {
                    ReleaseBgrMat(target);
                }

                HandleSharpDxError(e);
                return null;
            }
            catch (Exception e)
            {
                if (target != null)
                {
                    ReleaseBgrMat(target);
                }

                // OpenCvSharp exceptions such as CvtColor/CopyTo: the Mat obtained by pooling has been returned (no leakage);
                // The cache timestamp is invalidated to avoid misuse of incomplete cache in the next tick.
                lock (_lock)
                {
                    _cachedFrameTs = 0;
                }

                Debug.WriteLine($"[WGC V2] Capture exception:{e.Message}");
                return null;
            }
            finally
            {
                lock (_lock)
                {
                    _activeCaptures--;
                    Monitor.PulseAll(_lock);
                }
            }
        }
    }

    private void EnsureCache(int width, int height)
    {
        if (_cachedBgr == null || _cachedBgr.Cols != width || _cachedBgr.Rows != height)
        {
            _cachedBgr?.Dispose();
            _cachedBgr = new Mat(height, width, MatType.CV_8UC3);
        }
    }

    private Mat AcquireBgrMat(int height, int width)
    {
        lock (_lock)
        {
            while (_bgrQueue.TryDequeue(out var mat))
            {
                if (_bgrBorrowed.Add(mat))
                {
                    if (mat.IsDisposed)
                    {
                        _bgrBorrowed.Remove(mat);
                        continue;
                    }
                    if (mat.Rows == height && mat.Cols == width && mat.Type() == MatType.CV_8UC3)
                    {
                        return mat;
                    }
                    _bgrBorrowed.Remove(mat);
                    mat.Dispose();
                }
                else
                {
                    // Defense branch: Mat in the team should not exist in the lending set at the same time (it can only be reached if the ledger is disordered)
                    var fresh = new Mat(height, width, MatType.CV_8UC3);
                    _bgrBorrowed.Add(fresh);
                    return fresh;
                }
            }
            return CreateAndRegisterBgrMat(height, width);
        }
    }

    private Mat CreateAndRegisterBgrMat(int height, int width)
    {
        var fresh = new Mat(height, width, MatType.CV_8UC3);
        _bgrBorrowed.Add(fresh);
        return fresh;
    }

    private void ReleaseBgrMat(Mat mat)
    {
        lock (_lock)
        {
            if (mat == null || !_bgrBorrowed.Remove(mat))
            {
                mat?.Dispose();
                return;
            }
            if (mat.IsDisposed)
            {
                mat.Dispose();
                return;
            }
            if (_bgrPoolClosed)
            {
                mat.Dispose();
                return;
            }
            if (_bgrQueue.Count < MaxPoolSize)
            {
                _bgrQueue.Enqueue(mat);
            }
            else
            {
                if (_bgrQueue.TryDequeue(out var stale))
                {
                    stale.Dispose();
                }
                _bgrQueue.Enqueue(mat);
            }
        }
    }


    public void Stop()
    {
        lock (_lock)
        {
            IsCapturing = false;
            _hWnd = 0;

            // WinRT object destruction must also go back to the pump thread (the same thread as creation).
            // In case of failure/timeout, local cleanup must also continue (FFmpeg wgc_stop_capture_session is the same as: CHECK_HR_LOG and then Reset as usual);
            // Stop may be triggered by the Closed event callback thread. Exception escape will penetrate the WinRT callback and cause the process to crash.
            try
            {
                RunOnWgcThread(() =>
                {
                    if (_captureItem != null)
                    {
                        _captureItem.Closed -= CaptureItemOnClosed;
                    }

                    _captureSession?.Dispose();
                    _captureSession = null;
                    _captureFramePool?.Dispose();
                    _captureFramePool = null;
                    _captureItem = null;
                });
            }
            catch (Exception e)
            {
                Debug.WriteLine($"[WGC V2] Pump thread cleanup failed on Stop (continue local cleanup):{e.GetType().Name}: {e.Message}");
            }

            // Clear stash (the pool has been destroyed, and only the COM release of the frame object is left; IsCapturing=false has blocked new stash writing)
            lock (_frameLock)
            {
                _stashedFrame?.Dispose();
                _stashedFrame = null;
            }

            // IsCapturing=false has blocked new Capture(); waiting for capture in progress (Mapping/CvtColor is locked outside) to exit,
            // To destroy the staging/texture/device it is using. Monitor.Wait releases the lock atomically and wakes up when the capture finally returns to zero.
            while (_activeCaptures > 0)
            {
                Monitor.Wait(_lock);
            }

            _gpuTextureRtv?.Dispose();
            _gpuTextureRtv = null;
            _gpuTexture?.Dispose();
            _gpuTexture = null;
            _drawVs?.Dispose();
            _drawVs = null;
            _drawPs?.Dispose();
            _drawPs = null;
            _drawSampler?.Dispose();
            _drawSampler = null;
            _drawCb?.Dispose();
            _drawCb = null;
            _packCs?.Dispose();
            _packCs = null;
            _packCb?.Dispose();
            _packCb = null;
            _packUav?.Dispose();
            _packUav = null;
            _packGpuBuf?.Dispose();
            _packGpuBuf = null;
            _packStagingBuf?.Dispose();
            _packStagingBuf = null;
            _stagingTexture?.Dispose();
            _stagingTexture = null;
            _cachedBgr?.Dispose();
            _cachedBgr = null;
            _cachedFrameTs = 0;
            while (_bgrQueue.TryDequeue(out var pooled)) pooled.Dispose();
            _bgrPoolClosed = true;
            _hdrOutputTexture?.Dispose();
            _hdrOutputTexture = null;
            _hdrOutputUav?.Dispose();
            _hdrOutputUav = null;
            _hdrComputeShader?.Dispose();
            _hdrComputeShader = null;
            _d3dDevice?.Dispose();
            _d3dDevice = null;
        }
    }

    private void CaptureItemOnClosed(GraphicsCaptureItem sender, object args)
    {
        Stop();
    }

    /// <summary>
    /// Same as FFmpeg gfxcapture: limit the WGC push frame rate to the consumption demand rate (26100+, IGraphicsCaptureSession5).
    /// The C# projection (TFM 22621) does not include this interface and uses QI + vtable direct adjustment; unavailability/failure only reduces the alarm and does not affect capture.
    /// </summary>
    private void TryApplyMinUpdateInterval(GraphicsCaptureSession session)
    {
        if (_minUpdateIntervalHns <= 0)
        {
            Debug.WriteLine("[WGC V2] MinUpdateInterval=0, disable current limiting");
            return;
        }

        if (!ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "MinUpdateInterval"))
        {
            Debug.WriteLine("[WGC V2] MinUpdateInterval is not available, skip the current limit (the frame fetching logic does not depend on it)");
            return;
        }

        try
        {
            // IGraphicsCaptureSession5 {67C0EA62-1F85-5061-925A-239BE0AC09CB}
            var iid = GraphicsCaptureSession5Iid;
            var unknown = Marshal.GetIUnknownForObject(session);
            try
            {
                if (Marshal.QueryInterface(unknown, ref iid, out var session5) != 0)
                {
                    Debug.WriteLine("[WGC V2] QueryInterface IGraphicsCaptureSession5 failed, skipping current limit");
                    return;
                }

                try
                {
                    // vtable layout: IUnknown 0-2 + ​​IInspectable 3-5 + get_MinUpdateInterval 6 + put_MinUpdateInterval 7
                    var vtbl = Marshal.ReadIntPtr(session5);
                    var putPtr = Marshal.ReadIntPtr(vtbl, PutMinUpdateIntervalVtableSlot * IntPtr.Size);
                    var put = Marshal.GetDelegateForFunctionPointer<PutMinUpdateIntervalDelegate>(putPtr);
                    var hr = put(session5, _minUpdateIntervalHns);
                    if (hr < 0)
                    {
                        Debug.WriteLine($"[WGC V2] put_MinUpdateInterval failed: 0x{hr:X8}");
                    }
                    else
                    {
                        Debug.WriteLine($"[WGC V2] MinUpdateInterval is set:{_minUpdateIntervalHns / 10000.0:0.##}ms");
                    }
                }
                finally
                {
                    Marshal.Release(session5);
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[WGC V2] Application MinUpdateInterval exception:{e.Message}");
        }
    }
}
