using System.IO;
using Veylo.App;
using Veylo.Core;
using Xunit;

namespace Veylo.WindowsTests;

public sealed class SettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "Veylo-settings-" + Guid.NewGuid());
    [Fact]
    public void PreferencesRoundTripAndReplaceAtomically()
    {
        var store = new SettingsStore(_directory);
        var settings = new UserSettings { CameraId = "camera", Mode = new(1920, 1080, 30000, 1001, "NV12"),
            Processor = "RVM MobileNetV3", Background = BackgroundKind.Video, VideoPath = @"C:\media\test.mp4" };
        store.Save(settings);
        Assert.Equal(settings, store.Load());
        store.Save(settings with { AutoReconnect = false });
        Assert.False(store.Load().AutoReconnect);
        Assert.False(File.Exists(Path.Combine(_directory, "settings.json.tmp")));
    }
    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("{\"Version\":999}")]
    [InlineData("{\"Blur\":999}")]
    [InlineData("{\"Background\":999}")]
    public void InvalidPreferencesFallBackWithoutOverwritingEvidence(string json)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "settings.json"), json);
        var store = new SettingsStore(_directory);
        Assert.Equal(new UserSettings(), store.Load());
        Assert.NotNull(store.Warning);
        Assert.Equal(json, File.ReadAllText(Path.Combine(_directory, "settings.json")));
    }
    [Fact]
    public void RunMarkerDetectsUncleanExitAndRejectsConcurrentWriter()
    {
        using (var run = new RunState(_directory))
        {
            Assert.False(run.PreviousRunUnclean);
            Assert.Throws<IOException>(() => new RunState(_directory));
        }
        using (var run = new RunState(_directory)) { Assert.True(run.PreviousRunUnclean); run.MarkClean(); }
        using (var run = new RunState(_directory)) Assert.False(run.PreviousRunUnclean);
    }
    [Fact]
    public void SessionLogsHaveBoundedRetention()
    {
        Directory.CreateDirectory(_directory);
        for (var i = 0; i < 15; i++) File.WriteAllText(Path.Combine(_directory, $"veylo-old-{i}.jsonl"), "{}");
        using var logs = new JsonLogProvider(_directory);
        Assert.Equal(11, Directory.GetFiles(_directory, "veylo-*.jsonl").Length);
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
