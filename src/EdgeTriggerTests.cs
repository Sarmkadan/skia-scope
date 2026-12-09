using System;
using SkiaScope;

namespace SkiaScope;

/// <summary>Console self-checks for <c>EdgeTrigger</c>; run them with <c>Run()</c>.</summary>
public static class EdgeTriggerTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        TestRisingEdgeDetection();
        TestFallingEdgeNoTrigger();
        TestNoTriggerCase();
        TestHoldoffBehavior();
        TestHysteresisBehavior();
        TestEmptySignalThrows();
        TestSingleSampleSignalThrows();
        TestNaNThresholdThrows();
        TestPositiveInfinityThresholdThrows();
        TestNegativeInfinityThresholdThrows();
        TestNegativeHysteresisThrows();
        TestNaNHysteresisThrows();
        TestInfiniteHysteresisThrows();
        TestNegativeHoldoffThrows();
        TestZeroHysteresisAccepted();
        TestCreateWithDefaultHysteresisRejectsNaN();
        Console.WriteLine("All EdgeTrigger tests passed.");
    }

    private static void ExpectArgumentOutOfRange(Action action, string testName, string expectedParam)
    {
        try
        {
            action();
        }
        catch (ArgumentOutOfRangeException ex)
        {
            if (ex.ParamName != expectedParam)
                throw new Exception($"{testName} failed: Expected ParamName '{expectedParam}', got '{ex.ParamName}'");
            return;
        }
        throw new Exception($"{testName} failed: Expected ArgumentOutOfRangeException was not thrown");
    }

    private static void TestEmptySignalThrows()
    {
        var trigger = new EdgeTrigger(0.5f);
        try
        {
            trigger.FindTriggerIndex(ReadOnlySpan<float>.Empty);
        }
        catch (ArgumentException ex) when (ex is not ArgumentOutOfRangeException)
        {
            if (ex.ParamName != "signal")
                throw new Exception($"TestEmptySignalThrows failed: Expected ParamName 'signal', got '{ex.ParamName}'");
            return;
        }
        throw new Exception("TestEmptySignalThrows failed: Expected ArgumentException was not thrown");
    }

    private static void TestSingleSampleSignalThrows()
    {
        var trigger = new EdgeTrigger(0.5f);
        float[] signal = { 0.6f };
        try
        {
            trigger.FindTriggerIndex(signal);
        }
        catch (ArgumentException ex) when (ex is not ArgumentOutOfRangeException)
        {
            if (ex.ParamName != "signal")
                throw new Exception($"TestSingleSampleSignalThrows failed: Expected ParamName 'signal', got '{ex.ParamName}'");
            return;
        }
        throw new Exception("TestSingleSampleSignalThrows failed: Expected ArgumentException was not thrown");
    }

    private static void TestNaNThresholdThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(float.NaN), "TestNaNThresholdThrows", "threshold");
    }

    private static void TestPositiveInfinityThresholdThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(float.PositiveInfinity), "TestPositiveInfinityThresholdThrows", "threshold");
    }

    private static void TestNegativeInfinityThresholdThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(float.NegativeInfinity), "TestNegativeInfinityThresholdThrows", "threshold");
    }

    private static void TestNegativeHysteresisThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(0.5f, -0.1f), "TestNegativeHysteresisThrows", "hysteresis");
    }

    private static void TestNaNHysteresisThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(0.5f, float.NaN), "TestNaNHysteresisThrows", "hysteresis");
    }

    private static void TestInfiniteHysteresisThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(0.5f, float.PositiveInfinity), "TestInfiniteHysteresisThrows", "hysteresis");
    }

    private static void TestNegativeHoldoffThrows()
    {
        ExpectArgumentOutOfRange(() => _ = new EdgeTrigger(0.5f, 0.1f, -1), "TestNegativeHoldoffThrows", "holdoffSamples");
    }

    private static void TestZeroHysteresisAccepted()
    {
        var trigger = new EdgeTrigger(0.5f, 0.0f);
        if (trigger.Hysteresis != 0.0f)
            throw new Exception($"TestZeroHysteresisAccepted failed: Expected hysteresis 0, got {trigger.Hysteresis}");
        // With zero hysteresis the band collapses to the threshold: 0.3 -> 0.5 crosses at index 0.
        float[] signal = { 0.3f, 0.5f, 0.6f };
        int? index = trigger.FindTriggerIndex(signal);
        if (index != 0)
            throw new Exception($"TestZeroHysteresisAccepted failed: Expected index 0, got {index}");
    }

    private static void TestCreateWithDefaultHysteresisRejectsNaN()
    {
        ExpectArgumentOutOfRange(() => _ = EdgeTrigger.CreateWithDefaultHysteresis(float.NaN), "TestCreateWithDefaultHysteresisRejectsNaN", "threshold");
    }

    private static void TestRisingEdgeDetection()
    {
        var trigger = new EdgeTrigger(0.5f);
        float[] signal = { 0.3f, 0.3f, 0.6f, 0.6f };
        int? index = trigger.FindTriggerIndex(signal);
        if (index != 1)
            throw new Exception($"TestRisingEdgeDetection failed: Expected index 1, got {index}");
    }

    private static void TestFallingEdgeNoTrigger()
    {
        var trigger = new EdgeTrigger(0.5f);
        float[] signal = { 0.6f, 0.6f, 0.4f, 0.4f };
        int? index = trigger.FindTriggerIndex(signal);
        if (index != null)
            throw new Exception($"TestFallingEdgeNoTrigger failed: Expected null, got {index}");
    }

    private static void TestNoTriggerCase()
    {
        var trigger = new EdgeTrigger(0.5f);
        float[] signal = { 0.2f, 0.2f, 0.2f, 0.2f };
        int? index = trigger.FindTriggerIndex(signal);
        if (index != null)
            throw new Exception($"TestNoTriggerCase failed: Expected null, got {index}");
    }

    private static void TestHoldoffBehavior()
    {
        var trigger = new EdgeTrigger(0.5f, holdoffSamples: 2);
        float[] signal = { 0.2f, 0.2f, 0.7f, 0.2f, 0.2f, 0.7f };
        int? index1 = trigger.FindTriggerIndex(signal);
        if (index1 != 1)
            throw new Exception($"TestHoldoffBehavior failed: Expected first trigger at index 1, got {index1}");
        
        int? index2 = trigger.FindTriggerIndex(signal);
        // Holdoff allows i >= 3, but the only rising crossing after index 1 is samples 4 -> 5.
        if (index2 != 4)
            throw new Exception($"TestHoldoffBehavior failed: Expected second trigger at index 4, got {index2}");
    }

    private static void TestHysteresisBehavior()
    {
        var trigger = new EdgeTrigger(0.5f, hysteresis: 0.1f);
        // lower=0.4, upper=0.6. Signal stays below lower, then jumps above upper.
        float[] signal = { 0.3f, 0.3f, 0.65f };
        int? index = trigger.FindTriggerIndex(signal);
        if (index != 1)
            throw new Exception($"TestHysteresisBehavior failed: Expected index 1, got {index}");
    }
}
