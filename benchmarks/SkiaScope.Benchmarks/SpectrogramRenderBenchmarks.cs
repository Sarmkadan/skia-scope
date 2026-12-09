using System;
using BenchmarkDotNet.Attributes;
using SkiaSharp;

namespace SkiaScope.Benchmarks;

/// <summary>
/// Measures the cost of rendering one 1024x256 spectrogram frame for several FFT sizes.
/// <para>
/// The repository has no <c>SpectrumRenderer</c> type; <see cref="SpectrogramRenderer"/> is the renderer that
/// draws FFT magnitude spectra, so it is the one benchmarked here.
/// </para>
/// <para>
/// Setup (history fill, bitmap allocation) runs once per parameter value and is excluded from the measurement.
/// The benchmark body is only <see cref="SpectrogramRenderer.Render"/> into a pre-allocated canvas, so
/// <see cref="MemoryDiagnoser"/> reports the per-frame allocations of the render call.
/// </para>
/// <para>
/// Note: <c>SpectrogramRenderer._bitmapNeedsFullRedraw</c> is set but never cleared, so <c>Render</c> currently
/// always takes the full O(width x height) redraw path and the persistent-bitmap fast path is not exercised.
/// These numbers measure the path the renderer actually runs today.
/// </para>
/// </summary>
[MemoryDiagnoser]
public class SpectrogramRenderBenchmarks
{
    private const int SampleRate = 48_000;
    private const int Width = 1024;
    private const int Height = 256;
    private const int HistoryColumns = 256;

    /// <summary>FFT sizes to compare.</summary>
    [Params(512, 1024, 4096)]
    public int FftSize { get; set; }

    private SpectrogramRenderer _renderer = null!;
    private SKBitmap _bitmap = null!;
    private SKCanvas _canvas = null!;
    private SKRect _bounds;

    /// <summary>
    /// Builds the renderer, fills its history with test frames, and performs one warm-up render so the
    /// persistent bitmap is initialised before measurement starts.
    /// </summary>
    [GlobalSetup]
    public void Setup()
    {
        // HistoryLength must be set before FftSize: the magnitude ring buffer holds
        // HistoryLength * (FftSize / 2 + 1) floats and RingBuffer caps capacity at 1,048,576.
        // The default 512 columns overflows at FftSize 4096, so 256 columns is used for every size.
        _renderer = new SpectrogramRenderer(new ScopeTheme(), ColorMap.Viridis())
        {
            SampleRate = SampleRate,
            HistoryLength = HistoryColumns,
            FftSize = FftSize,
            FftWindow = FftWindow.Hann,
            MinDb = -90f,
            MaxDb = 0f
        };

        float[] frame = CreateTestFrame(FftSize);
        for (int i = 0; i < _renderer.HistoryLength; i++)
        {
            _renderer.PushSamples(frame);
        }

        _bitmap = new SKBitmap(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        _canvas = new SKCanvas(_bitmap);
        _bounds = new SKRect(0, 0, Width, Height);

        _renderer.Render(_canvas, _bounds);
    }

    /// <summary>Releases the canvas and bitmap created in <see cref="Setup"/>.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _canvas.Dispose();
        _bitmap.Dispose();
    }

    /// <summary>Renders one 1024x256 spectrogram frame from the filled history.</summary>
    [Benchmark(Description = "Render 1024x256")]
    public void RenderFrame()
    {
        _renderer.Render(_canvas, _bounds);
    }

    /// <summary>
    /// Deterministic multi-tone signal, so every FFT size sees the same kind of spectrum.
    /// </summary>
    private static float[] CreateTestFrame(int length)
    {
        var samples = new float[length];
        for (int i = 0; i < length; i++)
        {
            double t = (double)i / SampleRate;
            samples[i] = (float)(0.5 * Math.Sin(2 * Math.PI * 1000.0 * t)
                               + 0.2 * Math.Sin(2 * Math.PI * 4000.0 * t));
        }

        return samples;
    }
}
