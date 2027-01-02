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

    /// <summary>
    /// Load of the stability test: the chaotic map x = 3.99 x (1 - x) in eight chains. An error doubles with every step
    /// instead of being rounded away, and an exclusive-or over all intermediate values keeps the few that vanish at once.
    /// </summary>
    public const string Chaos = """
        RWStructuredBuffer<uint> Out : register(u0);
        cbuffer P : register(b0) { uint Iter; float Seed; uint Pad0; uint Pad1; };
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            float s = Seed * 0.5f + (id.x & 0xFFFF) * 1e-5f * 0.5f + (id.x >> 16) * 1e-3f;
            precise float4 x = float4(s + 0.05f, s + 0.13f, s + 0.21f, s + 0.29f), y = float4(s + 0.07f, s + 0.17f, s + 0.23f, s + 0.31f);
            uint4 trace = 0;
            [loop] for (uint i = 0; i < Iter; i++)
            {
                precise float4 p = x * 3.99f, q = y * 3.99f;
                x = mad(-p, x, p); y = mad(-q, y, q);
                /*damage*/
                trace ^= asuint(x) ^ (asuint(y) << 1 | asuint(y) >> 31);
            }
            trace ^= asuint(x) * 3 ^ asuint(y) * 5;
            Out[id.x] = trace.x ^ (trace.y << 7 | trace.y >> 25) ^ (trace.z << 14 | trace.z >> 18) ^ (trace.w << 21 | trace.w >> 11);
        }
        """;

    /// <summary>Whole numbers only: see <see cref="KnownAnswers.Integers"/>, which has to do exactly the same.</summary>
    public const string Known = """
        RWStructuredBuffer<uint> Out : register(u0);
        cbuffer P : register(b0) { uint Rounds; uint Seed; uint Pad0; uint Pad1; };
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID)
        {
            uint a = (id.x & 4095u) * 2654435761u + Seed, b = a ^ 0x9E3779B9u, c = ~a, d = b + 0x7F4A7C15u;
            [loop] for (uint i = 0; i < Rounds; i++)
            {
                a += b * 0x2545F491u;
                d ^= a; d = d << 13 | d >> 19;
                /*damage*/
                c += d * 0x9E3779B1u;
                b ^= c; b = b << 7 | b >> 25;
                a ^= c & d;
                d -= a | b;
            }
            Out[id.x] = a ^ (b << 5 | b >> 27) ^ (c << 11 | c >> 21) ^ (d << 17 | d >> 15);
        }
        """;
    /// <summary>Wrong everywhere, and wrong in one unit of 32 only, each from the first time on.</summary>
    public static readonly string KnownDamaged = Known.Replace("/*damage*/", "if (i == 100) a ^= 1;", StringComparison.Ordinal), KnownUnit = Known.Replace("/*damage*/", "if (i == 100 && (id.x >> 8) % 32 == 5) a ^= 1;", StringComparison.Ordinal);

    /// <summary>The load once more, but every 4096 threads calculate the same as the 4096 before.</summary>
    public static readonly string Twins = Chaos.Replace("(id.x & 0xFFFF)", "(id.x & 0xFFF)", StringComparison.Ordinal).Replace(" + (id.x >> 16) * 1e-3f", "", StringComparison.Ordinal);
    /// <summary>One unit of 32 is wrong in the same way every time: a card that is only compared with its own first pass hides it.</summary>
    private const string OneUnit = "if (i == 1000 && (id.x >> 8) % 32 == 5) x.y = asfloat(asuint(x.y) ^ 1);";
    public static readonly string ChaosUnit = Chaos.Replace("/*damage*/", OneUnit, StringComparison.Ordinal), TwinsUnit = Twins.Replace("/*damage*/", OneUnit, StringComparison.Ordinal);

    /// <summary>The lowest bit of one value flips once in the middle of the work, to prove that the test notices it.</summary>
    public static readonly string ChaosDamaged = Chaos.Replace("/*damage*/", "if (i == 1000 && id.x == 77) x.y = asfloat(asuint(x.y) ^ 1);", StringComparison.Ordinal);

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

    /// <summary>Checks the pattern written by <see cref="Fill"/>: mismatches, the first of them, and the number of words looked at.</summary>
    public const string Verify = """
        RWStructuredBuffer<uint> Buf : register(u0);
        RWStructuredBuffer<uint> Err : register(u1);
        cbuffer P : register(b0) { uint Seed; uint Offset; uint Pad0; uint Pad1; };
        uint Hash(uint x) { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; return x; }
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID, uint inGroup : SV_GroupIndex)
        {
            uint i = id.x + Offset;
            if (inGroup == 0) InterlockedAdd(Err[2], 256);
            if (Buf[i] != Hash(i ^ Seed)) { InterlockedAdd(Err[0], 1); InterlockedMin(Err[1], i); }
        }
        """;

    /// <summary>Flips one bit, to prove that the tests notice it.</summary>
    public const string Damage = """
        RWStructuredBuffer<uint> Buf : register(u0);
        [numthreads(1, 1, 1)]
        void main() { Buf[2311] = Buf[2311] ^ 16; }
        """;

    /// <summary>Compares two buffers bit for bit: differences and the number of words looked at.</summary>
    public const string Compare = """
        RWStructuredBuffer<uint> A : register(u0);
        RWStructuredBuffer<uint> B : register(u1);
        RWStructuredBuffer<uint> Err : register(u2);
        [numthreads(256, 1, 1)]
        void main(uint3 id : SV_DispatchThreadID, uint inGroup : SV_GroupIndex)
        {
            if (inGroup == 0) InterlockedAdd(Err[2], 256);
            if (A[id.x] != B[id.x]) InterlockedAdd(Err[0], 1);
        }
        """;
}
