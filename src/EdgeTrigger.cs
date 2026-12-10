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
/// <b>Edge direction:</b> only rising edges trigger. Falling edges are ignored. The trigger arms on the first
/// sample at or below the lower band edge (<c>Threshold - Hysteresis</c>) and fires on the first later sample at
/// or above the upper band edge (<c>Threshold + Hysteresis</c>). Samples inside the band keep it armed, so a
/// slow ramp that crosses the band over many samples still triggers. Noise that stays inside the band does not.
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
    /// Gets the holdoff passed to the constructor, in samples. <see cref="FindTriggerIndex"/> reports only the first
    /// rising edge of each buffer, so this value does not change its result.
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
    /// Holdoff in samples. Must be non-negative. The default is 0. Validated and exposed through <see cref="HoldoffSamples"/>,
    /// but it does not change <see cref="FindTriggerIndex"/>, which reports only the first edge of each buffer.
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
    /// Each call is independent: no state is kept between calls, so repeated calls with the same
    /// <paramref name="signal"/> return the same index, and a trigger in one buffer never affects the next buffer.
    /// Only the first qualifying edge in the buffer is reported.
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
        int length = signal.Length;

        // Use ref to eliminate bounds checks in the loop
        ref float start = ref MemoryMarshal.GetReference(signal);

        // Schmitt trigger: armIndex is -1 while disarmed. A sample at or below the lower edge arms the trigger
        // and records its index; samples inside the band leave the state unchanged; the first sample at or above
        // the upper edge while armed fires and returns the most recent arming index.
        int armIndex = -1;

        for (int i = 0; i < length; i++)
        {
            float sample = Unsafe.Add(ref start, i);

            if (armIndex >= 0 && sample >= upperThreshold)
            {
                return armIndex;
            }

            if (sample <= lowerThreshold)
            {
                armIndex = i;
            }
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
