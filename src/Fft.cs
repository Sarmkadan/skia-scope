using System;
using System.Buffers;
using System.Text.Json.Serialization;
using System.Threading;

namespace SkiaScope;

/// <summary>
/// Specifies the window function to apply before FFT computation.
/// Window functions reduce spectral leakage by tapering the input signal
/// at the boundaries. Different windows trade off main-lobe width against
/// side-lobe suppression.
/// </summary>
public enum FftWindow
{
    /// <summary>
    /// No windowing (rectangular window) - preserves all signal energy but may have high spectral leakage.
    /// </summary>
    None = 0,

    /// <summary>
    /// Hann window - good general-purpose window with moderate spectral leakage reduction.
    /// </summary>
    Hann = 1,

    /// <summary>
    /// Hamming window - similar to Hann but with different coefficients for better side‑lobe suppression.
    /// </summary>
    Hamming = 2,

    /// <summary>
    /// Blackman window - provides stronger side‑lobe suppression at the cost of a wider main lobe.
    /// </summary>
    Blackman = 3
}

/// <summary>
/// Computes the frequency spectrum of real‑valued audio buffers using an
/// iterative radix‑2 Cooley‑Tukey Fast Fourier Transform.
///
/// The transform operates in‑place on paired real/imaginary buffers and
/// uses pre‑computed twiddle factors for each butterfly stage. Bit-reversal
/// permutation is applied first, followed by successive doubling stages
/// (len = 2, 4, 8, …, N) where each stage performs butterfly operations
/// with twiddle factors W_N^k = e^{-2πi·k/len}.
/// </summary>
public sealed class Fft
{
    private readonly float[] _realBuffer;
    private readonly float[] _imaginaryBuffer;
    private readonly float[] _windowCoefficients;
    private readonly float[] _twiddleReal;
    private readonly float[] _twiddleImag;
    private readonly FftWindow _windowType;

    /// <summary>
    /// Initializes a new instance of the <see cref="Fft"/> class.
    /// </summary>
    /// <param name="size">
    /// The number of samples processed per transform. Must be a positive power of two
    /// (e.g. 64, 128, 256, 512, 1024, 2048, ...). The radix-2 Cooley‑Tukey decomposition
    /// requires this constraint for the bit‑reversal permutation and butterfly stages.
    /// </param>
    /// <param name="window">
    /// The window function to apply before FFT computation. Defaults to <see cref="FftWindow.Hann"/>.
    /// Coefficients are pre‑computed once at construction and reused across calls.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="size"/> is not a positive power of two or is less than 1.
    /// </exception>
    [JsonConstructor]
    public Fft(int size = 1024, FftWindow window = FftWindow.Hann)
    {
        if (size <= 0 || (size & (size - 1)) != 0)
        {
            throw new ArgumentException("Size must be a positive power of two", nameof(size));
        }

        Size = size;
        _windowType = window;

        // Pre‑allocate reusable buffers to avoid allocations per call
        _realBuffer = new float[size];
        _imaginaryBuffer = new float[size];
        _windowCoefficients = new float[size];

        // Pre‑compute window coefficients once
        PrecomputeWindowCoefficients();

        // Pre‑compute twiddle factors for all butterfly stages
        _twiddleReal = new float[size];
        _twiddleImag = new float[size];
        PrecomputeTwiddleFactors();
    }

    /// <summary>
    /// Gets the number of samples processed per transform (the FFT size).
    /// Must be a power of two; set at construction and immutable.
    /// </summary>
    public int Size { get; }

    /// <summary>
    /// Computes the magnitude spectrum for the given audio samples.
    /// </summary>
    /// <param name="samples">
    /// The input samples. Must be non-empty. If shorter than <see cref="Size"/> the remainder
    /// is zero-padded; if longer, only the first <see cref="Size"/> samples are used.
    /// Samples should be normalized to the range [-1, 1] for meaningful magnitude values.
    /// </param>
    /// <returns>
    /// An array of length <c>Size / 2 + 1</c> containing the magnitude of each
    /// non-negative frequency bin (bin 0 is DC, the last bin is Nyquist at SampleRate/2).
    /// The algorithm applies the configured window, performs an in-place iterative radix-2
    /// Cooley-Tukey FFT, then computes sqrt(re^2 + im^2) for each bin.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="samples"/> is empty (length 0).
    /// </exception>
    public float[] ComputeMagnitudeSpectrum(ReadOnlySpan<float> samples)
        => ComputeMagnitudeSpectrum(samples, CancellationToken.None);

    /// <summary>
    /// Computes the magnitude spectrum for the given audio samples, observing a cancellation token.
    /// </summary>
    /// <param name="samples">
    /// The input samples. Must be non-empty. If shorter than <see cref="Size"/> the remainder
    /// is zero-padded; if longer, only the first <see cref="Size"/> samples are used.
    /// Samples should be normalized to the range [-1, 1] for meaningful magnitude values.
    /// </param>
    /// <param name="ct">
    /// The token to observe. Checked before the transform starts and at every butterfly stage boundary.
    /// </param>
    /// <returns>
    /// An array of length <c>Size / 2 + 1</c> containing the magnitude of each
    /// non-negative frequency bin (bin 0 is DC, the last bin is Nyquist at SampleRate/2).
    /// The algorithm applies the configured window, performs an in-place iterative radix-2
    /// Cooley-Tukey FFT, then computes sqrt(re^2 + im^2) for each bin.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="samples"/> is empty (length 0).
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> was canceled. The instance's internal buffers are reset on the next call, so it remains usable.
    /// </exception>
    public float[] ComputeMagnitudeSpectrum(ReadOnlySpan<float> samples, CancellationToken ct)
    {
        if (samples.Length == 0)
        {
            throw new ArgumentException("Input samples cannot be empty", nameof(samples));
        }

        // Rent a buffer from the shared pool to avoid a per‑call allocation.
        var rented = ArrayPool<float>.Shared.Rent(Size / 2 + 1);
        try
        {
            var resultSpan = rented.AsSpan(0, Size / 2 + 1);
            ComputeMagnitudeSpectrum(samples, resultSpan, ct);

            // Return a correctly sized array to the caller.
            var result = new float[Size / 2 + 1];
            resultSpan.CopyTo(result);
            return result;
        }
        finally
        {
            // Return the rented buffer; the caller has its own copy.
            ArrayPool<float>.Shared.Return(rented);
        }
    }

    /// <summary>
    /// Computes the magnitude spectrum and writes results into the provided output span.
    /// </summary>
    /// <param name="samples">
    /// The input samples. Must be non-empty. If shorter than <see cref="Size"/> the remainder
    /// is zero-padded; if longer, only the first <see cref="Size"/> samples are used.
    /// Samples should be normalized to the range [-1, 1] for meaningful magnitude values.
    /// </param>
    /// <param name="magnitudes">
    /// The span to write magnitude results into. Must have length of at least <c>Size / 2 + 1</c>.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="samples"/> is empty (length 0) or <paramref name="magnitudes"/> is too small.
    /// </exception>
    public void ComputeMagnitudeSpectrum(ReadOnlySpan<float> samples, Span<float> magnitudes)
        => ComputeMagnitudeSpectrum(samples, magnitudes, CancellationToken.None);

    /// <summary>
    /// Computes the magnitude spectrum into the provided output span, observing a cancellation token.
    /// </summary>
    /// <param name="samples">
    /// The input samples. Must be non-empty. If shorter than <see cref="Size"/> the remainder
    /// is zero-padded; if longer, only the first <see cref="Size"/> samples are used.
    /// Samples should be normalized to the range [-1, 1] for meaningful magnitude values.
    /// </param>
    /// <param name="magnitudes">
    /// The span to write magnitude results into. Must have length of at least <c>Size / 2 + 1</c>.
    /// </param>
    /// <param name="ct">
    /// The token to observe. Checked before the transform starts and at every butterfly stage boundary.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="samples"/> is empty (length 0) or <paramref name="magnitudes"/> is too small.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> was canceled. <paramref name="magnitudes"/> is left unspecified.
    /// </exception>
    public void ComputeMagnitudeSpectrum(ReadOnlySpan<float> samples, Span<float> magnitudes, CancellationToken ct)
    {
        if (samples.Length == 0)
        {
            throw new ArgumentException("Input samples cannot be empty", nameof(samples));
        }

        if (magnitudes.Length < Size / 2 + 1)
        {
            throw new ArgumentOutOfRangeException(nameof(magnitudes), $"Span must have length at least {Size / 2 + 1}");
        }

        ct.ThrowIfCancellationRequested();

        // Apply window function to input samples
        ApplyWindow(samples, _realBuffer.AsSpan(0, Size));

        // Perform FFT in‑place on the real buffer. The imaginary input must be zero on every call:
        // the buffer is reused across calls, so clear it explicitly.
        _imaginaryBuffer.AsSpan(0, Size).Clear();
        Transform(_realBuffer, _imaginaryBuffer, ct);

        // Compute magnitudes
        for (int i = 0; i <= Size / 2; i++)
        {
            magnitudes[i] = MathF.Sqrt(_realBuffer[i] * _realBuffer[i] + _imaginaryBuffer[i] * _imaginaryBuffer[i]);
        }
    }

    /// <summary>
    /// Performs an in-place iterative radix-2 Cooley-Tukey FFT on the given real and
    /// imaginary components.
    /// </summary>
    /// <remarks>
    /// The algorithm first applies a bit-reversal permutation to both spans, then runs
    /// log2(N) butterfly stages (len = 2, 4, 8, ..., N) using pre-computed twiddle
    /// factors. The transform is computed in place: no additional buffers are allocated
    /// and the input contents are destroyed. Both spans must have length exactly
    /// <see cref="Size"/> (enforced with <see cref="ArgumentException"/>).
    /// </remarks>
    /// <param name="real">
    /// The real components. Must have length exactly <see cref="Size"/>. On entry, the
    /// time-domain real part; on return, overwritten with the transform's real part.
    /// </param>
    /// <param name="imaginary">
    /// The imaginary components. Must have length exactly <see cref="Size"/>. On entry,
    /// the time-domain imaginary part (zero for a purely real signal); on return,
    /// overwritten with the transform's imaginary part.
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="real"/> or <paramref name="imaginary"/> does not have length equal to <see cref="Size"/>.
    /// </exception>
    public void Transform(Span<float> real, Span<float> imaginary)
        => Transform(real, imaginary, CancellationToken.None);

    /// <summary>
    /// Performs an in-place iterative radix-2 Cooley-Tukey FFT on the given real and
    /// imaginary components, observing a cancellation token.
    /// </summary>
    /// <remarks>
    /// The algorithm first applies a bit-reversal permutation to both spans, then runs
    /// log2(N) butterfly stages (len = 2, 4, 8, ..., N) using pre-computed twiddle
    /// factors. The transform is computed in place: no additional buffers are allocated
    /// and the input contents are destroyed.
    /// </remarks>
    /// <param name="real">
    /// The real components. Must have length exactly <see cref="Size"/>. On entry, the
    /// time-domain real part; on return, overwritten with the transform's real part.
    /// </param>
    /// <param name="imaginary">
    /// The imaginary components. Must have length exactly <see cref="Size"/>. On entry,
    /// the time-domain imaginary part (zero for a purely real signal); on return,
    /// overwritten with the transform's imaginary part.
    /// </param>
    /// <param name="ct">
    /// The token to observe. Checked before the bit-reversal permutation and at the start of every
    /// butterfly stage (one check per stage, never inside the butterfly loops).
    /// </param>
    /// <exception cref="ArgumentException">
    /// <paramref name="real"/> or <paramref name="imaginary"/> does not have length equal to <see cref="Size"/>.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// <paramref name="ct"/> was canceled. <paramref name="real"/> and <paramref name="imaginary"/> are
    /// left partially transformed and must be discarded or re-filled before further use.
    /// </exception>
    public void Transform(Span<float> real, Span<float> imaginary, CancellationToken ct)
    {
        if (real.Length != Size)
        {
            throw new ArgumentException($"Span must have length {Size}", nameof(real));
        }

        if (imaginary.Length != Size)
        {
            throw new ArgumentException($"Span must have length {Size}", nameof(imaginary));
        }

        ct.ThrowIfCancellationRequested();

        int n = Size;

        // Bit‑reversal permutation.
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1)
            {
                j ^= bit;
            }

            j ^= bit;

            if (i < j)
            {
                (real[i], real[j]) = (real[j], real[i]);
                (imaginary[i], imaginary[j]) = (imaginary[j], imaginary[i]);
            }
        }

        // Iterative Cooley‑Tukey butterfly using pre‑computed twiddle factors.
        for (int len = 2; len <= n; len <<= 1)
        {
            // Stage boundary: one cheap check per stage, outside the butterfly loops.
            ct.ThrowIfCancellationRequested();

            int twiddleStep = n / len;

            for (int i = 0; i < n; i += len)
            {
                for (int k = 0; k < len / 2; k++)
                {
                    int evenIdx = i + k;
                    int oddIdx = i + k + (len / 2);

                    float evenReal = real[evenIdx];
                    float evenImag = imaginary[evenIdx];

                    // Use pre‑computed twiddle factors
                    int twiddleIndex = k * twiddleStep;
                    float wReal = _twiddleReal[twiddleIndex];
                    float wImag = _twiddleImag[twiddleIndex];

                    float oddReal = (real[oddIdx] * wReal) - (imaginary[oddIdx] * wImag);
                    float oddImag = (real[oddIdx] * wImag) + (imaginary[oddIdx] * wReal);

                    real[evenIdx] = evenReal + oddReal;
                    imaginary[evenIdx] = evenImag + oddImag;
                    real[oddIdx] = evenReal - oddReal;
                    imaginary[oddIdx] = evenImag - oddImag;
                }
            }
        }
    }

    /// <summary>
    /// Applies the window function to the input samples.
    /// </summary>
    /// <param name="input">The input samples to window.</param>
    /// <param name="output">The span to write windowed samples into.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="input"/> is empty or <paramref name="output"/> is too small.
    /// </exception>
    private void ApplyWindow(ReadOnlySpan<float> input, Span<float> output)
    {
        if (input.Length == 0)
        {
            throw new ArgumentException("Input cannot be empty", nameof(input));
        }

        if (output.Length < Math.Min(input.Length, Size))
        {
            throw new ArgumentOutOfRangeException(nameof(output), $"Span must have length at least {Math.Min(input.Length, Size)}");
        }

        int copyCount = Math.Min(input.Length, Size);

        // Apply pre‑computed window coefficients
        for (int i = 0; i < copyCount; i++)
        {
            output[i] = input[i] * _windowCoefficients[i];
        }

        // Zero‑pad the remainder if input is shorter than Size
        if (copyCount < Size)
        {
            output[copyCount..Size].Clear();
        }
    }

    /// <summary>
    /// Pre‑computes window coefficients for the configured window type.
    /// </summary>
    private void PrecomputeWindowCoefficients()
    {
        switch (_windowType)
        {
            case FftWindow.None:
                // Rectangular window – all coefficients are 1.0
                for (int i = 0; i < Size; i++)
                {
                    _windowCoefficients[i] = 1.0f;
                }
                break;

            case FftWindow.Hann:
                // Hann window: w(n) = 0.5 · (1 - cos(2πn/(N‑1))) for n = 0 … N‑1
                for (int i = 0; i < Size; i++)
                {
                    float normalizedIndex = i / (float)Math.Max(Size - 1, 1);
                    _windowCoefficients[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * normalizedIndex);
                }
                break;

            case FftWindow.Hamming:
                // Hamming window: w(n) = 0.54 - 0.46 · cos(2πn/(N‑1))
                for (int i = 0; i < Size; i++)
                {
                    float normalizedIndex = i / (float)Math.Max(Size - 1, 1);
                    _windowCoefficients[i] = 0.54f - 0.46f * MathF.Cos(2f * MathF.PI * normalizedIndex);
                }
                break;

            case FftWindow.Blackman:
                // Blackman window: w(n) = 0.42 - 0.5 · cos(2πn/(N‑1)) + 0.08 · cos(4πn/(N‑1))
                for (int i = 0; i < Size; i++)
                {
                    float normalizedIndex = i / (float)Math.Max(Size - 1, 1);
                    _windowCoefficients[i] = 0.42f
                        - 0.5f * MathF.Cos(2f * MathF.PI * normalizedIndex)
                        + 0.08f * MathF.Cos(4f * MathF.PI * normalizedIndex);
                }
                break;

            default:
                throw new ArgumentOutOfRangeException(nameof(_windowType), _windowType, "Unsupported window function");
        }
    }

    /// <summary>
    /// Pre‑computes twiddle factors for all butterfly stages.
    /// </summary>
    private void PrecomputeTwiddleFactors()
    {
        int n = Size;

        for (int len = 2; len <= n; len <<= 1)
        {
            int twiddleStep = n / len;
            float angle = -2f * MathF.PI / len;

            for (int k = 0; k < len / 2; k++)
            {
                int twiddleIndex = k * twiddleStep;
                _twiddleReal[twiddleIndex] = MathF.Cos(angle * k);
                _twiddleImag[twiddleIndex] = MathF.Sin(angle * k);
            }
        }
    }

    /// <summary>
    /// Gets the window function coefficients for the specified window type.
    /// </summary>
    /// <remarks>
    /// Coefficients are computed on demand using the same formulas as the constructor's
    /// pre-computation. The returned array has length equal to <see cref="Size"/>.
    /// Supported window types: <see cref="FftWindow.None"/> (rectangular, all 1.0),
    /// <see cref="FftWindow.Hann"/>, <see cref="FftWindow.Hamming"/>. <see cref="FftWindow.Blackman"/>
    /// is not supported by this method (throws <see cref="ArgumentOutOfRangeException"/>).
    /// </remarks>
    /// <param name="window">The window function type. Must be a valid <see cref="FftWindow"/> value.</param>
    /// <returns>An array of window coefficients of length <see cref="Size"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown if <paramref name="window"/> is not a valid <see cref="FftWindow"/> value
    /// or is <see cref="FftWindow.Blackman"/> (not implemented in this method).
    /// </exception>
    public float[] GetWindowCoefficients(FftWindow window)
    {
        // Rent a buffer to avoid allocating a new array on every call.
        var rented = ArrayPool<float>.Shared.Rent(Size);
        try
        {
            var coefficients = rented.AsSpan(0, Size);

            switch (window)
            {
                case FftWindow.None:
                    for (int i = 0; i < Size; i++)
                    {
                        coefficients[i] = 1.0f;
                    }
                    break;

                case FftWindow.Hann:
                    for (int i = 0; i < Size; i++)
                    {
                        float normalizedIndex = i / (float)Math.Max(Size - 1, 1);
                        coefficients[i] = 0.5f - 0.5f * MathF.Cos(2f * MathF.PI * normalizedIndex);
                    }
                    break;

                case FftWindow.Hamming:
                    for (int i = 0; i < Size; i++)
                    {
                        float normalizedIndex = i / (float)Math.Max(Size - 1, 1);
                        coefficients[i] = 0.54f - 0.46f * MathF.Cos(2f * MathF.PI * normalizedIndex);
                    }
                    break;

                default:
                    throw new ArgumentOutOfRangeException(nameof(window), window, "Unsupported window function");
            }

            // Return a correctly sized array to the caller.
            var result = new float[Size];
            coefficients.CopyTo(result);
            return result;
        }
        finally
        {
            // Return the rented buffer to the pool.
            ArrayPool<float>.Shared.Return(rented);
        }
    }
}
