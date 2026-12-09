using System;
using System.Globalization;

namespace SkiaScope;

/// <summary>
/// Thrown when a renderer fails while producing output, for example when a Skia bitmap or canvas operation
/// fails or the FFT stage rejects its buffers. The original failure is kept in <see cref="Exception.InnerException"/>,
/// and the frame and FFT sizes in effect are recorded so callers can log or diagnose the failure without
/// inspecting the inner exception type.
/// </summary>
public sealed class ScopeRenderException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ScopeRenderException"/> class.
    /// </summary>
    /// <param name="operation">A short identifier of the failing stage, such as <c>fft</c> or <c>initialize_bitmap</c>.</param>
    /// <param name="detail">A human-readable description of what went wrong.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    /// <param name="frameSize">The number of input samples in the frame being processed, or <c>null</c> when not applicable.</param>
    /// <param name="fftSize">The FFT size in effect, or <c>null</c> when not applicable.</param>
    /// <exception cref="ArgumentException"><paramref name="operation"/> or <paramref name="detail"/> is null or whitespace.</exception>
    public ScopeRenderException(string operation, string detail, Exception? innerException = null, int? frameSize = null, int? fftSize = null)
        : base(BuildMessage(operation, detail, frameSize, fftSize), innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operation);
        ArgumentException.ThrowIfNullOrWhiteSpace(detail);

        Operation = operation;
        Detail = detail;
        FrameSize = frameSize;
        FftSize = fftSize;
    }

    /// <summary>
    /// Gets the identifier of the stage that failed, such as <c>fft</c> or <c>initialize_bitmap</c>.
    /// </summary>
    public string Operation { get; }

    /// <summary>
    /// Gets the human-readable description of the failure.
    /// </summary>
    public string Detail { get; }

    /// <summary>
    /// Gets the number of input samples in the frame being processed, or <c>null</c> when not applicable.
    /// </summary>
    public int? FrameSize { get; }

    /// <summary>
    /// Gets the FFT size in effect when the failure occurred, or <c>null</c> when not applicable.
    /// </summary>
    public int? FftSize { get; }

    private static string BuildMessage(string operation, string detail, int? frameSize, int? fftSize)
    {
        var context = new System.Text.StringBuilder();
        if (frameSize is int frame)
        {
            context.Append(CultureInfo.InvariantCulture, $" frame_size={frame}");
        }

        if (fftSize is int fft)
        {
            context.Append(CultureInfo.InvariantCulture, $" fft_size={fft}");
        }

        return string.Format(CultureInfo.InvariantCulture,
            "Render failed during '{0}': {1}.{2}", operation, detail, context.ToString());
    }
}
