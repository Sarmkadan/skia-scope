using System;
using System.Diagnostics;

namespace SkiaScope;

/// <summary>
/// Auto-trigger mode that automatically falls back to free-run when no trigger is found within a timeout.
/// This is the standard scope behavior where the display is continuously updated regardless of trigger conditions.
/// </summary>
public sealed class AutoTrigger : ITrigger
{
    private readonly ITrigger? _fallbackTrigger;
    private readonly TimeSpan _timeout;
    private readonly Func<long> _timestampSource;
    private long _lastTriggerTimestamp;
    private bool _isWaitingForTrigger;

    /// <summary>
    /// Gets the fallback trigger that will be used when no trigger is found within the timeout.
    /// </summary>
    public ITrigger? FallbackTrigger => _fallbackTrigger;

    /// <summary>
    /// Gets the elapsed duration without a trigger before falling back to free-run mode.
    /// </summary>
    public TimeSpan Timeout => _timeout;

    /// <summary>
    /// Gets a value indicating whether the last <see cref="FindTriggerIndex"/> call found no edge and the timeout has
    /// not expired yet. While <c>true</c>, the last call returned <c>null</c> and callers may keep the previous frame.
    /// It is <c>false</c> after a call that returned an index or free-run (0). It is not updated for signals shorter
    /// than two samples.
    /// </summary>
    public bool IsWaitingForTrigger => _isWaitingForTrigger;

    /// <summary>
    /// Initializes a new instance of the <see cref="AutoTrigger"/> class.
    /// </summary>
    /// <param name="timeout">The elapsed duration without a trigger before falling back to free-run mode.</param>
    /// <param name="fallbackTrigger">Optional fallback trigger to use when conditions are met. If null, always returns free-run.</param>
    /// <exception cref="ArgumentOutOfRangeException">Thrown if timeout is negative or zero.</exception>
    public AutoTrigger(TimeSpan timeout, ITrigger? fallbackTrigger = null)
        : this(timeout, fallbackTrigger, Stopwatch.GetTimestamp)
    {
    }

    /// <summary>
    /// Initializes a new instance with an injectable clock, so the timeout can be tested deterministically.
    /// </summary>
    /// <param name="timeout">The elapsed duration without a trigger before falling back to free-run mode.</param>
    /// <param name="fallbackTrigger">Optional fallback trigger, or null.</param>
    /// <param name="timestampSource">Clock in <see cref="Stopwatch"/> timestamp units.</param>
    internal AutoTrigger(TimeSpan timeout, ITrigger? fallbackTrigger, Func<long> timestampSource)
    {
        if (timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(timeout), "Timeout must be positive");
        }

        _timeout = timeout;
        _fallbackTrigger = fallbackTrigger;
        _timestampSource = timestampSource;
        _lastTriggerTimestamp = timestampSource();
    }

    /// <summary>
    /// Finds the optimal starting index for waveform alignment, using standard scope "auto" behaviour.
    ///
    /// - If the fallback trigger finds an edge in this buffer, returns that index and records the time of the edge.
    /// - If there is no edge and the timeout since the last edge (or since construction) has not expired, returns
    ///   <c>null</c> and sets <see cref="IsWaitingForTrigger"/>, so callers can hold the previous frame.
    /// - If the timeout has expired, returns 0 (free-run from the start of the buffer).
    /// - Indices outside <c>[0, signal.Length)</c> reported by the fallback trigger are treated as "no edge".
    ///   A returned index is always less than <c>signal.Length</c>.
    /// </summary>
    /// <param name="signal">The input signal to analyze for trigger conditions.</param>
    /// <returns>The index where alignment should start, 0 for free-run, or null while waiting for a trigger
    /// (returned for signals shorter than two samples as well).</returns>
    /// <exception cref="ArgumentNullException">Thrown if signal is null.</exception>
    public int? FindTriggerIndex(ReadOnlySpan<float> signal)
    {
        if (signal.Length < 2)
        {
            return null; // Not enough data for any trigger
        }

        long now = _timestampSource();

        if (_fallbackTrigger != null)
        {
            int? triggerIndex = _fallbackTrigger.FindTriggerIndex(signal);
            if (triggerIndex.HasValue && triggerIndex.Value >= 0 && triggerIndex.Value < signal.Length)
            {
                _lastTriggerTimestamp = now;
                _isWaitingForTrigger = false;
                return triggerIndex.Value;
            }
        }

        if (Stopwatch.GetElapsedTime(_lastTriggerTimestamp, now) <= _timeout)
        {
            _isWaitingForTrigger = true;
            return null;
        }

        // Timeout expired without an edge: free-run from the start of the buffer.
        _isWaitingForTrigger = false;
        return 0;
    }

    /// <summary>
    /// Creates an AutoTrigger with a default timeout of 500ms.
    /// </summary>
    /// <param name="timeout">Optional timeout duration. Defaults to 500ms if null.</param>
    /// <param name="fallbackTrigger">Optional fallback trigger to use when conditions are met.</param>
    /// <returns>A new AutoTrigger instance.</returns>
    public static AutoTrigger CreateDefault(TimeSpan? timeout = null, ITrigger? fallbackTrigger = null)
    {
        return new AutoTrigger(timeout ?? TimeSpan.FromMilliseconds(500), fallbackTrigger);
    }
}
