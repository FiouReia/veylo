using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Veylo.AI;

internal static class BgraPacking
{
    // SIMD conversion rounds to nearest-even, matching MathF.Round, then saturates to bytes.
    public static uint Pack(Vector4 bgra)
    {
        if (Sse2.IsSupported)
        {
            var ints = Sse2.ConvertToVector128Int32(Vector128.Create(bgra.X, bgra.Y, bgra.Z, 255));
            var shorts = Sse2.PackSignedSaturate(ints, ints);
            return Sse2.PackUnsignedSaturate(shorts, shorts).AsUInt32().GetElement(0);
        }
        return (uint)Math.Clamp((int)MathF.Round(bgra.X), 0, 255) |
            ((uint)Math.Clamp((int)MathF.Round(bgra.Y), 0, 255) << 8) |
            ((uint)Math.Clamp((int)MathF.Round(bgra.Z), 0, 255) << 16) | 0xff000000;
    }
}
