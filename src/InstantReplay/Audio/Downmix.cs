namespace InstantReplay.Audio;

/// <summary>
/// Mixes any speaker layout to stereo. Windows' own conversion turns stereo sound down by 13 dB
/// when the output device is set to 7.1, so clips would be far too quiet.
/// </summary>
static class Downmix
{
    const float Side = 0.70710678f; // -3 dB

    public static short[] ToStereo(ReadOnlySpan<float> samples, int channels)
    {
        var result = new short[samples.Length / channels * 2];
        // 5.1 and 7.1 have centre and bass after the front pair; quad goes straight to the rear pair.
        int pairs = channels >= 6 ? 4 : 2;
        for (int i = 0, o = 0; o < result.Length; i += channels, o += 2)
        {
            float left = samples[i], right = channels > 1 ? samples[i + 1] : left;
            if (channels >= 6 || channels == 3)
            {
                left += samples[i + 2] * Side;
                right += samples[i + 2] * Side;
            }
            for (int c = pairs; c + 1 < channels; c += 2)
            {
                left += samples[i + c] * Side;
                right += samples[i + c + 1] * Side;
            }
            result[o] = ToShort(left);
            result[o + 1] = ToShort(right);
        }
        return result;
    }

    static short ToShort(float v) => (short)Math.Clamp(MathF.Round(v * 32768), short.MinValue, short.MaxValue);
}
