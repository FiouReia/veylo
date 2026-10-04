using Veylo.Core;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Veylo.AI;

/// <summary>Composes continuous alpha and predicted RGB; resizes premultiplied color, avoiding edge fringes.</summary>
public sealed class MattingCompositor
{
    private Vector4[] _composed = [], _row0 = [], _row1 = [];
    private float[] _fx = [];
    private int[] _x0 = [], _x1 = [];
    private int _sourceWidth, _targetWidth;

    public void Compose(VideoFrame frame, ReadOnlySpan<float> foreground, ReadOnlySpan<float> alpha,
        int width, int height, CancellationToken token = default, BackgroundSurface background = default, bool transparent = false)
    {
        var count = checked(width * height);
        if (width < 1 || height < 1 || alpha.Length != count || foreground.Length != checked(3 * count))
            throw new ArgumentException("Matting tensor dimensions do not match.");
        if (_composed.Length != count) _composed = new Vector4[count];
        for (var i = 0; i < count; i++)
        {
            if (i % width == 0) token.ThrowIfCancellationRequested();
            var a = Probability(alpha[i]);
            var color = new Vector4(Probability(foreground[2 * count + i]), Probability(foreground[count + i]),
                Probability(foreground[i]), 1);
            _composed[i] = color * (255 * a);
            _composed[i].W = a;
        }
        if (_sourceWidth != width || _targetWidth != frame.Width)
        {
            _sourceWidth = width; _targetWidth = frame.Width;
            _x0 = new int[frame.Width]; _x1 = new int[frame.Width]; _fx = new float[frame.Width];
            _row0 = new Vector4[frame.Width]; _row1 = new Vector4[frame.Width];
            for (var x = 0; x < frame.Width; x++)
            {
                var sx = Math.Clamp((x + .5f) * width / frame.Width - .5f, 0, width - 1);
                _x0[x] = (int)sx; _x1[x] = Math.Min((int)sx + 1, width - 1); _fx[x] = sx - (int)sx;
            }
        }
        frame.HasAlpha = transparent;
        var pixels = MemoryMarshal.Cast<byte, uint>(frame.Buffer.AsSpan(0, frame.Length));
        var row0Index = -1; var row1Index = -1;
        for (var y = 0; y < frame.Height; y++)
        {
            token.ThrowIfCancellationRequested();
            var sy = Math.Clamp((y + .5f) * height / frame.Height - .5f, 0, height - 1);
            var y0 = (int)sy; var y1 = Math.Min(y0 + 1, height - 1); var fy = sy - y0;
            if (y0 != row0Index)
            {
                if (y0 == row1Index)
                {
                    (_row0, _row1) = (_row1, _row0);
                    (row0Index, row1Index) = (row1Index, row0Index);
                }
                else { ResizeRow(y0, width, _row0); row0Index = y0; }
            }
            if (y1 != row1Index) { ResizeRow(y1, width, _row1); row1Index = y1; }
            for (var x = 0; x < frame.Width; x++)
            {
                var value = _row0[x] * (1 - fy) + _row1[x] * fy;
                pixels[y * frame.Width + x] = transparent ? PackTransparent(value)
                    : BgraPacking.Pack(value + background.At(y * frame.Width + x) * (1 - value.W));
            }
        }
    }

    private static uint PackTransparent(Vector4 value)
    {
        // Resize in premultiplied space, then convert once to canonical straight BGRA for PNG/WPF.
        var alpha = Math.Clamp(value.W, 0, 1);
        if (alpha <= 0) return 0;
        var rgb = BgraPacking.Pack(value / alpha) & 0x00ffffff;
        return rgb | ((uint)Math.Clamp((int)MathF.Round(alpha * 255), 0, 255) << 24);
    }
    private void ResizeRow(int y, int width, Vector4[] row)
    {
        var offset = y * width;
        for (var x = 0; x < row.Length; x++)
        {
            var a = _composed[offset + _x0[x]];
            row[x] = a + (_composed[offset + _x1[x]] - a) * _fx[x];
        }
    }

    private static float Probability(float value)
    {
        if (!float.IsFinite(value) || value < -.001f || value > 1.001f) throw new InvalidDataException("Invalid matting value.");
        return Math.Clamp(value, 0, 1);
    }
}
