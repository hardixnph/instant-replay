using Vortice.Direct3D11;
using Vortice.DXGI;
using Rational = Vortice.DXGI.Rational;
using Size = System.Drawing.Size;

namespace InstantReplay.Capture;

/// <summary>Converts a BGRA picture of any size to NV12 (BT.709) of one fixed size, on the GPU's video unit.</summary>
sealed class FrameScaler : IDisposable
{
    // The encoder reads a texture after Convert returns, so results rotate through more textures than it can hold.
    const int PoolSize = 20;

    readonly ID3D11VideoDevice videoDevice;
    readonly ID3D11VideoContext context;
    readonly Size output;
    readonly ID3D11Texture2D[] textures = new ID3D11Texture2D[PoolSize];
    readonly ID3D11VideoProcessorOutputView?[] outputViews = new ID3D11VideoProcessorOutputView?[PoolSize];
    ID3D11VideoProcessorEnumerator? enumerator;
    ID3D11VideoProcessor? processor;
    ID3D11VideoProcessorInputView? inputView;
    IntPtr inputTexture;
    Size inputSize;
    int next;

    public FrameScaler(ID3D11Device device, Size output)
    {
        this.output = output;
        videoDevice = device.QueryInterface<ID3D11VideoDevice>();
        context = device.ImmediateContext.QueryInterface<ID3D11VideoContext>();
        for (int i = 0; i < PoolSize; i++)
            textures[i] = device.CreateTexture2D(new Texture2DDescription(Format.NV12, (uint)output.Width, (uint)output.Height, 1, 1,
                BindFlags.RenderTarget | BindFlags.VideoEncoder));
    }

    public ID3D11Texture2D Convert(ID3D11Texture2D bgra, Size source)
    {
        if (processor == null || inputTexture != bgra.NativePointer || inputSize != source) Configure(bgra, source);
        int index = next;
        next = (next + 1) % PoolSize;
        var view = outputViews[index] ??= videoDevice.CreateVideoProcessorOutputView(textures[index], enumerator!,
            new VideoProcessorOutputViewDescription { ViewDimension = VideoProcessorOutputViewDimension.Texture2D });
        context.VideoProcessorBlt(processor!, view, 0, [new VideoProcessorStream { Enable = true, InputSurface = inputView! }]).CheckError();
        return textures[index];
    }

    void Configure(ID3D11Texture2D bgra, Size source)
    {
        ReleaseProcessor();
        var rate = new Rational(60, 1);
        enumerator = videoDevice.CreateVideoProcessorEnumerator(new VideoProcessorContentDescription
        {
            InputFrameFormat = VideoFrameFormat.Progressive,
            InputFrameRate = rate, OutputFrameRate = rate,
            InputWidth = (uint)source.Width, InputHeight = (uint)source.Height,
            OutputWidth = (uint)output.Width, OutputHeight = (uint)output.Height,
            Usage = VideoUsage.PlaybackNormal,
        });
        processor = videoDevice.CreateVideoProcessor(enumerator, 0);
        inputView = videoDevice.CreateVideoProcessorInputView(bgra, enumerator,
            new VideoProcessorInputViewDescription { ViewDimension = VideoProcessorInputViewDimension.Texture2D });

        double scale = Math.Min((double)output.Width / source.Width, (double)output.Height / source.Height);
        int w = (int)Math.Round(source.Width * scale) & ~1, h = (int)Math.Round(source.Height * scale) & ~1;
        int x = (output.Width - w) / 2 & ~1, y = (output.Height - h) / 2 & ~1;
        context.VideoProcessorSetStreamSourceRect(processor, 0, true, new Vortice.RawRect(0, 0, source.Width, source.Height));
        context.VideoProcessorSetStreamDestRect(processor, 0, true, new Vortice.RawRect(x, y, x + w, y + h));
        context.VideoProcessorSetOutputTargetRect(processor, true, new Vortice.RawRect(0, 0, output.Width, output.Height));
        context.VideoProcessorSetStreamFrameFormat(processor, 0, VideoFrameFormat.Progressive);
        context.VideoProcessorSetStreamAutoProcessingMode(processor, 0, false);
        context.VideoProcessorSetStreamColorSpace(processor, 0, new VideoProcessorColorSpace { RGB_Range = 0, Nominal_Range = 2 });
        context.VideoProcessorSetOutputColorSpace(processor, new VideoProcessorColorSpace { YCbCr_Matrix = 1, Nominal_Range = 1 });
        inputTexture = bgra.NativePointer;
        inputSize = source;
    }

    void ReleaseProcessor()
    {
        for (int i = 0; i < PoolSize; i++) { outputViews[i]?.Dispose(); outputViews[i] = null; }
        inputView?.Dispose(); processor?.Dispose(); enumerator?.Dispose();
        inputView = null; processor = null; enumerator = null;
    }

    public void Dispose()
    {
        ReleaseProcessor();
        foreach (var t in textures) t.Dispose();
        context.Dispose();
        videoDevice.Dispose();
    }
}
