using System;
using SkiaSharp;

namespace SkiaScope;

/// <summary>Console self-checks for <c>WaveformRendererBuilder</c> and <c>WaveformRenderer</c>; run them with <c>Run()</c>.</summary>
public static class WaveformRendererBuilderTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running WaveformRendererBuilderTests...");

        TestDefaultBuild();
        TestEachSetterReturnsSameBuilder();
        TestChainedConfigurationIsApplied();
        TestTriggerOverloads();
        TestNullTriggerIsRejected();
        TestBuiltRendererIsIsolatedFromBuilder();
        TestValidationFailuresOnBuild();
        TestInvalidCombinationsOnBuild();
        TestBuildReportsAllViolations();
        TestRendererSmokeRender();

        Console.WriteLine("All WaveformRendererBuilderTests passed successfully.");
    }

    private static void TestDefaultBuild()
    {
        Console.WriteLine(" Testing default build...");

        WaveformRenderer renderer = new WaveformRendererBuilder().Build();

        AssertEqual(new SKColor(0x00, 0xFF, 0x66), renderer.StrokeColor, "default StrokeColor");
        AssertEqual(1.5f, renderer.StrokeWidth, "default StrokeWidth");
        AssertEqual(1f, renderer.AmplitudeScale, "default AmplitudeScale");
        AssertTrue(renderer.Trigger is null, "default Trigger is null");
        AssertEqual(800, renderer.Width, "default Width");
        AssertEqual(200, renderer.Height, "default Height");

        Console.WriteLine(" ✓ Default build yields default configuration");
    }

    private static void TestEachSetterReturnsSameBuilder()
    {
        Console.WriteLine(" Testing setters return the builder for chaining...");

        var builder = new WaveformRendererBuilder();

        AssertTrue(ReferenceEquals(builder, builder.WithStrokeColor(SKColors.Red)), "WithStrokeColor returns builder");
        AssertTrue(ReferenceEquals(builder, builder.WithStrokeWidth(2f)), "WithStrokeWidth returns builder");
        AssertTrue(ReferenceEquals(builder, builder.WithAmplitudeScale(1.25f)), "WithAmplitudeScale returns builder");
        AssertTrue(ReferenceEquals(builder, builder.WithTrigger(EdgeTrigger.CreateWithDefaultHysteresis(0f))), "WithTrigger(EdgeTrigger) returns builder");
        AssertTrue(ReferenceEquals(builder, builder.WithTrigger(new AutoTrigger(TimeSpan.FromMilliseconds(50)))), "WithTrigger(AutoTrigger) returns builder");
        AssertTrue(ReferenceEquals(builder, builder.WithSize(320, 120)), "WithSize returns builder");

        Console.WriteLine(" ✓ Every setter returns the same builder instance");
    }

    private static void TestChainedConfigurationIsApplied()
    {
        Console.WriteLine(" Testing chained configuration...");

        var trigger = new EdgeTrigger(0.1f, 0.05f, 16);

        WaveformRenderer renderer = new WaveformRendererBuilder()
            .WithStrokeColor(SKColors.Orange)
            .WithStrokeWidth(3f)
            .WithAmplitudeScale(2.5f)
            .WithTrigger(trigger)
            .WithSize(640, 240)
            .Build();

        AssertEqual(SKColors.Orange, renderer.StrokeColor, "chained StrokeColor");
        AssertEqual(3f, renderer.StrokeWidth, "chained StrokeWidth");
        AssertEqual(2.5f, renderer.AmplitudeScale, "chained AmplitudeScale");
        AssertTrue(ReferenceEquals(trigger, renderer.Trigger), "chained Trigger is the supplied instance");
        AssertEqual(640, renderer.Width, "chained Width");
        AssertEqual(240, renderer.Height, "chained Height");

        Console.WriteLine(" ✓ Chained values are applied to the built renderer");
    }

    private static void TestTriggerOverloads()
    {
        Console.WriteLine(" Testing WithTrigger overloads...");

        var auto = new AutoTrigger(TimeSpan.FromMilliseconds(100));
        WaveformRenderer renderer = new WaveformRendererBuilder().WithTrigger(auto).Build();
        AssertTrue(ReferenceEquals(auto, renderer.Trigger), "AutoTrigger overload stores the instance");

        Console.WriteLine(" ✓ EdgeTrigger and AutoTrigger overloads both accepted");
    }

    private static void TestNullTriggerIsRejected()
    {
        Console.WriteLine(" Testing null trigger rejection...");

        AssertThrows<ArgumentNullException>(
            () => new WaveformRendererBuilder().WithTrigger((EdgeTrigger)null!),
            "null EdgeTrigger");
        AssertThrows<ArgumentNullException>(
            () => new WaveformRendererBuilder().WithTrigger((AutoTrigger)null!),
            "null AutoTrigger");

        Console.WriteLine(" ✓ Null triggers throw ArgumentNullException");
    }

    private static void TestBuiltRendererIsIsolatedFromBuilder()
    {
        Console.WriteLine(" Testing built renderer is immutable with respect to the builder...");

        var builder = new WaveformRendererBuilder().WithStrokeWidth(2f).WithSize(400, 100);
        WaveformRenderer first = builder.Build();

        builder.WithStrokeWidth(5f).WithSize(900, 300).WithAmplitudeScale(4f);
        WaveformRenderer second = builder.Build();

        AssertEqual(2f, first.StrokeWidth, "first StrokeWidth unchanged after builder reuse");
        AssertEqual(400, first.Width, "first Width unchanged after builder reuse");
        AssertEqual(1f, first.AmplitudeScale, "first AmplitudeScale unchanged after builder reuse");
        AssertEqual(5f, second.StrokeWidth, "second StrokeWidth reflects new builder state");
        AssertEqual(900, second.Width, "second Width reflects new builder state");

        Console.WriteLine(" ✓ Renderers keep the configuration they were built with");
    }

    private static void TestValidationFailuresOnBuild()
    {
        Console.WriteLine(" Testing per-setting validation on Build...");

        AssertThrowsWith(() => new WaveformRendererBuilder().WithStrokeWidth(0f).Build(), "StrokeWidth must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithStrokeWidth(float.NaN).Build(), "StrokeWidth must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithStrokeWidth(WaveformRendererOptions.MaxStrokeWidth + 1f).Build(), "StrokeWidth must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithAmplitudeScale(0f).Build(), "AmplitudeScale must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithAmplitudeScale(float.PositiveInfinity).Build(), "AmplitudeScale must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithAmplitudeScale(-1f).Build(), "AmplitudeScale must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithSize(0, 100).Build(), "Width must be");
        AssertThrowsWith(() => new WaveformRendererBuilder().WithSize(100, -1).Build(), "Height must be");

        Console.WriteLine(" ✓ Out-of-range values are rejected on Build");
    }

    private static void TestInvalidCombinationsOnBuild()
    {
        Console.WriteLine(" Testing invalid combinations on Build...");

        // Fully transparent stroke: the waveform would be invisible.
        AssertThrowsWith(
            () => new WaveformRendererBuilder().WithStrokeColor(SKColors.Transparent).Build(),
            "must not be fully transparent");

        // Stroke wider than half the height: the trace cannot fit inside the view.
        AssertThrowsWith(
            () => new WaveformRendererBuilder().WithSize(800, 20).WithStrokeWidth(11f).Build(),
            "must not exceed half of Height");

        // Boundary: exactly half the height is allowed.
        WaveformRenderer fits = new WaveformRendererBuilder().WithSize(800, 20).WithStrokeWidth(10f).Build();
        AssertEqual(10f, fits.StrokeWidth, "stroke exactly half of height is accepted");

        // Transparent stroke with a non-transparent color is fine; only alpha 0 is rejected.
        WaveformRenderer semi = new WaveformRendererBuilder().WithStrokeColor(new SKColor(255, 255, 255, 1)).Build();
        AssertEqual((byte)1, semi.StrokeColor.Alpha, "near-transparent stroke accepted");

        Console.WriteLine(" ✓ Invalid combinations are rejected; boundary values are accepted");
    }

    private static void TestBuildReportsAllViolations()
    {
        Console.WriteLine(" Testing Build reports every violation...");

        var ex = AssertThrows<WaveformRendererOptionsException>(
            () => new WaveformRendererBuilder()
                .WithStrokeColor(SKColors.Transparent)
                .WithStrokeWidth(-2f)
                .WithAmplitudeScale(0f)
                .WithSize(0, 0)
                .Build(),
            "multiple violations");

        AssertTrue(ex.Violations.Count >= 5, $"expected at least 5 violations, got {ex.Violations.Count}");
        AssertContains(ex.Message, "StrokeColor");
        AssertContains(ex.Message, "StrokeWidth");
        AssertContains(ex.Message, "AmplitudeScale");
        AssertContains(ex.Message, "Width");
        AssertContains(ex.Message, "Height");

        Console.WriteLine(" ✓ Exception lists all violations");
    }

    private static void TestRendererSmokeRender()
    {
        Console.WriteLine(" Testing render smoke path...");

        WaveformRenderer renderer = new WaveformRendererBuilder()
            .WithStrokeColor(SKColors.Lime)
            .WithSize(64, 32)
            .WithTrigger(EdgeTrigger.CreateWithDefaultHysteresis(0f))
            .Build();

        using var bitmap = new SKBitmap(64, 32);
        using var canvas = new SKCanvas(bitmap);

        // Nothing pushed yet: must not throw.
        renderer.Render(canvas, new SKRect(0, 0, 64, 32));

        var samples = new float[512];
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = (float)Math.Sin(2 * Math.PI * i / 64.0);
        }

        samples[10] = float.NaN; // non-finite input must be tolerated
        renderer.PushSamples(samples);
        renderer.Render(canvas, new SKRect(0, 0, 64, 32));

        AssertThrows<ArgumentOutOfRangeException>(
            () => renderer.Render(canvas, new SKRect(0, 0, 0, 32)),
            "zero-width bounds");

        Console.WriteLine(" ✓ Render draws without error and rejects empty bounds");
    }

    private static void AssertTrue(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception($"Assertion failed: {message}");
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"Assertion failed: {message}. Expected {expected}, got {actual}");
        }
    }

    private static void AssertContains(string text, string fragment)
    {
        if (!text.Contains(fragment, StringComparison.Ordinal))
        {
            throw new Exception($"Assertion failed: '{text}' does not contain '{fragment}'");
        }
    }

    private static void AssertThrowsWith(Action action, string messageFragment)
    {
        try
        {
            action();
        }
        catch (WaveformRendererOptionsException ex)
        {
            AssertContains(ex.Message, messageFragment);
            return;
        }

        throw new Exception($"Assertion failed: expected WaveformRendererOptionsException containing '{messageFragment}'");
    }

    private static TException AssertThrows<TException>(Action action, string context)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException ex)
        {
            return ex;
        }

        throw new Exception($"Assertion failed: expected {typeof(TException).Name} for {context}");
    }
}
