using System.Numerics;

namespace Volt.Gpu;

/// <summary>
/// Answers that are known before the card is asked. Adding, multiplying, shifting and combining whole numbers of 32 bits has one right
/// result on every card that runs Direct3D 11; numbers with a fraction have not, makers may round differently, so they never stand here.
/// </summary>
internal static class KnownAnswers
{
    /// <summary>
    /// THE ONE SWITCH. So far these comparisons have run on the software adapter of Windows only, and a false alarm would make somebody
    /// replace a good card. Until real cards of several makers have confirmed them, what they alone find is a warning: the test runs on, so
    /// that the older check can confirm it, and nothing of it counts as an error anywhere. Set to true, they count like every other error.
    /// </summary>
    public const bool Proved = false;

    /// <summary>Different calculations; all other threads repeat them, so that every unit of the card gets some.</summary>
    public const int Distinct = 4096;
    public const int Rounds = 512;

    /// <summary>The same as <see cref="Shaders.Known"/>, on the processor.</summary>
    public static uint[] Integers(uint seed)
    {
        var all = new uint[Distinct];
        unchecked
        {
            for (uint n = 0; n < Distinct; n++)
            {
                uint a = n * 2654435761u + seed, b = a ^ 0x9E3779B9u, c = ~a, d = b + 0x7F4A7C15u;
                for (int i = 0; i < Rounds; i++)
                {
                    a += b * 0x2545F491u;
                    d = BitOperations.RotateLeft(d ^ a, 13);
                    c += d * 0x9E3779B1u;
                    b = BitOperations.RotateLeft(b ^ c, 7);
                    a ^= c & d;
                    d -= a | b;
                }
                all[n] = a ^ BitOperations.RotateLeft(b, 5) ^ BitOperations.RotateLeft(c, 11) ^ BitOperations.RotateLeft(d, 17);
            }
        }
        return all;
    }

    /// <summary>The pattern of the video memory, as <see cref="Shaders.Fill"/> writes it.</summary>
    public static uint Pattern(uint x)
    {
        unchecked { x ^= x >> 16; x *= 0x7feb352du; x ^= x >> 15; x *= 0x846ca68bu; x ^= x >> 16; }
        return x;
    }

    /// <summary>How many results differ from the answers, which repeat.</summary>
    public static int Wrong(ReadOnlySpan<uint> got, ReadOnlySpan<uint> answers)
    {
        int wrong = 0;
        for (int at = 0; at < got.Length; at += answers.Length)
        {
            var part = got.Slice(at, Math.Min(answers.Length, got.Length - at));
            if (part.SequenceEqual(answers[..part.Length])) continue;
            for (int i = 0; i < part.Length; i++) if (part[i] != answers[i]) wrong++;
        }
        return wrong;
    }

    /// <summary>
    /// The same calculation in different units of one card has to give the same bits, whatever its maker does with fractions. Compared with
    /// the first ones; when those are the wrong ones, nearly all differ.
    /// </summary>
    public static int Unequal(ReadOnlySpan<uint> got) => got.Length <= Distinct ? 0 : Wrong(got[Distinct..], got[..Distinct]);

    /// <summary>
    /// How much of the tested memory lay on the card itself. Windows moves what has no room into the memory of the PC, and there it says
    /// nothing about the card. Only what Windows clearly counts there is left out; when it does not tell, all of it is believed.
    /// </summary>
    /// <param name="before">What Volt had in the memory of the PC for the card before the blocks were made, and after they were filled.</param>
    public static long OnCard(long tested, long? before, long? after) => before is { } b && after is { } a && a - b >= Little ? Math.Max(0, tested - (a - b)) : tested;
    /// <summary>The ways back to the processor lie there as well.</summary>
    private const long Little = 64L << 20;
}
