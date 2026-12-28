using System.Runtime.Intrinsics.X86;
using Volt.Bench;
using Xunit.Abstractions;

namespace Volt.Tests;

/// <summary>A PC restarted at once whenever x264 used 512-bit instructions, and had passed every stability test before.</summary>
public class WideKernelTests(ITestOutputHelper output)
{
    [Fact]
    public void Wide_instructions_give_exactly_the_same_as_narrow_ones()
    {
        output.WriteLine($"AVX-512 here: {Avx512F.IsSupported}, FMA {Fma.IsSupported}");
        if (!Kernels.HasWide) return; // proven on the servers, whose processors have them
        for (int seed = 0; seed < 12; seed++)
        {
            double[] a = Kernels.ChaosStart(seed), b = Kernels.ChaosStart(seed + 1), low = Kernels.ChaosStart(seed), high = Kernels.ChaosStart(seed + 1);
            Kernels.Chaos(a, 20_000);
            Kernels.Chaos(b, 20_000);
            Kernels.ChaosWide(low, high, 20_000);
            Assert.Equal(a, low);
            Assert.Equal(b, high);
        }
    }
}
