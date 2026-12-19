using System.IO;
using ClipSprite.App.Services;
using Xunit;

namespace ClipSprite.Shell.Tests;

/// <summary>
/// Task M2-4D-R2 §4: the settings-window diagnostic must never fall back to
/// a default data root (which resolved to C-drive Temp when run bare) — a
/// missing --data-root argument is a hard failure.
/// </summary>
public sealed class DiagnosticCommandsR2Tests
{
    [Fact]
    public void DiagnosticCommandRequiresDataRoot()
    {
        var scratch = Path.Combine(
            Path.GetTempPath(),
            "clipsprite-m2-4d-r2",
            "diag-cmd-" + Guid.NewGuid().ToString("N") + ".json");

        try
        {
            var exit = DiagnosticCommands.Run(
                DiagnosticCommands.SettingsWindow, scratch, argument: null);

            Assert.Equal(2, exit);
            Assert.False(File.Exists(scratch), "no output JSON is written on failure");
        }
        finally
        {
            try { Directory.Delete(Path.GetDirectoryName(scratch)!, recursive: true); } catch (IOException) { }
        }
    }
}
