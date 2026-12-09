using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SkiaScope;

/// <summary>
/// Aligns waveforms on rising-edge crossings of a threshold, using a hysteresis band to reject noise
/// and an optional holdoff to suppress repeated triggers.
/// </summary>
/// <remarks>
/// <para>
/// <b>Edge direction:</b> only rising edges trigger. Falling edges are ignored. A trigger fires on the first
/// pair of consecutive samples where the first sample is at or below the lower band edge
/// (<c>Threshold - Hysteresis</c>) and the second sample is at or above the upper band edge
/// (<c>Threshold + Hysteresis</c>). Because the test compares only adjacent samples, a signal must cross the
/// whole band in a single sample step; a slower ramp that passes through the band one sample at a time does
/// not trigger.
/// </para>
/// <para>
/// <b>Hysteresis:</b> the requested hysteresis is clamped to at most half of <c>|Threshold|</c>, so the band
/// never extends past the threshold's magnitude. <see cref="Hysteresis"/> returns the clamped value. With a
/// threshold of exactly 0 the clamped hysteresis is 0.
/// </para>
/// <para>
/// <b>Return value:</b> <see cref="FindTriggerIndex"/> returns the index of the sample that sits at or below the
/// lower band edge, i.e. the sample before the rising transition (not the first sample above the threshold). It
/// returns <c>null</c> (not -1) when no trigger is found.
/// </para>
/// <para>
/// <b>Thread safety:</b> instances are not thread-safe. <see cref="FindTriggerIndex"/> updates internal
/// holdoff state, so concurrent calls on the same instance require external synchronization. Use one instance
/// per renderer and call it from the thread that renders.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// // Align a waveform on rising edges at 0.2, with a 0.05 hysteresis band and a 512-sample holdoff.
/// var trigger = new EdgeTrigger(threshold: 0.2f, hysteresis: 0.05f, holdoffSamples: 512);
///
/// WaveformRenderer renderer = new WaveformRendererBuilder()
///     .WithTrigger(trigger)
///     .WithSize(800, 200)
///     .Build();
///
/// renderer.SampleRate = 48000;
/// renderer.PushSamples(audioChunk);   // mono samples normalized to -1..1
/// renderer.Render(canvas, new SKRect(0, 0, 800, 200));
/// </code>
/// </example>
public sealed class EdgeTrigger : ITrigger
{
    private readonly float _threshold;
    private readonly float _hysteresis;
    private readonly int _holdoffSamples;
    private int _lastTriggerIndex = -1;

    /// <summary>
    /// Gets the level that a rising edge must cross. Any finite value is accepted; audio is normally in the range -1 to 1.
    /// </summary>
    public float Threshold => _threshold;

    /// <summary>
    /// Gets the effective half-width of the hysteresis band, after clamping to at most <c>|Threshold| / 2</c>.
    /// The band spans <c>Threshold - Hysteresis</c> to <c>Threshold + Hysteresis</c>.
    /// </summary>
    public float Hysteresis => _hysteresis;

    /// <summary>
    /// Gets the minimum number of samples between consecutive triggers. A value of 0 disables holdoff.
    /// </summary>
    public int HoldoffSamples => _holdoffSamples;

    /// <summary>
    /// Initializes a new instance of the <see cref="EdgeTrigger"/> class.
    /// </summary>
    /// <param name="threshold">
    /// The level to cross on a rising edge. Must be finite. Normally in the range -1 to 1.
    /// </param>
    /// <param name="hysteresis">
    /// Half-width of the hysteresis band, in the same units as <paramref name="threshold"/>. Must be finite and
    /// non-negative. The value is clamped to at most <c>|threshold| / 2</c>. The default is 0.1 (an absolute
    /// value, not a fraction of the threshold). Use <see cref="CreateWithDefaultHysteresis"/> for a band scaled
    /// to the threshold.
    /// </param>
    /// <param name="holdoffSamples">
    /// Minimum number of samples between triggers. Must be non-negative. The default is 0 (no holdoff).
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown if <paramref name="threshold"/> is NaN or infinite, <paramref name="hysteresis"/> is negative, NaN or
    /// infinite, or <paramref name="holdoffSamples"/> is negative.
    /// </exception>
    public EdgeTrigger(float threshold, float hysteresis = 0.1f, int holdoffSamples = 0)
    {
        if (!float.IsFinite(threshold))
        {
            throw new ArgumentOutOfRangeException(nameof(threshold), threshold, "Threshold must be a finite number");
        }

        if (!float.IsFinite(hysteresis) || hysteresis < 0.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(hysteresis), hysteresis, "Hysteresis must be a finite, non-negative number");
        }

        if (holdoffSamples < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(holdoffSamples), holdoffSamples, "Holdoff samples cannot be negative");
        }

        // Clamp hysteresis to half of the threshold magnitude
        _threshold = threshold;
        _hysteresis = Math.Min(hysteresis, Math.Abs(threshold) * 0.5f);
        _holdoffSamples = holdoffSamples;
    }

    /// <summary>
    /// Finds the first rising-edge crossing in <paramref name="signal"/>, respecting the hysteresis band and the holdoff.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The index of the most recent trigger is kept between calls and is never cleared. The holdoff therefore applies
    /// across calls, and a stored index is compared against indices of the current <paramref name="signal"/>. For
    /// independent frames, use a new <see cref="EdgeTrigger"/> per frame, or accept that a previous trigger can
    /// suppress edges early in the next frame.
    /// </para>
    /// <para>
    /// This method is not thread-safe. See the class remarks.
    /// </para>
    /// </remarks>
    /// <param name="signal">The mono input signal to analyze. Must contain at least 2 samples.</param>
    /// <returns>
    /// The index of the sample at or below the lower band edge that precedes the first qualifying rising edge, or
    /// <c>null</c> if no rising edge is found.
    /// </returns>
    /// <exception cref="ArgumentException">Thrown if <paramref name="signal"/> is empty or has fewer than 2 samples.</exception>
    public int? FindTriggerIndex(ReadOnlySpan<float> signal)
    {
        if (signal.IsEmpty)
        {
            throw new ArgumentException("Signal cannot be empty", nameof(signal));
        }

        if (signal.Length < 2)
        {
            throw new ArgumentException("Signal must have at least 2 samples", nameof(signal));
        }

        float lowerThreshold = _threshold - _hysteresis;
        float upperThreshold = _threshold + _hysteresis;

        // Cache fields to locals for faster access and potential register allocation
        int lastTriggerIndex = _lastTriggerIndex;
        int holdoffSamples = _holdoffSamples;
        int length = signal.Length;

        // Use ref to eliminate bounds checks in the loop
        ref float start = ref MemoryMarshal.GetReference(signal);
        bool wasInLowerBand = start < lowerThreshold;

        for (int i = 0; i < length - 1; i++)
        {
            ref float current = ref Unsafe.Add(ref start, i);
            ref float next = ref Unsafe.Add(ref start, i + 1);

            // Check holdoff first to skip edge detection when not needed
            bool isAfterHoldoff = lastTriggerIndex < 0 || i >= lastTriggerIndex + holdoffSamples;

            if (isAfterHoldoff)
            {
                // Check for rising edge: was in lower band, current <= lower, next >= upper
                if (wasInLowerBand && current <= lowerThreshold && next >= upperThreshold)
                {
                    lastTriggerIndex = i;
                    _lastTriggerIndex = lastTriggerIndex;
                    return i;
                }
            }

            // Update state for next iteration
            wasInLowerBand = current < lowerThreshold;
        }

        return null;
    }

    /// <summary>
    /// Creates an <see cref="EdgeTrigger"/> whose hysteresis is 10% of the magnitude of <paramref name="threshold"/>.
    /// </summary>
    /// <remarks>
    /// The hysteresis is <c>|threshold| * 0.1</c>, which is within the clamp applied by the constructor. The holdoff is 0.
    /// </remarks>
    /// <param name="threshold">The level to cross on a rising edge. Must be finite.</param>
    /// <returns>A new <see cref="EdgeTrigger"/> instance.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if <paramref name="threshold"/> is NaN or infinite.</exception>
    public static EdgeTrigger CreateWithDefaultHysteresis(float threshold)
    {
        return new EdgeTrigger(threshold, Math.Abs(threshold) * 0.1f);
    }
}
