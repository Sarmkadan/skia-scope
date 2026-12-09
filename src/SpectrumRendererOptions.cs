using System;
using System.Collections.Generic;

namespace SkiaScope;

/// <summary>
/// Immutable, validated configuration for a spectrum view. Create instances with <see cref="SpectrumRendererBuilder"/>.
/// </summary>
public sealed record SpectrumRendererOptions : IValidatable
{
    /// <summary>Smallest accepted FFT size.</summary>
    public const int MinFftSize = 64;

    /// <summary>Largest accepted FFT size.</summary>
    public const int MaxFftSize = 16384;

    /// <summary>
    /// Gets the FFT size in samples. Must be a power of two between <see cref="MinFftSize"/> and <see cref="MaxFftSize"/>. Default 1024.
    /// </summary>
    public int FftSize { get; init; } = 1024;

    /// <summary>
    /// Gets the window function applied before each FFT. Default <see cref="FftWindow.Hann"/>.
    /// </summary>
    public FftWindow Window { get; init; } = FftWindow.Hann;

    /// <summary>
    /// Gets the lower bound of the dB range mapped to the color map. Must be finite and less than <see cref="MaxDb"/>. Default -90.
    /// </summary>
    public float MinDb { get; init; } = -90f;

    /// <summary>
    /// Gets the upper bound of the dB range mapped to the color map. Must be finite and greater than <see cref="MinDb"/>. Default 0.
    /// </summary>
    public float MaxDb { get; init; } = 0f;

    /// <summary>
    /// Gets the color map used to shade magnitudes. Must not be null and must have at least 2 stops. Default Viridis.
    /// </summary>
    public ColorMap? ColorMap { get; init; } = SkiaScope.ColorMap.Viridis();

    /// <summary>
    /// Gets how magnitudes are drawn (bars or line). Default <see cref="SpectrumDisplayMode.Bars"/>.
    /// </summary>
    public SpectrumDisplayMode DisplayMode { get; init; } = SpectrumDisplayMode.Bars;

    /// <summary>
    /// Gets the render width in pixels. Must be greater than 0. Default 800.
    /// </summary>
    public int Width { get; init; } = 800;

    /// <summary>
    /// Gets the render height in pixels. Must be greater than 0. Default 200.
    /// </summary>
    public int Height { get; init; } = 200;

    /// <summary>
    /// Validates the options and returns every violation found.
    /// </summary>
    /// <returns>A list of human-readable validation problems; empty if valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();

        if (!IsPowerOfTwo(FftSize) || FftSize < MinFftSize || FftSize > MaxFftSize)
        {
            problems.Add($"FftSize must be a power of two between {MinFftSize} and {MaxFftSize} (was {FftSize}).");
        }

        if (!Enum.IsDefined(Window))
        {
            problems.Add($"Window must be a defined FftWindow value (was {(int)Window}).");
        }

        // Negated comparisons so NaN and infinities are rejected as well
        if (!(float.IsFinite(MinDb) && float.IsFinite(MaxDb) && MinDb < MaxDb))
        {
            problems.Add(FormattableString.Invariant(
                $"MinDb must be finite and less than MaxDb (was {MinDb} .. {MaxDb})."));
        }

        if (ColorMap is null)
        {
            problems.Add("ColorMap must not be null.");
        }
        else if (ColorMap.StopCount < 2)
        {
            problems.Add($"ColorMap must have at least 2 color stops (has {ColorMap.StopCount}).");
        }

        if (!Enum.IsDefined(DisplayMode))
        {
            problems.Add($"DisplayMode must be a defined SpectrumDisplayMode value (was {(int)DisplayMode}).");
        }

        if (Width <= 0)
        {
            problems.Add($"Width must be greater than 0 (was {Width}).");
        }

        if (Height <= 0)
        {
            problems.Add($"Height must be greater than 0 (was {Height}).");
        }

        return problems.AsReadOnly();
    }

    /// <summary>
    /// Determines whether the options are valid.
    /// </summary>
    /// <returns>True if valid; otherwise, false.</returns>
    public bool IsValid() => Validate().Count == 0;

    /// <summary>
    /// Ensures the options are valid, throwing an exception that lists every violation if not.
    /// </summary>
    /// <exception cref="SpectrumRendererOptionsException">Thrown if one or more rules are violated.</exception>
    public void EnsureValid()
    {
        var problems = Validate();
        if (problems.Count > 0)
        {
            throw new SpectrumRendererOptionsException(problems);
        }
    }

    private static bool IsPowerOfTwo(int value) => value > 0 && (value & (value - 1)) == 0;
}
