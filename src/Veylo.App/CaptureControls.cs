using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Veylo.Core;

namespace Veylo.App;

public sealed class CaptureControls : INotifyPropertyChanged, IAsyncDisposable
{
    private readonly ProcessedFrameHub _frames;
    private readonly PhotoCaptureService _photos;
    private readonly VideoRecordingService _video;
    private Task _pendingPhoto = Task.CompletedTask;
    private bool _closing, _requireAlpha;
    private string? _reported;
    private DateTime _noticeUntil;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string PhotoDirectory { get; set; } = CapturePaths.Photos;
    public string VideoDirectory { get; set; } = CapturePaths.Videos;
    public int[] FrameRates { get; } = [15, 30, 60];
    public int FrameRate { get; set; } = 30;
    public bool HighQuality { get; set; } = true;
    public string? LastPhoto { get; private set; }
    public AsyncCommand OpenPhotoCommand { get; }
    public string Notice { get; private set; } = "";
    public string RecordingStatus => _video.IsFinalizing ? "Saving recording..." : _video.IsRecording
        ? $"REC {_video.Metrics?.Elapsed:hh\\:mm\\:ss}" : "";
    public string RecordLabel => _video.IsRecording ? "Stop recording" : "Record";
    public string Diagnostics => _video.Metrics is { } m
        ? $"Recorded: {m.Written} frames | Dropped: {m.Dropped} | Repeated: {m.Repeated} | Queue: {m.QueueDepth}" : "";
    public AsyncCommand PhotoCommand { get; }
    public AsyncCommand RecordCommand { get; }
    public CaptureControls(ProcessedFrameHub frames, PhotoCaptureService photos, VideoRecordingService video)
    {
        _frames = frames; _photos = photos; _video = video;
        OpenPhotoCommand = new(() => { Process.Start(new ProcessStartInfo(LastPhoto!) { UseShellExecute = true }); return Task.CompletedTask; }, () => LastPhoto is not null, Error);
        PhotoCommand = new(() => _pendingPhoto = TakeAsync(), () => !_closing && _frames.HasFrame(_requireAlpha), Error);
        RecordCommand = new(ToggleAsync, () => !_closing && !_video.IsFinalizing && (_video.IsRecording || _frames.HasFrame(_requireAlpha)), Error);
    }
    private async Task TakeAsync()
    {
        LastPhoto = await _photos.TakeAsync(PhotoDirectory, _requireAlpha);
        OpenPhotoCommand.Notify(); Notify("Photo saved: " + LastPhoto);
    }
    private async Task ToggleAsync()
    {
        if (_video.IsRecording) await _video.StopAsync();
        else { _reported = null; await _video.StartAsync(VideoDirectory, FrameRate, HighQuality, _requireAlpha); }
        Update(_requireAlpha);
    }
    private void Error(Exception error) => Notify("Capture failed: " + error.Message);
    private void Notify(string text) { Notice = text; _noticeUntil = DateTime.UtcNow.AddSeconds(12); Changed(nameof(Notice)); }
    public void Update(bool requireAlpha)
    {
        _requireAlpha = requireAlpha;
        var result = _video.Failure ?? _video.SavedPath;
        if (result is not null && result != _reported)
        { _reported = result; Notify(_video.Failure is null ? "Video saved: " + result + " (" + _video.CompletionReason + ")" : "Recording failed: " + result); }
        if (Notice.Length > 0 && DateTime.UtcNow > _noticeUntil) { Notice = ""; Changed(nameof(Notice)); }
        Changed(nameof(RecordingStatus)); Changed(nameof(RecordLabel)); Changed(nameof(Diagnostics));
        PhotoCommand.Notify(); RecordCommand.Notify();
    }
    public void Restore(UserSettings settings)
    {
        PhotoDirectory = settings.PhotoDirectory ?? CapturePaths.Photos;
        VideoDirectory = settings.VideoDirectory ?? CapturePaths.Videos;
        FrameRate = settings.RecordingFps; HighQuality = settings.RecordingHighQuality;
    }
    public UserSettings Save(UserSettings settings) => settings with
    { PhotoDirectory = PhotoDirectory, VideoDirectory = VideoDirectory, RecordingFps = FrameRate, RecordingHighQuality = HighQuality };
    public async ValueTask DisposeAsync()
    {
        _closing = true; Update(_requireAlpha);
        try { await _pendingPhoto; } catch (Exception) { /* The command reports its own failure. */ }
        await _video.StopAsync();
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}
