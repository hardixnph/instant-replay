using System.Runtime.InteropServices;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace InstantReplay.Capture;

/// <summary>Keeps the newest picture of the main monitor in one texture. Problems restart only the capture session.</summary>
sealed class ScreenCapture(ID3D11Device device) : IDisposable
{
    readonly Lock gate = new();
    readonly IDirect3DDevice winrtDevice = CreateWinRtDevice(device);
    GraphicsCaptureItem? item;
    Direct3D11CaptureFramePool? pool;
    GraphicsCaptureSession? session;
    SizeInt32 poolSize;
    ID3D11Texture2D? latest;
    Size latestSize;
    long latestAt;
    bool disposed;
    bool restarting;

    public event Action<long>? FrameArrived;

    public int SessionsStarted { get; private set; }

    public Size SourceSize { get; private set; }

    public void Start()
    {
        lock (gate) StartSession();
    }

    /// <summary>Runs <paramref name="use"/> with the newest picture. False when nothing was captured yet.</summary>
    public bool UseLatest(Action<ID3D11Texture2D, Size> use, out long arrivedAt)
    {
        lock (gate)
        {
            arrivedAt = latestAt;
            if (latest == null) return false;
            use(latest, latestSize);
            return true;
        }
    }

    void StartSession()
    {
        var monitor = MonitorFromPoint(default, 1 /* MONITOR_DEFAULTTOPRIMARY */);
        var interop = GraphicsCaptureItem.As<IGraphicsCaptureItemInterop>();
        IntPtr abi = interop.CreateForMonitor(monitor, new Guid("79C3F95B-31F7-4EC2-A464-632EF5D30760"));
        try { item = GraphicsCaptureItem.FromAbi(abi); }
        finally { Marshal.Release(abi); }

        poolSize = item.Size;
        SourceSize = new Size(poolSize.Width, poolSize.Height);
        pool = Direct3D11CaptureFramePool.CreateFreeThreaded(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
        pool.FrameArrived += OnFrame;
        item.Closed += OnClosed;
        session = pool.CreateCaptureSession(item);
        session.IsCursorCaptureEnabled = true;
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "IsBorderRequired"))
            session.IsBorderRequired = false;
        if (ApiInformation.IsPropertyPresent("Windows.Graphics.Capture.GraphicsCaptureSession", "MinUpdateInterval"))
            session.MinUpdateInterval = TimeSpan.FromMilliseconds(1);
        session.StartCapture();
        SessionsStarted++;
    }

    void StopSession()
    {
        if (pool != null) pool.FrameArrived -= OnFrame;
        if (item != null) item.Closed -= OnClosed;
        session?.Dispose();
        pool?.Dispose();
        session = null; pool = null; item = null;
    }

    void OnFrame(Direct3D11CaptureFramePool sender, object args)
    {
        try
        {
            lock (gate)
            {
                if (disposed || sender != pool) return;
                using var frame = sender.TryGetNextFrame();
                if (frame == null) return;
                Keep(frame);
                if (frame.ContentSize.Width != poolSize.Width || frame.ContentSize.Height != poolSize.Height)
                {
                    poolSize = frame.ContentSize;
                    sender.Recreate(winrtDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, poolSize);
                }
            }
            FrameArrived?.Invoke(latestAt);
        }
        catch (Exception e) { Restart(e.Message); }
    }

    void Keep(Direct3D11CaptureFrame frame)
    {
        var access = frame.Surface.As<IDirect3DDxgiInterfaceAccess>();
        using var source = new ID3D11Texture2D(access.GetInterface(typeof(ID3D11Texture2D).GUID));
        var d = source.Description;
        if (latest == null || latest.Description.Width != d.Width || latest.Description.Height != d.Height)
        {
            latest?.Dispose();
            latest = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, d.Width, d.Height, 1, 1,
                BindFlags.RenderTarget | BindFlags.ShaderResource));
        }
        device.ImmediateContext.CopyResource(latest, source);
        latestSize = new Size(Math.Min((int)d.Width, frame.ContentSize.Width), Math.Min((int)d.Height, frame.ContentSize.Height));
        latestAt = Clock.Now;
    }

    void OnClosed(GraphicsCaptureItem sender, object args) => Restart("the monitor went away");

    public void Restart(string reason)
    {
        lock (gate)
        {
            if (disposed || restarting) return;
            restarting = true;
        }
        Log.Info($"screen capture restarting: {reason}");
        _ = Task.Run(async () =>
        {
            while (true)
            {
                lock (gate)
                {
                    if (disposed) return;
                    try
                    {
                        StopSession();
                        StartSession();
                        restarting = false;
                        return;
                    }
                    catch (Exception e) { Log.Error("screen capture could not restart yet", e); }
                }
                await Task.Delay(250);
            }
        });
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            StopSession();
            latest?.Dispose();
            latest = null;
            winrtDevice.Dispose();
        }
    }

    static IDirect3DDevice CreateWinRtDevice(ID3D11Device device)
    {
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi.NativePointer, out IntPtr abi));
        try { return MarshalInterface<IDirect3DDevice>.FromAbi(abi); }
        finally { Marshal.Release(abi); }
    }

    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);

    [ComImport, System.Runtime.InteropServices.Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IGraphicsCaptureItemInterop
    {
        IntPtr CreateForWindow(IntPtr window, in Guid iid);
        IntPtr CreateForMonitor(IntPtr monitor, in Guid iid);
    }

    [ComImport, System.Runtime.InteropServices.Guid("A9B3D012-3DF2-4EE3-B8D1-8695F457D3C1"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDirect3DDxgiInterfaceAccess
    {
        IntPtr GetInterface(in Guid iid);
    }
}
