using System;
using System.Collections.Generic;
using SkiaSharp;

namespace SkiaScope;

/// <summary>Console self-checks for <c>SpectrumRendererBuilder</c>; run them with <c>Run()</c>.</summary>
public static class SpectrumRendererBuilderTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running SpectrumRendererBuilderTests...");

        TestDefaultBuild();
        TestChainedConfiguration();
        TestValidationFailuresOnBuild();
        TestBuildReportsAllViolations();

        Console.WriteLine("All SpectrumRendererBuilderTests passed successfully.");
    }

    private static void TestDefaultBuild()
    {
        Console.WriteLine(" Testing default build...");

        SpectrumRendererOptions options = new SpectrumRendererBuilder().Build();

        AssertEqual(1024, options.FftSize, "default FftSize");
        AssertEqual(FftWindow.Hann, options.Window, "default Window");
        AssertEqual(-90f, options.MinDb, "default MinDb");
        AssertEqual(0f, options.MaxDb, "default MaxDb");
        AssertTrue(options.ColorMap is not null && options.ColorMap.StopCount >= 2, "default ColorMap present");
        AssertEqual(SpectrumDisplayMode.Bars, options.DisplayMode, "default DisplayMode");
        AssertEqual(800, options.Width, "default Width");
        AssertEqual(200, options.Height, "default Height");
        AssertTrue(options.IsValid(), "default build IsValid");

        Console.WriteLine(" ✓ Default build yields valid defaults");
    }

    private static void TestChainedConfiguration()
    {
        Console.WriteLine(" Testing chained configuration...");

        var colorMap = ColorMap.Inferno();
        SpectrumRendererOptions options = new SpectrumRendererBuilder()
            .WithFftSize(2048)
            .WithWindow(FftWindow.Blackman)
            .WithDbRange(-100f, -10f)
            .WithColorMap(colorMap)
            .WithDisplayMode(SpectrumDisplayMode.Line)
            .WithDimensions(1024, 256)
            .Build();

        AssertEqual(2048, options.FftSize, "FftSize");
        AssertEqual(FftWindow.Blackman, options.Window, "Window");
        AssertEqual(-100f, options.MinDb, "MinDb");
        AssertEqual(-10f, options.MaxDb, "MaxDb");
        AssertTrue(ReferenceEquals(colorMap, options.ColorMap), "ColorMap instance preserved");
        AssertEqual(SpectrumDisplayMode.Line, options.DisplayMode, "DisplayMode");
        AssertEqual(1024, options.Width, "Width");
        AssertEqual(256, options.Height, "Height");

        // Setters can be called again; the last value wins
        SpectrumRendererOptions overridden = new SpectrumRendererBuilder()
            .WithFftSize(4096)
            .WithFftSize(512)
            .Build();
        AssertEqual(512, overridden.FftSize, "last FftSize wins");

        Console.WriteLine(" ✓ Chained setters are applied to Build() output");
    }

    private static void TestValidationFailuresOnBuild()
    {
        Console.WriteLine(" Testing validation failures on Build()...");

        ExpectInvalid(b => b.WithFftSize(0), "FftSize=0", "FftSize must be a power of two");
        ExpectInvalid(b => b.WithFftSize(1000), "FftSize=1000", "FftSize must be a power of two");
        ExpectInvalid(b => b.WithFftSize(32), "FftSize=32", "FftSize must be a power of two");
        ExpectInvalid(b => b.WithFftSize(32768), "FftSize=32768", "FftSize must be a power of two");
        ExpectInvalid(b => b.WithWindow((FftWindow)99), "Window=99", "Window must be a defined FftWindow");
        ExpectInvalid(b => b.WithDbRange(0f, -90f), "MinDb>MaxDb", "MinDb must be finite and less than MaxDb");
        ExpectInvalid(b => b.WithDbRange(-60f, -60f), "MinDb==MaxDb", "MinDb must be finite and less than MaxDb");
        ExpectInvalid(b => b.WithDbRange(float.NaN, 0f), "MinDb=NaN", "MinDb must be finite and less than MaxDb");
        ExpectInvalid(b => b.WithDbRange(-90f, float.PositiveInfinity), "MaxDb=+Inf", "MinDb must be finite and less than MaxDb");
        ExpectInvalid(b => b.WithColorMap(null), "ColorMap=null", "ColorMap must not be null");
        ExpectInvalid(b => b.WithDisplayMode((SpectrumDisplayMode)42), "DisplayMode=42", "DisplayMode must be a defined");
        ExpectInvalid(b => b.WithDimensions(0, 200), "Width=0", "Width must be greater than 0");
        ExpectInvalid(b => b.WithDimensions(800, -1), "Height=-1", "Height must be greater than 0");

        Console.WriteLine(" ✓ Each invalid setting is rejected by Build()");
    }

    private static void TestBuildReportsAllViolations()
    {
        Console.WriteLine(" Testing Build() reports all violations together...");

        var ex = ExpectInvalid(
            b => b.WithFftSize(1000).WithDimensions(0, 0).WithColorMap(null),
            "multiple violations",
            null);

        AssertEqual(4, ex.Violations.Count, "violation count");
        AssertTrue(ex.InnerException is null, "no inner exception");
        AssertTrue(ex is ArgumentException, "exception derives from ArgumentException");
        AssertEqual("options", ex.ParamName ?? string.Empty, "ParamName");

        Console.WriteLine(" ✓ Build() exception lists every violation");
    }

    private static SpectrumRendererOptionsException ExpectInvalid(
        Func<SpectrumRendererBuilder, SpectrumRendererBuilder> configure,
        string label,
        string? expectedFragment)
    {
        try
        {
            configure(new SpectrumRendererBuilder()).Build();
        }
        catch (SpectrumRendererOptionsException ex)
        {
            if (expectedFragment is not null)
            {
                AssertEqual(1, ex.Violations.Count, $"violation count for {label}");
                AssertContains(ex.Violations[0], expectedFragment);
            }

            return ex;
        }

        throw new Exception($"{label}: expected SpectrumRendererOptionsException but Build() succeeded");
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
}
