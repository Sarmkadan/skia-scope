namespace SkiaScope;

/// <summary>
/// Fluent builder for <see cref="SpectrumRendererOptions"/>. Starts from sensible defaults; every setter returns
/// the builder so calls can be chained. All validation happens in <see cref="Build"/>.
/// </summary>
/// <example>
/// <code>
/// var options = new SpectrumRendererBuilder()
///     .WithFftSize(2048)
///     .WithWindow(FftWindow.Blackman)
///     .WithDbRange(-100f, -10f)
///     .WithColorMap(ColorMap.Inferno())
///     .WithDisplayMode(SpectrumDisplayMode.Line)
///     .WithDimensions(1024, 256)
///     .Build();
/// </code>
/// </example>
public sealed class SpectrumRendererBuilder
{
    private readonly SpectrumRendererOptions _defaults = new();

    private int _fftSize;
    private FftWindow _window;
    private float _minDb;
    private float _maxDb;
    private ColorMap? _colorMap;
    private SpectrumDisplayMode _displayMode;
    private int _width;
    private int _height;

    /// <summary>
    /// Initializes a new builder populated with the default values from <see cref="SpectrumRendererOptions"/>.
    /// </summary>
    public SpectrumRendererBuilder()
    {
        _fftSize = _defaults.FftSize;
        _window = _defaults.Window;
        _minDb = _defaults.MinDb;
        _maxDb = _defaults.MaxDb;
        _colorMap = _defaults.ColorMap;
        _displayMode = _defaults.DisplayMode;
        _width = _defaults.Width;
        _height = _defaults.Height;
    }

    /// <summary>Sets the FFT size in samples (validated in <see cref="Build"/>).</summary>
    /// <param name="fftSize">A power of two between <see cref="SpectrumRendererOptions.MinFftSize"/> and <see cref="SpectrumRendererOptions.MaxFftSize"/>.</param>
    /// <returns>This builder.</returns>
    public SpectrumRendererBuilder WithFftSize(int fftSize)
    {
        _fftSize = fftSize;
        return this;
    }

    /// <summary>Sets the window function applied before each FFT (validated in <see cref="Build"/>).</summary>
    /// <param name="window">The window function.</param>
    /// <returns>This builder.</returns>
    public SpectrumRendererBuilder WithWindow(FftWindow window)
    {
        _window = window;
        return this;
    }

    /// <summary>Sets the dB range mapped onto the color map (validated in <see cref="Build"/>).</summary>
    /// <param name="minDb">The lower dB bound.</param>
    /// <param name="maxDb">The upper dB bound; must be greater than <paramref name="minDb"/>.</param>
    /// <returns>This builder.</returns>
    public SpectrumRendererBuilder WithDbRange(float minDb, float maxDb)
    {
        _minDb = minDb;
        _maxDb = maxDb;
        return this;
    }

    /// <summary>Sets the color map used to shade magnitudes (validated in <see cref="Build"/>).</summary>
    /// <param name="colorMap">The color map. Null is reported by <see cref="Build"/>.</param>
    /// <returns>This builder.</returns>
    public SpectrumRendererBuilder WithColorMap(ColorMap? colorMap)
    {
        _colorMap = colorMap;
        return this;
    }

    /// <summary>Selects bar or line drawing (validated in <see cref="Build"/>).</summary>
    /// <param name="displayMode">The display mode.</param>
    /// <returns>This builder.</returns>
    public SpectrumRendererBuilder WithDisplayMode(SpectrumDisplayMode displayMode)
    {
        _displayMode = displayMode;
        return this;
    }

    /// <summary>Sets the render size in pixels (validated in <see cref="Build"/>).</summary>
    /// <param name="width">Width in pixels; must be greater than 0.</param>
    /// <param name="height">Height in pixels; must be greater than 0.</param>
    /// <returns>This builder.</returns>
    public SpectrumRendererBuilder WithDimensions(int width, int height)
    {
        _width = width;
        _height = height;
        return this;
    }

    /// <summary>
    /// Validates the accumulated configuration and returns it as an immutable options object.
    /// </summary>
    /// <returns>A validated <see cref="SpectrumRendererOptions"/>.</returns>
    /// <exception cref="SpectrumRendererOptionsException">Thrown if any setting violates its rule; lists every violation.</exception>
    public SpectrumRendererOptions Build()
    {
        var options = new SpectrumRendererOptions
        {
            FftSize = _fftSize,
            Window = _window,
            MinDb = _minDb,
            MaxDb = _maxDb,
            ColorMap = _colorMap,
            DisplayMode = _displayMode,
            Width = _width,
            Height = _height
        };

        options.EnsureValid();
        return options;
    }
}
