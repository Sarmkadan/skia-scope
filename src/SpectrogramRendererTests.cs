using System;
using SkiaSharp;

namespace SkiaScope;

/// <summary>Console self-checks for <c>SpectrogramRenderer</c> failure wrapping; run them with <c>Run()</c>.</summary>
public static class SpectrogramRendererTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        TestComputeColumnUndersizedOutputThrowsScopeRenderException();
        TestComputeColumnEmptyFrameThrowsScopeRenderException();
        TestComputeColumnValidBuffersDoNotThrow();
        TestScopeRenderExceptionMessageIncludesContext();
        TestPushSamplesAndRenderValidFrame();
        Console.WriteLine("SpectrogramRendererTests completed successfully.");
    }

    private static ScopeRenderException ExpectScopeRenderException(Action action, string caseName)
    {
        try
        {
            action();
        }
        catch (ScopeRenderException ex)
        {
            return ex;
        }

        throw new InvalidOperationException($"{caseName}: expected ScopeRenderException was not thrown.");
    }

    private static void TestComputeColumnUndersizedOutputThrowsScopeRenderException()
    {
        // A 10-element destination cannot hold the 513 bins a 1024-point FFT produces.
        var fft = new Fft(1024);
        ScopeRenderException ex = ExpectScopeRenderException(
            () => SpectrogramRenderer.ComputeColumn(fft, new float[1024], new float[10]),
            "undersized output buffer");

        if (ex.Operation != "fft")
        {
            throw new InvalidOperationException($"Undersized buffer: unexpected operation '{ex.Operation}'.");
        }

        if (ex.FftSize != 1024 || ex.FrameSize != 1024)
        {
            throw new InvalidOperationException(
                $"Undersized buffer: expected frame 1024 and fft 1024, got frame {ex.FrameSize} and fft {ex.FftSize}.");
        }

        if (ex.InnerException is not ArgumentOutOfRangeException)
        {
            throw new InvalidOperationException(
                $"Undersized buffer: expected ArgumentOutOfRangeException inner exception, got {ex.InnerException?.GetType().Name ?? "none"}.");
        }

        Console.WriteLine("  PASS: ComputeColumn undersized output buffer -> ScopeRenderException with context");
    }

    private static void TestComputeColumnEmptyFrameThrowsScopeRenderException()
    {
        var fft = new Fft(256);
        ScopeRenderException ex = ExpectScopeRenderException(
            () => SpectrogramRenderer.ComputeColumn(fft, ReadOnlySpan<float>.Empty, new float[129]),
            "empty frame");

        if (ex.FrameSize != 0 || ex.FftSize != 256)
        {
            throw new InvalidOperationException(
                $"Empty frame: expected frame 0 and fft 256, got frame {ex.FrameSize} and fft {ex.FftSize}.");
        }

        if (ex.InnerException is not ArgumentException)
        {
            throw new InvalidOperationException("Empty frame: expected ArgumentException inner exception.");
        }

        Console.WriteLine("  PASS: ComputeColumn empty frame -> ScopeRenderException with inner ArgumentException");
    }

    private static void TestComputeColumnValidBuffersDoNotThrow()
    {
        var fft = new Fft(512);
        var magnitudes = new float[512 / 2 + 1];
        var samples = new float[512];
        samples[0] = 1f;

        SpectrogramRenderer.ComputeColumn(fft, samples, magnitudes);

        Console.WriteLine("  PASS: ComputeColumn with correctly sized buffers does not throw");
    }

    private static void TestScopeRenderExceptionMessageIncludesContext()
    {
        var inner = new InvalidOperationException("boom");
        var ex = new ScopeRenderException("fft", "magnitude spectrum failed", inner, frameSize: 512, fftSize: 1024);

        if (!ReferenceEquals(ex.InnerException, inner))
        {
            throw new InvalidOperationException("Exception context: inner exception was not preserved.");
        }

        if (!ex.Message.Contains("frame_size=512", StringComparison.Ordinal) ||
            !ex.Message.Contains("fft_size=1024", StringComparison.Ordinal) ||
            !ex.Message.Contains("'fft'", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Exception context: message lacks context: {ex.Message}");
        }

        Console.WriteLine("  PASS: ScopeRenderException keeps inner exception and reports context in message");
    }

    private static void TestPushSamplesAndRenderValidFrame()
    {
        var renderer = new SpectrogramRenderer(new ScopeTheme(), ColorMap.Viridis())
        {
            FftSize = 512,
            HistoryLength = 64,
            SampleRate = 48000,
        };

        var samples = new float[512];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = MathF.Sin(2f * MathF.PI * 1000f * i / 48000f);
        }

        for (int frame = 0; frame < 4; frame++)
        {
            renderer.PushSamples(samples);
        }

        using var bitmap = new SKBitmap(200, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(bitmap);
        renderer.Render(canvas, new SKRect(0, 0, 200, 100));

        Console.WriteLine("  PASS: PushSamples and Render complete on a valid frame without wrapping");
    }
}
