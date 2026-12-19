using ClipSprite.Core.Supervision;

namespace ClipSprite.Supervisor;

/// <summary>Standalone supervisor entry point delegating to <see cref="SupervisorHost"/>.</summary>
internal static class Program
{
    private static int Main(string[] args) => SupervisorHost.Run(args);
}
