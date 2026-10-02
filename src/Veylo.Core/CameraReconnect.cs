namespace Veylo.Core;

/// <summary>Retries only the explicitly started camera and exact negotiated mode.</summary>
public sealed class CameraReconnect(CameraSession session,
    Func<TimeSpan, CancellationToken, Task>? delay = null)
{
    public async Task RecoverAsync(CameraDevice device, CameraMode mode,
        Action<int> attempting, CancellationToken token)
    {
        Exception? last = null;
        for (var attempt = 1; attempt <= 5; attempt++)
        {
            token.ThrowIfCancellationRequested();
            attempting(attempt);
            await (delay ?? Task.Delay)(TimeSpan.FromSeconds(Math.Min(attempt * 2, 10)), token);
            try
            {
                var devices = await session.GetDevicesAsync(token);
                var match = devices.FirstOrDefault(candidate => candidate.Id == device.Id && candidate.SourceId == device.SourceId)
                    ?? throw new IOException("The original camera is still disconnected.");
                var modes = await session.GetModesAsync(match, token);
                if (!modes.Contains(mode)) throw new IOException("The original camera mode is unavailable.");
                await session.StartAsync(match, mode, token);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (UnauthorizedAccessException) { throw; }
            catch (Exception error) { last = error; }
        }
        throw new IOException("Camera recovery stopped after five attempts. Reconnect the camera, then Refresh and Start Camera.", last);
    }
}

public sealed class CameraCaptureException(string message, Exception? inner = null) : Exception(message, inner);
