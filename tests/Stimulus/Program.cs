// A window that draws something different on every vsync, so any missing captured frame is a capture stall.
// Commands on stdin: "enter" / "leave" (exclusive fullscreen), "exit".
using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

static class Program
{
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);

    static string Arg(string[] args, string name, string fallback)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        string mode = Arg(args, "--mode", "windowed");
        int[] size = Arg(args, "--resolution", "1000x700").Split('x').Select(int.Parse).ToArray();
        int[] pos = Arg(args, "--position", "100,100").Split(',').Select(int.Parse).ToArray();
        double seconds = double.Parse(Arg(args, "--seconds", "60"), System.Globalization.CultureInfo.InvariantCulture);
        bool exclusive = mode == "exclusive";

        using var form = new Form
        {
            Text = Arg(args, "--title", "Stimulus"),
            FormBorderStyle = mode == "windowed" ? FormBorderStyle.FixedSingle : FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            Location = mode == "windowed" ? new Point(pos[0], pos[1]) : Point.Empty,
            ClientSize = new System.Drawing.Size(size[0], size[1]),
            ShowInTaskbar = true,
        };
        ShowWindow(form.Handle, mode == "windowed" ? 4 /* SW_SHOWNOACTIVATE */ : 5);
        form.Visible = true;

        var device = D3D11.D3D11CreateDevice(DriverType.Hardware, DeviceCreationFlags.BgraSupport, [FeatureLevel.Level_11_0]);
        using var context = device.ImmediateContext.QueryInterface<ID3D11DeviceContext1>();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory2>();
        // The old blt model gives true exclusive fullscreen, as older games use.
        var desc = new SwapChainDescription1((uint)size[0], (uint)size[1], Format.B8G8R8A8_UNorm, false,
            Usage.RenderTargetOutput, exclusive ? 1u : 2u, Scaling.Stretch,
            exclusive ? SwapEffect.Discard : SwapEffect.FlipDiscard, AlphaMode.Ignore,
            exclusive ? SwapChainFlags.AllowModeSwitch : SwapChainFlags.None);
        using var swapChain = factory.CreateSwapChainForHwnd(device, form.Handle, desc);

        var commands = new System.Collections.Concurrent.ConcurrentQueue<string>();
        new Thread(() => { while (Console.In.ReadLine() is { } line) commands.Enqueue(line.Trim()); }) { IsBackground = true }.Start();

        ID3D11RenderTargetView? view = null;
        void Resize()
        {
            view?.Dispose(); view = null;
            context.Flush();
            swapChain.ResizeBuffers(0, 0, 0, Format.Unknown, exclusive ? SwapChainFlags.AllowModeSwitch : SwapChainFlags.None).CheckError();
        }

        var clock = Stopwatch.StartNew();
        int n = 0;
        while (clock.Elapsed.TotalSeconds < seconds && !form.IsDisposed)
        {
            Application.DoEvents();
            if (commands.TryDequeue(out var command))
            {
                if (command == "exit") break;
                if (command is "enter" or "leave")
                {
                    bool enter = command == "enter";
                    if (enter) form.Activate();
                    if (enter) swapChain.ResizeTarget(new ModeDescription((uint)size[0], (uint)size[1], new Rational(60, 1), Format.B8G8R8A8_UNorm));
                    var result = swapChain.SetFullscreenState(enter, null);
                    Resize();
                    Console.Out.WriteLine($"{command} {(result.Success ? "ok" : result.Code.ToString("x"))}");
                    Console.Out.Flush();
                }
            }
            if (view == null)
            {
                using var back = swapChain.GetBuffer<ID3D11Texture2D>(0);
                view = device.CreateRenderTargetView(back);
            }
            n++;
            context.ClearRenderTargetView(view, new Color4(0.1f, (n % 32) / 64f, 0.3f, 1f));
            int x = n * 12 % Math.Max(1, size[0] - 80);
            context.ClearView(view, new Color4(1f, 1f, (n % 2), 1f), [new Vortice.RawRect(x, 0, x + 80, size[1])]);
            swapChain.Present(1, PresentFlags.None);
        }
        swapChain.SetFullscreenState(false, null);
        view?.Dispose();
    }
}
