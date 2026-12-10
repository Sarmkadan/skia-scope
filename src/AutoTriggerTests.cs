using System;
using System.Diagnostics;
using System.Threading;

namespace SkiaScope;

/// <summary>Console self-checks for <c>AutoTrigger</c>; run them with <c>Run()</c>.</summary>
public static class AutoTriggerTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running AutoTriggerTests...");

        TestTimeoutValidation();
        TestNullFallbackTriggerUsesFreeRun();
        TestFallbackTriggerResultIsUsed();
        TestTimeoutFallsBackToFreeRun();
        TestIndexFromLongerBufferIsNotReusedForShorterBuffer();
        TestFreeRunStartsAfterTimeout();
        TestRecoveryWhenEdgesReappear();

        Console.WriteLine("All AutoTriggerTests passed successfully.");
    }

    private static void TestTimeoutValidation()
    {
        Console.WriteLine(" Testing timeout validation...");

        try
        {
            _ = new AutoTrigger(TimeSpan.Zero);
            throw new Exception("Expected ArgumentOutOfRangeException for zero timeout");
        }
        catch (ArgumentOutOfRangeException)
        {
            Console.WriteLine(" ✓ Zero timeout throws ArgumentOutOfRangeException");
        }

        try
        {
            _ = new AutoTrigger(TimeSpan.FromMilliseconds(-1));
            throw new Exception("Expected ArgumentOutOfRangeException for negative timeout");
        }
        catch (ArgumentOutOfRangeException)
        {
            Console.WriteLine(" ✓ Negative timeout throws ArgumentOutOfRangeException");
        }
    }

    private static void TestNullFallbackTriggerUsesFreeRun()
    {
        Console.WriteLine(" Testing null fallback trigger uses free-run...");

        var trigger = new AutoTrigger(TimeSpan.FromMilliseconds(100));
        int? triggerIndex = trigger.FindTriggerIndex(new float[] { -1.0f, 1.0f });

        if (triggerIndex.HasValue)
        {
            throw new Exception($"Expected free-run result, got trigger index {triggerIndex.Value}");
        }

        Console.WriteLine(" ✓ Null fallback trigger uses free-run");
    }

    private static void TestFallbackTriggerResultIsUsed()
    {
        Console.WriteLine(" Testing fallback trigger result is used...");

        var fallbackTrigger = new StubTrigger(1);
        var trigger = new AutoTrigger(TimeSpan.FromMilliseconds(100), fallbackTrigger);
        int? triggerIndex = trigger.FindTriggerIndex(new float[] { -1.0f, 1.0f, -1.0f });

        if (triggerIndex != 1)
        {
            throw new Exception($"Expected fallback trigger index 1, got {triggerIndex?.ToString() ?? "null"}");
        }

        Console.WriteLine(" ✓ Fallback trigger result is used");
    }

    private static void TestTimeoutFallsBackToFreeRun()
    {
        Console.WriteLine(" Testing timeout fallback path...");

        var fallbackTrigger = new StubTrigger(1, null);
        var trigger = new AutoTrigger(TimeSpan.FromMilliseconds(10), fallbackTrigger);
        var signal = new float[] { -1.0f, 1.0f, -1.0f };

        int? initialTriggerIndex = trigger.FindTriggerIndex(signal);
        if (initialTriggerIndex != 1)
        {
            throw new Exception($"Expected initial trigger index 1, got {initialTriggerIndex?.ToString() ?? "null"}");
        }

        Thread.Sleep(50);

        int? timedOutTriggerIndex = trigger.FindTriggerIndex(signal);
        if (timedOutTriggerIndex != 0)
        {
            throw new Exception($"Expected free-run (0) after timeout, got {timedOutTriggerIndex?.ToString() ?? "null"}");
        }

        Console.WriteLine(" ✓ Timeout falls back to free-run");
    }

    private static void TestIndexFromLongerBufferIsNotReusedForShorterBuffer()
    {
        Console.WriteLine(" Testing stale index from a longer buffer is not reused...");

        long now = 0;
        var fallbackTrigger = new StubTrigger(8, null, 8);
        var trigger = new AutoTrigger(TimeSpan.FromSeconds(1), fallbackTrigger, () => now);
        var longSignal = new float[10];
        var shortSignal = new float[3];

        int? first = trigger.FindTriggerIndex(longSignal);
        if (first != 8)
        {
            throw new Exception($"Expected edge index 8 on long buffer, got {first?.ToString() ?? "null"}");
        }

        int? second = trigger.FindTriggerIndex(shortSignal);
        if (second.HasValue)
        {
            throw new Exception($"Expected no result while waiting on short buffer, got {second.Value}");
        }

        if (!trigger.IsWaitingForTrigger)
        {
            throw new Exception("Expected IsWaitingForTrigger after a miss within the timeout");
        }

        // The fallback reports an index beyond the short buffer: it must be treated as "no edge".
        now += Ms(10);
        int? outOfRange = trigger.FindTriggerIndex(shortSignal);
        if (outOfRange.HasValue && outOfRange.Value >= shortSignal.Length)
        {
            throw new Exception($"Returned index {outOfRange.Value} >= signal length {shortSignal.Length}");
        }

        Console.WriteLine(" ✓ Stale index from a longer buffer is never returned");
    }

    private static void TestFreeRunStartsAfterTimeout()
    {
        Console.WriteLine(" Testing free-run starts after timeout...");

        long now = 0;
        var trigger = new AutoTrigger(TimeSpan.FromMilliseconds(100), new StubTrigger(), () => now);
        var signal = new float[] { -1.0f, 1.0f, -1.0f, 1.0f };

        if (trigger.FindTriggerIndex(signal).HasValue || !trigger.IsWaitingForTrigger)
        {
            throw new Exception("Expected waiting (null) at t=0");
        }

        now += Ms(50);
        if (trigger.FindTriggerIndex(signal).HasValue || !trigger.IsWaitingForTrigger)
        {
            throw new Exception("Expected waiting (null) at t=50ms, before the timeout");
        }

        now += Ms(100);
        int? expiredIndex = trigger.FindTriggerIndex(signal);
        if (expiredIndex != 0 || trigger.IsWaitingForTrigger)
        {
            throw new Exception($"Expected free-run (0) and not waiting at t=150ms, got {expiredIndex?.ToString() ?? "null"}");
        }

        now += Ms(1000);
        if (trigger.FindTriggerIndex(signal) != 0)
        {
            throw new Exception("Expected free-run to continue while no edge is found");
        }

        Console.WriteLine(" ✓ Free-run starts after timeout and continues without edges");
    }

    private static void TestRecoveryWhenEdgesReappear()
    {
        Console.WriteLine(" Testing recovery when edges reappear...");

        long now = 0;
        var fallbackTrigger = new StubTrigger(null, 2, null);
        var trigger = new AutoTrigger(TimeSpan.FromMilliseconds(100), fallbackTrigger, () => now);
        var signal = new float[] { -1.0f, -1.0f, 1.0f, -1.0f };

        now += Ms(200);
        if (trigger.FindTriggerIndex(signal) != 0)
        {
            throw new Exception("Expected free-run before recovery");
        }

        // Edge reappears: its index is returned and the timeout restarts from here.
        now += Ms(10);
        int? recovered = trigger.FindTriggerIndex(signal);
        if (recovered != 2 || trigger.IsWaitingForTrigger)
        {
            throw new Exception($"Expected recovered index 2, got {recovered?.ToString() ?? "null"}");
        }

        // Miss shortly after recovery: waiting again, not free-run, because the timeout has restarted.
        now += Ms(50);
        if (trigger.FindTriggerIndex(signal).HasValue || !trigger.IsWaitingForTrigger)
        {
            throw new Exception("Expected waiting after a miss within the restarted timeout");
        }

        Console.WriteLine(" ✓ Recovery when edges reappear");
    }

    private static long Ms(long milliseconds)
    {
        return Stopwatch.Frequency * milliseconds / 1000;
    }

    private sealed class StubTrigger : ITrigger
    {
        private readonly int?[] _results;
        private int _nextResult;

        public StubTrigger(params int?[] results)
        {
            _results = results;
        }

        public int? FindTriggerIndex(ReadOnlySpan<float> signal)
        {
            if (_nextResult >= _results.Length)
            {
                return null;
            }

            return _results[_nextResult++];
        }
    }
}
