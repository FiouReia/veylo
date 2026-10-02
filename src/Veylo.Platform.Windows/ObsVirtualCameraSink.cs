using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using Microsoft.Win32;
using Veylo.Core;

namespace Veylo.Platform.Windows;

/// <summary>OBS 32.2.2 NV12 queue protocol. Single writer; the registered OBS filter owns consumer cadence.</summary>
public sealed class ObsVirtualCameraSink : IVideoSink
{
    public const string CameraName = "Veylo Camera";
    public const string MappingName = "OBSVirtualCamVideo";
    public const string ClassId = "{A3FCE0F5-3493-419F-958A-ABA1250EC20B}";
    private readonly MemoryMappedFile _mapping;
    private readonly MemoryMappedViewAccessor _view;
    private readonly Nv12Converter _converter;
    private readonly byte[] _nv12;
    private readonly int[] _offsets = new int[3];
    private uint _sequence;
    private bool _disposed;

    public static bool IsInstalled
    {
        get
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{ClassId}\InprocServer32");
            return key?.GetValue(null) is string path && File.Exists(path);
        }
    }

    public ObsVirtualCameraSink(int width = 1280, int height = 720, string mappingName = MappingName, bool requireRegistration = true)
    {
        if (requireRegistration && !IsInstalled)
            throw new InvalidOperationException("Veylo Camera is unavailable. Run scripts/Setup-VirtualCamera.ps1, then restart the consumer.");
        _converter = new(width, height); _nv12 = new byte[_converter.Length];
        var capacity = 96; // sizeof(queue_header)=80, aligned to 32 bytes.
        for (var i = 0; i < 3; i++) { _offsets[i] = capacity; capacity = Align(capacity + 32 + _nv12.Length); }
        try { _mapping = MemoryMappedFile.CreateNew(mappingName, capacity, MemoryMappedFileAccess.ReadWrite); }
        catch (IOException error)
        { throw new InvalidOperationException("Virtual camera is busy. Stop OBS's virtual camera or another Veylo output, and retry after consumers release it.", error); }
        try
        {
            _view = _mapping.CreateViewAccessor(0, capacity, MemoryMappedFileAccess.ReadWrite);
            _view.Write(8, 1u); // Starting.
            for (var i = 0; i < 3; i++) _view.Write(12 + i * 4, (uint)_offsets[i]);
            _view.Write(28, (uint)width); _view.Write(32, (uint)height);
            _view.Write(40, 10_000_000UL / 30); // Consumer's 100ns frame interval, not new-frame throughput.
        }
        catch { _view?.Dispose(); _mapping.Dispose(); throw; }
    }
    private static int Align(int value) => (value + 31) & ~31;
    public void Write(VideoFrame frame, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _converter.Convert(frame, _nv12, token); token.ThrowIfCancellationRequested();
        var sequence = unchecked(++_sequence);
        var offset = _offsets[sequence % 3];
        _view.Write(0, sequence);
        // OBS producer timestamps are monotonic nanoseconds; the filter assigns delivery timestamps itself.
        _view.Write(offset, (ulong)(Stopwatch.GetTimestamp() * (1_000_000_000d / Stopwatch.Frequency)));
        _view.WriteArray(offset + 32, _nv12, 0, _nv12.Length);
        Thread.MemoryBarrier();
        _view.Write(4, sequence); _view.Write(8, 2u); // Publish completed slot, then Ready.
    }
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _view.Write(8, 3u); Thread.MemoryBarrier(); } // Stopping: consumers release their map handles.
        finally { _view.Dispose(); _mapping.Dispose(); }
    }
}
