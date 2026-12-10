using System;
using System.Security.Cryptography;
using SkiaSharp;
using SkiaScope;
using Xunit;

namespace SkiaScope.IntegrationTests;

/// <summary>
/// Golden-hash regression for <see cref="SpectrogramRenderer"/>: the SHA-256 of the rendered
/// RGBA pixels must stay identical across refactors that are meant to be visually neutral
/// (allocation reuse, paint caching). The hashes were captured from the implementation before
/// the allocation-reduction change; scenarios 0 and 2 were re-captured after the column-history
/// fix in the full redraw path (previously every column was drawn from the newest frame).
/// </summary>
public sealed class SpectrogramRenderHashTests
{
    private const int SampleRate = 44100;

    [Theory]
    [InlineData(0, "0E7CB5EFB57A2B07F5F28724C18E9139E21D598FCC97E74F1765AD0B368AA626")]
    [InlineData(1, "D5126696614BF0326DF823FB9D420ACCA31675DE80F5048178EC9ED124365E25")]
    [InlineData(2, "009942462891B3B4F07F1BD67B2DCC8338640A98CCAE4B7B9BC55E04CA3A4A4C")]
    [InlineData(3, "37E6C829202D16516C1A10C2C94BB3141C9B19D9A5582510A37A3F2F27A88B5B")]
    public void Rendered_pixels_match_golden_hash(int scenario, string expectedHash)
    {
        Assert.Equal(expectedHash, RenderHash(scenario));
    }

    [Fact]
    public void Fft_reused_instance_matches_fresh_instance_on_every_frame()
    {
        const int size = 1024;
        float[] pcm = MultiToneWithNoise(size * 6);
        var reused = new Fft(size, FftWindow.Hann);

        for (int offset = 0; offset < pcm.Length; offset += size)
        {
            float[] expected = new Fft(size, FftWindow.Hann).ComputeMagnitudeSpectrum(pcm.AsSpan(offset, size));
            float[] actual = reused.ComputeMagnitudeSpectrum(pcm.AsSpan(offset, size));
            Assert.Equal(expected, actual);
        }
    }

    /// <summary>Renders one deterministic scenario and returns the SHA-256 of its pixels.</summary>
    internal static string RenderHash(int scenario)
    {
        var theme = new ScopeTheme();
        SpectrogramRenderer renderer;
        int width;
        int height;
        float[] pcm;

        switch (scenario)
        {
            case 0:
                // Pure 1 kHz tone, default settings, square-ish target.
                renderer = new SpectrogramRenderer(theme, ColorMap.Viridis())
                {
                    SampleRate = SampleRate,
                    FftSize = 1024,
                    FftWindow = FftWindow.Hann
                };
                pcm = Tone(1000f, 0.5f, 1024 * 24);
                width = 256;
                height = 260;
                break;

            case 1:
                // Multi-tone plus deterministic noise, larger FFT, non-default dB range,
                // time scale and alpha falloff, non-square bounds.
                renderer = new SpectrogramRenderer(theme, ColorMap.Inferno())
                {
                    SampleRate = SampleRate,
                    FftSize = 2048,
                    FftWindow = FftWindow.Blackman,
                    HistoryLength = 128,
                    MinDb = -60f,
                    MaxDb = 0f,
                    TimeScale = 0.5f,
                    AlphaFalloff = 0.95f
                };
                pcm = MultiToneWithNoise(2048 * 12);
                width = 300;
                height = 200;
                break;

            case 2:
                // Small FFT, Hamming window, fewer history columns than samples pushed.
                renderer = new SpectrogramRenderer(theme, ColorMap.Magma())
                {
                    SampleRate = SampleRate,
                    FftSize = 512,
                    FftWindow = FftWindow.Hamming,
                    HistoryLength = 64,
                    MinDb = -90f,
                    MaxDb = -10f
                };
                pcm = MultiToneWithNoise(512 * 40);
                width = 180;
                height = 257;
                break;

            case 3:
                // Silence: every bin floors to the colour map minimum; grid still drawn.
                renderer = new SpectrogramRenderer(theme, ColorMap.Grayscale())
                {
                    SampleRate = SampleRate,
                    FftSize = 1024,
                    FftWindow = FftWindow.None
                };
                pcm = new float[1024 * 8];
                width = 128;
                height = 128;
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(scenario));
        }

        for (int offset = 0; offset + renderer.FftSize <= pcm.Length; offset += renderer.FftSize)
        {
            renderer.PushSamples(pcm.AsSpan(offset, renderer.FftSize));
        }

        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Black);
            renderer.Render(canvas, new SKRect(0, 0, width, height));
            canvas.Flush();
        }

        byte[] hash = SHA256.HashData(bitmap.GetPixelSpan());
        return Convert.ToHexString(hash);
    }

    private static float[] Tone(float hz, float amplitude, int count)
    {
        var samples = new float[count];
        for (int n = 0; n < count; n++)
        {
            samples[n] = amplitude * MathF.Sin(2f * MathF.PI * hz * n / SampleRate);
        }

        return samples;
    }

    private static float[] MultiToneWithNoise(int count)
    {
        var samples = new float[count];
        uint state = 0x12345678u; // fixed LCG seed: deterministic noise
        for (int n = 0; n < count; n++)
        {
            state = state * 1664525u + 1013904223u;
            float noise = ((state >> 8) / (float)(1 << 24)) * 2f - 1f;
            float t = n / (float)SampleRate;
            float tones = 0.3f * MathF.Sin(2f * MathF.PI * 440f * t)
                        + 0.2f * MathF.Sin(2f * MathF.PI * 3100f * t)
                        + 0.1f * MathF.Sin(2f * MathF.PI * 8800f * t);
            samples[n] = tones + 0.05f * noise;
        }

        return samples;
    }
}
