using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SkiaSharp;

namespace SkiaScope;

/// <summary>
/// A composite renderer that manages multiple child renderers, rendering them in sequence
/// and propagating theme and sample rate changes.
/// </summary>
public sealed class CompositeScopeRenderer : IScopeRenderer
{
    private sealed class Layer
    {
        public IScopeRenderer Renderer { get; }
        public bool IsEnabled { get; set; } = true;

        public Layer(IScopeRenderer renderer)
        {
            Renderer = renderer;
        }
    }

    private readonly List<Layer> _layers = new();
    private readonly ILogger<CompositeScopeRenderer> _logger;
    private ScopeTheme _theme;
    private int _sampleRate;

    /// <summary>
    /// Initializes a new instance of the <see cref="CompositeScopeRenderer"/> class with default options.
    /// </summary>
    /// <param name="theme">The initial theme to apply to this renderer and all its children.</param>
    /// <exception cref="ArgumentNullException">Thrown if theme is null.</exception>
    public CompositeScopeRenderer(ScopeTheme theme)
        : this(theme, new CompositeScopeOptions())
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CompositeScopeRenderer"/> class with the given options.
    /// </summary>
    /// <param name="theme">The initial theme to apply to this renderer and all its children.</param>
    /// <param name="options">The startup options. They are validated before the renderer is created.</param>
    /// <exception cref="ArgumentNullException">Thrown if theme or options is null.</exception>
    /// <exception cref="CompositeScopeOptionsException">Thrown if the options fail validation. The exception lists every violation.</exception>
    public CompositeScopeRenderer(ScopeTheme theme, CompositeScopeOptions options)
        : this(theme, options, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="CompositeScopeRenderer"/> class with the given options and logger.
    /// </summary>
    /// <param name="theme">The initial theme to apply to this renderer and all its children.</param>
    /// <param name="options">The startup options. They are validated before the renderer is created.</param>
    /// <param name="logger">
    /// The logger for frame timing (Debug) and child renderer failures (Warning). Null disables logging.
    /// </param>
    /// <exception cref="ArgumentNullException">Thrown if theme or options is null.</exception>
    /// <exception cref="CompositeScopeOptionsException">Thrown if the options fail validation. The exception lists every violation.</exception>
    public CompositeScopeRenderer(ScopeTheme theme, CompositeScopeOptions options, ILogger<CompositeScopeRenderer>? logger)
    {
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        ArgumentNullException.ThrowIfNull(options);
        options.EnsureValid();
        Options = options;
        _logger = logger ?? NullLogger<CompositeScopeRenderer>.Instance;
    }

    /// <summary>
    /// Gets the validated options this renderer was created with.
    /// </summary>
    public CompositeScopeOptions Options { get; }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">Thrown if value is null.</exception>
    public ScopeTheme Theme
    {
        get => _theme;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            _theme = value;
            foreach (var layer in _layers)
            {
                layer.Renderer.Theme = _theme;
            }
        }
    }

    /// <inheritdoc/>
    public int SampleRate
    {
        get => _sampleRate;
        set
        {
            _sampleRate = value;
            foreach (var layer in _layers)
            {
                layer.Renderer.SampleRate = _sampleRate;
            }
        }
    }

    /// <inheritdoc/>
    public void PushSamples(ReadOnlySpan<float> samples)
    {
        foreach (var layer in _layers.Where(l => l.IsEnabled))
        {
            layer.Renderer.PushSamples(samples);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="ArgumentNullException">Thrown if canvas is null.</exception>
    public void Render(SKCanvas canvas, SKRect bounds)
    {
        Render(canvas, bounds, CancellationToken.None);
    }

    /// <summary>
    /// Renders all enabled child layers in z-order, observing a cancellation token.
    /// The token is checked before each child is rendered, so no further children are drawn once it is cancelled.
    /// Children that accept a token (such as <see cref="OscilloscopeRenderer"/>) receive it directly.
    /// </summary>
    /// <param name="canvas">The canvas to render to.</param>
    /// <param name="bounds">The bounds within which to render.</param>
    /// <param name="cancellationToken">A token to observe between child renders.</param>
    /// <exception cref="ArgumentNullException">Thrown if canvas is null.</exception>
    /// <exception cref="OperationCanceledException">Thrown if cancellation is requested before a child is rendered.</exception>
    public void Render(SKCanvas canvas, SKRect bounds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(canvas);

        long startTimestamp = Stopwatch.GetTimestamp();
        CompositeScopeRendererLog.FrameRenderStarted(_logger, _layers.Count);

        foreach (var layer in _layers.Where(l => l.IsEnabled))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                if (layer.Renderer is OscilloscopeRenderer oscilloscope)
                {
                    // RenderAsync completes synchronously (SkiaSharp is synchronous), so GetResult does not block.
                    oscilloscope.RenderAsync(canvas, bounds, cancellationToken).GetAwaiter().GetResult();
                }
                else
                {
                    layer.Renderer.Render(canvas, bounds);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                CompositeScopeRendererLog.ChildRendererFailed(_logger, layer.Renderer.GetType().Name, ex);
                throw;
            }
        }

        CompositeScopeRendererLog.FrameRenderFinished(_logger, Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds);
    }

    /// <summary>
    /// Adds a renderer as a new layer.
    /// </summary>
    /// <param name="renderer">The renderer to add.</param>
    /// <param name="enabled">Whether the layer is enabled by default.</param>
    /// <exception cref="ArgumentNullException">Thrown if renderer is null.</exception>
    /// <exception cref="ArgumentException">Thrown if renderer is this composite renderer.</exception>
    public void AddRenderer(IScopeRenderer renderer, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (ReferenceEquals(renderer, this))
        {
            throw new ArgumentException("A composite renderer cannot be added to itself.", nameof(renderer));
        }

        renderer.Theme = _theme;
        renderer.SampleRate = _sampleRate;
        _layers.Add(new Layer(renderer) { IsEnabled = enabled });
    }

    /// <summary>
    /// Sets the enabled state of a specific renderer.
    /// </summary>
    /// <param name="renderer">The renderer whose state to change.</param>
    /// <param name="enabled">The new enabled state.</param>
    /// <exception cref="ArgumentNullException">Thrown if renderer is null.</exception>
    public void SetEnabled(IScopeRenderer renderer, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        var layer = _layers.FirstOrDefault(l => l.Renderer == renderer);
        if (layer != null)
        {
            layer.IsEnabled = enabled;
        }
    }

    /// <summary>
    /// Moves a renderer to a new index in the z-order (rendering order).
    /// </summary>
    /// <param name="renderer">The renderer to move.</param>
    /// <param name="newIndex">The target index.</param>
    /// <exception cref="ArgumentNullException">Thrown if renderer is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if newIndex is invalid.</exception>
    public void MoveRenderer(IScopeRenderer renderer, int newIndex)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        if (newIndex < 0 || newIndex >= _layers.Count)
        {
            throw new ArgumentOutOfRangeException(
                nameof(newIndex),
                newIndex,
                $"Layer index must be between 0 and {_layers.Count - 1}.");
        }

        var layer = _layers.FirstOrDefault(l => l.Renderer == renderer);
        if (layer != null)
        {
            _layers.Remove(layer);
            _layers.Insert(newIndex, layer);
        }
    }
}
