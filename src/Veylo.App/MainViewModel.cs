using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Veylo.Core;
using Veylo.Platform.Windows;
using System.Diagnostics;

namespace Veylo.App;

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly CameraSession _session;
    private readonly PreviewRenderer _renderer;
    private readonly ILogger<MainViewModel> _logger;
    private readonly DispatcherTimer _timer;
    private CancellationTokenSource? _operationCancellation;
    private Task _pending = Task.CompletedTask;
    private bool _busy, _closing, _rendering, _stopping;
    private CameraDevice? _selectedCamera;
    private CameraMode? _selectedMode;
    private string _status = "Discovering cameras…";
    private string _metrics = "Capture: —   Processing: —   Preview: —   Latency: —   Dropped: —";
    private int _samples;
    private readonly VideoOutput _output;
    private bool _outputBusy;
    private Exception? _lastOutputFailure;
    private long _lastOutputCount, _lastOutputSample = Stopwatch.GetTimestamp();
    private string _virtualStatus = "Virtual output is off. Consumer camera: Veylo Camera.";
    public string VirtualStatus { get => _virtualStatus; private set { _virtualStatus = value; Changed(); } }
    public AsyncCommand StartVirtualCommand { get; }
    public AsyncCommand StopVirtualCommand { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public IReadOnlyList<CameraDevice> Cameras { get; private set; } = [];
    public IReadOnlyList<CameraMode> Modes { get; private set; } = [];
    public ImageSource? Preview => _renderer.Bitmap;
    public string Status { get => _status; private set { _status = value; Changed(); } }
    public string Metrics { get => _metrics; private set { _metrics = value; Changed(); } }
    public bool CanSelect => !_busy && !_stopping && !_session.IsRunning && !_closing;
    public bool CanSelectProcessor => !_closing;
    public BackgroundControls Backgrounds { get; }
    public IReadOnlyList<IVideoProcessor> Processors { get; }
    public IVideoProcessor SelectedProcessor
    {
        get => _session.Processor;
        set
        {
            if (value is null || _closing || ReferenceEquals(value, _session.Processor)) return;
            _session.SelectProcessor(value);
            UpdateBackgroundActivity();
            Changed();
        }
    }
    public CameraDevice? SelectedCamera
    {
        get => _selectedCamera;
        set
        {
            if (Equals(_selectedCamera, value)) return;
            _selectedCamera = value;
            Changed();
            if (CanSelect) _ = RunOperationAsync(LoadModesAsync);
        }
    }
    public CameraMode? SelectedMode
    {
        get => _selectedMode;
        set { _selectedMode = value; Changed(); NotifyCommands(); }
    }
    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand ReloadModesCommand { get; }
    public AsyncCommand StartCommand { get; }
    public AsyncCommand StopCommand { get; }

    public MainViewModel(CameraSession session, PreviewRenderer renderer, ILogger<MainViewModel> logger,
        IReadOnlyList<IVideoProcessor>? processors = null, BackgroundControls? backgrounds = null, VideoOutput? output = null)
    {
        Backgrounds = backgrounds ?? new BackgroundControls(new BackgroundState());
        Processors = processors ?? VideoProcessors.All;
        _session = session;
        _renderer = renderer;
        _logger = logger;
        _output = output ?? new VideoOutput();
        StartVirtualCommand = new(StartVirtualAsync, () => !_closing && !_busy && !_stopping && !_outputBusy && _session.IsRunning && !_output.IsRunning, OutputError);
        StopVirtualCommand = new(StopVirtualAsync, () => !_closing && !_outputBusy && _output.IsRunning, OutputError);
        RefreshCommand = new(() => RunOperationAsync(RefreshAsync), () => CanSelect, ShowError);
        ReloadModesCommand = new(() => RunOperationAsync(LoadModesAsync), () => CanSelect && SelectedCamera is not null, ShowError);
        StartCommand = new(() => RunOperationAsync(StartAsync), () => CanSelect && SelectedCamera is not null && SelectedMode is not null, ShowError);
        StopCommand = new(StopAsync, () => !_closing && !_stopping && (_busy || _session.IsRunning), ShowError);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnMetrics, Dispatcher.CurrentDispatcher);
    }

    public Task InitializeAsync() => RunOperationAsync(RefreshAsync);
    private async Task StartVirtualAsync()
    {
        _outputBusy = true; NotifyCommands();
        try
        {
            if (SelectedCamera?.Name.Contains("Veylo Camera", StringComparison.OrdinalIgnoreCase) == true ||
                SelectedCamera?.Name.Contains("OBS Virtual Camera", StringComparison.OrdinalIgnoreCase) == true)
                throw new InvalidOperationException("Choose a different input camera to avoid virtual-camera feedback.");
            await _output.StartAsync(() => new ObsVirtualCameraSink());
            _lastOutputCount = 0; _lastOutputSample = Stopwatch.GetTimestamp(); _lastOutputFailure = null;
            VirtualStatus = "Virtual output started: choose Veylo Camera in your consumer.";
            _logger.LogInformation("Virtual output started: Veylo Camera, 1280x720 NV12, nominal 30 FPS");
        }
        finally { _outputBusy = false; NotifyCommands(); }
    }
    private async Task StopVirtualAsync()
    {
        _outputBusy = true; NotifyCommands();
        try { await _output.StopAsync(); VirtualStatus = "Virtual output stopped. Local preview continues."; _logger.LogInformation("Virtual output stopped"); }
        finally { _outputBusy = false; NotifyCommands(); }
    }
    private void OutputError(Exception error)
    {
        _lastOutputFailure = error;
        VirtualStatus = "Virtual output: " + error.Message + " Local preview is unaffected.";
        _logger.LogWarning(error, "Virtual output failed; capture continues"); NotifyCommands();
    }
    private void SampleOutput()
    {
        if (_output.Failure is { } failure && !ReferenceEquals(failure, _lastOutputFailure)) OutputError(failure);
        if (_output.IsRunning && _output.Metrics is { } metrics)
        {
            var now = Stopwatch.GetTimestamp(); var elapsed = Stopwatch.GetElapsedTime(_lastOutputSample, now).TotalSeconds;
            var fps = (metrics.Written - _lastOutputCount) / Math.Max(.001, elapsed);
            _lastOutputCount = metrics.Written; _lastOutputSample = now;
            VirtualStatus = $"Veylo Camera · 1280×720 · {fps:0.0} new FPS · {metrics.WriteMs:0.00} ms/output · Drops: {metrics.Dropped} · Queue: {metrics.QueueDepth}/1";
        }
        NotifyCommands();
    }
    private Task RunOperationAsync(Func<CancellationToken, Task> operation)
    {
        if (_busy || _closing) return Task.CompletedTask;
        _pending = ExecuteOperationAsync(operation);
        return _pending;
    }
    private async Task ExecuteOperationAsync(Func<CancellationToken, Task> operation)
    {
        _busy = true;
        using var cancellation = new CancellationTokenSource();
        _operationCancellation = cancellation;
        NotifyCommands();
        try { await operation(cancellation.Token); }
        catch (OperationCanceledException) { Status = "Operation cancelled."; }
        catch (Exception error) { ShowError(error); }
        finally
        {
            _operationCancellation = null;
            _busy = false;
            NotifyCommands();
        }
    }

    private async Task RefreshAsync(CancellationToken token)
    {
        Status = "Discovering cameras…";
        Cameras = await _session.GetDevicesAsync(token);
        Changed(nameof(Cameras));
        _selectedCamera = Cameras.FirstOrDefault();
        Changed(nameof(SelectedCamera));
        await LoadModesAsync(token);
    }

    private async Task LoadModesAsync(CancellationToken token)
    {
        Modes = [];
        Changed(nameof(Modes));
        SelectedMode = null;
        if (SelectedCamera is null)
        {
            Status = "No color camera found. Connect a camera, enable Windows camera access, then Refresh.";
            return;
        }
        Status = "Reading supported modes (briefly opens camera)…";
        Modes = await _session.GetModesAsync(SelectedCamera, token);
        Changed(nameof(Modes));
        SelectedMode = Modes.OrderBy(mode => Math.Abs(mode.FramesPerSecond - 30))
            .ThenBy(mode => Math.Abs((long)mode.Width * mode.Height - 1280L * 720)).FirstOrDefault();
        Status = Modes.Count > 0 ? "Ready. Choose a supported mode and start the camera." : "No supported color modes. Try another camera.";
    }

    private async Task StartAsync(CancellationToken token)
    {
        if (SelectedCamera is null || SelectedMode is null) return;
        ClearPreview();
        Metrics = "Capture: —   Processing: —   Preview: —   Latency: —   Dropped: —";
        Status = "Starting camera…";
        await _session.StartAsync(SelectedCamera, SelectedMode, token);
        if (!_rendering)
        {
            CompositionTarget.Rendering += Render;
            _rendering = true;
        }
        Status = $"Live · {SelectedMode.DisplayName}";
        _samples = 0;
        UpdateBackgroundActivity();
    }

    public async Task StopAsync()
    {
        _stopping = true;
        NotifyCommands();
        try
        {
            _operationCancellation?.Cancel();
            await _pending;
            Status = "Stopping camera…";
            ClearPreview();
            await Backgrounds.StopAsync();
            await _session.StopAsync();
            await _output.StopAsync();
            VirtualStatus = "Virtual output is off. Start it again after starting capture.";
            Status = "Stopped. The camera is released.";
        }
        finally { _stopping = false; NotifyCommands(); }
    }

    private void Render(object? sender, EventArgs args)
    {
        var frames = _session.Frames;
        if (frames is null) return;
        try { if (_renderer.Present(frames)) Changed(nameof(Preview)); }
        catch (Exception error)
        {
            ClearPreview();
            _ = StopAfterRenderFailureAsync(error);
        }
    }

    private async Task StopAfterRenderFailureAsync(Exception error)
    {
        try { await StopAsync(); }
        catch (Exception cleanup) { _logger.LogError(cleanup, "Preview failure cleanup failed"); }
        ShowError(error);
    }

    private void UpdateBackgroundActivity() => Backgrounds.SetActive(_session.IsRunning && SelectedProcessor is Veylo.AI.BackgroundRemovalProcessor or Veylo.AI.RvmProcessor);

    private void OnMetrics(object? sender, EventArgs args)
    {
        UpdateBackgroundActivity();
        Backgrounds.Poll();
        SampleOutput();
        if (_session.SampleMetrics() is { } metrics)
        {
            Metrics = $"Capture: {metrics.CaptureFps:0.0} FPS   Processing: {metrics.ProcessingFps:0.0} FPS   Preview: {metrics.PreviewFps:0.0} FPS\n" +
                $"Processing time: {metrics.MeanProcessingMs:0.00} ms   Callback → preview: {metrics.MeanLatencyMs:0.0} ms   " +
                $"Dropped: {metrics.Dropped}   Queues: capture {metrics.CaptureQueueDepth}/1, preview {metrics.PreviewQueueDepth}/1";
            if (SelectedProcessor is IProcessorDiagnostics diagnostics)
            {
                var details = diagnostics.SampleDiagnostics();
                Metrics += "\n" + details;
                if ((_samples + 1) % 5 == 0) _logger.LogInformation("AI metrics: {Details}", details);
            }
            if (++_samples % 5 == 0)
                _logger.LogInformation("Video metrics: {CaptureFps} capture FPS, {ProcessingFps} processing FPS, {PreviewFps} preview FPS, " +
                    "{ProcessingMs} ms processing, {LatencyMs} ms latency, {Dropped} drops, {CaptureQueueDepth}/{PreviewQueueDepth} queued",
                    metrics.CaptureFps, metrics.ProcessingFps, metrics.PreviewFps, metrics.MeanProcessingMs,
                    metrics.MeanLatencyMs, metrics.Dropped, metrics.CaptureQueueDepth, metrics.PreviewQueueDepth);
        }
        else if (_rendering)
        {
            ClearPreview();
            if (_session.Failure is { } error) ShowError(error);
            NotifyCommands();
        }
    }

    private void ClearPreview()
    {
        if (_rendering) CompositionTarget.Rendering -= Render;
        _rendering = false;
        _renderer.Clear();
        Changed(nameof(Preview));
    }

    public async Task CloseAsync()
    {
        _closing = true;
        _timer.Stop();
        _timer.Tick -= OnMetrics;
        _operationCancellation?.Cancel();
        ClearPreview();
        NotifyCommands();
        await _pending;
        ClearPreview();
        await Backgrounds.DisposeAsync();
        await _session.DisposeAsync();
        await _output.DisposeAsync();
    }

    public void ShowError(Exception error)
    {
        _logger.LogError(error, "Camera operation failed");
        Status = error switch
        {
            UnauthorizedAccessException => "Camera access denied. Enable camera access for desktop apps in Windows Settings → Privacy → Camera.",
            VideoProcessingException => $"{error.Message} Choose Original or another processor, then Start Camera to retry.",
            _ => $"{error.Message} If the camera is busy, close other camera apps; then Refresh or Reload modes."
        };
        NotifyCommands();
    }
    private void NotifyCommands()
    {
        Changed(nameof(CanSelect));
        Changed(nameof(CanSelectProcessor));
        RefreshCommand?.Notify(); ReloadModesCommand?.Notify(); StartCommand?.Notify(); StopCommand?.Notify();
        StartVirtualCommand?.Notify(); StopVirtualCommand?.Notify();
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
