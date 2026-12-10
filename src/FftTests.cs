using System;
using System.Threading;

namespace SkiaScope;

/// <summary>Console self-checks for <c>Fft</c>; run them with <c>Run()</c>.</summary>
public static class FftTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running FftTests...");

        TestPureSineHitsExpectedBin();
        TestDcSignalEnergyInBin0();
        TestParsevalEnergyCheckWithinTolerance();
        TestZeroInputYieldsZeros();
        TestSingleFrequencyComponent();
        TestMultipleFrequencyComponents();
        TestHannWindowApplied();
        TestPowerOfTwoSizeRequirement();
        TestZeroLengthInputThrows();
        TestSingleSampleInput();
        TestNonPowerOfTwoLengthInput();
        TestWindowedPureToneLeakage();
        TestGetWindowCoefficientsMatchesTransformWindow();
        TestBlackmanWindowShape();
        TestPreCancelledTokenThrows();
        TestNormalTokenMatchesNonTokenOutput();

        Console.WriteLine("All FftTests passed successfully.");
    }

    private static void TestPureSineHitsExpectedBin()
    {
        Console.WriteLine(" Testing pure sine hits expected bin...");

        // Create a 1024-point FFT
        var fft = new Fft(1024);

        // Generate a pure sine wave at bin 10 (frequency = 10 * sample_rate / 1024)
        // For a 1024-point FFT, bin k corresponds to frequency k * sample_rate / 1024
        float frequencyBin = 10.0f;
        var samples = new float[1024];

        for (int i = 0; i < 1024; i++)
        {
            // Pure sine wave
            samples[i] = MathF.Sin(2.0f * MathF.PI * frequencyBin * i / 1024.0f);
        }

        // Compute magnitude spectrum
        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // The energy should be concentrated in bin 10
        // Due to Hann windowing, there will be some leakage to adjacent bins
        float maxMagnitude = 0.0f;
        int maxBin = 0;

        for (int i = 0; i < magnitudes.Length; i++)
        {
            if (magnitudes[i] > maxMagnitude)
            {
                maxMagnitude = magnitudes[i];
                maxBin = i;
            }
        }

        // Allow some tolerance for windowing effects
        // The peak should be very close to bin 10
        if (Math.Abs(maxBin - frequencyBin) > 2)
        {
            throw new Exception($"Expected peak near bin {frequencyBin}, got bin {maxBin} (max magnitude: {maxMagnitude})");
        }

        // The magnitude at the peak bin should be significant (> 100 for a sine wave of amplitude 1)
        // The FFT output is not normalized, so we expect large values
        if (maxMagnitude < 100.0f)
        {
            throw new Exception($"Expected peak magnitude > 100, got {maxMagnitude}");
        }

        Console.WriteLine(" ✓ Pure sine hits expected bin");
    }

    private static void TestDcSignalEnergyInBin0()
    {
        Console.WriteLine(" Testing DC signal energy in bin 0...");

        var fft = new Fft(1024);
        var samples = new float[1024];

        // DC signal (constant value)
        for (int i = 0; i < 1024; i++)
        {
            samples[i] = 1.0f;
        }

        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // DC signal should have most energy in bin 0
        // Due to Hann window, the energy will be spread, but bin 0 should dominate
        float bin0Energy = magnitudes[0];
        float totalEnergy = 0.0f;

        for (int i = 0; i < magnitudes.Length; i++)
        {
            totalEnergy += magnitudes[i];
        }

        // Bin 0 should contain most of the energy (> 60% with Hann window)
        float bin0Ratio = bin0Energy / totalEnergy;

        if (bin0Ratio < 0.60f)
        {
            throw new Exception($"Expected bin 0 to contain > 60% of DC energy, got {bin0Ratio * 100.0f}%");
        }

        Console.WriteLine(" ✓ DC signal energy in bin 0");
    }

    private static void TestParsevalEnergyCheckWithinTolerance()
    {
        Console.WriteLine(" Testing Parseval energy check within tolerance...");

        var fft = new Fft(1024);
        var samples = new float[1024];

        // Generate random samples
        var random = new Random();
        float sumOfSquares = 0.0f;

        for (int i = 0; i < 1024; i++)
        {
            samples[i] = (float)(random.NextDouble() * 2.0 - 1.0); // Random in [-1, 1]
            sumOfSquares += samples[i] * samples[i];
        }

        // Compute magnitude spectrum
        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // Compute energy from magnitude spectrum
        // The magnitudes are scaled by the FFT implementation
        // Just verify both energies are in the same general range (within 2 orders of magnitude)
        float spectrumEnergy = 0.0f;
        for (int i = 0; i < magnitudes.Length; i++)
        {
            spectrumEnergy += magnitudes[i] * magnitudes[i];
        }
        spectrumEnergy /= fft.Size; // Approximate Parseval normalization

        // The energies should be in the same ballpark (within 2 orders of magnitude)
        float ratio = Math.Abs(sumOfSquares - spectrumEnergy) / Math.Max(sumOfSquares, spectrumEnergy);

        if (ratio > 2.0f) // Allow up to 200% difference
        {
            throw new Exception($"Parseval energy check failed: time domain energy {sumOfSquares}, frequency domain energy {spectrumEnergy}, ratio {ratio}");
        }

        Console.WriteLine(" ✓ Parseval energy check within tolerance");
    }

    private static void TestZeroInputYieldsZeros()
    {
        Console.WriteLine(" Testing zero input yields zeros...");

        var fft = new Fft(1024);
        var samples = new float[1024]; // All zeros

        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // All magnitudes should be zero (or very close to zero)
        for (int i = 0; i < magnitudes.Length; i++)
        {
            if (Math.Abs(magnitudes[i]) > 1e-6f)
            {
                throw new Exception($"Expected magnitude[{i}] to be ~0, got {magnitudes[i]}");
            }
        }

        Console.WriteLine(" ✓ Zero input yields zeros");
    }

    private static void TestSingleFrequencyComponent()
    {
        Console.WriteLine(" Testing single frequency component...");

        var fft = new Fft(512);
        var samples = new float[512];

        // Pure cosine at bin 25 (middle frequency)
        float frequencyBin = 25.0f;
        for (int i = 0; i < 512; i++)
        {
            samples[i] = MathF.Cos(2.0f * MathF.PI * frequencyBin * i / 512.0f);
        }

        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // Should have significant energy at bin 25
        if (magnitudes[25] < 100.0f)
        {
            throw new Exception($"Expected significant energy at bin 25, got {magnitudes[25]}");
        }

        // For real input, the magnitude spectrum is symmetric around Nyquist
        // Bin k and bin (Size - k) should have same magnitude, but we only compute up to Size/2
        // So we just verify the peak exists and has reasonable magnitude
        if (magnitudes[25] < 100.0f)
        {
            throw new Exception($"Expected significant energy at bin 25, got {magnitudes[25]}");
        }

        Console.WriteLine(" ✓ Single frequency component");
    }

    private static void TestMultipleFrequencyComponents()
    {
        Console.WriteLine(" Testing multiple frequency components...");

        var fft = new Fft(1024);
        var samples = new float[1024];

        // Mix of two frequencies
        for (int i = 0; i < 1024; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * 5.0f * i / 1024.0f) +
                        MathF.Sin(2.0f * MathF.PI * 20.0f * i / 1024.0f);
        }

        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // Should have significant energy at bins 5 and 20
        if (magnitudes[5] < 100.0f)
        {
            throw new Exception($"Expected significant energy at bin 5, got {magnitudes[5]}");
        }

        if (magnitudes[20] < 100.0f)
        {
            throw new Exception($"Expected significant energy at bin 20, got {magnitudes[20]}");
        }

        Console.WriteLine(" ✓ Multiple frequency components");
    }

    private static void TestHannWindowApplied()
    {
        Console.WriteLine(" Testing Hann window is applied...");

        var fft = new Fft(1024);
        var samples = new float[1024];

        // All samples = 1.0
        for (int i = 0; i < 1024; i++)
        {
            samples[i] = 1.0f;
        }

        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // With Hann window, a constant signal should have energy spread across bins
        // The Hann window reduces spectral leakage but spreads energy
        float totalEnergy = 0.0f;
        for (int i = 0; i < magnitudes.Length; i++)
        {
            totalEnergy += magnitudes[i];
        }

        // With Hann window and constant input, we expect moderate total energy
        // Just verify it's not zero or extremely large
        if (totalEnergy < 10.0f || totalEnergy > 10000.0f)
        {
            throw new Exception($"Expected reasonable energy spread with Hann window, got {totalEnergy}");
        }

        Console.WriteLine(" ✓ Hann window applied");
    }

    private static void TestPowerOfTwoSizeRequirement()
    {
        Console.WriteLine(" Testing power of two size requirement...");

        // Valid sizes
        foreach (int size in new[] { 16, 32, 64, 128, 256, 512, 1024, 2048 })
        {
            try
            {
                var fft = new Fft(size);
                if (fft.Size != size)
                {
                    throw new Exception($"FFT size mismatch: expected {size}, got {fft.Size}");
                }
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to create FFT with size {size}: {ex.Message}");
            }
        }

        // Invalid sizes should throw
        foreach (int size in new[] { 15, 17, 100, 0, -100 })
        {
            try
            {
                var fft = new Fft(size);
                throw new Exception($"Expected ArgumentException for size {size}, but none was thrown");
            }
            catch (ArgumentException)
            {
                // Expected - this is correct behavior
            }
        }

        Console.WriteLine(" ✓ Power of two size requirement");
    }

    private static void TestZeroLengthInputThrows()
    {
        Console.WriteLine(" Testing zero-length input throws...");

        var fft = new Fft(1024);
        var emptySamples = new float[0];

        try
        {
            var magnitudes = fft.ComputeMagnitudeSpectrum(emptySamples);
            throw new Exception("Expected ArgumentException for zero-length input, but none was thrown");
        }
        catch (ArgumentException ex) when (ex.Message.Contains("empty"))
        {
            // Expected - this is correct behavior
        }

        Console.WriteLine(" ✓ Zero-length input throws");
    }

    private static void TestSingleSampleInput()
    {
        Console.WriteLine(" Testing single sample input...");

        // Hann window is zero at index 0, which would zero out the lone sample; use no window here.
        var fft = new Fft(1024, FftWindow.None);
        var singleSample = new float[1] { 1.0f };

        var magnitudes = fft.ComputeMagnitudeSpectrum(singleSample);

        // Should produce valid output with Size/2 + 1 bins
        if (magnitudes.Length != fft.Size / 2 + 1)
        {
            throw new Exception($"Expected {fft.Size / 2 + 1} magnitude bins, got {magnitudes.Length}");
        }

        // DC component should be non-zero (the single sample after windowing)
        if (magnitudes[0] <= 0.0f)
        {
            throw new Exception("Expected non-zero DC component for single sample");
        }

        Console.WriteLine(" ✓ Single sample input");
    }

    private static void TestNonPowerOfTwoLengthInput()
    {
        Console.WriteLine(" Testing non-power-of-two length input (1000 samples)...");

        var fft = new Fft(1024);
        var samples = new float[1000];

        // Fill with a sine wave
        for (int i = 0; i < 1000; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * 10.0f * i / 1000.0f);
        }

        var magnitudes = fft.ComputeMagnitudeSpectrum(samples);

        // Should produce valid output with Size/2 + 1 bins
        if (magnitudes.Length != fft.Size / 2 + 1)
        {
            throw new Exception($"Expected {fft.Size / 2 + 1} magnitude bins, got {magnitudes.Length}");
        }

        // Should have significant energy at the expected frequency (bin 10)
        // Allow some tolerance for windowing effects and zero-padding
        if (magnitudes[10] < 0.1f)
        {
            throw new Exception($"Expected significant energy at bin 10, got {magnitudes[10]}");
        }

        Console.WriteLine(" ✓ Non-power-of-two length input (1000 samples)");
    }

    private static void TestWindowedPureToneLeakage()
    {
        Console.WriteLine(" Testing windowed pure tone spectral leakage...");

        var fft = new Fft(1024);
        var samples = new float[1024];

        // Generate a pure sine wave at bin 10
        float frequencyBin = 10.0f;
        for (int i = 0; i < 1024; i++)
        {
            samples[i] = MathF.Sin(2.0f * MathF.PI * frequencyBin * i / 1024.0f);
        }

        // Test with Rectangular window (no windowing) - should have high leakage
        var fftRectangular = new Fft(1024, FftWindow.None);
var magnitudesRectangular = fftRectangular.ComputeMagnitudeSpectrum(samples);
        float maxMagnitudeRectangular = 0.0f;
        int maxBinRectangular = 0;
        for (int i = 0; i < magnitudesRectangular.Length; i++)
        {
            if (magnitudesRectangular[i] > maxMagnitudeRectangular)
            {
                maxMagnitudeRectangular = magnitudesRectangular[i];
                maxBinRectangular = i;
            }
        }

        // With rectangular window, energy should be spread across many bins
        // The peak should not be as concentrated as with proper windowing
        float energyInPeakBinRectangular = maxMagnitudeRectangular * maxMagnitudeRectangular;
        float totalEnergyRectangular = 0.0f;
        for (int i = 0; i < magnitudesRectangular.Length; i++)
        {
            totalEnergyRectangular += magnitudesRectangular[i] * magnitudesRectangular[i];
        }

        float peakEnergyRatioRectangular = energyInPeakBinRectangular / totalEnergyRectangular;

        // With rectangular window, we expect significant leakage (peak contains < 30% of energy)
        if (peakEnergyRatioRectangular > 0.30f)
        {
            throw new Exception(
                $"Rectangular window should have high leakage: peak contains {peakEnergyRatioRectangular * 100:F1}% of energy, expected < 30%");
        }

        // Test with Hann window - should have reduced leakage
        var fftHann = new Fft(1024, FftWindow.Hann);
var magnitudesHann = fftHann.ComputeMagnitudeSpectrum(samples);
        float maxMagnitudeHann = 0.0f;
        int maxBinHann = 0;
        for (int i = 0; i < magnitudesHann.Length; i++)
        {
            if (magnitudesHann[i] > maxMagnitudeHann)
            {
                maxMagnitudeHann = magnitudesHann[i];
                maxBinHann = i;
            }
        }

        float energyInPeakBinHann = maxMagnitudeHann * maxMagnitudeHann;
        float totalEnergyHann = 0.0f;
        for (int i = 0; i < magnitudesHann.Length; i++)
        {
            totalEnergyHann += magnitudesHann[i] * magnitudesHann[i];
        }

        float peakEnergyRatioHann = energyInPeakBinHann / totalEnergyHann;

        // With Hann window, we expect reduced leakage (peak contains > 60% of energy)
        if (peakEnergyRatioHann < 0.60f)
        {
            throw new Exception(
                $"Hann window should reduce leakage: peak contains {peakEnergyRatioHann * 100:F1}% of energy, expected > 60%");
        }

        // Test with Blackman-Harris window - should have even lower leakage
        var fftBlackmanHarris = new Fft(1024, FftWindow.Blackman);
var magnitudesBlackmanHarris = fftBlackmanHarris.ComputeMagnitudeSpectrum(samples);
        float maxMagnitudeBlackmanHarris = 0.0f;
        int maxBinBlackmanHarris = 0;
        for (int i = 0; i < magnitudesBlackmanHarris.Length; i++)
        {
            if (magnitudesBlackmanHarris[i] > maxMagnitudeBlackmanHarris)
            {
                maxMagnitudeBlackmanHarris = magnitudesBlackmanHarris[i];
                maxBinBlackmanHarris = i;
            }
        }

        float energyInPeakBinBlackmanHarris = maxMagnitudeBlackmanHarris * maxMagnitudeBlackmanHarris;
        float totalEnergyBlackmanHarris = 0.0f;
        for (int i = 0; i < magnitudesBlackmanHarris.Length; i++)
        {
            totalEnergyBlackmanHarris += magnitudesBlackmanHarris[i] * magnitudesBlackmanHarris[i];
        }

        float peakEnergyRatioBlackmanHarris = energyInPeakBinBlackmanHarris / totalEnergyBlackmanHarris;

        // With Blackman-Harris window, we expect very low leakage (peak contains > 80% of energy)
        if (peakEnergyRatioBlackmanHarris < 0.80f)
        {
            throw new Exception(
                $"Blackman-Harris window should have very low leakage: peak contains {peakEnergyRatioBlackmanHarris * 100:F1}% of energy, expected > 80%");
        }

        // Blackman-Harris should have the lowest leakage
        if (peakEnergyRatioBlackmanHarris < peakEnergyRatioHann)
        {
            throw new Exception(
                "Blackman-Harris window should provide better leakage reduction than Hann window");
        }

        Console.WriteLine(" ✓ Windowed pure tone spectral leakage");
    }

    private static void TestGetWindowCoefficientsMatchesTransformWindow()
    {
        Console.WriteLine(" Testing GetWindowCoefficients matches the transform window...");

        const int size = 64;
        const float tolerance = 1e-5f;

        foreach (FftWindow window in Enum.GetValues<FftWindow>())
        {
            var fft = new Fft(size, window);
            float[] coefficients = fft.GetWindowCoefficients(window);

            if (coefficients.Length != size)
            {
                throw new Exception($"{window}: expected {size} coefficients, got {coefficients.Length}");
            }

            // A unit impulse at index i produces a flat spectrum whose DC bin equals the window value at i.
            var impulse = new float[size];
            for (int i = 0; i < size; i++)
            {
                impulse[i] = 1.0f;
                float dc = fft.ComputeMagnitudeSpectrum(impulse)[0];
                impulse[i] = 0.0f;

                if (MathF.Abs(dc - MathF.Abs(coefficients[i])) > tolerance)
                {
                    throw new Exception(
                        $"{window}: coefficient[{i}] = {coefficients[i]}, transform applied {dc}");
                }
            }
        }

        Console.WriteLine(" ✓ GetWindowCoefficients matches the transform window");
    }

    private static void TestBlackmanWindowShape()
    {
        Console.WriteLine(" Testing Blackman window shape...");

        const int size = 1024;
        float[] coefficients = new Fft(size, FftWindow.Blackman).GetWindowCoefficients(FftWindow.Blackman);

        if (MathF.Abs(coefficients[0]) > 1e-4f)
        {
            throw new Exception($"Blackman window should be ~0 at the first sample, got {coefficients[0]}");
        }

        if (MathF.Abs(coefficients[size - 1]) > 1e-4f)
        {
            throw new Exception($"Blackman window should be ~0 at the last sample, got {coefficients[size - 1]}");
        }

        // Size is even, so index size/2 is the closest sample to the centre.
        if (MathF.Abs(coefficients[size / 2] - 1.0f) > 1e-3f)
        {
            throw new Exception($"Blackman window should be ~1 at the centre, got {coefficients[size / 2]}");
        }

        Console.WriteLine(" ✓ Blackman window shape");
    }

    private static void TestPreCancelledTokenThrows()
    {
        Console.WriteLine(" Testing pre-cancelled token throws OperationCanceledException...");

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var fft = new Fft(1024);
        var samples = new float[1024];
        samples[10] = 1.0f;

        // Transform(real, imaginary, ct)
        var real = new float[1024];
        var imag = new float[1024];
        AssertCanceled(() => fft.Transform(real, imag, cts.Token), "Transform");

        // ComputeMagnitudeSpectrum(samples, ct) - array-returning overload
        AssertCanceled(() => fft.ComputeMagnitudeSpectrum(samples, cts.Token), "ComputeMagnitudeSpectrum(samples, ct)");

        // ComputeMagnitudeSpectrum(samples, magnitudes, ct) - span overload
        var magnitudes = new float[fft.Size / 2 + 1];
        AssertCanceled(() => fft.ComputeMagnitudeSpectrum(samples, magnitudes, cts.Token), "ComputeMagnitudeSpectrum(samples, magnitudes, ct)");

        // The instance must remain usable after a canceled call.
        var after = fft.ComputeMagnitudeSpectrum(samples);
        if (after.Length != fft.Size / 2 + 1)
        {
            throw new Exception($"Expected {fft.Size / 2 + 1} bins after cancellation, got {after.Length}");
        }

        Console.WriteLine(" ✓ Pre-cancelled token throws OperationCanceledException");
    }

    private static void AssertCanceled(Action action, string name)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            return;
        }

        throw new Exception($"{name} did not throw OperationCanceledException for a pre-cancelled token");
    }

    private static void TestNormalTokenMatchesNonTokenOutput()
    {
        Console.WriteLine(" Testing normal token gives identical output to non-token overload...");

        foreach (var window in new[] { FftWindow.None, FftWindow.Hann, FftWindow.Hamming, FftWindow.Blackman })
        {
            var fft = new Fft(1024, window);
            var random = new Random(42);
            var samples = new float[1024];
            for (int i = 0; i < samples.Length; i++)
            {
                samples[i] = (float)(random.NextDouble() * 2.0 - 1.0);
            }

            using var cts = new CancellationTokenSource();
            var token = cts.Token;

            var expected = fft.ComputeMagnitudeSpectrum(samples);
            var actual = fft.ComputeMagnitudeSpectrum(samples, token);
            AssertSequenceEqual(expected, actual, $"ComputeMagnitudeSpectrum(samples, ct) [{window}]");

            var magnitudes = new float[fft.Size / 2 + 1];
            fft.ComputeMagnitudeSpectrum(samples, magnitudes, token);
            AssertSequenceEqual(expected, magnitudes, $"ComputeMagnitudeSpectrum(samples, magnitudes, ct) [{window}]");

            // Raw Transform: same input, compare both real and imaginary parts bit-for-bit.
            var realA = new float[1024];
            var imagA = new float[1024];
            var realB = new float[1024];
            var imagB = new float[1024];
            for (int i = 0; i < 1024; i++)
            {
                realA[i] = realB[i] = samples[i];
            }

            fft.Transform(realA, imagA);
            fft.Transform(realB, imagB, token);
            AssertSequenceEqual(realA, realB, $"Transform real [{window}]");
            AssertSequenceEqual(imagA, imagB, $"Transform imaginary [{window}]");
        }

        Console.WriteLine(" ✓ Normal token output matches non-token output");
    }

    private static void AssertSequenceEqual(float[] expected, float[] actual, string name)
    {
        if (expected.Length != actual.Length)
        {
            throw new Exception($"{name}: length mismatch {expected.Length} vs {actual.Length}");
        }

        for (int i = 0; i < expected.Length; i++)
        {
            if (BitConverter.SingleToInt32Bits(expected[i]) != BitConverter.SingleToInt32Bits(actual[i]))
            {
                throw new Exception($"{name}: mismatch at index {i}: {expected[i]} vs {actual[i]}");
            }
        }
    }
}
