using System.Diagnostics;
using System.Text.Json;
using Veylo.Core;

// Headless diagnostic: exercises the same processing engine, not a camera or WPF renderer.
var seconds = ReadOption("--seconds", 20, 1, 300);
var delayMs = ReadOption("--delay-ms", 0, 0, 1000);
const int width = 1920, height = 1080, fps = 30;
foreach (var processor in VideoProcessors.All)
{
    var selected = new AllocationMeasuredProcessor(delayMs == 0 ? processor : new DelayedProcessor(processor, delayMs));
    using var lifetime = new CancellationTokenSource();
    Exception? failure = null;
    await using var pipeline = new FrameProcessingPipeline(() => selected, error =>
    {
        Interlocked.CompareExchange(ref failure, error, null);
        lifetime.Cancel();
    });
    long skippedDeadlines = 0, producerAllocated = 0, largeAllocationFrames = 0;
    var producer = Task.Factory.StartNew(() =>
    {
        var start = Stopwatch.GetTimestamp();
        long sequence = 0;
        var ticksPerFrame = (double)Stopwatch.Frequency / fps;
        while (!lifetime.IsCancellationRequested)
        {
            var due = start + (long)(sequence * ticksPerFrame);
            if (Stopwatch.GetTimestamp() < due) { Thread.Sleep(1); continue; }
            var currentSequence = (long)((Stopwatch.GetTimestamp() - start) / ticksPerFrame);
            if (currentSequence > sequence)
                Interlocked.Add(ref skippedDeadlines, currentSequence - sequence);
            sequence = currentSequence + 1; // Do not generate bursts to catch up after a scheduling stall.
            var allocationStart = GC.GetAllocatedBytesForCurrentThread();
            var frame = new VideoFrame(width, height, Stopwatch.GetTimestamp());
            frame.Buffer.AsSpan(0, frame.Length).Fill(96);
            pipeline.Publish(frame);
            var frameAllocation = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
            Interlocked.Add(ref producerAllocated, frameAllocation);
            if (frameAllocation > 1024 * 1024) Interlocked.Increment(ref largeAllocationFrames);
        }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    var sink = Task.Factory.StartNew(() =>
    {
        while (!lifetime.IsCancellationRequested)
        {
            using var frame = pipeline.Output.Take();
            if (frame is null) { Thread.Sleep(1); continue; }
            pipeline.Output.Presented(frame); // A drained frame; no bitmap upload/display is performed.
        }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    try
    {
        await Task.Delay(TimeSpan.FromSeconds(3)); // JIT and buffer-pool warmup, excluded below.
        var before = pipeline.Sample();
        var skippedBefore = Interlocked.Read(ref skippedDeadlines);
        var producerAllocatedBefore = Interlocked.Read(ref producerAllocated);
        var largeAllocationsBefore = Interlocked.Read(ref largeAllocationFrames);
        var processorAllocatedBefore = selected.AllocatedBytes;
        var allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);
        using var process = Process.GetCurrentProcess();
        var cpuBefore = process.TotalProcessorTime;
        var elapsed = Stopwatch.StartNew();
        await Task.Delay(TimeSpan.FromSeconds(seconds));
        var allocated = GC.GetTotalAllocatedBytes(precise: true) - allocatedBefore;
        var after = pipeline.Sample();
        process.Refresh();
        var captured = after.Captured - before.Captured;
        if (failure is not null) throw new InvalidOperationException("Benchmark pipeline failed", failure);
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            source = "Synthetic packed BGRA (not a physical camera)", processor = selected.Name,
            width, height, requestedFps = fps, seconds = elapsed.Elapsed.TotalSeconds,
            captureFps = after.CaptureFps, processingFps = after.ProcessingFps,
            headlessSinkFps = after.PreviewFps, wpfRenderFps = (double?)null,
            processingMs = after.MeanProcessingMs, arrivalToSinkMs = after.MeanLatencyMs,
            captured, processed = after.Processed - before.Processed,
            drained = after.Presented - before.Presented,
            dropped = after.Dropped - before.Dropped,
            inputDropped = after.InputDropped - before.InputDropped,
            previewDropped = after.PreviewDropped - before.PreviewDropped,
            captureQueueDepth = after.CaptureQueueDepth, previewQueueDepth = after.PreviewQueueDepth,
            schedulerSkipped = Interlocked.Read(ref skippedDeadlines) - skippedBefore,
            allocatedBytesPerCapturedFrame = captured > 0 ? allocated / (double)captured : 0,
            producerAllocatedBytes = Interlocked.Read(ref producerAllocated) - producerAllocatedBefore,
            framesWithOver1MiBAllocatedByProducer = Interlocked.Read(ref largeAllocationFrames) - largeAllocationsBefore,
            processorAllocatedBytes = selected.AllocatedBytes - processorAllocatedBefore,
            normalizedCpuPercent = (process.TotalProcessorTime - cpuBefore).TotalSeconds /
                elapsed.Elapsed.TotalSeconds / Environment.ProcessorCount * 100,
            workingSetMiB = process.WorkingSet64 / (1024.0 * 1024)
        }));
    }
    finally
    {
        lifetime.Cancel();
        await Task.WhenAll(producer, sink);
        await pipeline.StopAsync();
    }
}

int ReadOption(string name, int fallback, int minimum, int maximum)
{
    var index = Array.IndexOf(args, name);
    if (index < 0) return fallback;
    if (index + 1 >= args.Length || !int.TryParse(args[index + 1], out var value) || value < minimum || value > maximum)
        throw new ArgumentException($"{name} must be {minimum}..{maximum}");
    return value;
}

sealed class DelayedProcessor(IVideoProcessor inner, int delayMs) : IVideoProcessor
{
    public string Name => $"{inner.Name} + {delayMs} ms deliberate delay";
    public void Process(VideoFrame frame, CancellationToken token)
    {
        if (token.WaitHandle.WaitOne(delayMs)) token.ThrowIfCancellationRequested();
        inner.Process(frame, token);
    }
}

sealed class AllocationMeasuredProcessor(IVideoProcessor inner) : IVideoProcessor
{
    private long _allocated;
    public string Name => inner.Name;
    public long AllocatedBytes => Interlocked.Read(ref _allocated);
    public void Process(VideoFrame frame, CancellationToken token)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        inner.Process(frame, token);
        Interlocked.Add(ref _allocated, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
