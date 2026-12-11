using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace SkiaScope;

/// <summary>Console self-checks for <c>SpscRingBuffer</c>; run them with <c>Run()</c>.</summary>
public static class SpscRingBufferTests
{
    /// <summary>Executes every check in this class and throws on the first failure.</summary>
    public static void Run()
    {
        Console.WriteLine("Running SpscRingBufferTests...");

        TestWriteToFullBufferReturnsZero();
        TestPartialWriteWhenNearlyFull();
        TestWraparoundWithOddChunks();
        TestReadIntoLargerDestination();
        TestCountAfterClear();
        TestPositionsBeyondInt32();
        TestTwoThreadSequenceIntegrity();

        Console.WriteLine("All SpscRingBufferTests passed successfully.");
    }

    private static void TestWriteToFullBufferReturnsZero()
    {
        Console.WriteLine(" Testing write into a full buffer...");
        var buffer = new SpscRingBuffer(4);

        ExpectWrite(buffer, Seq(1, 4), 4, "fill");
        ExpectWrite(buffer, Seq(7, 1), 0, "write to full buffer");

        if (buffer.Count != 4)
            throw new Exception($"Expected count 4 after rejected write, got {buffer.Count}");

        // The rejected sample must not appear, and the original data must be intact.
        ExpectRead(buffer, Seq(1, 4), "data after rejected write");
        if (buffer.Count != 0)
            throw new Exception($"Expected count 0 after draining, got {buffer.Count}");

        Console.WriteLine(" ✓ Write into a full buffer returns 0 and keeps the data");
    }

    private static void TestPartialWriteWhenNearlyFull()
    {
        Console.WriteLine(" Testing partial write when free space is smaller than the chunk...");
        var buffer = new SpscRingBuffer(5);

        ExpectWrite(buffer, Seq(1, 3), 3, "first write");
        ExpectWrite(buffer, Seq(4, 4), 2, "write with 2 free slots");

        if (buffer.Count != 5)
            throw new Exception($"Expected count 5 after partial write, got {buffer.Count}");

        // Only the leading samples that fit are stored: 4 and 5, not 6 and 7.
        ExpectRead(buffer, Seq(1, 5), "data after partial write");

        Console.WriteLine(" ✓ Partial write accepts only the leading samples that fit");
    }

    private static void TestWraparoundWithOddChunks()
    {
        Console.WriteLine(" Testing wraparound with capacity 7 and odd-sized chunks...");
        var buffer = new SpscRingBuffer(7);

        // Slots 0-2 hold 1..3; reading two leaves head at slot 2 and tail at slot 3.
        ExpectWrite(buffer, Seq(1, 3), 3, "initial write");
        ExpectRead(buffer, Seq(1, 2), "initial read");

        // Tail moves from slot 3 through 6 and then wraps to slot 0.
        ExpectWrite(buffer, Seq(4, 5), 5, "write across end of array");
        if (buffer.Count != 6)
            throw new Exception($"Expected count 6 after wrapping write, got {buffer.Count}");

        // Head moves from slot 2 through 6 and wraps to slot 0.
        ExpectRead(buffer, Seq(3, 6), "read across end of array");
        if (buffer.Count != 0)
            throw new Exception($"Expected count 0 after wrapping read, got {buffer.Count}");

        // Full-capacity chunk starting at slot 1: slots 1-6 then 0.
        ExpectWrite(buffer, Seq(9, 7), 7, "full-capacity write across end of array");
        ExpectRead(buffer, Seq(9, 7), "full-capacity read across end of array");

        Console.WriteLine(" ✓ Wraparound preserves data order for odd-sized chunks");
    }

    private static void TestReadIntoLargerDestination()
    {
        Console.WriteLine(" Testing read into a destination larger than Count...");
        var buffer = new SpscRingBuffer(8);
        ExpectWrite(buffer, Seq(1, 3), 3, "write");

        var dest = new float[10];
        Array.Fill(dest, -1f);

        int read = buffer.Read(dest);
        if (read != 3)
            throw new Exception($"Expected 3 samples read into larger destination, got {read}");

        for (int i = 0; i < 3; i++)
        {
            if (dest[i] != i + 1)
                throw new Exception($"Sample {i}: expected {i + 1}, got {dest[i]}");
        }

        // Positions past the read count must not be touched.
        for (int i = 3; i < dest.Length; i++)
        {
            if (dest[i] != -1f)
                throw new Exception($"Destination position {i} should be untouched, got {dest[i]}");
        }

        if (buffer.Count != 0)
            throw new Exception($"Expected count 0 after read, got {buffer.Count}");

        Console.WriteLine(" ✓ Read into a larger destination returns only available samples");
    }

    private static void TestCountAfterClear()
    {
        Console.WriteLine(" Testing count after clear...");
        var buffer = new SpscRingBuffer(6);
        ExpectWrite(buffer, Seq(1, 4), 4, "initial write");

        buffer.Clear();
        if (buffer.Count != 0)
            throw new Exception($"Expected count 0 after clear, got {buffer.Count}");
        if (buffer.Read(new float[4]) != 0)
            throw new Exception("Expected no samples to be readable after clear");

        // Writes after clear start at the cleared position and wrap correctly.
        ExpectWrite(buffer, Seq(5, 4), 4, "write after clear");
        if (buffer.Count != 4)
            throw new Exception($"Expected count 4 after write following clear, got {buffer.Count}");
        ExpectRead(buffer, Seq(5, 4), "read after clear");

        Console.WriteLine(" ✓ Count is 0 after clear and later writes still work");
    }

    private static void TestPositionsBeyondInt32()
    {
        Console.WriteLine(" Testing positions beyond int.MaxValue...");

        // Seed head and tail directly. Reaching these positions by real traffic would take billions of operations.
        // The bases sit just below int.MaxValue, just above it, and well beyond 2^32, with capacity 7 so the
        // slot index (position % capacity) changes at each base.
        long[] bases = { int.MaxValue - 4L, 2L * int.MaxValue + 1, (1L << 40) + 3 };
        int[] sizes = { 4, 3, 5, 2, 6, 1, 7 };

        foreach (long start in bases)
        {
            var buffer = new SpscRingBuffer(7);
            SetPosition(buffer, "head", start);
            SetPosition(buffer, "tail", start);

            float next = 1;
            long total = 0;
            for (int cycle = 0; cycle < 3; cycle++)
            {
                foreach (int n in sizes)
                {
                    float[] chunk = Seq((int)next, n);
                    next += n;
                    total += n;

                    ExpectWrite(buffer, chunk, n, $"write at base {start}");
                    if (buffer.Count != n)
                        throw new Exception($"Expected count {n} at base {start}, got {buffer.Count}");
                    ExpectRead(buffer, chunk, $"read at base {start}");
                }
            }

            long tail = GetPosition(buffer, "tail");
            long head = GetPosition(buffer, "head");
            if (tail != start + total || head != start + total)
                throw new Exception($"Expected positions {start + total} at base {start}, got head {head} and tail {tail}");
        }

        Console.WriteLine(" ✓ Positions beyond int.MaxValue keep slot and count arithmetic correct");
    }

    private static void TestTwoThreadSequenceIntegrity()
    {
        Console.WriteLine(" Testing two-thread sequence integrity with 10M samples...");

        // Sample values are their sequence index. Indices stay below 2^24, so every value is exact as a float.
        const int total = 10_000_000;
        const int capacity = 1024;
        const int maxChunk = 2048;

        var buffer = new SpscRingBuffer(capacity);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        CancellationToken token = cts.Token;

        Task producer = Task.Run(() =>
        {
            var rng = new Random(0x5EED);
            var chunk = new float[maxChunk];
            int next = 0;
            while (next < total)
            {
                int n = Math.Min(rng.Next(1, maxChunk + 1), total - next);
                for (int i = 0; i < n; i++)
                    chunk[i] = next + i;

                int offset = 0;
                while (offset < n)
                {
                    token.ThrowIfCancellationRequested();
                    int accepted = buffer.Write(chunk.AsSpan(offset, n - offset));
                    offset += accepted;
                    if (accepted == 0)
                        Thread.Yield();
                }

                next += n;
            }
        }, token);

        Task consumer = Task.Run(() =>
        {
            var rng = new Random(0xC0FFEE);
            var dest = new float[maxChunk];
            int received = 0;
            try
            {
                while (received < total)
                {
                    token.ThrowIfCancellationRequested();
                    int request = rng.Next(1, dest.Length + 1);
                    int read = buffer.Read(dest.AsSpan(0, request));
                    if (read == 0)
                    {
                        Thread.Yield();
                        continue;
                    }

                    for (int i = 0; i < read; i++)
                    {
                        if (dest[i] != received + i)
                            throw new Exception($"Sequence break at index {received + i}: expected {received + i}, got {dest[i]}");
                    }

                    received += read;
                }
            }
            catch
            {
                // Stop the producer so a consumer failure is reported immediately instead of after the timeout.
                cts.Cancel();
                throw;
            }
        }, token);

        try
        {
            Task.WaitAll(producer, consumer);
        }
        catch (AggregateException ex)
        {
            // Prefer the real failure over the cancellation it triggered in the other task.
            Exception root = ex.Flatten().InnerExceptions.FirstOrDefault(e => e is not OperationCanceledException) ?? ex;
            throw root;
        }

        // Nothing beyond the 10M expected samples may be left behind.
        if (buffer.Count != 0 || buffer.Read(new float[1]) != 0)
            throw new Exception($"Expected buffer to be drained after {total} samples, count {buffer.Count}");

        Console.WriteLine(" ✓ Two-thread stream of 10M samples arrives in exact order with no gaps or duplicates");
    }

    private static float[] Seq(int first, int count)
    {
        var values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = first + i;
        return values;
    }

    private static void ExpectWrite(SpscRingBuffer buffer, float[] samples, int expectedAccepted, string context)
    {
        int accepted = buffer.Write(samples);
        if (accepted != expectedAccepted)
            throw new Exception($"{context}: expected {expectedAccepted} samples accepted, got {accepted}");
    }

    private static void ExpectRead(SpscRingBuffer buffer, float[] expected, string context)
    {
        var dest = new float[expected.Length];
        int read = buffer.Read(dest);
        if (read != expected.Length)
            throw new Exception($"{context}: expected {expected.Length} samples, read {read}");

        for (int i = 0; i < expected.Length; i++)
        {
            if (dest[i] != expected[i])
                throw new Exception($"{context}: sample {i} expected {expected[i]}, got {dest[i]}");
        }
    }

    // Field names are fixed in SpscRingBuffer; a missing field means this reflection needs updating, so fail loudly.
    private static void SetPosition(SpscRingBuffer buffer, string fieldName, long value)
    {
        FieldInfo field = typeof(SpscRingBuffer).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new Exception($"SpscRingBuffer has no field '{fieldName}'; update SpscRingBufferTests reflection.");
        field.SetValue(buffer, value);
    }

    private static long GetPosition(SpscRingBuffer buffer, string fieldName)
    {
        FieldInfo field = typeof(SpscRingBuffer).GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new Exception($"SpscRingBuffer has no field '{fieldName}'; update SpscRingBufferTests reflection.");
        return (long)field.GetValue(buffer)!;
    }
}
