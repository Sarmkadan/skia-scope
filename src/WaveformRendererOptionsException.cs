using System;
using System.Collections.Generic;

namespace SkiaScope;

/// <summary>
/// Thrown when <see cref="WaveformRendererOptions"/> fails validation. A single instance reports every violation found.
/// </summary>
public sealed class WaveformRendererOptionsException : ArgumentException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="WaveformRendererOptionsException"/> class.
    /// </summary>
    /// <param name="violations">The validation problems that were found. Must not be empty.</param>
    /// <exception cref="ArgumentNullException">Thrown if violations is null.</exception>
    /// <exception cref="ArgumentException">Thrown if violations is empty.</exception>
    public WaveformRendererOptionsException(IEnumerable<string> violations)
        : this(new List<string>(violations ?? throw new ArgumentNullException(nameof(violations))))
    {
    }

    private WaveformRendererOptionsException(List<string> violations)
        : base(BuildMessage(violations), "options")
    {
        Violations = violations.AsReadOnly();
    }

    /// <summary>
    /// Gets every validation problem reported for the options.
    /// </summary>
    public IReadOnlyList<string> Violations { get; }

    private static string BuildMessage(List<string> violations)
    {
        if (violations.Count == 0)
        {
            throw new ArgumentException("At least one violation is required.", nameof(violations));
        }

        return $"WaveformRenderer options are invalid ({violations.Count} violation(s)):" +
               $"{Environment.NewLine}- {string.Join($"{Environment.NewLine}- ", violations)}";
    }
}
