namespace Volt.Gpu;

/// <summary>HLSL compute shaders, compiled at run time with the D3DCompiler that ships with Windows.</summary>
internal static class Shaders
{
    public const int Group = 256;

    /// <summary>Eight independent multiply-add chains per thread: 16 FLOP per iteration.</summary>
    public const string Fma = """
        RWStructuredBuffer<float> Out : register(u0);
        cbuffer P : register(b0) { uint Iter; float Seed; uint Pad0; uint Pad1; };
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            float a = Seed + id.x * 1e-7f, b = a * 0.5f + 0.1f, c = a * 0.25f + 0.2f, d = a * 0.125f + 0.3f;
            float e = a + 0.4f, f = b + 0.5f, g = c + 0.6f, h = d + 0.7f;
            const float m = 0.99991f, k = 0.00007f;
            [loop] for (uint i = 0; i < Iter; i++)
            {
                a = mad(a, m, k); b = mad(b, m, k); c = mad(c, m, k); d = mad(d, m, k);
                e = mad(e, m, k); f = mad(f, m, k); g = mad(g, m, k); h = mad(h, m, k);
            }
            Out[id.x] = a + b + c + d + e + f + g + h;
        }
        """;

    /// <summary>Streams one buffer into another: every byte is read once and written once.</summary>
    public const string Copy = """
        RWStructuredBuffer<uint4> Src : register(u0);
        RWStructuredBuffer<uint4> Dst : register(u1);
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID) { Dst[id.x] = Src[id.x] + uint4(1, 1, 1, 1); }
        """;

    /// <summary>Fills a buffer with a pattern derived from the element index and a per-pass seed.</summary>
    public const string Fill = """
        RWStructuredBuffer<uint> Buf : register(u0);
        cbuffer P : register(b0) { uint Seed; uint Offset; uint Pad0; uint Pad1; };
        uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID) { uint i = id.x + Offset; Buf[i] = Hash(i ^ Seed); }
        """;

    /// <summary>Checks the pattern written by <see cref="Fill"/> and counts mismatches.</summary>
    public const string Verify = """
        RWStructuredBuffer<uint> Buf : register(u0);
        RWStructuredBuffer<uint> Err : register(u1);
        cbuffer P : register(b0) { uint Seed; uint Offset; uint Pad0; uint Pad1; };
        uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            uint i = id.x + Offset;
            if (Buf[i] != Hash(i ^ Seed)) { InterlockedAdd(Err[0], 1); InterlockedMin(Err[1], i); }
        }
        """;

    /// <summary>Flips one bit, to prove that the tests notice it.</summary>
    public const string Damage = """
        RWStructuredBuffer<uint> Buf : register(u0);
        [numthreads(1, 1, 1)]
        void main() { Buf[2311] = Buf[2311] ^ 16; }
        """;

    /// <summary>Compares two float buffers bit for bit and counts differences.</summary>
    public const string Compare = """
        RWStructuredBuffer<float> A : register(u0);
        RWStructuredBuffer<float> B : register(u1);
        RWStructuredBuffer<uint> Err : register(u2);
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID) { if (asuint(A[id.x]) != asuint(B[id.x])) InterlockedAdd(Err[0], 1); }
        """;
}
