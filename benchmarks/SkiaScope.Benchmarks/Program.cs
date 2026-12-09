using BenchmarkDotNet.Running;

namespace SkiaScope.Benchmarks;

/// <summary>
/// Entry point. Lets the user pick benchmarks interactively or by filter, e.g.
/// <c>dotnet run -c Release -- --filter "*SpectrogramRender*"</c>.
/// </summary>
internal static class Program
{
    private static void Main(string[] args)
    {
        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
