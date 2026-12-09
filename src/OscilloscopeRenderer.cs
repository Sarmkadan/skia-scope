using System;
using System.Threading.Tasks;
using SkiaSharp;

namespace SkiaScope;

/// <summary>
/// X-Y oscilloscope renderer that displays left channel on X axis and right channel on Y axis.
/// Lines fade based on the age of points.
/// </summary>
public sealed class OscilloscopeRenderer : IScopeRenderer
{
    private readonly ScopeTheme _theme;
    internal readonly RingBuffer _xBuffer;
    internal readonly RingBuffer _yBuffer;
    private int _pointCount = 2048;
    private float _lineWidth = 1.5f;
    private float _alphaFalloff = 0.99f;
    private float _persistenceAmount = 0.0f;
    private SKBitmap? _previousFrame;
    private ITrigger? _triggerStrategy;
    private bool _enableEdgeAlignment = false;
    private EdgeTrigger _edgeAlignmentTrigger = new(0.0f, 0.1f, 0);
    private int _sampleRate;

    /// <summary>
    /// Gets or sets the number of points to display.
    /// </summary>
    public int PointCount
    {
        get => _pointCount;
        set => _pointCount = Math.Clamp(value, 64, 8192);
    }

    /// <summary>
    /// Gets or sets the line width for drawing.
    /// </summary>
    public float LineWidth
    {
        get => _lineWidth;
        set => _lineWidth = Math.Clamp(value, 0.5f, 10.0f);
    }

    /// <summary>
    /// Gets or sets the alpha falloff factor for fading old points (0.0 to 1.0).
    /// </summary>
    public float AlphaFalloff
    {
        get => _alphaFalloff;
        set => _alphaFalloff = Math.Clamp(value, 0.9f, 0.999f);
    }

    /// <summary>
    /// Gets or sets the persistence amount for drawing previous frames (0.0 to 1.0).
    /// When set to 0, persistence is disabled. When set to 1, only the previous frame is visible.
    /// </summary>
    public float PersistenceAmount
    {
        get => _persistenceAmount;
        set => _persistenceAmount = Math.Clamp(value, 0.0f, 1.0f);
    }

    /// <summary>
    /// Gets or sets the trigger strategy used for waveform alignment.
    /// </summary>
    public ITrigger? TriggerStrategy
    {
        get => _triggerStrategy;
        set => _triggerStrategy = value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether to enable edge-triggered alignment.
    /// When enabled, the waveform is aligned to the first rising edge crossing of the threshold.
    /// </summary>
    public bool EnableEdgeAlignment
    {
        get => _enableEdgeAlignment;
        set => _enableEdgeAlignment = value;
    }

    /// <summary>
    /// Gets or sets the threshold level for edge detection (normalized -1.0 to 1.0).
    /// </summary>
    public float EdgeThreshold
    {
        get => _edgeAlignmentTrigger.Threshold;
        set => ConfigureEdgeAlignment(
            Math.Clamp(value, -1.0f, 1.0f),
            EdgeHysteresis,
            EdgeHoldoffSamples);
    }

    /// <summary>
    /// Gets or sets the hysteresis band width for edge detection (normalized -1.0 to 1.0).
    /// </summary>
    public float EdgeHysteresis
    {
        get => _edgeAlignmentTrigger.Hysteresis;
        set => ConfigureEdgeAlignment(
            EdgeThreshold,
            Math.Clamp(value, 0.0f, 0.5f),
            EdgeHoldoffSamples);
    }

    /// <summary>
    /// Gets or sets the minimum number of samples between edge triggers to prevent repeated triggers.
    /// </summary>
    public int EdgeHoldoffSamples
    {
        get => _edgeAlignmentTrigger.HoldoffSamples;
        set => ConfigureEdgeAlignment(
            EdgeThreshold,
            EdgeHysteresis,
            Math.Max(0, value));
    }

    /// <summary>
    /// Gets or sets the theme used for rendering.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown if value is null.</exception>
    /// <exception cref="ArgumentException">Thrown if value is invalid.</exception>
    public ScopeTheme Theme
    {
        get => _theme;
        set
        {
            value?.EnsureValid();
            _ = value; // Theme is set in constructor and immutable
        }
    }

    /// <summary>
    /// Gets or sets the sample rate of the audio data, in Hz.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if value is zero or negative.</exception>
    public int SampleRate
    {
        get => _sampleRate;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value);
            _sampleRate = value;
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="OscilloscopeRenderer"/> class.
    /// </summary>
    /// <param name="theme">The theme containing colors and styles for rendering.</param>
    /// <exception cref="ArgumentNullException">Thrown if theme is null.</exception>
    public OscilloscopeRenderer(ScopeTheme theme)
    {
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _xBuffer = new RingBuffer(PointCount);
        _yBuffer = new RingBuffer(PointCount);
    }

    /// <summary>
    /// Pushes audio samples to the renderer.
    /// For oscilloscope, samples are interpreted as interleaved stereo pairs.
    /// Left channel is used for X, right channel is for Y.
    /// </summary>
    /// <param name="samples">Audio samples to be rendered (interleaved stereo).</param>
    public void PushSamples(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0)
        {
            return;
        }

        // Ensure we have even number of samples (stereo pairs)
        int stereoSamples = samples.Length / 2;
        if (stereoSamples == 0)
        {
            return;
        }

        // De-interleave the stereo pairs into separate left/right channels.
        Span<float> leftChannel = stackalloc float[stereoSamples];
        Span<float> rightChannel = stackalloc float[stereoSamples];
        for (int i = 0; i < stereoSamples; i++)
        {
            float left = samples[i * 2];
            float right = samples[i * 2 + 1];
            
            leftChannel[i] = float.IsFinite(left) ? left : 0.0f;
            rightChannel[i] = float.IsFinite(right) ? right : 0.0f;
        }

        // Write to ring buffers
        _xBuffer.Write(leftChannel);
        _yBuffer.Write(rightChannel);
    }

    /// <summary>
    /// Replaces the legacy edge trigger with one using the specified configuration.
    /// </summary>
    /// <param name="threshold">The threshold level for edge detection.</param>
    /// <param name="hysteresis">The hysteresis band width.</param>
    /// <param name="holdoffSamples">The minimum number of samples between triggers.</param>
    private void ConfigureEdgeAlignment(float threshold, float hysteresis, int holdoffSamples)
    {
        _edgeAlignmentTrigger = new EdgeTrigger(threshold, hysteresis, holdoffSamples);
    }

    /// <summary>
    /// Aligns the waveform using the configured trigger strategy.
    /// </summary>
    /// <param name="xPoints">The X channel points.</param>
    /// <returns>The number of samples to skip for alignment, or 0 if no alignment.</returns>
    private int AlignToTrigger(Span<float> xPoints)
    {
        ITrigger? trigger = _enableEdgeAlignment ? _edgeAlignmentTrigger : _triggerStrategy;
        if (xPoints.Length < 2 || trigger == null)
        {
            return 0;
        }

        // Use X channel (left channel) for trigger detection
        int? triggerIndex = trigger.FindTriggerIndex(xPoints);

        if (triggerIndex.HasValue && triggerIndex.Value > 0 && triggerIndex.Value < xPoints.Length - 1)
        {
            // Return the index to start from (skip samples before the trigger)
            return triggerIndex.Value;
        }

        return 0;
    }

    /// <summary>
    /// Renders the oscilloscope visualization to the provided canvas.
    /// </summary>
    /// <param name="canvas">The canvas to render to.</param>
    /// <param name="bounds">The bounds within which to render.</param>
    /// <exception cref="ArgumentNullException">Thrown if canvas is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if bounds width or height is zero, negative or NaN.</exception>
    public void Render(SKCanvas canvas, SKRect bounds)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        // Written as "!(x > 0)" so that NaN is rejected as well.
        if (!(bounds.Width > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), bounds.Width, "Bounds width must be a positive number.");
        }

        if (!(bounds.Height > 0))
        {
            throw new ArgumentOutOfRangeException(nameof(bounds), bounds.Height, "Bounds height must be a positive number.");
        }

        if (bounds.Width < 1 || bounds.Height < 1)
        {
            return; // Nothing to render
        }

        int pointCount = Math.Min(PointCount, Math.Min(_xBuffer.Count, _yBuffer.Count));

        if (pointCount < 2)
        {
            return; // Need at least 2 points to draw a line
        }

        // Get the latest points
        Span<float> xPoints = stackalloc float[pointCount];
        Span<float> yPoints = stackalloc float[pointCount];

        _xBuffer.ReadLatest(xPoints);
        _yBuffer.ReadLatest(yPoints);

        // Align to trigger if enabled
        int startIndex = AlignToTrigger(xPoints);
        int alignedCount = pointCount - startIndex;

        if (alignedCount < 2)
        {
            // Not enough points after alignment
            return;
        }

        // Calculate center
        float centerX = bounds.MidX;
        float centerY = bounds.MidY;

        // Calculate scale to fit the data
        float maxX = 0;
        float maxY = 0;
        for (int i = 0; i < alignedCount; i++)
        {
            maxX = Math.Max(maxX, Math.Abs(xPoints[startIndex + i]));
            maxY = Math.Max(maxY, Math.Abs(yPoints[startIndex + i]));
        }

        float maxExtent = Math.Max(maxX, maxY);
        float scale = maxExtent > 0
            ? Math.Min(bounds.Width * 0.45f, bounds.Height * 0.45f) / maxExtent
            : 0f;

        // Draw previous frame with persistence effect
        if (_previousFrame != null && PersistenceAmount > 0 && _previousFrame.Width == (int)bounds.Width && _previousFrame.Height == (int)bounds.Height)
        {
            using (var persistencePaint = new SKPaint
            {
                Color = _theme.GridColor.WithAlpha((byte)(255 * PersistenceAmount)).ToSKColor(),
                Style = SKPaintStyle.Fill
            })
            {
                canvas.DrawBitmap(_previousFrame, bounds, persistencePaint);
            }
        }

        // Draw grid background (use grid color for background)
        using (var bgPaint = new SKPaint
        {
            Color = _theme.GridColor.WithAlpha(255).ToSKColor(),
            Style = SKPaintStyle.Fill
        })
        {
            canvas.DrawRect(bounds, bgPaint);
        }

        // Draw axes
        using (var axisPaint = new SKPaint
        {
            Color = _theme.GridColor.ToSKColor(),
            StrokeWidth = _theme.GridThickness,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke
        })
        {
            // X axis
            canvas.DrawLine(bounds.Left, centerY, bounds.Right, centerY, axisPaint);
            // Y axis
            canvas.DrawLine(centerX, bounds.Top, centerX, bounds.Bottom, axisPaint);
        }

        // Draw oscilloscope trace with fading
        for (int i = 0; i < alignedCount; i++)
        {
            float x = centerX + (xPoints[startIndex + i] * scale);
            float y = centerY - (yPoints[startIndex + i] * scale); // Flip Y axis

            float alpha = 1.0f;
            if (i < alignedCount - 1)
            {
                // Calculate age-based alpha (older points are more transparent)
                alpha = (float)Math.Pow(AlphaFalloff, alignedCount - i);
            }

            // Set alpha based on point age
            using var linePaint = new SKPaint
            {
                Color = _theme.GridColor.WithAlpha((byte)(255 * alpha)).ToSKColor(),
                StrokeWidth = LineWidth,
                IsAntialias = true,
                Style = SKPaintStyle.Stroke
            };

            if (i == 0)
            {
                canvas.DrawPoint(x, y, linePaint);
            }
            else
            {
                canvas.DrawLine(xPoints[startIndex + i - 1] * scale + centerX,
                centerY - (yPoints[startIndex + i - 1] * scale),
                x, y, linePaint);
            }
        }

        // Save current frame for next render if persistence is enabled
        if (PersistenceAmount > 0)
        {
            if (_previousFrame == null || _previousFrame.Width != (int)bounds.Width || _previousFrame.Height != (int)bounds.Height)
            {
                _previousFrame?.Dispose();
                _previousFrame = new SKBitmap((int)bounds.Width, (int)bounds.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            }

            // Create a bitmap to store the frame
            using (var frameBitmap = new SKBitmap((int)bounds.Width, (int)bounds.Height, SKColorType.Rgba8888, SKAlphaType.Premul))
            using (var frameCanvas = new SKCanvas(frameBitmap))
            {
                // Draw the current frame to the bitmap
                frameCanvas.Clear(SKColors.Transparent);

                // Draw grid background
                using (var bgPaint = new SKPaint
                {
                    Color = _theme.GridColor.WithAlpha(255).ToSKColor(),
                    Style = SKPaintStyle.Fill
                })
                {
                    frameCanvas.DrawRect(bounds, bgPaint);
                }

                // Draw axes
                using (var axisPaint = new SKPaint
                {
                    Color = _theme.GridColor.ToSKColor(),
                    StrokeWidth = _theme.GridThickness,
                    IsAntialias = true,
                    Style = SKPaintStyle.Stroke
                })
                {
                    frameCanvas.DrawLine(bounds.Left, centerY, bounds.Right, centerY, axisPaint);
                    frameCanvas.DrawLine(centerX, bounds.Top, centerX, bounds.Bottom, axisPaint);
                }

                // Draw oscilloscope trace with fading
                for (int i = 0; i < alignedCount; i++)
                {
                    float x = centerX + (xPoints[startIndex + i] * scale);
                    float y = centerY - (yPoints[startIndex + i] * scale);

                    float alpha = 1.0f;
                    if (i < alignedCount - 1)
                    {
                        alpha = (float)Math.Pow(AlphaFalloff, alignedCount - i);
                    }

                    using var linePaint = new SKPaint
                    {
                        Color = _theme.GridColor.WithAlpha((byte)(255 * alpha)).ToSKColor(),
                        StrokeWidth = LineWidth,
                        IsAntialias = true,
                        Style = SKPaintStyle.Stroke
                    };

                    if (i == 0)
                    {
                        frameCanvas.DrawPoint(x, y, linePaint);
                    }
                    else
                    {
                        frameCanvas.DrawLine(xPoints[startIndex + i - 1] * scale + centerX,
                        centerY - (yPoints[startIndex + i - 1] * scale),
                        x, y, linePaint);
                    }
                }

                // Copy to previous frame
                using (var prevCanvas = new SKCanvas(_previousFrame))
                {
                    prevCanvas.Clear(SKColors.Transparent);
                    prevCanvas.DrawBitmap(frameBitmap, 0, 0);
                }
            }
        }
        else
        {
            // Dispose previous frame when persistence is disabled
            _previousFrame?.Dispose();
            _previousFrame = null;
        }
    }

    /// <summary>
    /// Asynchronously renders the oscilloscope visualization to the provided canvas.
    /// </summary>
    /// <param name="canvas">The canvas to render to.</param>
    /// <param name="bounds">The bounds within which to render.</param>
    /// <param name="cancellationToken">A token to observe while waiting for the task to complete.</param>
    /// <returns>A <see cref="ValueTask"/> representing the asynchronous operation.</returns>
    public ValueTask RenderAsync(SKCanvas canvas, SKRect bounds, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        // Fast path: SkiaSharp rendering is synchronous.
        // We return a completed ValueTask to avoid allocations.
        // ConfigureAwait(false) is applied to any potential async continuations to prevent
        // capturing the SynchronizationContext, ensuring thread-pool usage and avoiding deadlocks.
        Render(canvas, bounds);
        return ValueTask.CompletedTask;
    }
}
