using System;
using System.Collections.Generic;
using System.Linq;
using SkiaSharp;

namespace SkiaScope;

/// <summary>Console self-checks for <c>ColorMap</c> stop validation; run them with <c>Run()</c>.</summary>
public static class ColorMapTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running ColorMapTests...");

        TestAtLeastTwoStopsRule();
        TestPositionRangeRule();
        TestSortedRule();
        TestNoDuplicatePositionsRule();
        TestFirstStopAtZeroRule();
        TestLastStopAtOneRule();
        TestStopAtExactlyOneIsAccepted();
        TestValidMapIsAccepted();
        TestSKColorConstructorSpacesStopsEvenly();
        TestExceptionReportsStopIndex();
        TestBuiltInPresetsAreValid();
        TestNullStopArrayIsRejected();
        TestEmptyStopArrayIsRejected();
        TestNaNLookupReturnsSentinel();
        TestToLutSingleEntrySamplesPositionZero();
        TestExceptionHierarchy();
        TestParseValidDefinitions();
        TestParseNullAndEmptyAreRejected();
        TestParseRejectsMalformedHexColor();
        TestParseRejectsUnknownNamedColor();
        TestParseRejectsBadPosition();
        TestParseRejectsInconsistentStopCount();
        TestParseWrapsValidationFailures();
        TestMapClampsOutOfRangeValues();
        TestMapDbClampsOutOfRangeValues();

        Console.WriteLine("All ColorMapTests passed successfully.");
    }

    private static void TestExceptionHierarchy()
    {
        Console.WriteLine(" Testing exception hierarchy...");

        // Cast to object so the compiler does not flag the type tests as always-true.
        var invalid = ExpectInvalid(Stops(0.1f, 1f), "hierarchy sample");
        AssertTrue((object)invalid is ColorMapException, "InvalidColorMapException is a ColorMapException");
        AssertTrue((object)invalid is ArgumentException, "InvalidColorMapException stays an ArgumentException");

        var parse = ExpectColorMapException(() => ColorMap.Parse("Nope,Red"), "hierarchy parse");
        AssertTrue((object)parse is ArgumentException, "ColorMapException is an ArgumentException");

        Console.WriteLine(" ✓ ColorMapException is the base of InvalidColorMapException and remains an ArgumentException");
    }

    private static void TestParseValidDefinitions()
    {
        Console.WriteLine(" Testing valid definitions parse...");

        var evenly = ColorMap.Parse("#000, Red, #ffffff");
        AssertEqual(3, evenly.StopCount, "evenly spaced StopCount");
        AssertEqual(0.5f, evenly.Stops[1].Position, "evenly spaced middle position");
        AssertEqual(SKColors.Red, evenly.Stops[1].Color, "named color is case-insensitive when lower-case");

        var explicitStops = ColorMap.Parse("#000000@0, #ff0000@0.25, white@1");
        AssertEqual(3, explicitStops.StopCount, "explicit StopCount");
        AssertEqual(SKColors.Red, explicitStops.Map(0.25f), "explicit position maps to its color");
        AssertEqual(SKColors.White, explicitStops.Map(1f), "explicit last stop maps to its color");

        var alpha = ColorMap.Parse("#80ff0000, #ff0000ff");
        AssertEqual(new SKColor(255, 0, 0, 128), alpha.Stops[0].Color, "#AARRGGBB-style 8-digit hex keeps alpha");

        Console.WriteLine(" ✓ Hex, named and explicitly positioned definitions parse");
    }

    private static void TestParseNullAndEmptyAreRejected()
    {
        Console.WriteLine(" Testing null and empty definitions...");

        AssertThrows<ArgumentNullException>(() => _ = ColorMap.Parse(null!), "Parse(null)");

        foreach (var text in new[] { "", "   ", "Red", "#000000@0" })
        {
            var ex = ExpectColorMapException(() => _ = ColorMap.Parse(text), $"Parse(\"{text}\")");
            AssertContains(ex.Message, "color map");
        }

        var emptyStop = ExpectColorMapException(() => _ = ColorMap.Parse("Red,,Blue"), "empty middle stop");
        AssertContains(emptyStop.Message, "stop 1");
        AssertContains(emptyStop.Message, "Red,,Blue");

        Console.WriteLine(" ✓ Null, empty and single-stop definitions are rejected with context");
    }

    private static void TestParseRejectsMalformedHexColor()
    {
        Console.WriteLine(" Testing malformed hex colors...");

        foreach (var bad in new[] { "#GG0000", "#12345", "#", "#ff00001" })
        {
            var ex = ExpectColorMapException(() => _ = ColorMap.Parse($"Black, {bad}, White"), $"hex {bad}");
            AssertContains(ex.Message, "stop 1");
            AssertContains(ex.Message, bad);
            AssertTrue(ex.ParamName == "definition", "hex failure reports the definition parameter");
        }

        Console.WriteLine(" ✓ Malformed hex colors are rejected with the stop index and token");
    }

    private static void TestParseRejectsUnknownNamedColor()
    {
        Console.WriteLine(" Testing unknown named colors...");

        var ex = ExpectColorMapException(() => _ = ColorMap.Parse("Black, Chartreusey, White"), "unknown name");
        AssertContains(ex.Message, "Chartreusey");
        AssertContains(ex.Message, "stop 1");

        Console.WriteLine(" ✓ Unknown named colors are rejected with the stop index and token");
    }

    private static void TestParseRejectsBadPosition()
    {
        Console.WriteLine(" Testing unreadable positions...");

        var notANumber = ExpectColorMapException(() => _ = ColorMap.Parse("Black@0, White@abc"), "non-numeric position");
        AssertContains(notANumber.Message, "abc");
        AssertContains(notANumber.Message, "stop 1");

        var missing = ExpectColorMapException(() => _ = ColorMap.Parse("Black@0, White@"), "empty position");
        AssertContains(missing.Message, "stop 1");

        Console.WriteLine(" ✓ Unreadable positions are rejected with the stop index and token");
    }

    private static void TestParseRejectsInconsistentStopCount()
    {
        Console.WriteLine(" Testing inconsistent explicit and implicit positions...");

        var mixed = ExpectColorMapException(() => _ = ColorMap.Parse("Black@0, Red, White@1"), "mixed positions");
        AssertContains(mixed.Message, "inconsistent stop count");
        AssertContains(mixed.Message, "2 of 3");
        AssertContains(mixed.Message, "Black@0, Red, White@1");

        Console.WriteLine(" ✓ Mixing explicit and implicit positions is rejected");
    }

    private static void TestParseWrapsValidationFailures()
    {
        Console.WriteLine(" Testing validation failures are wrapped with the definition...");

        // Parses fine, but the last stop is not at 1.
        var ex = ExpectColorMapException(() => _ = ColorMap.Parse("Black@0, White@0.5"), "last stop not at 1");
        AssertContains(ex.Message, "Black@0, White@0.5");
        AssertContains(ex.Message, "last stop must be at position 1");
        AssertTrue(ex.InnerException is InvalidColorMapException, "wrapped exception keeps the InvalidColorMapException cause");

        // A single color parses to one stop, which the validator rejects.
        var single = ExpectColorMapException(() => _ = ColorMap.Parse("Black"), "single color");
        AssertTrue(single.InnerException is InvalidColorMapException, "single-stop failure keeps its cause");
        AssertContains(single.Message, "at least 2 color stops");

        Console.WriteLine(" ✓ Validation failures surface as ColorMapException with the original cause");
    }

    private static void TestMapClampsOutOfRangeValues()
    {
        Console.WriteLine(" Testing Map clamps out-of-range values...");

        var map = ColorMap.Grayscale();
        var first = map.Stops[0].Color;
        var last = map.Stops[^1].Color;

        AssertEqual(first, map.Map(-0.0001f), "just below 0 clamps to first");
        AssertEqual(first, map.Map(-1e9f), "large negative clamps to first");
        AssertEqual(first, map.Map(float.MinValue), "float.MinValue clamps to first");
        AssertEqual(last, map.Map(1.0001f), "just above 1 clamps to last");
        AssertEqual(last, map.Map(1e9f), "large positive clamps to last");
        AssertEqual(last, map.Map(float.MaxValue), "float.MaxValue clamps to last");
        AssertEqual(first, map.Map(-float.Epsilon), "negative denormal clamps to first");

        // Explicitly positioned maps clamp the same way.
        var explicitMap = ColorMap.Parse("#000000@0, #ffffff@1");
        AssertEqual(SKColors.Black, explicitMap.Map(-5f), "explicit map clamps below range");
        AssertEqual(SKColors.White, explicitMap.Map(5f), "explicit map clamps above range");

        Console.WriteLine(" ✓ Out-of-range values clamp to the end colors without throwing");
    }

    private static void TestMapDbClampsOutOfRangeValues()
    {
        Console.WriteLine(" Testing MapDb clamps out-of-range decibels...");

        var map = ColorMap.Grayscale();
        AssertEqual(map.Stops[0].Color, ColorMapExtras.MapDb(map, -200f), "below minDb clamps to first");
        AssertEqual(ColorMap.NegativeInfinitySentinelColor, ColorMapExtras.MapDb(map, float.NegativeInfinity), "negative infinity keeps sentinel rule");
        AssertEqual(map.Stops[^1].Color, ColorMapExtras.MapDb(map, 12f), "above maxDb clamps to last");
        AssertEqual(map.Stops[^1].Color, ColorMapExtras.MapDb(map, float.MaxValue), "float.MaxValue clamps to last");

        Console.WriteLine(" ✓ MapDb clamps decibel values outside [minDb, maxDb]");
    }

    private static ColorMapException ExpectColorMapException(Action action, string label)
    {
        try
        {
            action();
        }
        catch (ColorMapException ex)
        {
            return ex;
        }

        throw new Exception($"Assertion failed: {label} should throw ColorMapException");
    }

    private static void TestNullStopArrayIsRejected()
    {
        Console.WriteLine(" Testing null stop array rule...");

        AssertThrows<ArgumentNullException>(() => ColorMap.Validate(null!), "Validate(null)");
        AssertThrows<ArgumentNullException>(() => _ = new ColorMap((ColorStop[])null!), "ColorStop[] constructor with null");
        AssertThrows<ArgumentNullException>(() => _ = new ColorMap((SKColor[])null!), "SKColor[] constructor with null");

        Console.WriteLine(" ✓ Null stop arrays are rejected with ArgumentNullException");
    }

    private static void TestEmptyStopArrayIsRejected()
    {
        Console.WriteLine(" Testing empty stop array rule...");

        var fromStops = ExpectInvalid(Array.Empty<ColorStop>(), "empty ColorStop[]");
        AssertEqual(-1, fromStops.Index, "empty ColorStop[] index");

        var fromColors = ExpectInvalidColors(Array.Empty<SKColor>(), "empty SKColor[]");
        AssertEqual(-1, fromColors.Index, "empty SKColor[] index");

        Console.WriteLine(" ✓ Empty stop arrays are rejected with InvalidColorMapException");
    }

    private static void TestNaNLookupReturnsSentinel()
    {
        Console.WriteLine(" Testing NaN lookup handling...");

        var map = ColorMap.Grayscale();
        AssertEqual(ColorMap.NaNSentinelColor, map.Map(float.NaN), "Map(NaN) returns NaN sentinel");

        var extras = ColorMapExtras.MapDb(map, float.NaN);
        AssertEqual(ColorMap.NaNSentinelColor, extras, "MapDb(NaN) returns NaN sentinel");

        var lut = map.ToLut(256);
        AssertTrue(Array.IndexOf(lut, ColorMap.NaNSentinelColor) < 0, "ToLut never yields the NaN sentinel");

        Console.WriteLine(" ✓ NaN input yields the NaN sentinel without throwing");
    }

    private static void TestToLutSingleEntrySamplesPositionZero()
    {
        Console.WriteLine(" Testing single-entry LUT...");

        var map = new ColorMap(new[] { SKColors.Red, SKColors.Blue });
        var lut = map.ToLut(1);
        AssertEqual(1, lut.Length, "single-entry LUT length");
        AssertEqual(SKColors.Red, lut[0], "single-entry LUT samples position 0");

        Console.WriteLine(" ✓ ToLut(1) returns the color at position 0");
    }

    private static void AssertThrows<TException>(Action action, string label) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new Exception($"Assertion failed: {label} should throw {typeof(TException).Name}");
    }

    private static void TestAtLeastTwoStopsRule()
    {
        Console.WriteLine(" Testing at-least-two-stops rule...");

        var empty = ExpectInvalid(Stops(), "empty");
        AssertEqual(-1, empty.Index, "empty index");
        AssertContains(empty.Message, "at least 2 color stops");

        var single = ExpectInvalid(Stops(0f), "single");
        AssertEqual(-1, single.Index, "single index");

        var singleColor = ExpectInvalidColors(new[] { SKColors.Black }, "single SKColor");
        AssertEqual(-1, singleColor.Index, "single SKColor index");

        Console.WriteLine(" ✓ At least 2 stops are required");
    }

    private static void TestPositionRangeRule()
    {
        Console.WriteLine(" Testing position range rule...");

        var below = ExpectInvalid(Stops(0f, -0.1f, 1f), "position -0.1");
        AssertEqual(1, below.Index, "below-range index");
        AssertContains(below.Message, "outside [0, 1]");

        var above = ExpectInvalid(Stops(0f, 1.5f), "position 1.5");
        AssertEqual(1, above.Index, "above-range index");

        var nan = ExpectInvalid(Stops(0f, float.NaN, 1f), "position NaN");
        AssertEqual(1, nan.Index, "NaN index");

        var infinity = ExpectInvalid(Stops(0f, float.PositiveInfinity), "position +Infinity");
        AssertEqual(1, infinity.Index, "infinity index");

        Console.WriteLine(" ✓ Positions must lie in [0, 1]");
    }

    private static void TestSortedRule()
    {
        Console.WriteLine(" Testing sorted rule...");

        var unsorted = ExpectInvalid(Stops(0f, 0.6f, 0.4f, 1f), "unsorted");
        AssertEqual(2, unsorted.Index, "unsorted index");
        AssertContains(unsorted.Message, "sorted by position");

        Console.WriteLine(" ✓ Stops must be sorted by position");
    }

    private static void TestNoDuplicatePositionsRule()
    {
        Console.WriteLine(" Testing no-duplicate-positions rule...");

        var duplicate = ExpectInvalid(Stops(0f, 0.5f, 0.5f, 1f), "duplicate");
        AssertEqual(2, duplicate.Index, "duplicate index");
        AssertContains(duplicate.Message, "duplicates");

        var duplicateAtOne = ExpectInvalid(Stops(0f, 1f, 1f), "duplicate at 1");
        AssertEqual(2, duplicateAtOne.Index, "duplicate-at-1 index");

        Console.WriteLine(" ✓ No two stops may share a position");
    }

    private static void TestFirstStopAtZeroRule()
    {
        Console.WriteLine(" Testing first-stop-at-zero rule...");

        var offset = ExpectInvalid(Stops(0.1f, 0.5f, 1f), "first at 0.1");
        AssertEqual(0, offset.Index, "first-stop index");
        AssertContains(offset.Message, "first stop must be at position 0");

        Console.WriteLine(" ✓ The first stop must be at position 0");
    }

    private static void TestLastStopAtOneRule()
    {
        Console.WriteLine(" Testing last-stop-at-one rule...");

        var shortEnd = ExpectInvalid(Stops(0f, 0.5f, 0.9f), "last at 0.9");
        AssertEqual(2, shortEnd.Index, "last-stop index");
        AssertContains(shortEnd.Message, "last stop must be at position 1");

        Console.WriteLine(" ✓ The last stop must be at position 1");
    }

    private static void TestStopAtExactlyOneIsAccepted()
    {
        Console.WriteLine(" Testing stop at exactly 1.0 boundary...");

        // A last stop at exactly 1.0 is valid, and sampling 1.0 returns its color.
        var stops = new[]
        {
            new ColorStop(SKColors.Black, 0f),
            new ColorStop(SKColors.White, 1f),
        };
        ColorMap.Validate(stops);
        var map = new ColorMap(stops);
        AssertEqual(SKColors.White, map.Map(1f), "Map(1.0) returns last stop color");
        AssertEqual(2, map.StopCount, "boundary StopCount");

        // An interior stop at exactly 1.0 is rejected when a later stop is below it.
        var interior = ExpectInvalid(Stops(0f, 1f, 0.8f), "stop at 1.0 before 0.8");
        AssertEqual(2, interior.Index, "interior-1.0 index");

        // Just above the boundary is rejected.
        var justAbove = ExpectInvalid(Stops(0f, 1.0000001f), "position just above 1");
        AssertEqual(1, justAbove.Index, "just-above-1 index");

        Console.WriteLine(" ✓ A stop at exactly 1.0 is accepted; values just above it are not");
    }

    private static void TestValidMapIsAccepted()
    {
        Console.WriteLine(" Testing valid map is accepted...");

        var stops = new[]
        {
            new ColorStop(SKColors.Black, 0f),
            new ColorStop(SKColors.Red, 0.25f),
            new ColorStop(SKColors.Green, 0.5f),
            new ColorStop(SKColors.White, 1f),
        };
        ColorMap.Validate(stops);
        var map = new ColorMap(stops);
        AssertEqual(4, map.StopCount, "valid StopCount");
        AssertEqual(SKColors.Red, map.Map(0.25f), "Map at explicit stop returns that stop's color");

        Console.WriteLine(" ✓ A well-formed explicit map passes validation");
    }

    private static void TestSKColorConstructorSpacesStopsEvenly()
    {
        Console.WriteLine(" Testing SKColor constructor spaces stops evenly...");

        var map = new ColorMap(new[] { SKColors.Black, SKColors.Gray, SKColors.White });
        var positions = map.Stops.Select(s => s.Position).ToArray();
        AssertEqual(0f, positions[0], "first evenly spaced position");
        AssertEqual(0.5f, positions[1], "middle evenly spaced position");
        AssertEqual(1f, positions[2], "last evenly spaced position");

        Console.WriteLine(" ✓ SKColor constructor places stops evenly over [0, 1]");
    }

    private static void TestExceptionReportsStopIndex()
    {
        Console.WriteLine(" Testing exception reports stop index...");

        var ex = ExpectInvalid(Stops(0f, 0.5f, 0.2f, 1f), "index check");
        AssertEqual(2, ex.Index, "reported index");
        AssertEqual("stops", ex.ParamName ?? string.Empty, "param name");
        AssertTrue(ex is ArgumentException, "exception is ArgumentException");
        AssertContains(ex.Message, "stop 2");

        Console.WriteLine(" ✓ Exception carries the index of the offending stop");
    }

    private static void TestBuiltInPresetsAreValid()
    {
        Console.WriteLine(" Testing built-in presets are valid...");

        var presets = new (string Name, Func<ColorMap> Create)[]
        {
            ("Viridis", ColorMap.Viridis),
            ("Magma", ColorMap.Magma),
            ("Inferno", ColorMap.Inferno),
            ("Grayscale", ColorMap.Grayscale),
        };

        foreach (var (name, create) in presets)
        {
            var map = create();
            try
            {
                ColorMap.Validate(map.Stops);
            }
            catch (InvalidColorMapException ex)
            {
                throw new Exception($"Preset '{name}' failed validation: {ex.Message}", ex);
            }

            AssertEqual(16, map.StopCount, $"{name} StopCount");
        }

        Console.WriteLine(" ✓ All built-in presets pass validation");
    }

    /// <summary>Builds stops at the given positions. Colors are irrelevant to validation, so they are all black.</summary>
    private static ColorStop[] Stops(params float[] positions) => positions
        .Select(p => new ColorStop(SKColors.Black, p))
        .ToArray();

    /// <summary>Asserts that both <see cref="ColorMap.Validate"/> and the constructor reject the stops, and returns the exception.</summary>
    private static InvalidColorMapException ExpectInvalid(ColorStop[] stops, string label)
    {
        InvalidColorMapException? fromValidate = null;
        try
        {
            ColorMap.Validate(stops);
        }
        catch (InvalidColorMapException ex)
        {
            fromValidate = ex;
        }

        AssertTrue(fromValidate is not null, $"{label}: Validate should reject the stops");

        InvalidColorMapException? fromConstructor = null;
        try
        {
            _ = new ColorMap(stops);
        }
        catch (InvalidColorMapException ex)
        {
            fromConstructor = ex;
        }

        AssertTrue(fromConstructor is not null, $"{label}: constructor should reject the stops");
        AssertEqual(fromValidate!.Index, fromConstructor!.Index, $"{label}: Validate and constructor index agree");

        return fromValidate;
    }

    private static InvalidColorMapException ExpectInvalidColors(SKColor[] colors, string label)
    {
        try
        {
            _ = new ColorMap(colors);
        }
        catch (InvalidColorMapException ex)
        {
            return ex;
        }

        throw new Exception($"Assertion failed: {label}: expected InvalidColorMapException but constructor succeeded");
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
