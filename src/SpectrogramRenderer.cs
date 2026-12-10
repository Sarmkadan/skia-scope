using System;
using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using SkiaSharp;
#pragma warning disable CA2014 // Potential stack overflow

namespace SkiaScope;

/// <summary>
/// Renders a spectrogram visualization that maintains a scrolling 2D history of magnitude spectra.
/// The horizontal axis represents time, the vertical axis represents frequency, and color intensity
/// represents magnitude in dB.
/// </summary>
public sealed class SpectrogramRenderer : IScopeRenderer
{
    private ScopeTheme _theme;
    private readonly ColorMap _colorMap;
    private RingBuffer _magnitudeBuffer;
    private RingBuffer _timeBuffer;
    private int _historyLength = 512;
    private int _fftSize = 1024;
    private FftWindow _fftWindow = FftWindow.Hann;
    private float _minDb = -90f;
    private float _maxDb = 0f;
    private float _timeScale = 1.0f;
    private float _alphaFalloff = 0.98f;
    private int _magnitudeBins;

    /// <summary>
    /// Reciprocal of <c>_maxDb - _minDb</c>, recomputed whenever either bound changes so the per-bin
    /// normalization multiplies instead of dividing.
    /// </summary>
    private float _invDbRange;

    /// <summary>
    /// Cached FFT engine for the current FftSize/FftWindow. Reset to null whenever either changes.
    /// </summary>
    private Fft? _fft;

    // Cached native paints. Their colour/stroke state is set before each use, so they are reused
    // across frames instead of being allocated per bin or per frame.
    private readonly SKPaint _clearPaint = new() { Color = SKColors.Transparent, Style = SKPaintStyle.Fill };
    private readonly SKPaint _columnPaint = new() { Style = SKPaintStyle.Fill, IsAntialias = false };
    private readonly SKPaint _cellPaint = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
    private readonly SKPaint _gridLinePaint = new() { Style = SKPaintStyle.Stroke, IsAntialias = true };
    private readonly SKPaint _gridMarkerPaint = new()
    {
        Style = SKPaintStyle.Stroke,
        IsAntialias = true,
        PathEffect = SKPathEffect.CreateDash(new float[] { 5, 5 }, 0)
    };

    /// <summary>
    /// Persistent bitmap that stores the entire spectrogram history.
    /// This bitmap is updated incrementally by shifting existing content and drawing only new columns,
    /// avoiding the O(width × height) full redraw operation.
    /// </summary>
    private SKBitmap? _spectrogramBitmap;

    /// <summary>
    /// Canvas for drawing to the persistent bitmap.
    /// </summary>
    private SKCanvas? _spectrogramCanvas;

    /// <summary>
    /// Current column index where the next column will be drawn.
    /// Cycles from 0 to HistoryLength-1 using modulo arithmetic.
    /// </summary>
    private int _currentColumnIndex;

    /// <summary>
    /// Flag indicating whether the persistent bitmap needs to be fully redrawn.
    /// Set to true when theme changes, history length changes, or initialization is needed.
    /// </summary>
    private bool _bitmapNeedsFullRedraw = true;

    /// <summary>
    /// Occurs when the renderer emits a lightweight diagnostic message. Messages use
    /// invariant-culture, key-value formatting and are produced only while subscribed.
    /// </summary>
    public event Action<string>? DiagnosticMessage;

    /// <summary>
    /// Gets or sets the number of time columns to maintain in the history.
    /// </summary>
    public int HistoryLength
    {
        get => _historyLength;
        set
        {
            if (value != _historyLength)
            {
                _historyLength = Math.Clamp(value, 64, 4096);
                ResizeBuffers(fftSizeChanged: false);
            }
        }
    }

    /// <summary>
    /// Gets or sets the FFT size used for frequency analysis.
    /// </summary>
    public int FftSize
    {
        get => _fftSize;
        set
        {
            if (value <= 0 || (value & (value - 1)) != 0)
            {
                throw new ArgumentException("Size must be a positive power of two", nameof(value));
            }
            if (value != _fftSize)
            {
                int oldFftSize = _fftSize;
                _fftSize = value;
                _fft = null;
                _magnitudeBins = _fftSize / 2 + 1;
                Action<string>? diagnosticMessage = DiagnosticMessage;
                if (diagnosticMessage != null)
                {
                    diagnosticMessage(string.Format(CultureInfo.InvariantCulture,
                        "event=fft_resize old={0} new={1}", oldFftSize, _fftSize));
                }
                ResizeBuffers(fftSizeChanged: true);
            }
        }
    }

    /// <summary>
    /// Gets or sets the window function applied before each FFT computation.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if value is not a defined window function.</exception>
    public FftWindow FftWindow
    {
        get => _fftWindow;
        set
        {
            if (!Enum.IsDefined(value))
            {
                throw new ArgumentOutOfRangeException(nameof(value), value, "Unsupported window function");
            }

            if (value != _fftWindow)
            {
                FftWindow oldWindow = _fftWindow;
                _fftWindow = value;
                _fft = null;
                Action<string>? diagnosticMessage = DiagnosticMessage;
                if (diagnosticMessage != null)
                {
                    diagnosticMessage(string.Format(CultureInfo.InvariantCulture,
                        "event=fft_window_change old={0} new={1}", oldWindow, _fftWindow));
                }
            }
        }
    }

    /// <summary>
    /// Gets or sets the minimum dB value for the color mapping. Default -90.
    /// Must be finite and less than <see cref="MaxDb"/>; the setter checks this against the current <see cref="MaxDb"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if value is not finite or is not less than <see cref="MaxDb"/>.</exception>
    public float MinDb
    {
        get => _minDb;
        set
        {
            ValidateDbRange(value, _maxDb, nameof(value));
            _minDb = value;
            _invDbRange = 1f / (_maxDb - _minDb);
        }
    }

    /// <summary>
    /// Gets or sets the maximum dB value for the color mapping. Default 0.
    /// Must be finite and greater than <see cref="MinDb"/>; the setter checks this against the current <see cref="MinDb"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if value is not finite or is not greater than <see cref="MinDb"/>.</exception>
    public float MaxDb
    {
        get => _maxDb;
        set
        {
            ValidateDbRange(_minDb, value, nameof(value));
            _maxDb = value;
            _invDbRange = 1f / (_maxDb - _minDb);
        }
    }

    /// <summary>
    /// Gets or sets the time scaling factor (1.0 = normal speed).
    /// </summary>
    public float TimeScale
    {
        get => _timeScale;
        set => _timeScale = Math.Max(0.1f, value);
    }

    /// <summary>
    /// Gets or sets the alpha falloff factor for fading old columns (0.9 to 0.999).
    /// </summary>
    public float AlphaFalloff
    {
        get => _alphaFalloff;
        set => _alphaFalloff = Math.Clamp(value, 0.9f, 0.999f);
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
            ArgumentNullException.ThrowIfNull(value);
            value.EnsureValid();
            _theme = value;
            // Invalidate bitmap when theme changes
            InvalidateBitmap();
        }
    }

    /// <summary>
    /// Gets or sets the sample rate of the audio data.
    /// </summary>
    public int SampleRate { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="SpectrogramRenderer"/> class.
    /// </summary>
    /// <param name="theme">The theme containing colors and styles for rendering.</param>
    /// <param name="colorMap">The color map to use for magnitude visualization.</param>
    /// <exception cref="ArgumentException">Thrown if theme is invalid.</exception>
    public SpectrogramRenderer(ScopeTheme theme, ColorMap colorMap)
        : this(theme, colorMap, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SpectrogramRenderer"/> class with an optional
    /// callback that can receive diagnostics emitted during construction.
    /// </summary>
    /// <param name="theme">The theme containing colors and styles for rendering.</param>
    /// <param name="colorMap">The color map to use for magnitude visualization.</param>
    /// <param name="diagnosticMessage">An optional callback for lightweight diagnostic messages.</param>
    /// <exception cref="ArgumentException">Thrown if theme is invalid.</exception>
    public SpectrogramRenderer(ScopeTheme theme, ColorMap colorMap, Action<string>? diagnosticMessage)
    {
        if (diagnosticMessage != null)
        {
            DiagnosticMessage += diagnosticMessage;
        }

        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _theme.EnsureValid();
        _colorMap = colorMap ?? throw new ArgumentNullException(nameof(colorMap));
        _fftSize = 1024;
        _magnitudeBins = _fftSize / 2 + 1;
        _invDbRange = 1f / (_maxDb - _minDb);
        _magnitudeBuffer = new RingBuffer(HistoryLength * _magnitudeBins);
        _timeBuffer = new RingBuffer(HistoryLength);

        // Initialize persistent bitmap
        InitializeBitmap();

        Action<string>? handler = DiagnosticMessage;
        if (handler != null)
        {
            handler(string.Format(CultureInfo.InvariantCulture,
                "event=renderer_constructed fft_size={0} fft_window={1} history_length={2} magnitude_bins={3} sample_rate={4}",
                _fftSize, _fftWindow, _historyLength, _magnitudeBins, SampleRate));
        }
    }

    /// <summary>
    /// Rebuilds the magnitude and time buffers when HistoryLength or FftSize changes.
    /// </summary>
    /// <param name="fftSizeChanged">
    /// True when FftSize changed: the bin count differs, so the stored history is dropped.
    /// False when only HistoryLength changed: the newest columns are kept, oldest first.
    /// </param>
    private void ResizeBuffers(bool fftSizeChanged)
    {
        int oldMagnitudeCapacity = _magnitudeBuffer.Capacity;
        int oldTimeCapacity = _timeBuffer.Capacity;
        int newMagnitudeBins = _fftSize / 2 + 1;
        var newMagnitudeBuffer = new RingBuffer(HistoryLength * newMagnitudeBins);
        var newTimeBuffer = new RingBuffer(HistoryLength);

        Action<string>? diagnosticMessage = DiagnosticMessage;
        if (diagnosticMessage != null)
        {
            diagnosticMessage(string.Format(CultureInfo.InvariantCulture,
                "event=buffer_resize old_magnitude_capacity={0} new_magnitude_capacity={1} old_time_capacity={2} new_time_capacity={3}",
                oldMagnitudeCapacity, newMagnitudeBuffer.Capacity, oldTimeCapacity, newTimeBuffer.Capacity));
        }

        if (fftSizeChanged)
        {
            // Each stored column holds the old bin count, so it cannot be reinterpreted for the new FFT size.
            // The time buffer holds one entry per column, so its count is the number of dropped columns.
            if (diagnosticMessage != null)
            {
                diagnosticMessage(string.Format(CultureInfo.InvariantCulture,
                    "event=magnitude_history_dropped reason=fft_size_change dropped_columns={0}", _timeBuffer.Count));
            }
        }
        else
        {
            CopyNewestColumns(_magnitudeBuffer, newMagnitudeBuffer, _magnitudeBins);
            CopyNewestColumns(_timeBuffer, newTimeBuffer, 1);
        }

        _magnitudeBins = newMagnitudeBins;
        _magnitudeBuffer = newMagnitudeBuffer;
        _timeBuffer = newTimeBuffer;

        // Reinitialize bitmap with new dimensions
        InitializeBitmap();
        _bitmapNeedsFullRedraw = true;
    }

    /// <summary>
    /// Copies the newest columns from <paramref name="source"/> into <paramref name="destination"/> in chronological order.
    /// </summary>
    /// <param name="source">The buffer to read from. It is not modified.</param>
    /// <param name="destination">The empty buffer to write to. Its capacity limits how many columns are copied.</param>
    /// <param name="valuesPerColumn">The number of values stored per column (the bin count, or 1 for the time buffer).</param>
    private static void CopyNewestColumns(RingBuffer source, RingBuffer destination, int valuesPerColumn)
    {
        int columns = Math.Min(source.Count / valuesPerColumn, destination.Capacity / valuesPerColumn);
        int valueCount = columns * valuesPerColumn;
        if (valueCount == 0)
        {
            return;
        }

        float[] rented = ArrayPool<float>.Shared.Rent(valueCount);
        try
        {
            // A single read returns the newest valueCount values, oldest first, so column order is preserved.
            Span<float> newest = rented.AsSpan(0, valueCount);
            source.ReadLatest(newest);
            destination.Write(newest);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Returns a copy of the stored magnitude history, oldest column first.
    /// </summary>
    /// <returns>An array of <c>columns × magnitude bins</c> values, or an empty array when no columns are stored.</returns>
    internal float[] SnapshotMagnitudeHistory()
    {
        float[] snapshot = new float[_magnitudeBuffer.Count];
        _magnitudeBuffer.ReadLatest(snapshot);
        return snapshot;
    }

    /// <summary>
    /// Initializes the persistent spectrogram bitmap and canvas.
    /// Creates a bitmap with dimensions HistoryLength × MagnitudeBins and transparent background.
    /// </summary>
    /// <remarks>
    /// This method is called during construction and whenever HistoryLength or FftSize changes.
    /// The bitmap stores the entire spectrogram history in a single contiguous memory block,
    /// enabling efficient incremental updates via bitmap shifting.
    /// </remarks>
    /// <exception cref="ScopeRenderException">The bitmap or canvas could not be created. No Skia objects are left allocated.</exception>
    private void InitializeBitmap()
    {
        // Calculate bitmap dimensions based on history length and FFT size
        int bitmapWidth = HistoryLength;
        int bitmapHeight = _magnitudeBins;

        // Build the replacement surface first; the old one stays valid until the new one is ready.
        SKBitmap? bitmap = null;
        SKCanvas? canvas = null;
        try
        {
            // Create bitmap with appropriate color type (8 bits per component)
            bitmap = new SKBitmap(bitmapWidth, bitmapHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
            if (!bitmap.ReadyToDraw)
            {
                throw new InvalidOperationException("Skia returned an unusable bitmap (allocation failed).");
            }

            canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.Transparent);
        }
        catch (Exception ex)
        {
            canvas?.Dispose();
            bitmap?.Dispose();

            // The old bitmap no longer matches the current dimensions; release it and let the next
            // UpdateBitmapColumn/Render rebuild it instead of drawing stale data.
            _spectrogramCanvas?.Dispose();
            _spectrogramBitmap?.Dispose();
            _spectrogramCanvas = null;
            _spectrogramBitmap = null;

            throw new ScopeRenderException(
                "initialize_bitmap",
                string.Format(CultureInfo.InvariantCulture, "could not create {0}x{1} Rgba8888 spectrogram bitmap", bitmapWidth, bitmapHeight),
                ex,
                fftSize: _fftSize);
        }

        SKBitmap? previousBitmap = _spectrogramBitmap;
        SKCanvas? previousCanvas = _spectrogramCanvas;
        _spectrogramBitmap = bitmap;
        _spectrogramCanvas = canvas;
        _currentColumnIndex = 0;

        previousCanvas?.Dispose();
        previousBitmap?.Dispose();
    }

    /// <summary>
    /// Invalidates the persistent bitmap, forcing a full redraw on next render.
    /// </summary>
    /// <remarks>
    /// This is called when the theme changes or when the bitmap needs to be recreated
    /// due to dimension changes. The next render will fall back to the O(width × height)
    /// RenderFullSpectrogram method until the bitmap is reinitialized.
    /// </remarks>
    private void InvalidateBitmap()
    {
        _bitmapNeedsFullRedraw = true;
    }

    /// <summary>
    /// Updates a single column in the persistent spectrogram bitmap using bitmap shifting.
    /// </summary>
    /// <param name="normalizedMagnitudes">Normalized magnitude values [0, 1] for the new column, one per frequency bin.</param>
    /// <remarks>
    /// This is the core optimization that transforms the renderer from O(width × height) to O(width + height):
    /// 1. Shifts all existing columns left by one pixel (O(width) pixel copies)
    /// 2. Draws the new column at the rightmost position (O(height) rectangle draws)
    ///
    /// The shift operation is cache-friendly as it operates on contiguous pixel memory,
    /// and SkiaSharp's DrawBitmap is highly optimized for this operation.
    /// </remarks>
    private void UpdateBitmapColumn(ReadOnlySpan<float> normalizedMagnitudes)
    {
        // If bitmap doesn't exist yet, initialize it
        if (_spectrogramBitmap == null || _spectrogramCanvas == null)
        {
            InitializeBitmap();
        }

        // If dimensions don't match, reinitialize
        if (_spectrogramBitmap != null && (_spectrogramBitmap.Width != HistoryLength || _spectrogramBitmap.Height != _magnitudeBins))
        {
            InitializeBitmap();
        }

        // Shift existing content left by one column (scroll effect)
        // This is O(width) but operates on contiguous pixel memory, much faster than O(width*height) full redraw
        if (_spectrogramBitmap != null && _spectrogramCanvas != null && _spectrogramBitmap.Width > 1)
        {
            // Use a highly optimized approach: draw the entire bitmap content shifted left by one pixel
            // This leverages SkiaSharp's hardware-accelerated bitmap operations

            // Save the current state
            _spectrogramCanvas.Save();

            // Clear the rightmost column (will be overwritten by new column)
            // Using a simple rectangle fill is faster than a bitmap operation for clearing
            _spectrogramCanvas.DrawRect(_spectrogramBitmap.Width - 1, 0, 1, _spectrogramBitmap.Height, _clearPaint);

            // Copy all columns left by one pixel in a single efficient operation
            // We draw from right to left to avoid overwriting source pixels before they're copied
            for (int x = _spectrogramBitmap.Width - 2; x >= 0; x--)
            {
                // Draw one column from source to destination, shifting everything left
                var srcRect = new SKRect(x + 1, 0, x + 2, _spectrogramBitmap.Height);
                var dstRect = new SKRect(x, 0, x + 1, _spectrogramBitmap.Height);
                _spectrogramCanvas.DrawBitmap(_spectrogramBitmap, srcRect, dstRect);
            }

            _spectrogramCanvas.Restore();
        }

        // Draw the new column at the current position
        if (_spectrogramBitmap != null)
        {
            DrawColumnToBitmap(_currentColumnIndex, normalizedMagnitudes);

            // Move to next column (wraps around)
            _currentColumnIndex = (_currentColumnIndex + 1) % _spectrogramBitmap.Width;
        }
    }

    /// <summary>
    /// Draws a single column of magnitudes to the persistent bitmap at the current column position.
    /// </summary>
    /// <param name="x">The X position (column index) to draw at.</param>
    /// <param name="magnitudes">Normalized magnitude values [0, 1] for the column, one per frequency bin.</param>
    /// <remarks>
    /// This draws only the new column that was added after the bitmap shift operation.
    /// The column is drawn as a series of 1-pixel wide rectangles, one per frequency bin.
    /// </remarks>
    private void DrawColumnToBitmap(int x, ReadOnlySpan<float> magnitudes)
    {
        if (_spectrogramCanvas == null || _spectrogramBitmap == null)
        {
            return;
        }

        // Apply alpha based on age (older columns are more transparent).
        // New columns are fully opaque, older ones fade according to AlphaFalloff.
        // The column at position x should be fully opaque (ageRatio = 0);
        // columns to the left are older and should fade. The alpha is constant for the column.
        float ageRatio = (float)x / _spectrogramBitmap.Width;
        byte alpha = (byte)(255 * MathF.Pow(AlphaFalloff, ageRatio));

        // Draw each frequency bin as a vertical rectangle
        for (int bin = 0; bin < _magnitudeBins; bin++)
        {
            // Map magnitude to color using the color map
            _columnPaint.Color = _colorMap.Map(magnitudes[bin]).WithAlpha(alpha);
            _spectrogramCanvas.DrawRect(x, bin, 1, 1, _columnPaint);
        }
    }

    /// <summary>
    /// Pushes audio samples to the renderer.
    /// Computes the magnitude spectrum and stores it in the history buffer.
    /// Updates the persistent spectrogram bitmap using bitmap shifting for optimal performance.
    /// </summary>
    /// <param name="samples">Audio samples to be rendered.</param>
    public void PushSamples(ReadOnlySpan<float> samples)
    {
        if (samples.Length == 0)
        {
            Action<string>? diagnosticMessage = DiagnosticMessage;
            if (diagnosticMessage != null)
            {
                diagnosticMessage("event=samples_dropped reason=empty sample_count=0");
            }
            return;
        }

        // Rent the magnitude scratch buffer instead of allocating one per frame
        int bins = _magnitudeBins;
        float[] rented = ArrayPool<float>.Shared.Rent(bins);
        try
        {
            // Reuse the FFT engine (twiddles and window coefficients) across frames
            _fft ??= CreateFft();

            Span<float> magnitudes = rented.AsSpan(0, bins);
            ComputeColumn(_fft, samples, magnitudes);

            // Convert to dB and normalize to [0, 1] for color mapping in one pass
            Span<float> normalizedMagnitudes = stackalloc float[bins];
            for (int i = 0; i < bins; i++)
            {
                // Add small epsilon to avoid log(0); dB = 20 * log10(magnitude)
                float magnitude = Math.Max(magnitudes[i], float.Epsilon);
                float db = 20f * MathF.Log10(magnitude);

                // Normalize from [MinDb, MaxDb] to [0, 1]
                normalizedMagnitudes[i] = Math.Clamp((db - _minDb) * _invDbRange, 0f, 1f);
            }

            // Write magnitude column to buffer
            _magnitudeBuffer.Write(normalizedMagnitudes);

            // Write time marker (always 1.0 to track time progression)
            _timeBuffer.Write(stackalloc float[] { 1.0f });

            // Update the persistent spectrogram bitmap using bitmap shifting
            UpdateBitmapColumn(normalizedMagnitudes);
        }
        catch (Exception ex) when (ex is not ScopeRenderException)
        {
            throw new ScopeRenderException(
                "push_samples",
                "failed to update spectrogram history",
                ex,
                frameSize: samples.Length,
                fftSize: _fftSize);
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Creates the FFT engine for the current <see cref="FftSize"/> and <see cref="FftWindow"/>.
    /// </summary>
    /// <exception cref="ScopeRenderException">The FFT engine could not be created.</exception>
    private Fft CreateFft()
    {
        try
        {
            return new Fft(FftSize, FftWindow);
        }
        catch (Exception ex) when (ex is not ScopeRenderException)
        {
            throw new ScopeRenderException("fft_init", "could not create FFT engine", ex, fftSize: _fftSize);
        }
    }

    /// <summary>
    /// Runs the FFT for one frame and writes the magnitude spectrum into <paramref name="magnitudes"/>.
    /// </summary>
    /// <param name="fft">The FFT engine. Its <see cref="Fft.Size"/> determines the required output length.</param>
    /// <param name="samples">The input frame. Must not be empty.</param>
    /// <param name="magnitudes">The destination; must hold at least <c>fft.Size / 2 + 1</c> values.</param>
    /// <exception cref="ScopeRenderException">
    /// The FFT rejected its input or output buffers (for example, an empty frame or an undersized destination).
    /// The original <see cref="ArgumentException"/> or <see cref="ArgumentOutOfRangeException"/> is the inner exception.
    /// </exception>
    internal static void ComputeColumn(Fft fft, ReadOnlySpan<float> samples, Span<float> magnitudes)
    {
        ArgumentNullException.ThrowIfNull(fft);

        try
        {
            fft.ComputeMagnitudeSpectrum(samples, magnitudes);
        }
        catch (Exception ex) when (ex is not ScopeRenderException)
        {
            throw new ScopeRenderException(
                "fft",
                string.Format(CultureInfo.InvariantCulture,
                    "magnitude spectrum failed: output buffer length {0}, required at least {1}",
                    magnitudes.Length, fft.Size / 2 + 1),
                ex,
                frameSize: samples.Length,
                fftSize: fft.Size);
        }
    }

    /// <summary>
    /// Renders the spectrogram visualization to the provided canvas.
    /// </summary>
    /// <param name="canvas">The canvas to render to. Must not be null.</param>
    /// <param name="bounds">The bounds within which to render. If width or height is less than 1, rendering is skipped.</param>
    /// <exception cref="ArgumentNullException">Thrown if canvas is null.</exception>
    /// <exception cref="ScopeRenderException">Thrown if drawing to the canvas or the persistent bitmap fails.</exception>
    /// <remarks>
    /// This method uses the optimized rendering path when the persistent bitmap is available:
    /// - Draws the pre-rendered bitmap with O(1) complexity
    /// - Falls back to RenderFullSpectrogram (O(width × height)) when needed
    ///
    /// The optimized path is used when:
    /// - The persistent bitmap has been initialized
    /// - There is sufficient data in the buffers
    /// - The bitmap hasn't been invalidated
    /// </remarks>
    public void Render(SKCanvas canvas, SKRect bounds)
    {
        if (canvas is null)
        {
            throw new ArgumentNullException(nameof(canvas));
        }

        if (bounds.Width < 1 || bounds.Height < 1)
        {
            Action<string>? diagnosticMessage = DiagnosticMessage;
            if (diagnosticMessage != null)
            {
                diagnosticMessage(string.Format(CultureInfo.InvariantCulture,
                    "event=render_dropped reason=invalid_bounds width={0} height={1}", bounds.Width, bounds.Height));
            }
            return; // Nothing to render
        }

        try
        {
            RenderCore(canvas, bounds);
        }
        catch (Exception ex) when (ex is not ScopeRenderException)
        {
            throw new ScopeRenderException(
                "render",
                string.Format(CultureInfo.InvariantCulture, "canvas drawing failed for {0}x{1} bounds", bounds.Width, bounds.Height),
                ex,
                fftSize: _fftSize);
        }
    }

    /// <summary>
    /// Performs the drawing for <see cref="Render"/>; any Skia failure is wrapped by the caller.
    /// </summary>
    private void RenderCore(SKCanvas canvas, SKRect bounds)
    {
        // If we don't have enough data or the bitmap needs full redraw, draw everything
        if (_spectrogramBitmap == null || _spectrogramCanvas == null || _magnitudeBuffer.Count / _magnitudeBins < 1 || _bitmapNeedsFullRedraw)
        {
            RenderFullSpectrogram(canvas, bounds);
            return;
        }

        // Calculate how many columns we can display
        int availableColumns = Math.Min(HistoryLength, _magnitudeBuffer.Count / _magnitudeBins);
        int displayColumns = Math.Min(availableColumns, HistoryLength);
        int columnsToRender = (int)(displayColumns * TimeScale);
        columnsToRender = Math.Clamp(columnsToRender, 1, displayColumns);

        // Calculate column width
        float columnWidth = bounds.Width / columnsToRender;

        // Draw the persistent spectrogram bitmap
        if (_spectrogramBitmap != null)
        {
            float bitmapAspect = (float)_spectrogramBitmap.Width / _spectrogramBitmap.Height;
            float targetAspect = bounds.Width / bounds.Height;

            SKRect destRect = bounds;
            if (Math.Abs(bitmapAspect - targetAspect) > 0.01f)
            {
                // Scale to fit while maintaining aspect ratio
                float scaleX = bounds.Width / _spectrogramBitmap.Width;
                float scaleY = bounds.Height / _spectrogramBitmap.Height;
                float scale = Math.Min(scaleX, scaleY);

                float scaledWidth = _spectrogramBitmap.Width * scale;
                float scaledHeight = _spectrogramBitmap.Height * scale;

                destRect = new SKRect(
                    bounds.MidX - scaledWidth / 2,
                    bounds.MidY - scaledHeight / 2,
                    bounds.MidX + scaledWidth / 2,
                    bounds.MidY + scaledHeight / 2
                );
            }

            // Draw the bitmap
            canvas.DrawBitmap(_spectrogramBitmap, destRect);
        }

        // Draw grid overlay
        DrawSpectrogramGrid(canvas, bounds);
    }

    /// <summary>
    /// Renders the entire spectrogram from scratch using the original O(width × height) algorithm.
    /// </summary>
    /// <param name="canvas">The canvas to render to.</param>
    /// <param name="bounds">The bounds within which to render.</param>
    /// <remarks>
    /// This is the fallback rendering method used during initialization, after theme changes,
    /// or when the persistent bitmap needs to be recreated. It draws all columns from scratch
    /// by iterating through the magnitude buffer and drawing each column as a series of rectangles.
    ///
    /// This method exists for correctness and backward compatibility, not for performance.
    /// </remarks>
    private void RenderFullSpectrogram(SKCanvas canvas, SKRect bounds)
    {
        int availableColumns = Math.Min(HistoryLength, _magnitudeBuffer.Count / _magnitudeBins);

        if (availableColumns < 1)
        {
            Action<string>? diagnosticMessage = DiagnosticMessage;
            if (diagnosticMessage != null)
            {
                diagnosticMessage(string.Format(CultureInfo.InvariantCulture,
                    "event=render_insufficient_samples available_columns={0} required_columns=1 buffered_samples={1}",
                    availableColumns, _magnitudeBuffer.Count));
            }
            return; // Need at least one column to render
        }

        // Calculate how many columns we can actually display
        int displayColumns = Math.Min(availableColumns, HistoryLength);
        int columnsToRender = (int)(displayColumns * TimeScale);
        columnsToRender = Math.Clamp(columnsToRender, 1, displayColumns);

        // Calculate column width
        float columnWidth = bounds.Width / columnsToRender;

        // Snapshot the displayed window once (oldest column first) instead of re-reading the ring per column
        float[] rented = ArrayPool<float>.Shared.Rent(displayColumns * _magnitudeBins);
        try
        {
            Span<float> history = rented.AsSpan(0, displayColumns * _magnitudeBins);
            _magnitudeBuffer.ReadLatest(history);

            // Draw spectrogram columns from oldest to newest (right to left)
            float binHeight = bounds.Height / _magnitudeBins;
            Span<float> magnitudes = stackalloc float[_magnitudeBins];
            for (int col = 0; col < columnsToRender; col++)
            {
                // Column 0 is the oldest column of the displayed window; its age is the distance from the newest
                ReadColumnAt(history, displayColumns - 1 - col, magnitudes);

                // Calculate column X position (right to left)
                float x = bounds.Right - ((col + 1) * columnWidth);
                float colLeft = x;
                float colRight = Math.Min(x + columnWidth, bounds.Right);

                // Skip if column is too narrow
                if (colRight - colLeft < 0.5f)
                {
                    continue;
                }

                // Apply alpha based on age (older columns are more transparent); constant per column
                float ageRatio = (float)col / columnsToRender;
                byte alpha = (byte)(255 * MathF.Pow(AlphaFalloff, ageRatio * 10));

                // Draw each frequency bin as a vertical rectangle
                for (int bin = 0; bin < _magnitudeBins; bin++)
                {
                    float yTop = bounds.Bottom - ((bin + 1) * binHeight);
                    float yBottom = bounds.Bottom - (bin * binHeight);

                    // Clamp to bounds
                    yTop = Math.Max(yTop, bounds.Top);
                    yBottom = Math.Min(yBottom, bounds.Bottom);

                    // Skip if bin is too small
                    if (yBottom - yTop < 0.5f)
                    {
                        continue;
                    }

                    // Map magnitude to color using the color map, then apply the column alpha
                    _cellPaint.Color = _colorMap.Map(magnitudes[bin]).WithAlpha(alpha);
                    canvas.DrawRect(colLeft, yTop, colRight - colLeft, yBottom - yTop, _cellPaint);
                }
            }
        }
        finally
        {
            ArrayPool<float>.Shared.Return(rented);
        }

        // Draw grid overlay
        DrawSpectrogramGrid(canvas, bounds);
    }

    /// <summary>
    /// Copies the magnitude column of the given age from a history snapshot.
    /// </summary>
    /// <param name="history">Whole columns in chronological order, oldest first, each <c>_magnitudeBins</c> long.</param>
    /// <param name="age">Distance from the newest column: 0 is the newest, <c>history.Length / _magnitudeBins - 1</c> is the oldest.</param>
    /// <param name="destination">The span to store the magnitudes in; must be <c>_magnitudeBins</c> long.</param>
    /// <exception cref="ArgumentException">Thrown if <paramref name="destination"/> has the wrong length.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="age"/> is outside the snapshot.</exception>
    private void ReadColumnAt(ReadOnlySpan<float> history, int age, Span<float> destination)
    {
        if (destination.Length != _magnitudeBins)
        {
            throw new ArgumentException($"Destination span must have length {_magnitudeBins}", nameof(destination));
        }

        int columnCount = history.Length / _magnitudeBins;
        if ((uint)age >= (uint)columnCount)
        {
            throw new ArgumentOutOfRangeException(nameof(age), age, $"Age must be in [0, {columnCount - 1}]");
        }

        int start = (columnCount - 1 - age) * _magnitudeBins;
        history.Slice(start, _magnitudeBins).CopyTo(destination);
    }

    /// <summary>
    /// Checks a dB range before either bound is stored. Shared by the <see cref="MinDb"/> and <see cref="MaxDb"/>
    /// setters and by <see cref="SpectrogramRendererExtensions.SetDbRange"/>.
    /// </summary>
    /// <param name="minDb">The lower bound to check.</param>
    /// <param name="maxDb">The upper bound to check.</param>
    /// <param name="paramName">The parameter name reported in the exception.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if either bound is not finite or minDb is not less than maxDb.</exception>
    internal static void ValidateDbRange(float minDb, float maxDb, string paramName)
    {
        // Negated comparison so NaN is rejected as well
        if (!(float.IsFinite(minDb) && float.IsFinite(maxDb) && minDb < maxDb))
        {
            throw new ArgumentOutOfRangeException(paramName,
                FormattableString.Invariant($"MinDb must be finite and less than MaxDb (was {minDb} .. {maxDb})."));
        }
    }

    /// <summary>
    /// Draws a frequency grid over the spectrogram.
    /// </summary>
    /// <param name="canvas">The canvas to render to.</param>
    /// <param name="bounds">The bounds within which to draw.</param>
    private void DrawSpectrogramGrid(SKCanvas canvas, SKRect bounds)
    {
        // Grid colour and stroke width are re-read from the theme on every draw, so the cached
        // paints always reflect the current theme state.
        SKColor gridColor = _theme.GridColor.WithAlpha(128).ToSKColor();
        float gridStrokeWidth = _theme.GridThickness * 0.5f;

        // Draw horizontal frequency lines
        float binHeight = bounds.Height / _magnitudeBins;
        _gridLinePaint.Color = gridColor;
        _gridLinePaint.StrokeWidth = gridStrokeWidth;

        for (int bin = 0; bin <= _magnitudeBins; bin++)
        {
            float y = bounds.Bottom - (bin * binHeight);
            y = Math.Clamp(y, bounds.Top, bounds.Bottom);

            canvas.DrawLine(bounds.Left, y, bounds.Right, y, _gridLinePaint);
        }

        // Draw vertical time markers (every 64 columns or so)
        int timeMarkers = Math.Min(HistoryLength / 64, 10);
        if (timeMarkers > 0)
        {
            float markerSpacing = bounds.Width / timeMarkers;
            _gridMarkerPaint.Color = gridColor;
            _gridMarkerPaint.StrokeWidth = gridStrokeWidth;

            for (int i = 1; i < timeMarkers; i++)
            {
                float x = bounds.Left + (i * markerSpacing);
                x = Math.Clamp(x, bounds.Left, bounds.Right);

                canvas.DrawLine(x, bounds.Top, x, bounds.Bottom, _gridMarkerPaint);
            }
        }
    }
}
