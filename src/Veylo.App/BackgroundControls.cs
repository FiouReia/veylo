using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Veylo.Core;

namespace Veylo.App;

/// <summary>UI-thread selection; serialized asynchronous decoder replacement and shutdown.</summary>
public sealed class BackgroundControls(BackgroundState state) : INotifyPropertyChanged, IAsyncDisposable
{
    private BackgroundKind _kind;
    private int _blur = 8;
    private uint _color = 0xff202020;
    private string _status = "Background effects apply to AI processors.";
    private BackgroundFrames? _image;
    private string? _videoPath;
    private string? _imagePath;
    public UserSettings CaptureSettings(UserSettings settings) => settings with
    { Background = Kind, Color = _color, Blur = BlurRadius, ImagePath = _imagePath, VideoPath = _videoPath };
    public async Task RestoreAsync(UserSettings settings)
    {
        _color = settings.Color | 0xff000000;
        ColorText = $"#{_color & 0xffffff:X6}"; Changed(nameof(ColorText));
        BlurRadius = settings.Blur;
        _videoPath = File.Exists(settings.VideoPath) ? settings.VideoPath : null;
        try
        {
            if (settings.ImagePath is { } path)
            {
                _image = await Task.Run(() => LoadImage(path, _lifetime.Token));
                _imagePath = path;
            }
            Kind = settings.Background;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        { Kind = BackgroundKind.Solid; Status = "Saved background unavailable: " + error.Message; }
    }
    private VideoBackgroundDecoder? _decoder;
    private bool _active, _closed, _loadingMedia;
    private long _version;
    private Task _pending = Task.CompletedTask;
    private Task _loading = Task.CompletedTask;
    private readonly CancellationTokenSource _lifetime = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public BackgroundKind[] Kinds { get; } = Enum.GetValues<BackgroundKind>();
    public BackgroundKind Kind { get => _kind; set { _kind = value; Changed(); Apply(); Reconcile();
        if (value == BackgroundKind.Image && _image is null) Status = "Choose an image. Using solid color until loaded.";
        if (value == BackgroundKind.Video && _videoPath is null) Status = "Choose a video. Using solid color until loaded.";
    } }
    public string ColorText { get; set; } = "#202020";
    public int BlurRadius { get => _blur; set { _blur = Math.Clamp(value, 1, 20); Changed(); Apply(); } }
    public string Status { get => _status; private set { _status = value; Changed(); } }
    public AsyncCommand ColorCommand => field ??= new(() =>
    {
        if (ColorText.Trim().TrimStart('#').Length != 6 || !uint.TryParse(ColorText.Trim().TrimStart('#'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            throw new ArgumentException("Enter a color as #RRGGBB, for example #205080.");
        _color = rgb | 0xff000000; Kind = BackgroundKind.Solid;
        Status = "Solid color applied."; return Task.CompletedTask;
    }, () => !_closed, Error);
    public AsyncCommand ImageCommand => field ??= new(() => _loading = PickAsync(false), () => !_closed && !_loadingMedia, Error);
    public AsyncCommand VideoCommand => field ??= new(() => _loading = PickAsync(true), () => !_closed && !_loadingMedia, Error);

    public void SetActive(bool active)
    { if (_active == active || _closed) return; _active = active; Reconcile(); }
    public void Poll()
    {
        if (_decoder?.Error is { } error)
        { Status = error; Kind = BackgroundKind.Solid; }
    }
    private void Apply() => state.Current = new(_kind, _color, _blur,
        _kind == BackgroundKind.Image ? _image : _kind == BackgroundKind.Video ? _decoder?.Frames : null);
    private void Reconcile()
    {
        var version = ++_version;
        _decoder?.RequestStop();
        _pending = UpdateAsync(_pending, version);
    }
    private async Task UpdateAsync(Task previous, long version)
    {
        await previous;
        if (version != _version) return;
        if (_decoder is not null)
        {
            var old = _decoder; _decoder = null; Apply();
            await old.DisposeAsync();
        }
        if (version != _version || _closed || !_active || Kind != BackgroundKind.Video || _videoPath is null) return;
        try
        {
            _decoder = new VideoBackgroundDecoder(_videoPath);
            Apply();
            await _decoder.Ready;
            if (version == _version) Status = "Video looping silently · 640 × 360 · 15 FPS";
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { Error(error); }
    }
    private async Task PickAsync(bool video)
    {
        var dialog = new OpenFileDialog { Title = video ? "Choose background video" : "Choose background image",
            Filter = video ? "Videos|*.mp4;*.mov;*.mkv;*.webm;*.avi" : "Images|*.png;*.jpg;*.jpeg;*.bmp", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        _loadingMedia = true; ImageCommand.Notify(); VideoCommand.Notify();
        Status = video ? "Loading video background…" : "Loading image background…";
        try
        {
            if (video)
            {
                await using (var probe = new VideoBackgroundDecoder(dialog.FileName))
                {
                    using var registration = _lifetime.Token.Register(probe.RequestStop);
                    await probe.Ready;
                }
                if (_closed) return;
                _videoPath = dialog.FileName; Kind = BackgroundKind.Video;
            }
            else
            {
                var loaded = await Task.Run(() => LoadImage(dialog.FileName, _lifetime.Token));
                if (_closed) { loaded.Dispose(); return; }
                var old = _image; _image = loaded; _imagePath = dialog.FileName; Kind = BackgroundKind.Image; old?.Dispose();
            }
            Status = $"Selected {Path.GetFileName(dialog.FileName)}. Images and videos fill the frame with a center crop.";
        }
        catch (OperationCanceledException) when (_closed) { }
        catch (Exception error) { Error(error); }
        finally { _loadingMedia = false; ImageCommand.Notify(); VideoCommand.Notify(); }
    }
    public static BackgroundFrames LoadImage(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        if (stream.Length > 64 * 1024 * 1024) throw new InvalidDataException("Choose an image smaller than 64 MiB.");
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);
        var original = decoder.Frames[0];
        if ((long)original.PixelWidth * original.PixelHeight > 16_777_216) throw new InvalidDataException("Choose an image of at most 16 megapixels.");
        BitmapSource source = original;
        var scale = Math.Min(1d, 1920d / Math.Max(source.PixelWidth, source.PixelHeight));
        if (scale < 1) source = new TransformedBitmap(source, new ScaleTransform(scale, scale));
        source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var frame = new VideoFrame(source.PixelWidth, source.PixelHeight, 0);
        try
        {
            source.CopyPixels(frame.Buffer, frame.Stride, 0);
            token.ThrowIfCancellationRequested();
            // Transparent image pixels use the default dark backing, rather than undefined RGB.
            for (var i = 0; i < frame.Length; i += 4)
            {
                var a = frame.Buffer[i + 3] / 255f;
                for (var c = 0; c < 3; c++) frame.Buffer[i + c] = (byte)MathF.Round(frame.Buffer[i + c] * a + 32 * (1 - a));
                frame.Buffer[i + 3] = 255;
            }
            var frames = new BackgroundFrames(frame.Width, frame.Height); frames.Publish(frame); return frames;
        }
        catch { frame.Dispose(); throw; }
    }
    private void Error(Exception error) => Status = error.Message;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public async Task StopAsync() { _active = false; Reconcile(); await _pending; }
    public async ValueTask DisposeAsync()
    {
        if (_closed) return;
        _closed = true; _lifetime.Cancel(); await StopAsync(); await _loading;
        _image?.Dispose(); _lifetime.Dispose();
    }
}
