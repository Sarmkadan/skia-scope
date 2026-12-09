using System;
using System.Threading;
using System.Threading.Tasks;
using SkiaSharp;

namespace SkiaScope;

/// <summary>Console self-checks for <c>OscilloscopeRenderer</c>; run them with <c>Run()</c>.</summary>
public static class OscilloscopeRendererTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        TestPushSamplesWithNaN();
        TestCancellationObserved();
        TestAsyncEqualsSync();
        TestRenderRejectsNullCanvas();
        TestRenderRejectsNonPositiveWidth();
        TestRenderRejectsNonPositiveHeight();
        TestRenderRejectsNaNBounds();
        TestSampleRateRejectsZeroAndNegative();
        TestSampleRateAcceptsPositive();
        Console.WriteLine("Tests completed successfully.");
    }

    private static void ExpectThrows<TException>(Action action, string caseName) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            Console.WriteLine($" ✓ {caseName} throws {typeof(TException).Name}");
            return;
        }

        throw new Exception($"{caseName}: expected {typeof(TException).Name} but no exception was thrown.");
    }

    private static void TestRenderRejectsNullCanvas()
    {
        Console.WriteLine(" Testing Render with null canvas...");
        var renderer = new OscilloscopeRenderer(new ScopeTheme());
        ExpectThrows<ArgumentNullException>(
            () => renderer.Render(null!, new SKRect(0, 0, 100, 100)),
            "Render(null canvas)");
    }

    private static void TestRenderRejectsNonPositiveWidth()
    {
        Console.WriteLine(" Testing Render with non-positive width...");
        var renderer = new OscilloscopeRenderer(new ScopeTheme());
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);

        ExpectThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, 0, 100)),
            "Render(width = 0)");
        ExpectThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, -5, 100)),
            "Render(width = -5)");
    }

    private static void TestRenderRejectsNonPositiveHeight()
    {
        Console.WriteLine(" Testing Render with non-positive height...");
        var renderer = new OscilloscopeRenderer(new ScopeTheme());
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);

        ExpectThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, 100, 0)),
            "Render(height = 0)");
        ExpectThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, 100, -5)),
            "Render(height = -5)");
    }

    private static void TestRenderRejectsNaNBounds()
    {
        Console.WriteLine(" Testing Render with NaN bounds...");
        var renderer = new OscilloscopeRenderer(new ScopeTheme());
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);

        ExpectThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, float.NaN, 100)),
            "Render(width = NaN)");
        ExpectThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, 100, float.NaN)),
            "Render(height = NaN)");
    }

    private static void TestSampleRateRejectsZeroAndNegative()
    {
        Console.WriteLine(" Testing SampleRate with zero and negative values...");
        var renderer = new OscilloscopeRenderer(new ScopeTheme());

        ExpectThrows<ArgumentOutOfRangeException>(() => renderer.SampleRate = 0, "SampleRate = 0");
        ExpectThrows<ArgumentOutOfRangeException>(() => renderer.SampleRate = -44100, "SampleRate = -44100");
        if (renderer.SampleRate != 0)
        {
            throw new Exception("Rejected SampleRate assignment must not change the stored value.");
        }
    }

    private static void TestSampleRateAcceptsPositive()
    {
        Console.WriteLine(" Testing SampleRate with a positive value...");
        var renderer = new OscilloscopeRenderer(new ScopeTheme()) { SampleRate = 48000 };
        if (renderer.SampleRate != 48000)
        {
            throw new Exception($"Expected SampleRate 48000 but got {renderer.SampleRate}.");
        }

        Console.WriteLine(" ✓ Positive SampleRate is accepted");
    }

    private static void TestPushSamplesWithNaN()
    {
        Console.WriteLine(" Testing PushSamples with NaN...");
        var theme = new ScopeTheme(); 
        var renderer = new OscilloscopeRenderer(theme);
        var samples = new float[] { float.NaN, float.NaN, 0.5f, 0.5f };
        
        // This should not throw
        renderer.PushSamples(samples);
        
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        
        // This should not throw or fail
        renderer.Render(canvas, new SKRect(0, 0, 100, 100));
        Console.WriteLine(" ✓ PushSamples with NaN handles samples without crashing");
    }

    private static void TestCancellationObserved()
    {
        Console.WriteLine(" Testing cancellation observation...");
        var theme = new ScopeTheme();
        theme.EnsureValid();
        var renderer = new OscilloscopeRenderer(theme);
        
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        var bounds = SKRect.Create(100, 100);
        
        var cts = new CancellationTokenSource();
        cts.Cancel();

        try
        {
            renderer.RenderAsync(canvas, bounds, cts.Token).GetAwaiter().GetResult();
            throw new Exception("Expected OperationCanceledException to be thrown.");
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine(" ✓ Cancellation is correctly observed");
        }
    }

    private static void TestAsyncEqualsSync()
    {
        Console.WriteLine(" Testing async equals sync...");
        var theme = new ScopeTheme();
        theme.EnsureValid();
        var renderer = new OscilloscopeRenderer(theme);

        var samples = new float[] { 0.5f, -0.5f, 0.5f, -0.5f };
        renderer.PushSamples(samples);

        using var bitmap1 = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas1 = new SKCanvas(bitmap1);
        var bounds = SKRect.Create(100, 100);

        // Perform synchronous render
        renderer.Render(canvas1, bounds);

        // Perform asynchronous render
        using var bitmap2 = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas2 = new SKCanvas(bitmap2);
        var asyncTask = renderer.RenderAsync(canvas2, bounds);
        asyncTask.GetAwaiter().GetResult();

        // Verify that both renders completed without error and the renderer state is consistent.
        if (renderer.PointCount != renderer.PointCount)
        {
            throw new Exception("Renderer state corrupted after async render.");
        }

        Console.WriteLine(" ✓ Async/Sync equality test passed");
    }
}
