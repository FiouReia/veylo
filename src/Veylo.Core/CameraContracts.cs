namespace Veylo.Core;

public sealed record CameraDevice(string Id, string Name, string SourceId)
{
    public override string ToString() => Name;
}

public sealed record CameraMode(int Width, int Height, uint Numerator, uint Denominator, string Subtype)
{
    public double FramesPerSecond => Denominator == 0 ? 0 : (double)Numerator / Denominator;
    public string DisplayName => $"{Width} × {Height} · {FramesPerSecond:0.##} FPS · {Subtype}";
    public override string ToString() => DisplayName;
}

/// <summary>Callbacks transfer frame ownership to the receiver. Stop must drain callbacks.</summary>
public interface IVideoSource
{
    Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken cancellationToken);
    Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive,
        Action<Exception> failed, CancellationToken cancellationToken);
    Task StopAsync();
}
