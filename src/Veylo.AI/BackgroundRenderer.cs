using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;
using Veylo.Core;

namespace Veylo.AI;

public readonly ref struct BackgroundSurface(ReadOnlySpan<uint> pixels, uint color = 0xff202020)
{
    private readonly ReadOnlySpan<uint> _pixels = pixels;
    private readonly uint _color = color;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public Vector4 At(int index)
    {
        var p = _pixels.IsEmpty ? (_color == 0 ? 0xff202020 : _color) : _pixels[index];
        return new Vector4(p & 255, (p >> 8) & 255, (p >> 16) & 255, 255);
    }
}

/// <summary>Worker-owned reusable storage. Camera pixels are read before composition overwrites them.</summary>
public sealed class BackgroundRenderer
{
    private uint[] _source = [], _output = [], _small = [], _scratch = [];
    private BackgroundFrames? _cachedSource;
    private long _cachedVersion;
    private int _cachedWidth, _cachedHeight;
    private readonly BgraResizer _downsample = new(), _resize = new();
    public BackgroundSurface Render(VideoFrame frame, BackgroundSelection selection, CancellationToken token)
    {
        if (selection.Kind is BackgroundKind.Solid or BackgroundKind.Transparent) return new([], selection.Color | 0xff000000);
        ResizeStorage(ref _output, frame.Width * frame.Height);
        if (selection.Kind == BackgroundKind.Blur)
        {
            _cachedSource = null;
            var scale = Math.Min(1f, 320f / Math.Max(frame.Width, frame.Height));
            var w = Math.Max(1, (int)(frame.Width * scale));
            var h = Math.Max(1, (int)(frame.Height * scale));
            ResizeStorage(ref _small, w * h); ResizeStorage(ref _scratch, w * h);
            _downsample.Resample(MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length)), frame.Width, frame.Height, _small, w, h, token);
            var radius = Math.Clamp(selection.BlurRadius, 1, 20);
            Box(_small, _scratch, w, h, radius, false, token);
            Box(_scratch, _small, w, h, radius, true, token);
            _resize.Resample(_small, w, h, _output, frame.Width, frame.Height, token);
        }
        else
        {
            var source = selection.Frames;
            if (source is null) return new([], selection.Color | 0xff000000);
            var version = source.Version;
            if (ReferenceEquals(source, _cachedSource) && version == _cachedVersion && frame.Width == _cachedWidth && frame.Height == _cachedHeight)
                return new(_output);
            ResizeStorage(ref _source, checked(source.Width * source.Height));
            if (!source.Copy(MemoryMarshal.AsBytes(_source.AsSpan()))) return new([], selection.Color | 0xff000000);
            _resize.Resample(_source, source.Width, source.Height, _output, frame.Width, frame.Height, token);
            _cachedSource = source; _cachedVersion = version; _cachedWidth = frame.Width; _cachedHeight = frame.Height;
        }
        return new(_output);
    }
    private static void ResizeStorage(ref uint[] array, int count)
    { if (array.Length != count) array = new uint[count]; }

    private static Vector4 Color(uint p) => new(p & 255, (p >> 8) & 255, (p >> 16) & 255, 255);

    private static void Box(uint[] source, uint[] target, int w, int h, int radius, bool vertical, CancellationToken token)
    {
        var lines = vertical ? w : h; var length = vertical ? h : w;
        var step = vertical ? w : 1;
        for (var line = 0; line < lines; line++)
        {
            token.ThrowIfCancellationRequested();
            var start = vertical ? line : line * w;
            var sum = Vector4.Zero;
            for (var k = -radius; k <= radius; k++) sum += Color(source[start + Math.Clamp(k, 0, length - 1) * step]);
            for (var i = 0; i < length; i++)
            {
                target[start + i * step] = BgraPacking.Pack(sum / (2 * radius + 1));
                sum += Color(source[start + Math.Clamp(i + radius + 1, 0, length - 1) * step])
                     - Color(source[start + Math.Clamp(i - radius, 0, length - 1) * step]);
            }
        }
    }

    private sealed class BgraResizer
    {
        private int _sw, _sh, _tw, _th;
        private int[] _x0 = [], _x1 = [];
        private float[] _fx = [];
        private Vector4[] _row0 = [], _row1 = [];
        public void Resample(ReadOnlySpan<uint> source, int sw, int sh, Span<uint> target, int tw, int th, CancellationToken token)
        {
            var scale = Math.Max((float)tw / sw, (float)th / sh);
            var left = (sw - tw / scale) * .5f; var top = (sh - th / scale) * .5f;
            if (_sw != sw || _sh != sh || _tw != tw || _th != th)
            {
                _sw = sw; _sh = sh; _tw = tw; _th = th;
                _x0 = new int[tw]; _x1 = new int[tw]; _fx = new float[tw];
                _row0 = new Vector4[tw]; _row1 = new Vector4[tw];
                for (var x = 0; x < tw; x++)
                {
                    var sx = Math.Clamp(left + (x + .5f) / scale - .5f, 0, sw - 1);
                    _x0[x] = (int)sx; _x1[x] = Math.Min((int)sx + 1, sw - 1); _fx[x] = sx - (int)sx;
                }
            }
            var index0 = -1; var index1 = -1;
            for (var y = 0; y < th; y++)
            {
                token.ThrowIfCancellationRequested();
                var sy = Math.Clamp(top + (y + .5f) / scale - .5f, 0, sh - 1);
                var y0 = (int)sy; var y1 = Math.Min(y0 + 1, sh - 1); var fy = sy - y0;
                if (y0 != index0)
                {
                    if (y0 == index1) { (_row0, _row1) = (_row1, _row0); (index0, index1) = (index1, index0); }
                    else { Row(source, y0, _row0); index0 = y0; }
                }
                if (y1 != index1) { Row(source, y1, _row1); index1 = y1; }
                for (var x = 0; x < tw; x++)
                {
                    target[y * tw + x] = BgraPacking.Pack(_row0[x] * (1 - fy) + _row1[x] * fy);
                }
            }
        }
        private void Row(ReadOnlySpan<uint> source, int y, Vector4[] row)
        {
            for (var x = 0; x < row.Length; x++)
                row[x] = Vector4.Lerp(Color(source[y * _sw + _x0[x]]), Color(source[y * _sw + _x1[x]]), _fx[x]);
        }
    }
}
