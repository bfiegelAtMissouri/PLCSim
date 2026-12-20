// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.App;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The crash log: what a report holds, the recovery copy of the project, the report of a crash that ended the
/// last run (from the folder, or in the browser from the work store), the GitHub issue address, and the stop when a
/// failure repeats.</summary>
public sealed class CrashLogTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "plcsim-crashlog-" + Guid.NewGuid().ToString("N"));
    private readonly string? previousFolder = CrashLog.Folder;
    private readonly IWorkStore? previousStore = WorkKeeping.Store;

    public CrashLogTests()
    {
        CrashLog.Folder = folder;
        CrashLog.ProjectL5x = () => "<RSLogix5000Content />";
    }

    public void Dispose()
    {
        CrashLog.Folder = previousFolder;
        CrashLog.ProjectL5x = null;
        WorkKeeping.Store = previousStore;
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
    }

    private static Exception Thrown()
    {
        try
        {
            throw new InvalidOperationException("scan failed");
        }
        catch (InvalidOperationException exception)
        {
            return exception;
        }
    }

    /// <summary>A work store in memory, standing in for the browser's local storage.</summary>
    private sealed class MemoryStore : IWorkStore
    {
        public string? Pending { get; private set; }

        public (string L5x, string FileName)? Load() => null;

        public bool Save(string l5x, string fileName) => true;

        public void KeepPendingCrash(string report) => Pending = report;

        public string? TakePendingCrash()
        {
            string? report = Pending;
            Pending = null;
            return report;
        }
    }

    [Fact]
    public void AReportHoldsTheBuildPlatformExceptionWithItsSourceAndRecentActionsAndSavesTheProject()
    {
        CrashLog.Note("run");
        CrashLog.Note("press DI 2");
        var (report, _) = CrashLog.Report(Thrown(), "while running the controller");

        Assert.NotNull(report.Path);
        Assert.Equal(report.Text, File.ReadAllText(report.Path));
        Assert.StartsWith("PLCSim crash report", report.Text);
        Assert.Contains($"Build: {CrashLog.Build}", report.Text);
        Assert.Matches("commit [0-9a-f]{12}", CrashLog.Build);
        Assert.Contains("Platform: ", report.Text);
        Assert.Contains("Thrown on: while running the controller", report.Text);
        Assert.Contains("InvalidOperationException: scan failed", report.Text);
        Assert.Contains("CrashLogTests.Thrown()", report.Text);
        Assert.Contains("press DI 2", report.Text);
        var recovery = Assert.Single(Directory.GetFiles(folder, "recovery-*.L5X"));
        Assert.Equal("<RSLogix5000Content />", File.ReadAllText(recovery));
    }

    [Fact]
    public void TheHomeFolderIsWrittenAsTildeInReports()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        CrashLog.Note($"saved {Path.Combine(home, "Lab3.L5X")}");
        var (report, _) = CrashLog.Report(Thrown(), "a test");

        Assert.Contains($"saved {Path.Combine("~", "Lab3.L5X")}", report.Text);
        Assert.DoesNotContain(home, report.Text);
    }

    [Fact]
    public void WithoutAFolderTheReportIsKeptInMemoryOnly()
    {
        CrashLog.Folder = null;
        var (report, _) = CrashLog.Report(new InvalidOperationException("no files"), "in the user interface");

        Assert.Null(report.Path);
        Assert.Contains("no files", report.Text);
        Assert.Contains("the browser keeps the project", report.Text);
    }

    [Fact]
    public void ACrashThatEndsTheAppIsShownOnceTheNextTimeItStarts()
    {
        CrashLog.Start();
        var (report, mayContinue) = CrashLog.Report(Thrown(), "a background thread (the app ends)", fatal: true);
        Assert.False(mayContinue);

        CrashLog.Start();
        Assert.Equal(report.Text, CrashLog.TakePreviousCrash()?.Text);
        Assert.Null(CrashLog.TakePreviousCrash());
        CrashLog.Start();
        Assert.Null(CrashLog.PreviousCrash);
    }

    [Fact]
    public void InTheBrowserACrashThatEndsTheAppIsKeptInTheWorkStoreForTheNextVisit()
    {
        CrashLog.Folder = null;
        var store = new MemoryStore();
        WorkKeeping.Store = store;
        CrashLog.Start();
        var (report, _) = CrashLog.Report(Thrown(), "a background thread (the app ends)", fatal: true);
        Assert.Equal(report.Text, store.Pending);

        CrashLog.Start();
        Assert.Equal(report.Text, CrashLog.TakePreviousCrash()?.Text);
        Assert.Null(store.Pending);
    }

    [Fact]
    public void AReportIsRaisedForTheUserInterface()
    {
        CrashReport? raised = null;
        void Seen(CrashReport report, bool mayContinue) => raised = report;
        CrashLog.Reported += Seen;
        try
        {
            var (report, _) = CrashLog.Report(Thrown(), "a test");
            Assert.Same(report, raised);
        }
        finally
        {
            CrashLog.Reported -= Seen;
        }
    }

    [Fact]
    public void TheIssueAddressNamesTheExceptionHoldsTheReportAndStaysShortEnoughToOpen()
    {
        for (int i = 0; CrashLog.RecentLimit > i; ++i)
        {
            CrashLog.Note($"action {i} with some words to make the line longer");
        }
        var (report, _) = CrashLog.Report(Thrown(), "a test");
        string url = CrashLog.IssueUrl(report);

        Assert.StartsWith(CrashLog.IssuesUrl + "?title=", url);
        Assert.True(CrashLog.IssueUrlLimit >= url.Length, $"{url.Length} characters");
        string decoded = Uri.UnescapeDataString(url);
        Assert.Contains("PLCSim: InvalidOperationException: scan failed", decoded);
        Assert.Contains("Build: ", decoded);
        Assert.Contains("(cut off here)", decoded);
        Assert.Contains("Report file: ", decoded);
        string problem = Uri.UnescapeDataString(CrashLog.IssueUrl(null));
        Assert.Contains("Build: ", problem);
        Assert.Contains("Platform: ", problem);
    }

    [Fact]
    public void TenReportsWithinFiveSecondsTellTheCallerToStop()
    {
        bool mayContinue = true;
        for (int i = 0; mayContinue && 10 > i; ++i)
        {
            mayContinue = CrashLog.Report(new InvalidOperationException("again"), "a test").MayContinue;
        }
        Assert.False(mayContinue);
    }
}
