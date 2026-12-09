using System;

namespace SkiaScope;

/// <summary>
/// Thrown when a color map definition cannot be read or turned into a valid <see cref="ColorMap"/>.
/// This is the base of every color map failure; <see cref="InvalidColorMapException"/> derives from it.
/// </summary>
/// <remarks>
/// Derives from <see cref="ArgumentException"/> so that existing callers catching argument errors keep working.
/// </remarks>
public class ColorMapException : ArgumentException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="ColorMapException"/> class.
    /// </summary>
    /// <param name="message">A message describing the failure, including the context in which it occurred.</param>
    /// <param name="paramName">The name of the parameter that carried the malformed input.</param>
    /// <param name="innerException">The underlying exception, if any.</param>
    public ColorMapException(string message, string? paramName = null, Exception? innerException = null)
        : base(message, paramName, innerException)
    {
    }
}
