using System;
using SkiaSharp;

namespace SkiaScope;

/// <summary>
/// Fluent builder for <see cref="WaveformRenderer"/>. Starts from <see cref="WaveformRendererOptions"/> defaults;
/// every setter returns the builder so calls can be chained. All validation happens in <see cref="Build"/>.
/// </summary>
/// <example>
/// <code>
/// var renderer = new WaveformRendererBuilder()
///     .WithStrokeColor(new SKColor(0x00, 0xFF, 0x66))
///     .WithStrokeWidth(2f)
///     .WithAmplitudeScale(1.5f)
///     .WithTrigger(EdgeTrigger.CreateWithDefaultHysteresis(0f))
///     .WithSize(800, 200)
///     .Build();
/// </code>
/// </example>
public sealed class WaveformRendererBuilder
{
    private SKColor _strokeColor;
    private float _strokeWidth;
    private float _amplitudeScale;
    private ITrigger? _trigger;
    private int _width;
    private int _height;

    /// <summary>
    /// Initializes a new builder populated with the default values from <see cref="WaveformRendererOptions"/>.
    /// </summary>
    public WaveformRendererBuilder()
    {
        var defaults = new WaveformRendererOptions();
        _strokeColor = defaults.StrokeColor;
        _strokeWidth = defaults.StrokeWidth;
        _amplitudeScale = defaults.AmplitudeScale;
        _trigger = defaults.Trigger;
        _width = defaults.Width;
        _height = defaults.Height;
    }

    /// <summary>Sets the trace color (validated in <see cref="Build"/>).</summary>
    /// <param name="color">The stroke color. Must not be fully transparent.</param>
    /// <returns>This builder.</returns>
    public WaveformRendererBuilder WithStrokeColor(SKColor color)
    {
        _strokeColor = color;
        return this;
    }

    /// <summary>Sets the trace width in pixels (validated in <see cref="Build"/>).</summary>
    /// <param name="width">The stroke width; must be finite and greater than 0.</param>
    /// <returns>This builder.</returns>
    public WaveformRendererBuilder WithStrokeWidth(float width)
    {
        _strokeWidth = width;
        return this;
    }

    /// <summary>Sets the vertical zoom applied to samples (validated in <see cref="Build"/>).</summary>
    /// <param name="scale">The amplitude scale; must be finite and greater than 0.</param>
    /// <returns>This builder.</returns>
    public WaveformRendererBuilder WithAmplitudeScale(float scale)
    {
        _amplitudeScale = scale;
        return this;
    }

    /// <summary>Aligns the waveform with an <see cref="EdgeTrigger"/>.</summary>
    /// <param name="trigger">The edge trigger. Must not be null.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown if trigger is null.</exception>
    public WaveformRendererBuilder WithTrigger(EdgeTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        _trigger = trigger;
        return this;
    }

    /// <summary>Aligns the waveform with an <see cref="AutoTrigger"/>.</summary>
    /// <param name="trigger">The auto trigger. Must not be null.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException">Thrown if trigger is null.</exception>
    public WaveformRendererBuilder WithTrigger(AutoTrigger trigger)
    {
        ArgumentNullException.ThrowIfNull(trigger);
        _trigger = trigger;
        return this;
    }

    /// <summary>Sets the nominal render size in pixels (validated in <see cref="Build"/>).</summary>
    /// <param name="width">Width in pixels; must be greater than 0.</param>
    /// <param name="height">Height in pixels; must be greater than 0.</param>
    /// <returns>This builder.</returns>
    public WaveformRendererBuilder WithSize(int width, int height)
    {
        _width = width;
        _height = height;
        return this;
    }

    /// <summary>
    /// Validates the accumulated configuration and returns a renderer that holds an immutable copy of it.
    /// Later calls on this builder do not affect renderers that were already built.
    /// </summary>
    /// <returns>A new <see cref="WaveformRenderer"/>.</returns>
    /// <exception cref="WaveformRendererOptionsException">Thrown if any setting or combination of settings is invalid; lists every violation.</exception>
    public WaveformRenderer Build()
    {
        var options = new WaveformRendererOptions
        {
            StrokeColor = _strokeColor,
            StrokeWidth = _strokeWidth,
            AmplitudeScale = _amplitudeScale,
            Trigger = _trigger,
            Width = _width,
            Height = _height
        };

        options.EnsureValid();
        return new WaveformRenderer(options);
    }
}
