using System.Drawing;
using InstantReplay.Buffer;
using InstantReplay.Capture;
using InstantReplay.Encoding;
using InstantReplay.Saving;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Color4 = Vortice.Mathematics.Color4;

namespace InstantReplay.Tests;

[Collection("Hardware"), Trait("Category", "Hardware")]
public class EncoderTests
{
    [Fact]
    public void EncodesFramesInOrderWithRightColoursAndAKeyframeEverySecond()
    {
        var output = new Size(2560, 1440);
        using var device = Gpu.CreateDevice();
        using var scaler = new FrameScaler(device, output);
        using var texture = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, 2560, 1440, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using var view = device.CreateRenderTargetView(texture);
        var packets = new List<EncodedPacket>();
        byte[] header;
        long skipped;
        using (var encoder = new H264Encoder(device, output, 60, 30))
        {
            encoder.PacketReady += packets.Add;
            for (int i = 0; i < 180; i++)
            {
                // One second each of red, green and blue.
                device.ImmediateContext.ClearRenderTargetView(view, i < 60 ? new Color4(1, 0, 0, 1) : i < 120 ? new Color4(0, 1, 0, 1) : new Color4(0, 0, 1, 1));
                encoder.Encode(scaler.Convert(texture, output), i * 10_000_000L / 60);
                Thread.Sleep(8);
            }
            encoder.Drain();
            header = encoder.SequenceHeader;
            skipped = encoder.SkippedFrames;
        }
        Assert.Equal(0, skipped);
        Assert.Equal(180, packets.Count);
        Assert.Equal(packets.Select(p => p.Pts).Order(), packets.Select(p => p.Pts));
        Assert.Equal([0, 60, 120], packets.Index().Where(p => p.Item.IsKey).Select(p => p.Index));

        string file = TestTools.TempFile("colours.mp4");
        Mp4Writer.Write(file, new ReplaySnapshot(packets, [], packets[0].Pts, packets[^1].Pts), new VideoFormat(output, 60, header), []);
        Near((255, 0, 0), TestTools.FrameColour(file, 0.5));
        Near((0, 255, 0), TestTools.FrameColour(file, 1.5));
        Near((0, 0, 255), TestTools.FrameColour(file, 2.5));
        File.Delete(file);
    }

    [Fact]
    public void ScalesOtherResolutionsKeepingShape()
    {
        // A 4:3 white picture on a 16:9 output fills 75% of it and leaves black bars.
        var output = new Size(2560, 1440);
        using var device = Gpu.CreateDevice();
        using var scaler = new FrameScaler(device, output);
        using var texture = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, 800, 600, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using var view = device.CreateRenderTargetView(texture);
        device.ImmediateContext.ClearRenderTargetView(view, new Color4(1, 1, 1, 1));
        var packets = new List<EncodedPacket>();
        byte[] header;
        using (var encoder = new H264Encoder(device, output, 60, 30))
        {
            encoder.PacketReady += packets.Add;
            for (int i = 0; i < 90; i++) { encoder.Encode(scaler.Convert(texture, new Size(800, 600)), i * 10_000_000L / 60); Thread.Sleep(8); }
            encoder.Drain();
            header = encoder.SequenceHeader;
        }
        string file = TestTools.TempFile("bars.mp4");
        Mp4Writer.Write(file, new ReplaySnapshot(packets, [], packets[0].Pts, packets[^1].Pts), new VideoFormat(output, 60, header), []);
        Near((191, 191, 191), TestTools.FrameColour(file, 0.5));
        File.Delete(file);
    }

    /// <summary>A busy graphics chip delivers no output for a while; ten frames at once is about 170 ms of that.</summary>
    [Fact]
    public void ShortBusySpell_LosesNoFrames()
    {
        var output = new Size(2560, 1440);
        using var device = Gpu.CreateDevice();
        using var scaler = new FrameScaler(device, output);
        using var texture = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, 2560, 1440, 1, 1, BindFlags.RenderTarget | BindFlags.ShaderResource));
        using var view = device.CreateRenderTargetView(texture);
        var packets = new List<EncodedPacket>();
        byte[] header;
        using (var encoder = new H264Encoder(device, output, 60, 30))
        {
            encoder.PacketReady += packets.Add;
            for (int i = 0; i < 40; i++)
            {
                float grey = i % 10 / 10f; // a texture reused too early would show a later grey
                device.ImmediateContext.ClearRenderTargetView(view, new Color4(grey, grey, grey, 1));
                encoder.Encode(scaler.Convert(texture, output), i * 10_000_000L / 60);
                if (i % 10 == 9) Thread.Sleep(300);
            }
            encoder.Drain();
            header = encoder.SequenceHeader;
            Assert.Equal(0, encoder.SkippedFrames);
        }
        Assert.Equal(40, packets.Count);
        string file = TestTools.TempFile("burst.mp4");
        Mp4Writer.Write(file, new ReplaySnapshot(packets, [], packets[0].Pts, packets[^1].Pts), new VideoFormat(output, 60, header), []);
        foreach (int frame in new[] { 21, 25, 29 })
        {
            int want = frame % 10 * 255 / 10;
            Near((want, want, want), TestTools.FrameColour(file, (frame - 0.5) / 60));
        }
        File.Delete(file);
    }

    static void Near((int R, int G, int B) want, (int R, int G, int B) got) =>
        Assert.True(Math.Abs(want.R - got.R) < 12 && Math.Abs(want.G - got.G) < 12 && Math.Abs(want.B - got.B) < 12, $"wanted {want}, got {got}");
}
