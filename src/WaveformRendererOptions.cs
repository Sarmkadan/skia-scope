using System;
using System.Collections.Generic;
using SkiaSharp;

namespace SkiaScope;

/// <summary>
/// Immutable, validated configuration for a time-domain waveform view. Create instances with
/// <see cref="WaveformRendererBuilder"/>; <see cref="WaveformRenderer"/> copies these values at construction.
/// </summary>
public sealed record WaveformRendererOptions : IValidatable
{
    /// <summary>Largest accepted stroke width, in pixels.</summary>
    public const float MaxStrokeWidth = 32f;

    /// <summary>Largest accepted amplitude scale factor.</summary>
    public const float MaxAmplitudeScale = 16f;

    /// <summary>
    /// Gets the stroke color of the waveform trace. Must not be fully transparent (alpha 0).
    /// Default is a light green.
    /// </summary>
    public SKColor StrokeColor { get; init; } = new SKColor(0x00, 0xFF, 0x66);

    /// <summary>
    /// Gets the stroke width in pixels. Must be finite, greater than 0, at most <see cref="MaxStrokeWidth"/>,
    /// and no more than half of <see cref="Height"/>. Default 1.5.
    /// </summary>
    public float StrokeWidth { get; init; } = 1.5f;

    /// <summary>
    /// Gets the vertical zoom applied to samples before drawing. Must be finite, greater than 0 and at most
    /// <see cref="MaxAmplitudeScale"/>. Values above 1 clip at the top and bottom of the view. Default 1.
    /// </summary>
    public float AmplitudeScale { get; init; } = 1f;

    /// <summary>
    /// Gets the optional trigger used to align the waveform, or null for free-running display. Default null.
    /// </summary>
    public ITrigger? Trigger { get; init; }

    /// <summary>
    /// Gets the nominal width in pixels. Must be greater than 0. Default 800.
    /// </summary>
    public int Width { get; init; } = 800;

    /// <summary>
    /// Gets the nominal height in pixels. Must be greater than 0. Default 200.
    /// </summary>
    public int Height { get; init; } = 200;

    /// <summary>
    /// Validates the options and returns every violation found, including invalid combinations of settings.
    /// </summary>
    /// <returns>A list of human-readable validation problems; empty if valid.</returns>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();

        if (StrokeColor.Alpha == 0)
        {
            problems.Add("StrokeColor must not be fully transparent (alpha 0); the waveform would be invisible.");
        }

        // Negated comparisons so NaN and infinities are rejected as well
        if (!(float.IsFinite(StrokeWidth) && StrokeWidth > 0f && StrokeWidth <= MaxStrokeWidth))
        {
            problems.Add(FormattableString.Invariant(
                $"StrokeWidth must be finite, greater than 0 and at most {MaxStrokeWidth} (was {StrokeWidth})."));
        }

        if (!(float.IsFinite(AmplitudeScale) && AmplitudeScale > 0f && AmplitudeScale <= MaxAmplitudeScale))
        {
            problems.Add(FormattableString.Invariant(
                $"AmplitudeScale must be finite, greater than 0 and at most {MaxAmplitudeScale} (was {AmplitudeScale})."));
        }

        if (Width <= 0)
        {
            problems.Add($"Width must be greater than 0 (was {Width}).");
        }

        if (Height <= 0)
        {
            problems.Add($"Height must be greater than 0 (was {Height}).");
        }

        // Combination rule: the stroke has to fit inside the view. Only checked when both values are individually usable.
        if (Height > 0 && float.IsFinite(StrokeWidth) && StrokeWidth > 0f && StrokeWidth > Height / 2f)
        {
            problems.Add(FormattableString.Invariant(
                $"StrokeWidth ({StrokeWidth}) must not exceed half of Height ({Height / 2f}); the trace would not fit."));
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
    /// <exception cref="WaveformRendererOptionsException">Thrown if one or more rules are violated.</exception>
    public void EnsureValid()
    {
        var problems = Validate();
        if (problems.Count > 0)
        {
            throw new WaveformRendererOptionsException(problems);
        }
    }
}
