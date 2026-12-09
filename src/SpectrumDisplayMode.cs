namespace SkiaScope;

/// <summary>
/// Selects how spectrum magnitudes are drawn.
/// </summary>
public enum SpectrumDisplayMode
{
    /// <summary>Draws one filled bar per frequency band.</summary>
    Bars = 0,

    /// <summary>Draws a continuous polyline through the magnitude of each frequency bin.</summary>
    Line = 1
}
