using System.Diagnostics;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.Extensions.Logging;
using Veylo.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.Capture.Frames;
using Windows.Media.MediaProperties;

namespace Veylo.Platform.Windows;

public sealed class WindowsCameraSource(
    Func<Func<Task>, Task> initializeOnSta,
    ILogger<WindowsCameraSource> logger) : IVideoSource
{
    private readonly object _callbacks = new();
    private MediaCapture? _capture;
    private MediaFrameReader? _reader;
    private Action<VideoFrame>? _receive;
    private Action<Exception>? _failed;
    private bool _accepting;
    private int _failureReported;
    private long _callbackCount, _callbackTicks, _maximumCallbackTicks;

    public async Task<IReadOnlyList<CameraDevice>> GetDevicesAsync(CancellationToken cancellationToken)
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        cancellationToken.ThrowIfCancellationRequested();
        var devices = groups.Select(group => new { Group = group, Source = group.SourceInfos
                .Where(info => info.SourceKind == MediaFrameSourceKind.Color &&
                    info.MediaStreamType is MediaStreamType.VideoPreview or MediaStreamType.VideoRecord)
                .OrderBy(info => info.MediaStreamType == MediaStreamType.VideoPreview ? 0 : 1).FirstOrDefault() })
            .Where(item => item.Source is not null)
            .Select(item => new CameraDevice(item.Group.Id, item.Group.DisplayName, item.Source!.Id))
            .OrderBy(device => device.Name).ToArray();
        logger.LogInformation("Camera discovery completed: {DeviceCount} color devices", devices.Length);
        return devices;
    }

    private async Task<MediaCapture> OpenAsync(CameraDevice device, CancellationToken token)
    {
        var groups = await MediaFrameSourceGroup.FindAllAsync();
        token.ThrowIfCancellationRequested();
        var group = groups.FirstOrDefault(item => item.Id == device.Id)
            ?? throw new InvalidOperationException("Camera is no longer connected. Refresh the device list.");
        MediaCapture? capture = null;
        try
        {
            // Only asynchronous initialization is dispatched for the native consent/STA contract.
            // No frame acquisition, conversion, or copies run on that dispatcher.
            await initializeOnSta(async () =>
            {
                token.ThrowIfCancellationRequested();
                capture = new MediaCapture();
                await capture.InitializeAsync(new MediaCaptureInitializationSettings
                {
                    SourceGroup = group,
                    StreamingCaptureMode = StreamingCaptureMode.Video,
                    SharingMode = MediaCaptureSharingMode.ExclusiveControl,
                    MemoryPreference = MediaCaptureMemoryPreference.Cpu
                });
            }).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            logger.LogInformation("Camera opened for video-only exclusive access");
            return capture!;
        }
        catch
        {
            capture?.Dispose();
            throw;
        }
    }

    public async Task<IReadOnlyList<CameraMode>> GetModesAsync(CameraDevice device, CancellationToken cancellationToken)
    {
        using var capture = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        if (!capture.FrameSources.TryGetValue(device.SourceId, out var source))
            throw new InvalidOperationException("The selected color stream is unavailable. Refresh cameras.");
        return source.SupportedFormats.Select(ToMode)
            .Where(mode => mode.Width is > 0 and <= 8192 && mode.Height is > 0 and <= 8192 &&
                mode.Numerator > 0 && mode.Denominator > 0)
            .Distinct().OrderBy(mode => mode.Width).ThenBy(mode => mode.Height)
            .ThenBy(mode => mode.FramesPerSecond).ToArray();
    }

    private static CameraMode ToMode(MediaFrameFormat format) => new(
        checked((int)format.VideoFormat.Width), checked((int)format.VideoFormat.Height),
        format.FrameRate.Numerator, format.FrameRate.Denominator, format.Subtype);

    public async Task StartAsync(CameraDevice device, CameraMode mode, Action<VideoFrame> receive,
        Action<Exception> failed, CancellationToken cancellationToken)
    {
        if (_capture is not null) throw new InvalidOperationException("Capture must be stopped first.");
        _capture = await OpenAsync(device, cancellationToken).ConfigureAwait(false);
        var source = _capture.FrameSources[device.SourceId];
        var selected = source.SupportedFormats.FirstOrDefault(format => ToMode(format) == mode)
            ?? throw new InvalidOperationException("This camera mode is no longer supported. Reload modes.");
        await source.SetFormatAsync(selected);
        cancellationToken.ThrowIfCancellationRequested();
        if (ToMode(source.CurrentFormat) != mode)
            throw new InvalidOperationException("The driver did not accept the selected camera mode.");
        logger.LogInformation("Camera format negotiated: {Width}x{Height}, {Numerator}/{Denominator}, {Subtype}",
            mode.Width, mode.Height, mode.Numerator, mode.Denominator, mode.Subtype);
        _reader = await _capture.CreateFrameReaderAsync(source, MediaEncodingSubtypes.Bgra8);
        _reader.AcquisitionMode = MediaFrameReaderAcquisitionMode.Realtime;
        lock (_callbacks)
        {
            _receive = receive;
            _failed = failed;
            _failureReported = 0;
            _callbackCount = _callbackTicks = _maximumCallbackTicks = 0;
            _accepting = true;
        }
        _capture.Failed += CaptureFailed;
        _reader.FrameArrived += FrameArrived;
        var result = await _reader.StartAsync();
        if (result != MediaFrameReaderStartStatus.Success)
            throw new InvalidOperationException($"Camera reader could not start ({result}). Try another supported mode.");
        cancellationToken.ThrowIfCancellationRequested();
    }

    private void FrameArrived(MediaFrameReader sender, MediaFrameArrivedEventArgs args)
    {
        var arrival = Stopwatch.GetTimestamp();
        lock (_callbacks)
        {
            if (!_accepting || !ReferenceEquals(sender, _reader)) return;
            try
            {
                using var native = sender.TryAcquireLatestFrame();
                using var bitmap = native?.VideoMediaFrame?.SoftwareBitmap;
                if (bitmap is null) return;
                var frame = CopyBitmap(bitmap, arrival);
                // The receiver takes ownership, including on shutdown/replacement.
                _receive!(frame);
                var elapsed = Stopwatch.GetTimestamp() - arrival;
                _callbackCount++;
                _callbackTicks += elapsed;
                _maximumCallbackTicks = Math.Max(_maximumCallbackTicks, elapsed);
            }
            catch (Exception error) { ReportFailure(error); }
        }
    }

    public static VideoFrame CopyBitmap(SoftwareBitmap bitmap, long arrival)
    {
        if (bitmap.BitmapPixelFormat != BitmapPixelFormat.Bgra8)
            throw new InvalidOperationException("The camera did not supply the requested BGRA preview format.");
        var frame = new VideoFrame(bitmap.PixelWidth, bitmap.PixelHeight, arrival);
        try
        {
            // CopyToBuffer exports packed pixel data, avoiding assumptions about native plane stride.
            // WPF uses Bgr32 and ignores alpha for this opaque camera preview.
            bitmap.CopyToBuffer(frame.Buffer.AsBuffer(0, frame.Length));
            return frame;
        }
        catch { frame.Dispose(); throw; }
    }

    private void CaptureFailed(MediaCapture sender, MediaCaptureFailedEventArgs args)
    {
        lock (_callbacks)
        {
            if (_accepting && ReferenceEquals(sender, _capture))
                ReportFailure(new InvalidOperationException($"Camera disconnected or failed (0x{args.Code:X8}): {args.Message}"));
        }
    }

    private void ReportFailure(Exception error)
    {
        if (Interlocked.Exchange(ref _failureReported, 1) == 0)
        {
            _accepting = false;
            _failed?.Invoke(error);
        }
    }

    public async Task StopAsync()
    {
        // Acquire after any in-flight copy; no callback can touch resources after this point.
        lock (_callbacks)
        {
            _accepting = false;
            if (_callbackCount > 0)
                logger.LogInformation("Capture callback profile: {Frames} frames, {MeanCallbackMs} ms mean, {MaximumCallbackMs} ms max (acquire/copy/publish)",
                    _callbackCount, _callbackTicks * 1000.0 / Stopwatch.Frequency / _callbackCount,
                    _maximumCallbackTicks * 1000.0 / Stopwatch.Frequency);
        }
        var reader = _reader;
        var capture = _capture;
        _reader = null;
        _capture = null;
        try
        {
            if (capture is not null) capture.Failed -= CaptureFailed;
            if (reader is not null)
            {
                reader.FrameArrived -= FrameArrived;
                await reader.StopAsync();
            }
        }
        finally
        {
            try { reader?.Dispose(); }
            finally
            {
                capture?.Dispose();
                lock (_callbacks) { _receive = null; _failed = null; }
            }
        }
    }
}
