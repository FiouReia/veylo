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
    private readonly SettingsStore? _settingsStore;
    private UserSettings _saved = new();
    private UserSettings? _lastSaved;
    private bool _initialized;
    private readonly ThemeService? _themeService;
    private AppTheme _selectedTheme;
    private IVideoProcessor? _lastAiProcessor;
    public AppTheme[] Themes { get; } = Enum.GetValues<AppTheme>();
    public AppTheme SelectedTheme
    {
        get => _selectedTheme;
        set { if (_selectedTheme == value) return; _selectedTheme = value; _themeService?.Apply(value); Changed(); SaveSettings(); }
    }
    public string[] BackgroundEffects { get; } = ["Original", "None", "Blur", "Color", "Image", "Video"];
    public bool IsAiSelected => SelectedProcessor is Veylo.AI.BackgroundRemovalProcessor or Veylo.AI.RvmProcessor;
    public string BackgroundEffect
    {
        get => !IsAiSelected ? "Original" : Backgrounds.Kind == BackgroundKind.Transparent ? "None" : Backgrounds.Kind == BackgroundKind.Solid ? "Color" : Backgrounds.Kind.ToString();
        set
        {
            if (!BackgroundEffects.Contains(value) || value == BackgroundEffect) return;
            if (value == "Original") SelectedProcessor = VideoProcessors.Original;
            else
            {
                var kind = value == "None" ? BackgroundKind.Transparent : value == "Color" ? BackgroundKind.Solid : Enum.Parse<BackgroundKind>(value);
                Backgrounds.Kind = kind;
                if (!IsAiSelected && (_lastAiProcessor ?? Processors.FirstOrDefault(p => p is Veylo.AI.BackgroundRemovalProcessor or Veylo.AI.RvmProcessor)) is { } processor)
                    SelectedProcessor = processor;
            }
            Changed();
        }
    }
    public string CameraState => _stopping ? "Stopping camera" : _busy ? "Updating camera" : _session.IsRunning ? "Camera active" : !string.IsNullOrEmpty(ActionMessage) ? "Needs attention" : SelectedCamera is null ? "No camera" : "Ready";
    public string ProcessingState => IsAiSelected ? "AI · " + SelectedProcessor.Name : SelectedProcessor.Name;
    public string VirtualState => _output.IsRunning ? "Virtual camera active" : "Virtual camera off";
    public string CompactMetrics { get; private set; } = "Preview off";
    public string ActionMessage { get; private set; } = "";
    public string OutputMessage { get; private set; } = "";
    private long _lastCaptured, _lastCaptureChange;
    public string StartupNotice { get; private set; } = "";
    public bool AutoReconnect { get; set; } = true;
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
    public bool CanChangeCapture => !_busy && !_stopping && !_closing && !_outputBusy;
    public bool CanSelectProcessor => !_closing;
    public CaptureControls? Capture { get; }
    public BackgroundControls Backgrounds { get; }
    public IReadOnlyList<IVideoProcessor> Processors { get; }
    public IVideoProcessor SelectedProcessor
    {
        get => _session.Processor;
        set
        {
            if (value is null || _closing || ReferenceEquals(value, _session.Processor)) return;
            _session.SelectProcessor(value);
            if (IsAiSelected) _lastAiProcessor = value;
            Capture?.Update(BackgroundEffect == "None");
            Changed(nameof(BackgroundEffect)); Changed(nameof(ProcessingState)); Changed(nameof(IsAiSelected));
            UpdateBackgroundActivity();
            Changed();
        }
    }
    public CameraDevice? SelectedCamera
    {
        get => _selectedCamera;
        set
        {
            if (Equals(_selectedCamera, value) || !CanChangeCapture || value is null || !Cameras.Contains(value)) return;
            var restart = _session.IsRunning;
            _selectedCamera = value;
            Changed();
            _ = RunOperationAsync(token => ChangeCaptureAsync(restart, true, token));
        }
    }
    public CameraMode? SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (Equals(_selectedMode, value) || !CanChangeCapture || value is null || !Modes.Contains(value)) return;
            var restart = _session.IsRunning;
            SetSelectedMode(value);
            if (restart) _ = RunOperationAsync(token => ChangeCaptureAsync(true, false, token));
        }
    }
    private void SetSelectedMode(CameraMode? value)
    { _selectedMode = value; Changed(nameof(SelectedMode)); NotifyCommands(); }

    private async Task ChangeCaptureAsync(bool restart, bool loadModes, CancellationToken token)
    {
        if (restart)
        {
            Status = "Applying camera selection…";
            ClearPreview();
            await Backgrounds.StopAsync();
            await _session.StopAsync();
            await _output.StopAsync();
            VirtualStatus = "Virtual output is off after changing camera settings. Start it again when ready.";
        }
        token.ThrowIfCancellationRequested();
        if (loadModes) await LoadModesAsync(token);
        token.ThrowIfCancellationRequested();
        if (restart) await StartAsync(token);
    }
    public AsyncCommand RefreshCommand { get; }
    public AsyncCommand ReloadModesCommand { get; }
    public AsyncCommand StartCommand { get; }
    public AsyncCommand StopCommand { get; }

    public MainViewModel(CameraSession session, PreviewRenderer renderer, ILogger<MainViewModel> logger,
        IReadOnlyList<IVideoProcessor>? processors = null, BackgroundControls? backgrounds = null, VideoOutput? output = null,
        SettingsStore? settingsStore = null, RunState? runState = null, ThemeService? themeService = null, CaptureControls? capture = null)
    {
        Backgrounds = backgrounds ?? new BackgroundControls(new BackgroundState());
        Processors = processors ?? VideoProcessors.All;
        _session = session;
        _renderer = renderer;
        _logger = logger;
        _output = output ?? new VideoOutput();
        _settingsStore = settingsStore;
        _saved = settingsStore?.Load() ?? new();
        Capture = capture; Capture?.Restore(_saved);
        _themeService = themeService;
        _selectedTheme = _saved.Theme;
        _themeService?.Apply(_selectedTheme);
        Backgrounds.PropertyChanged += OnBackgroundChanged;
        AutoReconnect = _saved.AutoReconnect;
        if (runState?.PreviousRunUnclean == true)
        {
            StartupNotice = "The previous run ended unexpectedly. Capture is off and Original processing is selected. Choose a processor and Start Camera when ready.";
        }
        else if (Processors.FirstOrDefault(item => item.Name == _saved.Processor) is { } processor)
            _session.SelectProcessor(processor);
        if (IsAiSelected) _lastAiProcessor = SelectedProcessor;
        if (settingsStore?.Warning is { } warning) StartupNotice += " " + warning;
        StartVirtualCommand = new(StartVirtualAsync, () => !_closing && !_busy && !_stopping && !_outputBusy && _session.IsRunning && !_output.IsRunning, OutputError);
        StopVirtualCommand = new(StopVirtualAsync, () => !_closing && !_outputBusy && _output.IsRunning, OutputError);
        RefreshCommand = new(() => RunOperationAsync(RefreshAsync), () => CanSelect, ShowError);
        ReloadModesCommand = new(() => RunOperationAsync(LoadModesAsync), () => CanSelect && SelectedCamera is not null, ShowError);
        StartCommand = new(() => RunOperationAsync(StartAsync), () => CanSelect && SelectedCamera is not null && SelectedMode is not null, ShowError);
        StopCommand = new(StopAsync, () => !_closing && !_stopping && (_busy || _session.IsRunning), ShowError);
        _timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnMetrics, Dispatcher.CurrentDispatcher);
    }

    public Task InitializeAsync() => RunOperationAsync(async token =>
    {
        await Backgrounds.RestoreAsync(_saved);
        await RefreshAsync(token);
        _initialized = true;
    });
    private void OnBackgroundChanged(object? sender, PropertyChangedEventArgs args)
    { if (args.PropertyName == nameof(BackgroundControls.Kind)) { Changed(nameof(BackgroundEffect)); Capture?.Update(BackgroundEffect == "None"); } }
    private void SaveSettings()
    {
        if (!_initialized || _settingsStore is null) return;
        var settings = Backgrounds.CaptureSettings(_saved with
        {
            CameraId = SelectedCamera?.Id ?? _saved.CameraId,
            Mode = SelectedMode ?? _saved.Mode, Processor = SelectedProcessor.Name, AutoReconnect = AutoReconnect, Theme = SelectedTheme
        });
        settings = Capture?.Save(settings) ?? settings;
        if (settings == _lastSaved) return;
        try { _settingsStore.Save(settings); _saved = settings; _lastSaved = settings; }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        { _logger.LogWarning(error, "Could not save preferences"); }
    }
    private async Task StartVirtualAsync()
    {
        OutputMessage = ""; Changed(nameof(OutputMessage));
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
        OutputMessage = error.Message; Changed(nameof(OutputMessage));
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
        ActionMessage = ""; Changed(nameof(ActionMessage));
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
        var preferred = SelectedCamera?.Id ?? _saved.CameraId;
        _selectedCamera = Cameras.FirstOrDefault(camera => camera.Id == preferred) ?? Cameras.FirstOrDefault();
        Changed(nameof(SelectedCamera));
        await LoadModesAsync(token);
    }

    private async Task LoadModesAsync(CancellationToken token)
    {
        Modes = [];
        Changed(nameof(Modes));
        SetSelectedMode(null);
        if (SelectedCamera is null)
        {
            Status = "No color camera found. Connect a camera, enable Windows camera access, then Refresh.";
            return;
        }
        Status = "Reading supported modes (briefly opens camera)…";
        Modes = await _session.GetModesAsync(SelectedCamera, token);
        Changed(nameof(Modes));
        SetSelectedMode((SelectedCamera.Id == _saved.CameraId ? Modes.FirstOrDefault(mode => mode == _saved.Mode) : null)
            ?? Modes.OrderBy(mode => Math.Abs(mode.FramesPerSecond - 30))
            .ThenBy(mode => Math.Abs((long)mode.Width * mode.Height - 1280L * 720)).FirstOrDefault());
        Status = Modes.Count > 0 ? "Ready. Choose a supported mode and start the camera." : "No supported color modes. Try another camera.";
    }

    private async Task StartAsync(CancellationToken token)
    {
        if (SelectedCamera is null || SelectedMode is null) return;
        ClearPreview();
        Metrics = "Capture: —   Processing: —   Preview: —   Latency: —   Dropped: —";
        Status = "Starting camera…";
        await _session.StartAsync(SelectedCamera, SelectedMode, token);
        CaptureStarted();
    }

    private void CaptureStarted()
    {
        _lastCaptured = 0; _lastCaptureChange = Stopwatch.GetTimestamp();
        if (!_rendering)
        {
            CompositionTarget.Rendering += Render;
            _rendering = true;
        }
        Status = $"Live · {SelectedMode?.DisplayName}";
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
        Capture?.Update(BackgroundEffect == "None");
        SaveSettings();
        UpdateBackgroundActivity();
        Backgrounds.Poll();
        SampleOutput();
        if (_session.SampleMetrics() is { } metrics)
        {
            CompactMetrics = $"{metrics.PreviewFps:0.0} preview FPS · {metrics.MeanLatencyMs:0} ms to preview";
            Changed(nameof(CompactMetrics));
            if (metrics.Captured != _lastCaptured)
            { _lastCaptured = metrics.Captured; _lastCaptureChange = Stopwatch.GetTimestamp(); }
            else if (!_busy && !_stopping && Stopwatch.GetElapsedTime(_lastCaptureChange).TotalSeconds >= 10)
            {
                _ = RunOperationAsync(token => RecoverAsync(new CameraCaptureException("Camera supplied no frames for ten seconds."), token));
                return;
            }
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
            if (_session.Failure is CameraCaptureException captureError && !_busy && !_stopping)
                _ = RunOperationAsync(token => RecoverAsync(captureError, token));
            else if (_session.Failure is { } error) ShowError(error);
            NotifyCommands();
        }
    }

    private async Task RecoverAsync(Exception error, CancellationToken token)
    {
        ClearPreview();
        await Backgrounds.StopAsync();
        await _session.StopAsync();
        VirtualStatus = "Virtual output is off. Start it again after camera recovery.";
        if (!AutoReconnect || SelectedCamera is null || SelectedMode is null) { ShowError(error); return; }
        _logger.LogWarning(error, "Attempting recovery of the selected camera");
        await new CameraReconnect(_session).RecoverAsync(SelectedCamera, SelectedMode,
            attempt => Status = $"Waiting for {SelectedCamera.Name}: reconnect attempt {attempt}/5. Stop / Cancel ends recovery.", token);
        CaptureStarted();
        _logger.LogInformation("Camera recovery completed; virtual output remains off");
    }

    private void ClearPreview()
    {
        if (_rendering) CompositionTarget.Rendering -= Render;
        _rendering = false;
        _renderer.Clear();
        CompactMetrics = "Preview off"; Changed(nameof(CompactMetrics));
        Changed(nameof(Preview));
    }

    public async Task CloseAsync()
    {
        SaveSettings();
        _closing = true;
        _timer.Stop();
        _timer.Tick -= OnMetrics;
        Backgrounds.PropertyChanged -= OnBackgroundChanged;
        _operationCancellation?.Cancel();
        ClearPreview();
        NotifyCommands();
        await _pending;
        ClearPreview();
        await Backgrounds.DisposeAsync();
        await _session.DisposeAsync();
        if (Capture is not null) await Capture.DisposeAsync();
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
        ActionMessage = Status; Changed(nameof(ActionMessage));
        NotifyCommands();
    }
    private void NotifyCommands()
    {
        Changed(nameof(CanSelect));
        Changed(nameof(CanChangeCapture));
        Changed(nameof(CameraState)); Changed(nameof(VirtualState));
        Changed(nameof(CanSelectProcessor));
        RefreshCommand?.Notify(); ReloadModesCommand?.Notify(); StartCommand?.Notify(); StopCommand?.Notify();
        StartVirtualCommand?.Notify(); StopVirtualCommand?.Notify();
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
