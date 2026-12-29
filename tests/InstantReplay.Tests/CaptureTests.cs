using InstantReplay.Capture;

namespace InstantReplay.Tests;

[Collection("Hardware"), Trait("Category", "Hardware")]
public class CaptureTests
{
    [Fact]
    public void GivesThePictureOfTheMainMonitor()
    {
        using var device = Gpu.CreateDevice();
        Size size = default;
        using var got = new ManualResetEventSlim();
        using var capture = new ScreenCapture(device, 60, (_, s) => { size = s; got.Set(); });
        capture.Start();
        Assert.True(got.Wait(2000), "no picture within 2 s");
        Assert.Equal(new Size(2560, 1440), size);
    }
}
