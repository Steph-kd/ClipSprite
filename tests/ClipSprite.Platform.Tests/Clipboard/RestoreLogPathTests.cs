using System.IO;
using Xunit;

namespace ClipSprite.Platform.Tests.Clipboard;

/// <summary>
/// F-1 regression: the restore-log fixture must never write into
/// <c>artifacts\audits\</c>. That tree holds frozen evidence from earlier
/// tasks; appending to it (or truncating it afterwards) is an evidence-hygiene
/// defect, so the default belongs to the current run's scratch area and any
/// explicit request for an audit path is redirected.
/// </summary>
public sealed class RestoreLogPathTests
{
    [Fact]
    public void DefaultPath_Lives_In_Scratch_Not_In_Audit_Evidence()
    {
        var defaultPath = RestoreLog.DefaultPath.Split('\\');

        Assert.DoesNotContain("audits", defaultPath, StringComparer.OrdinalIgnoreCase);
        Assert.Contains("tmp", defaultPath, StringComparer.OrdinalIgnoreCase);
        Assert.EndsWith("clipboard-restore.log", defaultPath[^1], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Explicit_Audit_Path_Is_Redirected_To_The_Run_Log()
    {
        var requested = Path.Combine(
            RepositoryRoot(), "artifacts", "audits", "task-m1-0", "logs", "clipboard-restore.log");

        var target = RestoreLog.ResolveTarget(requested);

        Assert.Equal(RestoreLog.DefaultPath, target);
        Assert.NotEqual(Path.GetFullPath(requested), target);
    }

    [Fact]
    public void Explicit_Scratch_Path_Is_Honoured()
    {
        var requested = Path.Combine(
            RepositoryRoot(), "artifacts", "tmp", "task-m1-1R", "an-explicit-name.log");

        Assert.Equal(Path.GetFullPath(requested), RestoreLog.ResolveTarget(requested));
    }

    [Fact]
    public void Writing_To_An_Audit_Path_Creates_No_File_There()
    {
        var probeDirectory = Path.Combine(
            RepositoryRoot(), "artifacts", "audits", "task-m1-1R-redirect-probe", "logs");
        var probe = Path.Combine(probeDirectory, "clipboard-restore.log");

        RestoreLog.Write(probe, nameof(Writing_To_An_Audit_Path_Creates_No_File_There), "redirect-probe");

        Assert.False(File.Exists(probe));
        Assert.False(Directory.Exists(probeDirectory));
        Assert.True(File.Exists(RestoreLog.DefaultPath));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ClipSprite.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found from " + AppContext.BaseDirectory);
    }
}
