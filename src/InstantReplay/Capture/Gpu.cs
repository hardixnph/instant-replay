using SharpGen.Runtime;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace InstantReplay.Capture;

static class Gpu
{
    public static ID3D11Device CreateDevice()
    {
        var device = D3D11.D3D11CreateDevice(DriverType.Hardware,
            DeviceCreationFlags.BgraSupport | DeviceCreationFlags.VideoSupport, [FeatureLevel.Level_11_0]);
        // Capture, scaling and encoding use the device from different threads.
        using var multithread = device.QueryInterface<ID3D11Multithread>();
        multithread.SetMultithreadProtected(true);
        // The recorder's small jobs go first, so a busy game cannot starve them.
        using var dxgi = device.QueryInterface<IDXGIDevice>();
        try { dxgi.GPUThreadPriority = 7; }
        catch (SharpGenException e) { Log.Info($"graphics priority not available: {e.Message}"); }
        return device;
    }
}
