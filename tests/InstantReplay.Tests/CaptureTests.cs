using InstantReplay.Capture;

namespace InstantReplay.Tests;

[Collection("Hardware"), Trait("Category", "Hardware")]
public class CaptureTests
{
    [Fact]
    public void GivesThePictureOfTheMainMonitor()
    {
        using var device = Gpu.CreateDevice();
        using var capture = new ScreenCapture(device);
        capture.Start();
        bool got = false;
        Size size = default;
        for (int i = 0; i < 100 && !got; i++) { Thread.Sleep(20); got = capture.UseLatest((_, s) => size = s, out _); }
        Assert.True(got, "no picture within 2 s");
        Assert.Equal(new Size(2560, 1440), size);
    }
}
