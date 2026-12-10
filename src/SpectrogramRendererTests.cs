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
        TestHistoryLengthChangeKeepsNewestColumnsInOrder();
        TestFftSizeChangeDropsHistoryWithoutThrowing();
        TestDbRangeRejectsEqualInvertedAndNonFiniteBounds();
        TestSetDbRangeAcceptsRangeThatMovesPastCurrentBounds();
        TestThemeSetterChangesGridColour();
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

    private static float[] AmplitudeFrame(int size, float amplitude)
    {
        var samples = new float[size];
        for (int i = 0; i < size; i++)
        {
            samples[i] = amplitude * MathF.Sin(2f * MathF.PI * 1000f * i / 48000f);
        }

        return samples;
    }

    private static void ExpectEqualColumns(ReadOnlySpan<float> actual, ReadOnlySpan<float> expected, string caseName)
    {
        if (!actual.SequenceEqual(expected))
        {
            throw new InvalidOperationException(
                $"{caseName}: history columns differ (actual {actual.Length} values, expected {expected.Length}).");
        }
    }

    private static void TestHistoryLengthChangeKeepsNewestColumnsInOrder()
    {
        const int bins = 512 / 2 + 1;

        // Wide dB range so that the amplitude ramp produces distinct, unclamped column values.
        var renderer = new SpectrogramRenderer(new ScopeTheme(), ColorMap.Viridis())
        {
            FftSize = 512,
            HistoryLength = 128,
            MinDb = -200f,
            MaxDb = 100f,
        };

        for (int k = 0; k < 100; k++)
        {
            renderer.PushSamples(AmplitudeFrame(512, 0.01f * (k + 1)));
        }

        float[] full = renderer.SnapshotMagnitudeHistory();
        if (full.Length != 100 * bins)
        {
            throw new InvalidOperationException($"History precondition: expected {100 * bins} values, got {full.Length}.");
        }

        if (full.AsSpan(0, bins).SequenceEqual(full.AsSpan(99 * bins, bins)))
        {
            throw new InvalidOperationException("History precondition: oldest and newest columns must differ.");
        }

        // Shrink: the newest 64 of the 100 columns remain, in the same order.
        renderer.HistoryLength = 64;
        float[] shrunk = renderer.SnapshotMagnitudeHistory();
        if (shrunk.Length != 64 * bins)
        {
            throw new InvalidOperationException($"Shrink: expected {64 * bins} values, got {shrunk.Length}.");
        }

        ExpectEqualColumns(shrunk, full.AsSpan(36 * bins), "Shrink HistoryLength 128 -> 64");

        // Grow: nothing is lost and no columns are invented.
        renderer.HistoryLength = 256;
        float[] grown = renderer.SnapshotMagnitudeHistory();
        ExpectEqualColumns(grown, shrunk, "Grow HistoryLength 64 -> 256");

        // New frames append after the kept columns, so the newest column is the last one pushed.
        renderer.PushSamples(AmplitudeFrame(512, 1.5f));
        float[] appended = renderer.SnapshotMagnitudeHistory();
        if (appended.Length != 65 * bins)
        {
            throw new InvalidOperationException($"Grow then push: expected {65 * bins} values, got {appended.Length}.");
        }

        ExpectEqualColumns(appended.AsSpan(0, 64 * bins), shrunk, "Grow then push keeps earlier columns");

        Console.WriteLine("  PASS: HistoryLength shrink and grow keep the newest columns in chronological order");
    }

    private static void TestFftSizeChangeDropsHistoryWithoutThrowing()
    {
        // HistoryLength 64 keeps 64 x 4097 below RingBuffer.MaxCapacity for the 8192-point FFT.
        var renderer = new SpectrogramRenderer(new ScopeTheme(), ColorMap.Viridis())
        {
            FftSize = 1024,
            HistoryLength = 64,
        };

        for (int k = 0; k < 5; k++)
        {
            renderer.PushSamples(AmplitudeFrame(1024, 0.5f));
        }

        if (renderer.SnapshotMagnitudeHistory().Length != 5 * (1024 / 2 + 1))
        {
            throw new InvalidOperationException("FFT resize precondition: expected 5 stored columns before resize.");
        }

        renderer.FftSize = 8192;
        if (renderer.SnapshotMagnitudeHistory().Length != 0)
        {
            throw new InvalidOperationException("FFT resize: history must be empty after an FftSize change.");
        }

        renderer.PushSamples(AmplitudeFrame(8192, 0.5f));
        if (renderer.SnapshotMagnitudeHistory().Length != 8192 / 2 + 1)
        {
            throw new InvalidOperationException("FFT resize: one new 8192-point column should be the only stored column.");
        }

        Console.WriteLine("  PASS: FftSize change to 8192 does not throw and drops the magnitude history");
    }

    private static void ExpectArgumentOutOfRange(Action action, string caseName)
    {
        try
        {
            action();
        }
        catch (ArgumentOutOfRangeException)
        {
            return;
        }

        throw new InvalidOperationException($"{caseName}: expected ArgumentOutOfRangeException was not thrown.");
    }

    private static void TestDbRangeRejectsEqualInvertedAndNonFiniteBounds()
    {
        // Defaults are MinDb -90 and MaxDb 0; every rejected assignment must leave both bounds unchanged.
        var renderer = new SpectrogramRenderer(new ScopeTheme(), ColorMap.Viridis());

        ExpectArgumentOutOfRange(() => renderer.MinDb = 0f, "MinDb equal to MaxDb");
        ExpectArgumentOutOfRange(() => renderer.MaxDb = -90f, "MaxDb equal to MinDb");
        ExpectArgumentOutOfRange(() => renderer.MinDb = 10f, "MinDb above MaxDb (inverted)");
        ExpectArgumentOutOfRange(() => renderer.MaxDb = -100f, "MaxDb below MinDb (inverted)");
        ExpectArgumentOutOfRange(() => renderer.MinDb = float.NaN, "MinDb NaN");
        ExpectArgumentOutOfRange(() => renderer.MaxDb = float.NaN, "MaxDb NaN");
        ExpectArgumentOutOfRange(() => renderer.MinDb = float.NegativeInfinity, "MinDb -Inf");
        ExpectArgumentOutOfRange(() => renderer.MaxDb = float.PositiveInfinity, "MaxDb +Inf");

        if (renderer.MinDb != -90f || renderer.MaxDb != 0f)
        {
            throw new InvalidOperationException(
                $"Rejected DB range: bounds changed to {renderer.MinDb} .. {renderer.MaxDb}.");
        }

        // A valid pair still applies, and the normalization uses the new range.
        renderer.MinDb = -120f;
        renderer.MaxDb = -20f;
        if (renderer.MinDb != -120f || renderer.MaxDb != -20f)
        {
            throw new InvalidOperationException("Valid DB range: bounds were not stored.");
        }

        Console.WriteLine("  PASS: MinDb/MaxDb reject equal, inverted and non-finite bounds and keep the previous range");
    }

    private static void TestSetDbRangeAcceptsRangeThatMovesPastCurrentBounds()
    {
        // Defaults are -90 .. 0. A range entirely above the current MaxDb only works if MaxDb moves first.
        var renderer = new SpectrogramRenderer(new ScopeTheme(), ColorMap.Viridis());
        renderer.SetDbRange(10f, 20f);
        if (renderer.MinDb != 10f || renderer.MaxDb != 20f)
        {
            throw new InvalidOperationException(
                $"SetDbRange above current range: expected 10 .. 20, got {renderer.MinDb} .. {renderer.MaxDb}.");
        }

        // A range entirely below the current MinDb only works if MinDb moves first.
        renderer.SetDbRange(-200f, -150f);
        if (renderer.MinDb != -200f || renderer.MaxDb != -150f)
        {
            throw new InvalidOperationException(
                $"SetDbRange below current range: expected -200 .. -150, got {renderer.MinDb} .. {renderer.MaxDb}.");
        }

        ExpectArgumentOutOfRange(() => renderer.SetDbRange(-60f, -60f), "SetDbRange equal bounds");
        ExpectArgumentOutOfRange(() => renderer.SetDbRange(float.NaN, 0f), "SetDbRange NaN");
        if (renderer.MinDb != -200f || renderer.MaxDb != -150f)
        {
            throw new InvalidOperationException("SetDbRange rejected input: range must be unchanged.");
        }

        Console.WriteLine("  PASS: SetDbRange applies ranges that move past the current bounds and rejects invalid input");
    }

    private static void TestThemeSetterChangesGridColour()
    {
        // A colour map with fully transparent stops makes the cells invisible, so only the grid reaches the bitmap.
        var clearMap = new ColorMap(new[] { SKColors.Transparent, SKColors.Transparent });
        var renderer = new SpectrogramRenderer(GridTheme(Color.FromRgb(255, 0, 0)), clearMap)
        {
            FftSize = 512,
            HistoryLength = 128, // two time markers, so one vertical grid line at the horizontal centre
        };
        renderer.PushSamples(AmplitudeFrame(512, 0.5f));

        SKColor before = CentreGridLineColour(renderer);
        ExpectColourClose(before, SKColors.Red, "Grid colour before Theme change");

        renderer.Theme = GridTheme(Color.FromRgb(0, 0, 255));
        SKColor after = CentreGridLineColour(renderer);
        ExpectColourClose(after, SKColors.Blue, "Grid colour after Theme change");

        ExpectArgumentNull(() => renderer.Theme = null!, "Theme null");
        ExpectColourClose(CentreGridLineColour(renderer), SKColors.Blue, "Grid colour after rejected null Theme");

        Console.WriteLine("  PASS: setting Theme changes the grid colour drawn by the spectrogram");
    }

    private static ScopeTheme GridTheme(Color gridColor)
    {
        return new ScopeTheme { GridColor = gridColor, GridThickness = 4f };
    }

    private static SKColor CentreGridLineColour(SpectrogramRenderer renderer)
    {
        // Canvas is 200 px wide, so the single time marker sits at x = 100 with a 2 px stroke.
        using var bitmap = new SKBitmap(200, 100);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        renderer.Render(canvas, new SKRect(0, 0, 200, 100));

        SKColor best = SKColors.Transparent;
        for (int y = 0; y < bitmap.Height; y++)
        {
            SKColor pixel = bitmap.GetPixel(100, y);
            if (pixel.Alpha > best.Alpha)
            {
                best = pixel;
            }
        }

        if (best.Alpha == 0)
        {
            throw new InvalidOperationException("Grid colour: no grid pixels were drawn on the centre line.");
        }

        return best;
    }

    private static void ExpectColourClose(SKColor actual, SKColor expected, string caseName)
    {
        // Premultiplied storage rounds the colour channels slightly, so allow a small tolerance.
        const int tolerance = 2;
        if (Math.Abs(actual.Red - expected.Red) > tolerance
            || Math.Abs(actual.Green - expected.Green) > tolerance
            || Math.Abs(actual.Blue - expected.Blue) > tolerance)
        {
            throw new InvalidOperationException(
                $"{caseName}: expected RGB {expected.Red},{expected.Green},{expected.Blue}, got {actual.Red},{actual.Green},{actual.Blue}.");
        }
    }

    private static void ExpectArgumentNull(Action action, string caseName)
    {
        try
        {
            action();
        }
        catch (ArgumentNullException)
        {
            return;
        }

        throw new InvalidOperationException($"{caseName}: expected ArgumentNullException was not thrown.");
    }
}
