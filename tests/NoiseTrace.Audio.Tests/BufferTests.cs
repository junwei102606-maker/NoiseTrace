using NoiseTrace.Core.Audio;

namespace NoiseTrace.Audio.Tests;

public sealed class AudioRingBufferTests
{
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public void Capacity_is_rounded_up_and_arguments_are_checked()
    {
        Assert.Equal(1024, new AudioRingBuffer(1000).Capacity);
        Assert.Equal(1024, new AudioRingBuffer(1024).Capacity);
        Assert.Throws<ArgumentOutOfRangeException>(() => new AudioRingBuffer(0));
    }

    [Fact]
    public void Samples_come_out_in_order_across_the_wrap()
    {
        var ring = new AudioRingBuffer(8);
        Assert.Equal(6, ring.Write([1, 2, 3, 4, 5, 6]));
        var head = new float[4];
        Assert.Equal(4, ring.Read(head));
        Assert.Equal(5, ring.Write([7, 8, 9, 10, 11])); // wraps
        Assert.Equal(7, ring.Available);
        var peeked = new float[16];
        Assert.Equal(7, ring.Peek(peeked));
        Assert.Equal([5f, 6, 7, 8, 9, 10, 11], peeked[..7]);
        Assert.Equal(2, ring.Skip(2));
        Assert.Equal(5, ring.Read(peeked));
        Assert.Equal([7f, 8, 9, 10, 11], peeked[..5]);
        Assert.Equal(0, ring.Read(peeked));
    }

    [Fact]
    public void Overflow_drops_the_tail_and_counts_it()
    {
        var ring = new AudioRingBuffer(8);
        Assert.Equal(8, ring.Write([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]));
        Assert.Equal(0, ring.Write([11, 12, 13]));
        Assert.Equal(5, ring.DroppedSamples);
        Assert.Equal(2, ring.OverflowCount);
        Assert.Equal(5, ring.TakeDroppedSamples());
        Assert.Equal(0, ring.TakeDroppedSamples());
        var all = new float[8];
        ring.Read(all);
        Assert.Equal([1f, 2, 3, 4, 5, 6, 7, 8], all); // existing data is never overwritten
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Producer_and_consumer_threads_exchange_everything_in_order(bool signal)
    {
        const int total = 5_000_000;
        using var ring = new AudioRingBuffer(4096, signal);
        var producer = Task.Factory.StartNew(() =>
        {
            var random = new Random(3);
            var block = new float[600];
            var next = 0;
            while (next < total)
            {
                var n = Math.Min(random.Next(1, block.Length), total - next);
                while (ring.FreeSpace < n) Thread.Yield(); // stay below capacity: nothing may be lost
                for (var i = 0; i < n; i++) block[i] = (next + i) & 0xFFFFF; // exactly representable
                Assert.Equal(n, ring.Write(block.AsSpan(0, n)));
                next += n;
            }
        }, Cancellation, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var buffer = new float[777];
        var expected = 0;
        while (expected < total)
        {
            if (!ring.WaitForData(1000) && ring.Available == 0)
            {
                Assert.False(producer.IsCompleted, "producer finished but data is missing");
                Thread.Yield();
                continue;
            }

            var n = ring.Read(buffer);
            for (var i = 0; i < n; i++)
                if (buffer[i] != ((expected + i) & 0xFFFFF)) Assert.Fail($"sample {expected + i} is {buffer[i]}");
            expected += n;
        }

        await producer;
        Assert.Equal(0, ring.DroppedSamples);
        Assert.Equal(total, ring.TotalRead);
    }

    [Fact]
    public void Overrun_between_threads_is_fully_accounted_for()
    {
        const int total = 2_000_000;
        using var ring = new AudioRingBuffer(1024);
        long accepted = 0;
        var producer = new Thread(() =>
        {
            var block = new float[480];
            for (var sent = 0; sent < total; sent += block.Length) accepted += ring.Write(block);
        });
        producer.Start();
        var buffer = new float[100];
        long read = 0;
        while (producer.IsAlive) read += ring.Read(buffer);
        producer.Join();
        for (int n; (n = ring.Read(buffer)) > 0;) read += n;
        var written = (total + 479) / 480 * 480L;
        Assert.Equal(accepted, read);
        Assert.Equal(written, read + ring.DroppedSamples);
        Assert.True(ring.DroppedSamples > 0);
    }

    [Fact]
    public async Task Waiting_reader_times_out_and_can_be_woken()
    {
        using var ring = new AudioRingBuffer(64, signalReader: true);
        Assert.False(ring.WaitForData(20));
        var waiting = Task.Run(() => ring.WaitForData(Timeout.Infinite), Cancellation);
        await Task.Delay(50, Cancellation);
        ring.WakeReader();
        Assert.False(await waiting.WaitAsync(TimeSpan.FromSeconds(5), Cancellation));
        waiting = Task.Run(() => ring.WaitForData(Timeout.Infinite, 3), Cancellation);
        ring.Write([1, 2]);
        await Task.Delay(50, Cancellation);
        Assert.False(waiting.IsCompleted);
        ring.Write([3]);
        Assert.True(await waiting.WaitAsync(TimeSpan.FromSeconds(5), Cancellation));
    }

    [Fact]
    public void Writing_does_not_allocate()
    {
        using var ring = new AudioRingBuffer(4096, signalReader: true);
        var block = new float[480];
        ring.Write(block);
        ring.Clear();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            ring.Write(block);
            ring.Clear();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}

public sealed class AudioBlockQueueTests
{
    [Fact]
    public void Blocks_keep_their_metadata()
    {
        using var queue = new AudioBlockQueue(1024);
        queue.TryEnqueue(new AudioBlock(new float[] { 1, 2 }, 48000, 5.25, 100, AudioBlockFlags.Silent));
        queue.TryEnqueue(new AudioBlock(new float[] { 3 }, 44100, 6.5, 102));
        Assert.Equal(2, queue.PendingBlocks);
        Assert.True(queue.TryDequeue(out var block));
        Assert.Equal((48000, 5.25, 100L, AudioBlockFlags.Silent), (block.SampleRate, block.Timestamp, block.SampleIndex, block.Flags));
        Assert.Equal([1f, 2], block.Samples.ToArray());
        Assert.True(queue.TryDequeue(out block));
        Assert.Equal((44100, 6.5, 102L), (block.SampleRate, block.Timestamp, block.SampleIndex));
        Assert.False(queue.TryDequeue(out _));
    }

    [Theory]
    [InlineData(1000, 4)]    // samples run out first
    [InlineData(100_000, 2)] // block slots run out first
    public void Dropped_blocks_are_counted_and_marked_for_the_consumer(int samples, int blocks)
    {
        using var queue = new AudioBlockQueue(samples, blocks);
        var accepted = 0;
        for (var i = 0; i < 10; i++)
            if (queue.TryEnqueue(new AudioBlock(new float[400], 48000, i, i * 400))) accepted++;
        Assert.Equal(2, accepted);
        Assert.Equal(8, queue.DroppedBlocks);
        Assert.Equal(3200, queue.DroppedSamples);
        for (var i = 0; i < accepted; i++)
        {
            Assert.True(queue.TryDequeue(out var old));
            Assert.Equal(AudioBlockFlags.None, old.Flags);
        }

        queue.TryEnqueue(new AudioBlock(new float[400], 48000, 10, 4000));
        queue.TryEnqueue(new AudioBlock(new float[400], 48000, 11, 4400));
        Assert.True(queue.TryDequeue(out var afterGap));
        Assert.Equal(AudioBlockFlags.Discontinuity, afterGap.Flags);
        Assert.True(queue.TryDequeue(out var next));
        Assert.Equal(AudioBlockFlags.None, next.Flags);
    }

    [Fact]
    public void Threaded_transfer_keeps_blocks_whole()
    {
        const int total = 100_000;
        using var queue = new AudioBlockQueue(1 << 14, 64);
        var producer = new Thread(() =>
        {
            var random = new Random(5);
            var buffer = new float[512];
            for (var i = 0; i < total; i++)
            {
                var n = random.Next(1, buffer.Length);
                buffer.AsSpan(0, n).Fill(i);
                var block = new AudioBlock(buffer.AsMemory(0, n), 48000, i, n);
                while (queue.PendingBlocks >= queue.BlockCapacity || queue.SampleCapacity - queue.PendingSamples < n) Thread.Yield();
                queue.TryEnqueue(in block);
            }
        });
        producer.Start();
        for (var i = 0; i < total; i++)
        {
            AudioBlock block;
            while (!queue.TryDequeue(out block)) queue.WaitForData(1000);
            if (block.Timestamp != i || block.SampleIndex != block.Count || block.Samples.Span.IndexOfAnyExcept((float)i) >= 0)
                Assert.Fail($"block {i} arrived as {block.Timestamp} with {block.Count} samples");
        }

        producer.Join();
        Assert.Equal(0, queue.DroppedBlocks);
    }
}