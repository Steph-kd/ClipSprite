using ClipSprite.Spikes.M0.Visual.Cli;
using ClipSprite.Spikes.M0.Visual.Emoji;

namespace ClipSprite.Spikes.M0.Visual;

/// <summary>Prints what this machine's DirectWrite actually exposes.</summary>
/// <remarks>
/// Kept as a command rather than a throwaway snippet: the vtable numbers in
/// <see cref="DirectWriteShaper"/> are the one part of Step 4 that cannot be
/// checked by reading the code, so the evidence that they are right has to be
/// reproducible on the machine that ran the test.
/// </remarks>
internal static class DWriteDiagnostics
{
    public static int Run()
    {
        foreach (var line in DirectWriteShaper.Probe())
        {
            Console.WriteLine(line);
        }

        return 0;
    }
}
