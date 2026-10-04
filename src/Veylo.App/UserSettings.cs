using System.IO;
using System.Text.Json;
using Veylo.Core;

namespace Veylo.App;

public sealed record UserSettings
{
    public string? PhotoDirectory { get; init; }
    public string? VideoDirectory { get; init; }
    public int RecordingFps { get; init; } = 30;
    public bool RecordingHighQuality { get; init; } = true;
    public int Version { get; init; } = 1;
    public string? CameraId { get; init; }
    public CameraMode? Mode { get; init; }
    public string? Processor { get; init; }
    public BackgroundKind Background { get; init; }
    public uint Color { get; init; } = 0xff202020;
    public int Blur { get; init; } = 8;
    public string? ImagePath { get; init; }
    public string? VideoPath { get; init; }
    public bool AutoReconnect { get; init; } = true;
    public AppTheme Theme { get; init; } = AppTheme.System;
}

public sealed class SettingsStore(string directory)
{
    public string DirectoryPath { get; } = Path.GetFullPath(directory);
    public string? Warning { get; private set; }
    public UserSettings Load()
    {
        var path = Path.Combine(DirectoryPath, "settings.json");
        if (!File.Exists(path)) return new();
        try
        {
            if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Settings exceed 64 KiB.");
            var value = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(path))
                ?? throw new InvalidDataException("Settings are empty.");
            if (value.RecordingFps is not (15 or 30 or 60) || value.Version != 1 || !Enum.IsDefined(value.Background) || !Enum.IsDefined(value.Theme) || value.Blur is < 1 or > 20)
                throw new InvalidDataException("Settings version or values are unsupported.");
            return value;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        { Warning = "Saved preferences could not be loaded; defaults are in use. " + error.Message; return new(); }
    }
    public void Save(UserSettings settings)
    {
        Directory.CreateDirectory(DirectoryPath);
        var path = Path.Combine(DirectoryPath, "settings.json");
        var temporary = path + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            { JsonSerializer.Serialize(stream, settings); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}

/// <summary>The exclusive file handle prevents concurrent writers; leftover content records an unclean exit.</summary>
public sealed class RunState : IDisposable
{
    private readonly FileStream _stream;
    public bool PreviousRunUnclean { get; }
    public RunState(string directory)
    {
        Directory.CreateDirectory(directory);
        _stream = new FileStream(Path.Combine(directory, "session.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        PreviousRunUnclean = _stream.Length != 0;
        _stream.SetLength(0);
        _stream.WriteByte(1);
        _stream.Flush(true);
    }
    public void MarkClean() { _stream.SetLength(0); _stream.Flush(true); }
    public void Dispose() => _stream.Dispose();
}
