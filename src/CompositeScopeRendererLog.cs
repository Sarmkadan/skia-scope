using System;
using Microsoft.Extensions.Logging;

namespace SkiaScope;

/// <summary>
/// Source-generated log messages for <see cref="CompositeScopeRenderer"/>. The generated methods check
/// <see cref="ILogger.IsEnabled(LogLevel)"/> before touching their arguments, so disabled logging costs no allocations.
/// </summary>
internal static partial class CompositeScopeRendererLog
{
    [LoggerMessage(EventId = 1, Level = LogLevel.Debug, Message = "Frame render started with {ChildCount} child renderers.")]
    public static partial void FrameRenderStarted(ILogger logger, int childCount);

    [LoggerMessage(EventId = 2, Level = LogLevel.Debug, Message = "Frame render finished in {ElapsedMs:F3} ms.")]
    public static partial void FrameRenderFinished(ILogger logger, double elapsedMs);

    [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Child renderer {ChildType} threw during render; the frame was aborted.")]
    public static partial void ChildRendererFailed(ILogger logger, string childType, Exception exception);
}
