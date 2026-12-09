using System;
using System.Collections.Generic;
using System.Threading;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace SkiaScope;

/// <summary>Console self-checks for <c>CompositeScopeRenderer</c> cancellation; run them with <c>Run()</c>.</summary>
public static class CompositeScopeRendererTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running CompositeScopeRendererTests...");

        TestAllChildrenRenderWithoutCancellation();
        TestCancelledBeforeRenderRendersNothing();
        TestCancelAfterFirstChildStopsFurtherChildren();
        TestFrameLogsStartAndFinish();
        TestChildFailureLogsWarningAndRethrows();
        TestDisabledLoggerRecordsNothing();

        Console.WriteLine("All CompositeScopeRendererTests passed successfully.");
    }

    private static void TestAllChildrenRenderWithoutCancellation()
    {
        Console.WriteLine(" Testing all children render when not cancelled...");

        var composite = new CompositeScopeRenderer(new ScopeTheme());
        var a = new CountingRenderer("a");
        var b = new CountingRenderer("b");
        composite.AddRenderer(a);
        composite.AddRenderer(b);

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        composite.Render(canvas, SKRect.Create(10, 10), CancellationToken.None);

        AssertEqual(1, a.RenderCount, "child a render count");
        AssertEqual(1, b.RenderCount, "child b render count");

        Console.WriteLine(" ✓ All children render when the token is not cancelled");
    }

    private static void TestCancelledBeforeRenderRendersNothing()
    {
        Console.WriteLine(" Testing pre-cancelled token renders nothing...");

        var composite = new CompositeScopeRenderer(new ScopeTheme());
        var a = new CountingRenderer("a");
        composite.AddRenderer(a);

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        AssertThrowsCancelled(() => composite.Render(canvas, SKRect.Create(10, 10), cts.Token), "pre-cancelled render");
        AssertEqual(0, a.RenderCount, "child a render count after pre-cancelled token");

        Console.WriteLine(" ✓ Pre-cancelled token throws and renders no children");
    }

    private static void TestCancelAfterFirstChildStopsFurtherChildren()
    {
        Console.WriteLine(" Testing cancellation after first child stops further children...");

        using var cts = new CancellationTokenSource();
        var composite = new CompositeScopeRenderer(new ScopeTheme());
        var first = new CountingRenderer("first", onRender: () => cts.Cancel());
        var second = new CountingRenderer("second");
        var third = new CountingRenderer("third");
        composite.AddRenderer(first);
        composite.AddRenderer(second);
        composite.AddRenderer(third);

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        AssertThrowsCancelled(() => composite.Render(canvas, SKRect.Create(10, 10), cts.Token), "cancel after first child");

        AssertEqual(1, first.RenderCount, "first child render count");
        AssertEqual(0, second.RenderCount, "second child render count");
        AssertEqual(0, third.RenderCount, "third child render count");

        Console.WriteLine(" ✓ Cancelling after the first child skips the remaining children");
    }

    private static void TestFrameLogsStartAndFinish()
    {
        Console.WriteLine(" Testing frame render logs start and finish with elapsed time...");

        var logger = new CapturingLogger();
        var composite = new CompositeScopeRenderer(new ScopeTheme(), new CompositeScopeOptions(), logger);
        composite.AddRenderer(new CountingRenderer("a"));
        composite.AddRenderer(new CountingRenderer("b"));

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        composite.Render(canvas, SKRect.Create(10, 10));

        AssertEqual(2, logger.Entries.Count, "logged event count");

        var started = logger.Entries[0];
        AssertEqual(LogLevel.Debug, started.Level, "start level");
        AssertEqual(1, started.EventId, "start event id");
        AssertEqual("Frame render started with 2 child renderers.", started.Message, "start message");

        var finished = logger.Entries[1];
        AssertEqual(LogLevel.Debug, finished.Level, "finish level");
        AssertEqual(2, finished.EventId, "finish event id");
        if (!finished.Message.StartsWith("Frame render finished in ", StringComparison.Ordinal)
            || !finished.Message.EndsWith(" ms.", StringComparison.Ordinal))
        {
            throw new Exception($"finish message: unexpected text '{finished.Message}'.");
        }

        Console.WriteLine(" ✓ Frame render logs a start event with child count and a finish event with elapsed ms");
    }

    private static void TestChildFailureLogsWarningAndRethrows()
    {
        Console.WriteLine(" Testing child failure logs a warning and rethrows...");

        var logger = new CapturingLogger();
        var composite = new CompositeScopeRenderer(new ScopeTheme(), new CompositeScopeOptions(), logger);
        var failing = new ThrowingRenderer();
        var after = new CountingRenderer("after");
        composite.AddRenderer(failing);
        composite.AddRenderer(after);

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);

        try
        {
            composite.Render(canvas, SKRect.Create(10, 10));
            throw new Exception("child failure: expected the child exception to propagate.");
        }
        catch (InvalidOperationException ex) when (ex.Message == "boom")
        {
            // Expected: the failure is logged, not swallowed.
        }

        AssertEqual(0, after.RenderCount, "child after failing renderer render count");

        var warning = logger.Entries.Find(e => e.Level == LogLevel.Warning);
        if (warning is null)
        {
            throw new Exception("child failure: expected a warning log entry.");
        }

        AssertEqual(3, warning.EventId, "warning event id");
        AssertEqual("Child renderer ThrowingRenderer threw during render; the frame was aborted.", warning.Message, "warning message");
        if (warning.Exception is not InvalidOperationException)
        {
            throw new Exception("child failure: warning should carry the child exception.");
        }

        Console.WriteLine(" ✓ Child failure logs a warning with the child type and rethrows the original exception");
    }

    private static void TestDisabledLoggerRecordsNothing()
    {
        Console.WriteLine(" Testing a disabled logger receives no events...");

        var logger = new CapturingLogger { Enabled = false };
        var composite = new CompositeScopeRenderer(new ScopeTheme(), new CompositeScopeOptions(), logger);
        composite.AddRenderer(new CountingRenderer("a"));

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        composite.Render(canvas, SKRect.Create(10, 10));

        AssertEqual(0, logger.Entries.Count, "logged event count with disabled logger");

        Console.WriteLine(" ✓ Disabled logger records no events");
    }

    private static void AssertThrowsCancelled(Action action, string label)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new Exception($"{label}: expected OperationCanceledException.");
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        if (!Equals(expected, actual))
        {
            throw new Exception($"{message}: expected {expected}, got {actual}.");
        }
    }

    /// <summary>Fake child renderer that counts how many times it was rendered.</summary>
    private sealed class CountingRenderer : IScopeRenderer
    {
        private readonly Action? _onRender;

        public CountingRenderer(string name, Action? onRender = null)
        {
            Name = name;
            _onRender = onRender;
        }

        public string Name { get; }
        public int RenderCount { get; private set; }
        public ScopeTheme Theme { get; set; } = new ScopeTheme();
        public int SampleRate { get; set; }

        public void PushSamples(ReadOnlySpan<float> samples)
        {
        }

        public void Render(SKCanvas canvas, SKRect bounds)
        {
            RenderCount++;
            _onRender?.Invoke();
        }
    }

    /// <summary>Fake child renderer whose render always throws.</summary>
    private sealed class ThrowingRenderer : IScopeRenderer
    {
        public ScopeTheme Theme { get; set; } = new ScopeTheme();
        public int SampleRate { get; set; }

        public void PushSamples(ReadOnlySpan<float> samples)
        {
        }

        public void Render(SKCanvas canvas, SKRect bounds)
        {
            throw new InvalidOperationException("boom");
        }
    }

    /// <summary>One captured log call, with the message already formatted.</summary>
    private sealed record CapturedLog(LogLevel Level, int EventId, string Message, Exception? Exception);

    /// <summary>Logger that records every event it receives so tests can assert on them.</summary>
    private sealed class CapturingLogger : ILogger<CompositeScopeRenderer>
    {
        public bool Enabled { get; set; } = true;
        public List<CapturedLog> Entries { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => Enabled;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new CapturedLog(logLevel, eventId.Id, formatter(state, exception), exception));
        }
    }
}
