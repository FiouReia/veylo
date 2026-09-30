namespace Veylo.Core;

/// <summary>
/// Transforms an exclusively borrowed packed BGRA frame on the processing worker.
/// Do not retain/dispose the frame. Observe cancellation; resources belong to the
/// processor's creator and may be disposed only after the pipeline has stopped.
/// </summary>
public interface IVideoProcessor
{
    string Name { get; }
    void Reset() { }
    void Process(VideoFrame frame, CancellationToken cancellationToken);
}

public interface IProcessorDiagnostics
{
    string SampleDiagnostics();
}

public sealed class VideoProcessingException(string processorName, Exception inner)
    : Exception($"Processor '{processorName}' failed: {inner.Message}", inner);
