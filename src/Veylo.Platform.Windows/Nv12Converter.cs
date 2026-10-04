using Veylo.Core;

namespace Veylo.Platform.Windows;

/// <summary>Top-down BGRA to limited-range BT.601 NV12, bilinear center crop and 2x2 chroma averaging.</summary>
public sealed class Nv12Converter
{
    public int Width { get; }
    public int Height { get; }
    public int Length => Width * Height * 3 / 2;
    private readonly int[] _x0, _x1, _fx;
    private int _sourceWidth, _sourceHeight;
    private float _scale, _top;
    public Nv12Converter(int width, int height)
    {
        if (width < 2 || height < 2 || width > 1920 || height > 1080 || (width | height) % 2 != 0)
            throw new ArgumentOutOfRangeException(nameof(width), "NV12 output requires even dimensions up to 1920x1080.");
        Width = width; Height = height; _x0 = new int[width]; _x1 = new int[width]; _fx = new int[width];
    }
    public void Convert(VideoFrame frame, Span<byte> target, CancellationToken token)
    {
        if (target.Length != Length) throw new ArgumentException("NV12 buffer size does not match output.");
        if (_sourceWidth != frame.Width || _sourceHeight != frame.Height)
        {
            _sourceWidth = frame.Width; _sourceHeight = frame.Height;
            _scale = Math.Max((float)Width / frame.Width, (float)Height / frame.Height);
            var left = (frame.Width - Width / _scale) * .5f;
            _top = (frame.Height - Height / _scale) * .5f;
            for (var x = 0; x < Width; x++)
            {
                var sx = Math.Clamp(left + (x + .5f) / _scale - .5f, 0, frame.Width - 1);
                _x0[x] = (int)sx * 4; _x1[x] = Math.Min((int)sx + 1, frame.Width - 1) * 4;
                _fx[x] = (int)((sx - (int)sx) * 256);
            }
        }
        var pixels = frame.Buffer;
        for (var y = 0; y < Height; y += 2)
        {
            token.ThrowIfCancellationRequested();
            for (var x = 0; x < Width; x += 2)
            {
                int sumR = 0, sumG = 0, sumB = 0;
                for (var dy = 0; dy < 2; dy++)
                {
                    var sy = Math.Clamp(_top + (y + dy + .5f) / _scale - .5f, 0, frame.Height - 1);
                    var y0 = (int)sy * frame.Stride; var y1 = Math.Min((int)sy + 1, frame.Height - 1) * frame.Stride;
                    var fy = (int)((sy - (int)sy) * 256);
                    for (var dx = 0; dx < 2; dx++)
                    {
                        var px = x + dx;
                        var b = Sample(pixels, frame.HasAlpha, px, y0, y1, fy, 0);
                        var g = Sample(pixels, frame.HasAlpha, px, y0, y1, fy, 1);
                        var r = Sample(pixels, frame.HasAlpha, px, y0, y1, fy, 2);
                        target[(y + dy) * Width + px] = (byte)(((66 * r + 129 * g + 25 * b + 128) >> 8) + 16);
                        sumR += r; sumG += g; sumB += b;
                    }
                }
                var ar = (sumR + 2) / 4; var ag = (sumG + 2) / 4; var ab = (sumB + 2) / 4;
                var uv = Width * Height + y / 2 * Width + x;
                target[uv] = (byte)(((-38 * ar - 74 * ag + 112 * ab + 128) >> 8) + 128);
                target[uv + 1] = (byte)(((112 * ar - 94 * ag - 18 * ab + 128) >> 8) + 128);
            }
        }
    }
    private static int Opaque(byte[] pixels, int index, int channel, bool alpha)
    {
        if (!alpha) return pixels[index];
        var a = pixels[index - channel + 3];
        return (pixels[index] * a + 32 * (255 - a) + 127) / 255;
    }
    private int Sample(byte[] source, bool alpha, int x, int y0, int y1, int fy, int channel)
    {
        var fx = _fx[x]; var x0 = _x0[x] + channel; var x1 = _x1[x] + channel;
        var a = Opaque(source, y0 + x0, channel, alpha) * (256 - fx) + Opaque(source, y0 + x1, channel, alpha) * fx;
        var b = Opaque(source, y1 + x0, channel, alpha) * (256 - fx) + Opaque(source, y1 + x1, channel, alpha) * fx;
        return (a * (256 - fy) + b * fy + 32768) >> 16;
    }
}
