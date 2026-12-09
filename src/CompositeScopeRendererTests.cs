using System;
using System.Threading;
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
}
