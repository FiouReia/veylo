using Veylo.Core;

namespace Veylo.AI;

/// <summary>Worker-confined adapter. The caller owns the destination mask.</summary>
public interface IBackgroundRemovalModel : IDisposable
{
    int Width { get; }
    int Height { get; }
    string Provider => "CPU";
    void Initialize(CancellationToken token);
    ModelTiming Predict(VideoFrame frame, Span<float> mask, CancellationToken token);
    void Reset() { }
}

public readonly record struct ModelTiming(double PreprocessingMs, double InferenceMs);
