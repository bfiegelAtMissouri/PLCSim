// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.App;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The crash log: what a report holds, the recovery copy of the project, and the stop when a failure
/// repeats.</summary>
public sealed class CrashLogTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "plcsim-crashlog-" + Guid.NewGuid().ToString("N"));
    private readonly string? previousFolder = CrashLog.Folder;

    public CrashLogTests()
    {
        CrashLog.Folder = folder;
        CrashLog.ProjectL5x = () => "<RSLogix5000Content />";
    }

    public void Dispose()
    {
        CrashLog.Folder = previousFolder;
        CrashLog.ProjectL5x = null;
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void AReportListsTheExceptionAndRecentActionsAndSavesTheProject()
    {
        CrashLog.Note("run");
        CrashLog.Note("press DI 2");
        var (text, path, _) = CrashLog.Report(new InvalidOperationException("scan failed"), "while running the controller");

        Assert.NotNull(path);
        Assert.Equal(text, File.ReadAllText(path));
        Assert.Contains("Thrown on: while running the controller", text);
        Assert.Contains("scan failed", text);
        Assert.Contains("press DI 2", text);
        var recovery = Assert.Single(Directory.GetFiles(folder, "recovery-*.L5X"));
        Assert.Equal("<RSLogix5000Content />", File.ReadAllText(recovery));
    }

    [Fact]
    public void WithoutAFolderTheReportIsKeptInMemoryOnly()
    {
        CrashLog.Folder = null;
        var (text, path, _) = CrashLog.Report(new InvalidOperationException("no files"), "in the user interface");

        Assert.Null(path);
        Assert.Contains("no files", text);
        Assert.Contains("the browser keeps the project", text);
    }

    [Fact]
    public void TenReportsWithinFiveSecondsTellTheCallerToStop()
    {
        bool mayContinue = true;
        for (int i = 0; mayContinue && i < 10; ++i)
        {
            mayContinue = CrashLog.Report(new InvalidOperationException("again"), "a test").MayContinue;
        }
        Assert.False(mayContinue);
    }
}
