using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using SkiaSharp;

namespace SkiaScope;

/// <summary>
/// A color map that maps a scalar value in [0, 1] to a color by interpolating between a sequence of color stops.
/// Typical uses are heatmaps, spectrogram intensity, and any other scalar field rendered as color.
/// </summary>
/// <remarks>
/// <para>
/// <b>Color stops.</b> A color map is an ordered list of <see cref="ColorStop"/> values. Each stop pairs a color with a
/// position in [0, 1]. Positions must be strictly ascending, the first stop must sit at 0 and the last at 1, so the
/// stops cover the whole input range. The stops are copied on construction; later changes to the array passed in do not
/// affect the map. Stops are not required to be evenly spaced.
/// </para>
/// <para>
/// <b>Interpolation.</b> For a value between two adjacent stops, the color is a straight-line blend of the two stop colors.
/// The blend is done independently on the red, green, blue and alpha channels of the 8-bit <see cref="SKColor"/> values,
/// so it operates on gamma-encoded sRGB components rather than linear light or a perceptual space such as CIELAB or
/// OKLab. Alpha is blended as a straight (non-premultiplied) value. Each channel is truncated toward zero, not rounded.
/// Blending is therefore cheap and deterministic, but mid-points are not perceptually even; use evenly spaced stops with
/// a perceptually uniform preset (<see cref="Viridis"/>, <see cref="Magma"/>, <see cref="Inferno"/>) when that matters.
/// </para>
/// <para>
/// <b>Value range.</b> Inputs are normalized to [0, 1]. Values below 0 map to the color of the first stop and values
/// above 1 map to the color of the last stop. NaN and infinities are mapped to dedicated sentinel colors instead; see
/// <see cref="Map"/>.
/// </para>
/// </remarks>
/// <example>
/// <code language="csharp">
/// // Three evenly spaced stops: black at 0, red at 0.5, white at 1.
/// var map = new ColorMap(new SKColor[] { SKColors.Black, SKColors.Red, SKColors.White });
/// SKColor mid = map.Map(0.25f); // halfway between black and red
///
/// // Explicit positions: the red band is narrow and sits near the top.
/// var banded = new ColorMap(new[]
/// {
///     new ColorStop(SKColors.Black, 0f),
///     new ColorStop(SKColors.Red, 0.9f),
///     new ColorStop(SKColors.White, 1f),
/// });
///
/// // Text definition.
/// var parsed = ColorMap.Parse("#000000, #ff0000, White");
/// </code>
/// </example>
public sealed class ColorMap
{
    /// <summary>
    /// Gets the color returned by <see cref="Map"/> for NaN input: bright magenta (255, 0, 255, 255).
    /// </summary>
    /// <remarks>
    /// The sentinel is deliberately outside the normal palette so that invalid samples stand out in a rendered scope.
    /// </remarks>
    public static SKColor NaNSentinelColor { get; } = new SKColor(255, 0, 255, 255); // Bright magenta

    /// <summary>
    /// Gets the color returned by <see cref="Map"/> for positive infinity: bright red (255, 0, 0, 255).
    /// </summary>
    public static SKColor PositiveInfinitySentinelColor { get; } = new SKColor(255, 0, 0, 255); // Bright red

    /// <summary>
    /// Gets the color returned by <see cref="Map"/> for negative infinity: bright blue (0, 0, 255, 255).
    /// </summary>
    public static SKColor NegativeInfinitySentinelColor { get; } = new SKColor(0, 0, 255, 255); // Bright blue

    private readonly ReadOnlyCollection<ColorStop> _stops;

    /// <summary>
    /// Initializes a new instance of the <see cref="ColorMap"/> class from colors that are spaced evenly over [0, 1].
    /// </summary>
    /// <remarks>
    /// The <paramref name="stops"/> colors are assigned positions <c>i / (n - 1)</c>, where <c>n</c> is the number of
    /// colors. The first color therefore sits at 0 and the last at 1. Use the <see cref="ColorStop"/> constructor for
    /// uneven spacing. The array is read, not retained.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// // Four colors: stops at 0, 1/3, 2/3 and 1.
    /// var map = new ColorMap(new SKColor[] { SKColors.Navy, SKColors.Teal, SKColors.Yellow, SKColors.White });
    /// </code>
    /// </example>
    /// <param name="stops">The colors to use in the color map, in order from position 0 to position 1. At least two are required.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stops"/> is null.</exception>
    /// <exception cref="InvalidColorMapException">Thrown when fewer than two colors are supplied. The <see cref="InvalidColorMapException.Index"/> is -1.</exception>
    public ColorMap(SKColor[] stops)
        : this(SpaceEvenly(stops))
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="ColorMap"/> class from explicitly positioned stops.
    /// </summary>
    /// <remarks>
    /// The stops are validated with <see cref="Validate"/> and then copied into an immutable list. They must already be
    /// sorted by position; the constructor does not sort them. Each call takes a snapshot, so the caller may reuse or
    /// modify the array afterward without affecting the map.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// var map = new ColorMap(new[]
    /// {
    ///     new ColorStop(SKColors.Black, 0f),
    ///     new ColorStop(SKColors.Orange, 0.2f),
    ///     new ColorStop(SKColors.White, 1f),
    /// });
    /// </code>
    /// </example>
    /// <param name="stops">The color stops to use in the color map, sorted in ascending order of position. See <see cref="Validate"/> for the rules they must satisfy.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stops"/> is null.</exception>
    /// <exception cref="InvalidColorMapException">Thrown when the stops violate any validation rule. The <see cref="InvalidColorMapException.Index"/> identifies the offending stop.</exception>
    public ColorMap(ColorStop[] stops)
    {
        Validate(stops);
        _stops = Array.AsReadOnly((ColorStop[])stops.Clone());
    }

    /// <summary>
    /// Gets the number of color stops defining this color map.
    /// </summary>
    /// <remarks>
    /// Always at least 2 for a constructed instance. The count is fixed for the lifetime of the map.
    /// </remarks>
    public int StopCount => _stops.Count;

    /// <summary>
    /// Gets the color stops defining this color map, ordered by ascending position.
    /// </summary>
    /// <remarks>
    /// The returned list is read-only and is the map's own storage, so it reflects the stops exactly as they were validated.
    /// The first stop is at position 0 and the last is at position 1.
    /// </remarks>
    public IReadOnlyList<ColorStop> Stops => _stops;

    /// <summary>
    /// Parses a color map from a text definition: a comma-separated list of stops, each written as <c>color</c> or <c>color@position</c>.
    /// </summary>
    /// <remarks>
    /// <para>A color is either a hex color (<c>#RGB</c>, <c>#ARGB</c>, <c>#RRGGBB</c> or <c>#AARRGGBB</c>) or a SkiaSharp
    /// named color such as <c>Red</c> (case-insensitive). Whitespace around each stop and around the <c>@</c> separator is ignored.</para>
    /// <para>Either every stop gives a position or none does. Stops without positions are spaced evenly over [0, 1], which
    /// is equivalent to calling the <see cref="ColorMap(SKColor[])"/> constructor. Positions are parsed with the invariant
    /// culture, so <c>0.5</c> is always the decimal form.
    /// Example: <c>"#000000, #ff0000@0.5, White"</c> is rejected; <c>"#000000@0, #ff0000@0.5, White@1"</c> is accepted.</para>
    /// <para>Parsing is strict. Errors are reported with the stop index and the full definition in the message, and the
    /// underlying cause is kept as the <see cref="Exception.InnerException"/>.</para>
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// var evenly = ColorMap.Parse("#000080, #00ffff, #ffff00");          // stops at 0, 0.5, 1
    /// var explicitPos = ColorMap.Parse("#000000@0, #ff0000@0.25, White@1");
    /// </code>
    /// </example>
    /// <param name="definition">The text definition to parse.</param>
    /// <returns>The parsed color map.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="definition"/> is null.</exception>
    /// <exception cref="ColorMapException">
    /// Thrown when the definition is empty, a stop has an unreadable color or position, the stops mix explicit and implicit
    /// positions, or the resulting stops fail validation. The message names the stop index and the full definition.
    /// </exception>
    public static ColorMap Parse(string definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        if (string.IsNullOrWhiteSpace(definition))
        {
            throw new ColorMapException($"color map definition is empty (\"{definition}\")", nameof(definition));
        }

        var tokens = definition.Split(',');
        var parsed = new (SKColor Color, float? Position)[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            parsed[i] = ParseStop(tokens[i], i, definition);
        }

        var withPosition = parsed.Count(p => p.Position.HasValue);
        if (withPosition != 0 && withPosition != parsed.Length)
        {
            throw new ColorMapException(
                $"inconsistent stop count in \"{definition}\": {withPosition} of {parsed.Length} stops give a position; " +
                "either every stop must use 'color@position' or none may", nameof(definition));
        }

        try
        {
            return withPosition == 0
                ? new ColorMap(parsed.Select(p => p.Color).ToArray())
                : new ColorMap(parsed.Select(p => new ColorStop(p.Color, p.Position!.Value)).ToArray());
        }
        catch (InvalidColorMapException ex)
        {
            throw new ColorMapException($"invalid color map definition \"{definition}\": {ex.Message}", nameof(definition), ex);
        }
    }

    /// <summary>
    /// Parses one comma-separated token of a definition, wrapping any format failure with the stop index and token text.
    /// </summary>
    private static (SKColor Color, float? Position) ParseStop(string token, int index, string definition)
    {
        var text = token.Trim();
        try
        {
            if (text.Length == 0)
            {
                throw new FormatException("the stop is empty");
            }

            var at = text.IndexOf('@');
            var colorText = (at < 0 ? text : text[..at]).Trim();
            var color = ParseColor(colorText);
            float? position = at < 0 ? null : ParsePosition(text[(at + 1)..].Trim());
            return (color, position);
        }
        catch (FormatException ex)
        {
            throw new ColorMapException(
                $"could not parse stop {index} (\"{text}\") in \"{definition}\": {ex.Message}", nameof(definition), ex);
        }
    }

    private static SKColor ParseColor(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("the color is missing");
        }

        if (text[0] == '#')
        {
            if (SKColor.TryParse(text, out var hex))
            {
                return hex;
            }

            throw new FormatException($"'{text}' is not a valid hex color (expected #RGB, #ARGB, #RRGGBB or #AARRGGBB)");
        }

        var field = typeof(SKColors).GetField(text, BindingFlags.Public | BindingFlags.Static | BindingFlags.IgnoreCase);
        if (field is not null && field.FieldType == typeof(SKColor))
        {
            return (SKColor)field.GetValue(null)!;
        }

        throw new FormatException($"'{text}' is neither a hex color nor a known SkiaSharp named color");
    }

    private static float ParsePosition(string text)
    {
        if (!float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var position))
        {
            throw new FormatException($"position '{text}' is not a number");
        }

        return position;
    }

    /// <summary>
    /// Validates a sequence of color stops against the rules required by <see cref="ColorMap"/>.
    /// </summary>
    /// <remarks>
    /// The rules a valid stop sequence must satisfy are:
    /// <list type="number">
    ///   <item><description>At least two stops are present.</description></item>
    ///   <item><description>Each position is a finite number in [0, 1]. Stops at exactly 0 and 1 are allowed. NaN is rejected.</description></item>
    ///   <item><description>Positions are sorted in ascending order.</description></item>
    ///   <item><description>No two stops share a position.</description></item>
    ///   <item><description>The first stop is at position 0.</description></item>
    ///   <item><description>The last stop is at position 1.</description></item>
    /// </list>
    /// The per-stop checks (rules 2 to 4) run from the first stop to the last; the endpoint checks (rules 5 and 6) run
    /// after them. The first violated rule is the one reported.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// // Valid: sorted, unique, spans 0 to 1.
    /// ColorMap.Validate(new[] { new ColorStop(SKColors.Black, 0f), new ColorStop(SKColors.White, 1f) });
    ///
    /// // Invalid: the last stop is at 0.9, so this throws InvalidColorMapException with Index == 1.
    /// ColorMap.Validate(new[] { new ColorStop(SKColors.Black, 0f), new ColorStop(SKColors.White, 0.9f) });
    /// </code>
    /// </example>
    /// <param name="stops">The stops to validate. Must not be null.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stops"/> is null.</exception>
    /// <exception cref="InvalidColorMapException">
    /// Thrown on the first violated rule. <see cref="InvalidColorMapException.Index"/> is the index of the offending stop
    /// (for a duplicate or out-of-order position, the later of the two), or -1 when fewer than two stops are present.
    /// </exception>
    public static void Validate(IReadOnlyList<ColorStop> stops)
    {
        ArgumentNullException.ThrowIfNull(stops);

        if (stops.Count < 2)
        {
            throw new InvalidColorMapException(-1, $"at least 2 color stops are required (has {stops.Count})");
        }

        for (var i = 0; i < stops.Count; i++)
        {
            var position = stops[i].Position;

            // Written as a negated comparison so that NaN is rejected too.
            if (!(position >= 0f && position <= 1f))
            {
                throw new InvalidColorMapException(i, $"position {position} is outside [0, 1]");
            }

            if (i == 0)
            {
                continue;
            }

            var previous = stops[i - 1].Position;
            if (position == previous)
            {
                throw new InvalidColorMapException(i, $"position {position} duplicates the previous stop");
            }

            if (position < previous)
            {
                throw new InvalidColorMapException(i, $"position {position} is before previous position {previous}; stops must be sorted by position");
            }
        }

        if (stops[0].Position != 0f)
        {
            throw new InvalidColorMapException(0, $"the first stop must be at position 0 (is {stops[0].Position})");
        }

        var last = stops.Count - 1;
        if (stops[last].Position != 1f)
        {
            throw new InvalidColorMapException(last, $"the last stop must be at position 1 (is {stops[last].Position})");
        }
    }

    /// <summary>
    /// Maps a value to a color based on the color stops in this color map.
    /// </summary>
    /// <remarks>
    /// Input handling, in order:
    /// <list type="bullet">
    ///   <item><description>NaN is mapped to <see cref="NaNSentinelColor"/>. It is not clamped and does not throw, so bad
    ///   samples stay visible in a rendered scope instead of crashing the render loop.</description></item>
    ///   <item><description>Positive infinity is mapped to <see cref="PositiveInfinitySentinelColor"/>.</description></item>
    ///   <item><description>Negative infinity is mapped to <see cref="NegativeInfinitySentinelColor"/>.</description></item>
    ///   <item><description>Any other value is clamped to [0, 1]. Values below 0 return the first stop's color and values
    ///   above 1 return the last stop's color.</description></item>
    ///   <item><description>A clamped value in [0, 1] is located between two adjacent stops and interpolated linearly per
    ///   channel, as described in the type remarks. A value exactly equal to a stop position returns that stop's color
    ///   (at a shared boundary the lower segment is evaluated, which yields the same color).</description></item>
    /// </list>
    /// The method is allocation-free and runs in O(number of stops). For bulk conversion, sample once with
    /// <see cref="ToLut(int)"/> and index the table.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// var map = ColorMap.Viridis();
    /// SKColor low = map.Map(0f);      // first stop
    /// SKColor high = map.Map(1.5f);   // clamped to 1, last stop
    /// SKColor bad = map.Map(float.NaN); // ColorMap.NaNSentinelColor
    /// </code>
    /// </example>
    /// <param name="value">The value to map. Can be any float value including NaN, ±Infinity, or values outside [0, 1].</param>
    /// <returns>The color that corresponds to the value. Returns a sentinel color for NaN and infinities. Never throws.</returns>
    public SKColor Map(float value)
    {
        // Handle NaN first
        if (float.IsNaN(value))
        {
            return NaNSentinelColor;
        }

        // Handle infinity values
        if (float.IsPositiveInfinity(value))
        {
            return PositiveInfinitySentinelColor;
        }

        if (float.IsNegativeInfinity(value))
        {
            return NegativeInfinitySentinelColor;
        }

        // Clamp regular values to [0, 1] range
        value = Math.Clamp(value, 0f, 1f);

        for (var i = 0; i < _stops.Count - 1; i++)
        {
            var from = _stops[i];
            var to = _stops[i + 1];
            if (value >= from.Position && value <= to.Position)
            {
                var t = (value - from.Position) / (to.Position - from.Position);
                return Lerp(from.Color, to.Color, t);
            }
        }

        return _stops[^1].Color;
    }

    /// <summary>
    /// Creates a lookup table (LUT) from this color map.
    /// </summary>
    /// <remarks>
    /// Entry <c>i</c> holds <c>Map(i / (size - 1))</c>, so the first entry is position 0 and the last is position 1.
    /// The table is a fresh array on every call; cache it when the map is used in a hot loop. The table is a discrete
    /// approximation: with a small <paramref name="size"/> the interpolated colors between entries are lost, so use at
    /// least as many entries as the output needs gradations (for example 256 for 8-bit intensity).
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// SKColor[] lut = ColorMap.Inferno().ToLut(256);
    /// // Index with a normalized value: lut[(int)(value01 * 255)] for value01 in [0, 1].
    /// </code>
    /// </example>
    /// <param name="size">The size of the LUT. Must be positive. A size of 1 yields the color at position 0.</param>
    /// <returns>The LUT, with entries evenly spaced over [0, 1]. Every entry is sampled through <see cref="Map"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="size"/> is not positive.</exception>
    public SKColor[] ToLut(int size)
    {
        if (size <= 0)
            throw new ArgumentOutOfRangeException(nameof(size), "Size must be positive");

        var lut = new SKColor[size];
        for (var i = 0; i < size; i++)
        {
            // A single-entry LUT would divide 0 by 0 (NaN), so it samples position 0 instead.
            var value = size == 1 ? 0f : (float)i / (size - 1);
            lut[i] = Map(value);
        }

        return lut;
    }

    private static ColorStop[] SpaceEvenly(SKColor[] colors)
    {
        ArgumentNullException.ThrowIfNull(colors);
        if (colors.Length < 2)
        {
            throw new InvalidColorMapException(-1, $"at least 2 color stops are required (has {colors.Length})");
        }

        return colors
            .Select((color, i) => new ColorStop(color, (float)i / (colors.Length - 1)))
            .ToArray();
    }

    /// <summary>
    /// Linearly interpolates between two colors.
    /// </summary>
    /// <param name="a">The first color.</param>
    /// <param name="b">The second color.</param>
    /// <param name="t">The interpolation factor.</param>
    /// <returns>The interpolated color.</returns>
    private static SKColor Lerp(SKColor a, SKColor b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        var r = (byte)(a.Red + (b.Red - a.Red) * t);
        var g = (byte)(a.Green + (b.Green - a.Green) * t);
        var bVal = (byte)(a.Blue + (b.Blue - a.Blue) * t);
        var aVal = (byte)(a.Alpha + (b.Alpha - a.Alpha) * t);
        return new SKColor(r, g, bVal, aVal);
    }

    /// <summary>
    /// Creates a new <see cref="ColorMap"/> instance with the Viridis color map.
    /// </summary>
    /// <remarks>
    /// The preset has 16 stops evenly spaced over [0, 1], so stop <c>i</c> sits at <c>i / 15</c>. Position 0 is dark
    /// purple (68, 1, 84). Position 1 is (105, 46, 113), a mauve; the stops do not reach the bright yellow end of the
    /// full Viridis scheme, so the preset covers only part of that scheme's range. Each call returns a new instance;
    /// cache the result if it is used repeatedly.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// var map = ColorMap.Viridis();
    /// SKColor c = map.Map(0.5f);
    /// </code>
    /// </example>
    /// <returns>A new <see cref="ColorMap"/> instance with the Viridis color map.</returns>
    public static ColorMap Viridis()
    {
        // Viridis color map with 16 stops
        return new ColorMap(new SKColor[]
        {
            new SKColor(68, 1, 84),
            new SKColor(72, 2, 90),
            new SKColor(76, 3, 96),
            new SKColor(80, 4, 102),
            new SKColor(84, 6, 107),
            new SKColor(87, 8, 111),
            new SKColor(90, 11, 115),
            new SKColor(93, 14, 118),
            new SKColor(95, 18, 120),
            new SKColor(97, 22, 121),
            new SKColor(99, 26, 121),
            new SKColor(101, 30, 121),
            new SKColor(102, 34, 120),
            new SKColor(103, 38, 118),
            new SKColor(104, 42, 116),
            new SKColor(105, 46, 113)
        });
    }

    /// <summary>
    /// Creates a new <see cref="ColorMap"/> instance with the Magma color map.
    /// </summary>
    /// <remarks>
    /// The preset has 16 stops evenly spaced over [0, 1], so stop <c>i</c> sits at <c>i / 15</c>. Position 0 is near-black
    /// (0, 0, 4). Position 1 is (131, 2, 112), a dark magenta; the stops stop well short of the pale end of the full Magma
    /// scheme. Each call returns a new instance; cache the result if it is used repeatedly.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// SKColor c = ColorMap.Magma().Map(0.75f);
    /// </code>
    /// </example>
    /// <returns>A new <see cref="ColorMap"/> instance with the Magma color map.</returns>
    public static ColorMap Magma()
    {
        // Magma color map with 16 stops
        return new ColorMap(new SKColor[]
        {
            new SKColor(0, 0, 4),
            new SKColor(1, 1, 7),
            new SKColor(3, 2, 12),
            new SKColor(7, 3, 19),
            new SKColor(12, 4, 27),
            new SKColor(19, 4, 36),
            new SKColor(27, 4, 45),
            new SKColor(36, 4, 55),
            new SKColor(46, 4, 65),
            new SKColor(57, 4, 74),
            new SKColor(68, 4, 83),
            new SKColor(80, 4, 91),
            new SKColor(92, 4, 98),
            new SKColor(105, 4, 104),
            new SKColor(118, 3, 109),
            new SKColor(131, 2, 112)
        });
    }

    /// <summary>
    /// Creates a new <see cref="ColorMap"/> instance with the Inferno color map.
    /// </summary>
    /// <remarks>
    /// The preset has 16 stops evenly spaced over [0, 1], so stop <c>i</c> sits at <c>i / 15</c>. Position 0 is near-black
    /// (0, 0, 4). Position 1 is (177, 0, 48), a dark red; the stops stop well short of the pale yellow end of the full
    /// Inferno scheme. Each call returns a new instance; cache the result if it is used repeatedly.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// SKColor c = ColorMap.Inferno().Map(0.75f);
    /// </code>
    /// </example>
    /// <returns>A new <see cref="ColorMap"/> instance with the Inferno color map.</returns>
    public static ColorMap Inferno()
    {
        // Inferno color map with 16 stops
        return new ColorMap(new SKColor[]
        {
            new SKColor(0, 0, 4),
            new SKColor(3, 1, 10),
            new SKColor(10, 2, 19),
            new SKColor(19, 3, 29),
            new SKColor(30, 4, 38),
            new SKColor(42, 4, 47),
            new SKColor(54, 4, 55),
            new SKColor(67, 4, 61),
            new SKColor(80, 4, 66),
            new SKColor(93, 4, 69),
            new SKColor(107, 4, 70),
            new SKColor(121, 4, 69),
            new SKColor(135, 4, 66),
            new SKColor(149, 3, 62),
            new SKColor(163, 2, 56),
            new SKColor(177, 0, 48)
        });
    }

    /// <summary>
    /// Creates a new <see cref="ColorMap"/> instance with the Grayscale color map.
    /// </summary>
    /// <remarks>
    /// A linear ramp from black (position 0) to white (position 1) in 16 evenly spaced steps of 17 (<c>0x11</c>) in sRGB
    /// code values, so stop <c>i</c> sits at <c>i / 15</c> and holds the gray level <c>17 * i</c>. Not perceptually
    /// uniform: equal steps in value do not look equally spaced. Each call returns a new instance.
    /// </remarks>
    /// <example>
    /// <code language="csharp">
    /// SKColor mid = ColorMap.Grayscale().Map(0.5f); // about (127, 127, 127): halfway between the 119 and 136 stops
    /// </code>
    /// </example>
    /// <returns>A new <see cref="ColorMap"/> instance with the Grayscale color map.</returns>
    public static ColorMap Grayscale()
    {
        // Grayscale color map with 16 stops from black to white
        return new ColorMap(new SKColor[]
        {
            new SKColor(0, 0, 0),
            new SKColor(17, 17, 17),
            new SKColor(34, 34, 34),
            new SKColor(51, 51, 51),
            new SKColor(68, 68, 68),
            new SKColor(85, 85, 85),
            new SKColor(102, 102, 102),
            new SKColor(119, 119, 119),
            new SKColor(136, 136, 136),
            new SKColor(153, 153, 153),
            new SKColor(170, 170, 170),
            new SKColor(187, 187, 187),
            new SKColor(204, 204, 204),
            new SKColor(221, 221, 221),
            new SKColor(238, 238, 238),
            new SKColor(255, 255, 255)
        });
    }
}
