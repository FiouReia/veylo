using System.IO.MemoryMappedFiles;
using Veylo.Core;
using Veylo.Platform.Windows;
using Xunit;

namespace Veylo.WindowsTests;

public sealed class VirtualCameraTests
{
    [Theory]
    [InlineData(0, 0, 0, 16, 128, 128)]
    [InlineData(255, 255, 255, 235, 128, 128)]
    [InlineData(0, 0, 255, 82, 90, 240)]
    [InlineData(255, 0, 0, 41, 240, 110)]
    public void Nv12HasExpectedLimitedRangeColors(byte b, byte g, byte r, byte y, byte u, byte v)
    {
        using var frame = new VideoFrame(2, 2, 0);
        for (var i = 0; i < 16; i += 4) { frame.Buffer[i] = b; frame.Buffer[i + 1] = g; frame.Buffer[i + 2] = r; frame.Buffer[i + 3] = 255; }
        var output = new byte[6]; new Nv12Converter(2, 2).Convert(frame, output, default);
        Assert.Equal(new[] { y, y, y, y, u, v }, output);
    }
    [Theory]
    [InlineData(0)]
    [InlineData(128)]
    [InlineData(255)]
    public void AlphaVirtualOutputMatchesRecordedOpaqueFallback(byte alpha)
    {
        using var transparent = new VideoFrame(2, 2, 0) { HasAlpha = true };
        for (var i = 0; i < 16; i += 4)
        { transparent.Buffer[i] = 220; transparent.Buffer[i + 1] = 60; transparent.Buffer[i + 2] = 150; transparent.Buffer[i + 3] = alpha; }
        using var flat = transparent.Clone(); flat.Flatten();
        var converter = new Nv12Converter(2, 2);
        var actual = new byte[6]; var expected = new byte[6];
        converter.Convert(transparent, actual, default);
        converter.Convert(flat, expected, default);
        Assert.Equal(expected, actual);
        Assert.True(transparent.HasAlpha);
    }
    [Fact]
    public void QueuePublishesCompleteNv12AndRejectsOtherWriter()
    {
        var name = "Veylo.Test." + Guid.NewGuid();
        var sink = new ObsVirtualCameraSink(2, 2, name, false);
        using var map = MemoryMappedFile.OpenExisting(name); using var view = map.CreateViewAccessor();
        Assert.Equal(1u, view.ReadUInt32(8)); Assert.Equal(2u, view.ReadUInt32(28)); Assert.Equal(333333UL, view.ReadUInt64(40));
        Assert.Throws<InvalidOperationException>(() => new ObsVirtualCameraSink(2, 2, name, false));
        using var frame = new VideoFrame(2, 2, 0); frame.Buffer.AsSpan(0, frame.Length).Clear();
        sink.Write(frame, default);
        Assert.Equal(2u, view.ReadUInt32(8)); Assert.Equal(1u, view.ReadUInt32(4));
        var offset = view.ReadUInt32(16); var bytes = new byte[6]; view.ReadArray(offset + 32, bytes, 0, 6);
        Assert.Equal(new byte[] { 16, 16, 16, 16, 128, 128 }, bytes);
        Assert.True(view.ReadUInt64(offset) > 0);
        sink.Dispose(); Assert.Equal(3u, view.ReadUInt32(8));
    }
    [Fact]
    public void ResizeAndCancellationRespectBounds()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Nv12Converter(3, 2));
        using var frame = new VideoFrame(1, 1, 0); frame.Buffer.AsSpan(0, 4).Fill(255);
        var converter = new Nv12Converter(8, 4); var result = new byte[converter.Length];
        converter.Convert(frame, result, default);
        Assert.All(result[..32], value => Assert.Equal(235, value));
        Assert.All(result[32..], value => Assert.Equal(128, value));
        Assert.Throws<OperationCanceledException>(() => converter.Convert(frame, result, new CancellationToken(true)));
    }
}
