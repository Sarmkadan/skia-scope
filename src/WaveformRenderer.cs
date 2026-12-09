using System;
using SkiaSharp;

namespace SkiaScope;

/// <summary>
/// Time-domain waveform renderer for mono audio. Draws the most recent <see cref="WindowLength"/> samples as a
/// polyline, optionally aligned with a trigger. Instances are created by <see cref="WaveformRendererBuilder"/>;
/// the configuration (stroke, amplitude scale, trigger, size) is fixed at construction.
/// </summary>
/// <remarks>
/// <see cref="Theme"/> and <see cref="SampleRate"/> are part of <see cref="IScopeRenderer"/> and remain settable
/// (composite renderers assign them). <see cref="PushSamples"/> may be called from one thread while
/// <see cref="Render"/> runs on another.
/// </remarks>
public sealed class WaveformRenderer : IScopeRenderer
{
    /// <summary>Number of most recent samples drawn in each frame.</summary>
    public const int WindowLength = 2048;

    private const int ScratchLength = 256;

    private readonly RingBuffer _buffer = new(WindowLength);
    private readonly float[] _window = new float[WindowLength];
    private readonly SKPath _path = new();
    private readonly SKPaint _paint;
    private readonly WaveformRendererOptions _options;

    private ScopeTheme _theme = new();
    private int _sampleRate = 44100;

    /// <summary>
    /// Initializes a new instance of the <see cref="WaveformRenderer"/> class from validated options.
    /// </summary>
    /// <param name="options">The validated configuration to copy.</param>
    /// <exception cref="ArgumentNullException">Thrown if options is null.</exception>
    /// <exception cref="WaveformRendererOptionsException">Thrown if options is invalid.</exception>
    public WaveformRenderer(WaveformRendererOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.EnsureValid();

        _options = options with { }; // Records are immutable; this makes the copy explicit.

        _paint = new SKPaint
        {
            Color = _options.StrokeColor,
            StrokeWidth = _options.StrokeWidth,
            IsAntialias = true,
            Style = SKPaintStyle.Stroke,
            StrokeJoin = SKStrokeJoin.Round
        };
    }

    /// <summary>Gets the trace color.</summary>
    public SKColor StrokeColor => _options.StrokeColor;

    /// <summary>Gets the trace width in pixels.</summary>
    public float StrokeWidth => _options.StrokeWidth;

    /// <summary>Gets the vertical zoom applied to samples.</summary>
    public float AmplitudeScale => _options.AmplitudeScale;

    /// <summary>Gets the trigger used for alignment, or null when free-running.</summary>
    public ITrigger? Trigger => _options.Trigger;

    /// <summary>Gets the nominal width in pixels.</summary>
    public int Width => _options.Width;

    /// <summary>Gets the nominal height in pixels.</summary>
    public int Height => _options.Height;

    /// <summary>
    /// Gets or sets the theme. The value is validated on assignment; the default is a new <see cref="ScopeTheme"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">Thrown if value is null.</exception>
    /// <exception cref="ArgumentException">Thrown if value is invalid.</exception>
    public ScopeTheme Theme
    {
        get => _theme;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            value.EnsureValid();
            _theme = value;
        }
    }

    /// <summary>
    /// Gets or sets the sample rate of the audio data, in Hz. Default 44100.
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
    /// Pushes mono samples into the internal window. Non-finite values are replaced with 0.
    /// </summary>
    /// <param name="samples">Mono samples normalized to -1..1.</param>
    public void PushSamples(ReadOnlySpan<float> samples)
    {
        Span<float> scratch = stackalloc float[ScratchLength];
        for (int offset = 0; offset < samples.Length; offset += ScratchLength)
        {
            int count = Math.Min(ScratchLength, samples.Length - offset);
            for (int i = 0; i < count; i++)
            {
                float sample = samples[offset + i];
                scratch[i] = float.IsFinite(sample) ? sample : 0f;
            }

            _buffer.Write(scratch[..count]);
        }
    }

    /// <summary>
    /// Draws the waveform inside <paramref name="bounds"/>. Draws nothing until at least two samples have been pushed.
    /// </summary>
    /// <param name="canvas">The canvas to render to.</param>
    /// <param name="bounds">The area to render into; width and height must be positive.</param>
    /// <exception cref="ArgumentNullException">Thrown if canvas is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if bounds width or height is not positive.</exception>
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

        int count = _buffer.ReadLatest(_window);
        if (count < 2)
        {
            return;
        }

        int start = AlignStart(count);
        int n = count - start;

        float halfHeight = bounds.Height / 2f;
        float midY = bounds.MidY;
        float xStep = bounds.Width / (n - 1);

        _path.Reset();
        for (int i = 0; i < n; i++)
        {
            // Clamp to the valid range so amplitude scaling clips at the top and bottom of the view.
            float value = Math.Clamp(_window[start + i] * _options.AmplitudeScale, -1f, 1f);
            float x = bounds.Left + i * xStep;
            float y = midY - value * halfHeight;

            if (i == 0)
            {
                _path.MoveTo(x, y);
            }
            else
            {
                _path.LineTo(x, y);
            }
        }

        canvas.DrawPath(_path, _paint);
    }

    private int AlignStart(int count)
    {
        ITrigger? trigger = _options.Trigger;
        if (trigger is null)
        {
            return 0;
        }

        int? index = trigger.FindTriggerIndex(_window.AsSpan(0, count));

        // Keep at least two points after the trigger so there is a line to draw.
        if (index is int i && i > 0 && i < count - 1)
        {
            return i;
        }

        return 0;
    }
}
