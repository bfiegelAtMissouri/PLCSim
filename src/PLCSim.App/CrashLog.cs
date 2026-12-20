// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace PLCSim.App;

/// <summary>A crash report: the file it was saved in (null when it was not written to a file) and its text.</summary>
public sealed record CrashReport(string? Path, string Text);

/// <summary>
/// The session log and crash reports. On the desktop, each run writes a session log (its recent actions and the
/// framework's warnings) to <see cref="Folder"/>; an exception that nothing caught writes a crash report there with the
/// build and its commit, the platform, the exception with its source lines (release builds embed their debug
/// information), and the last <see cref="RecentLimit"/> actions, and saves the open project beside it as an L5X recovery
/// file. The folder keeps the newest <see cref="KeptFiles"/> files of each kind. The browser version has no folder: the
/// report is kept in memory and shown, and the project is already kept in the browser's storage
/// (<see cref="WorkKeeping"/>). A crash that ends the app is shown the next time it starts (<see cref="PreviousCrash"/>),
/// in the browser too, through the work store. The user's home folder is written as ~ in logs and reports, so a report
/// can be posted without naming the user.
/// </summary>
public static class CrashLog
{
    /// <summary>How many recent actions a crash report lists.</summary>
    public const int RecentLimit = 300;

    /// <summary>How many session logs, crash reports, and recovery files the folder keeps, each kind.</summary>
    public const int KeptFiles = 20;

    /// <summary>Where users report problems: the project's new-issue page on GitHub.</summary>
    public const string IssuesUrl = "https://github.com/bfiegelAtMissouri/PLCSim/issues/new";

    /// <summary>The longest issue address <see cref="IssueUrl"/> makes; browsers and GitHub refuse much longer ones.</summary>
    public const int IssueUrlLimit = 7000;

    /// <summary>Names the report of a crash that ended the app, until the next run shows it.</summary>
    private const string PendingFile = "pending-crash.txt";

    private static readonly object Gate = new();
    private static readonly Queue<string> Recent = new();
    private static readonly List<DateTime> ReportTimes = [];
    private static StreamWriter? session;
    private static bool catching;

    /// <summary>The folder for logs (PLCSim/logs in the user's local application data), or null in the browser,
    /// where nothing is written to files. Tests point it at a folder of their own.</summary>
    public static string? Folder { get; set; } = OperatingSystem.IsBrowser()
        ? null
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PLCSim", "logs");

    /// <summary>The session log's path, once <see cref="Start"/> has run on the desktop.</summary>
    public static string? SessionPath { get; private set; }

    /// <summary>Gives the open project as L5X text, for the recovery file; set by the main view.</summary>
    public static Func<string?>? ProjectL5x { get; set; }

    /// <summary>The report of a crash that ended the previous run, or null.</summary>
    public static CrashReport? PreviousCrash { get; private set; }

    /// <summary>Raised after a crash report is written, with the report and whether the app goes on. It can be raised
    /// on any thread.</summary>
    public static event Action<CrashReport, bool>? Reported;

    /// <summary>The build: the version (the date and time it was built) and the commit it was built from.</summary>
    public static string Build
    {
        get
        {
            var assembly = typeof(CrashLog).Assembly;
            string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";
            string? commit = assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(attribute => "SourceRevision" == attribute.Key)?.Value;
            return string.IsNullOrEmpty(commit) ? version : $"{version}, commit {commit[..Math.Min(12, commit.Length)]}";
        }
    }

    /// <summary>The operating system, processor, and .NET version.</summary>
    public static string Platform =>
        $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture}), .NET {Environment.Version}";

    /// <summary>Gives <see cref="PreviousCrash"/> once, so it is shown once.</summary>
    public static CrashReport? TakePreviousCrash()
    {
        var report = PreviousCrash;
        PreviousCrash = null;
        return report;
    }

    /// <summary>
    /// Opens the session log, reads the report of a crash that ended the last run (from the folder, or in the browser
    /// from the work store, which the host must set first), and catches exceptions that no code catches, on any thread.
    /// </summary>
    public static void Start()
    {
        PreviousCrash = null;
        if (null != Folder)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                Prune("session-*.log");
                Prune("crash-*.txt");
                Prune("recovery-*.L5X");
                string pending = Path.Combine(Folder, PendingFile);
                if (File.Exists(pending))
                {
                    string reportPath = File.ReadAllText(pending).Trim();
                    File.Delete(pending);
                    if (File.Exists(reportPath))
                    {
                        PreviousCrash = new CrashReport(reportPath, File.ReadAllText(reportPath));
                    }
                }
                SessionPath = Path.Combine(Folder, $"session-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                session = new StreamWriter(SessionPath, false, Encoding.UTF8) { AutoFlush = true };
                session.WriteLine($"PLCSim {Build} on {Platform}");
                // The framework logs its warnings to Trace (LogToTrace); they go to the session log too.
                Trace.Listeners.Add(new TextWriterTraceListener(session));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                session = null;
                SessionPath = null;
            }
        }
        else if (WorkKeeping.Store?.TakePendingCrash() is { Length: > 0 } text)
        {
            PreviousCrash = new CrashReport(null, text);
        }
        if (!catching)
        {
            catching = true;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }
    }

    private static void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            Report(exception, "a background thread (the app ends)", fatal: true);
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        Report(e.Exception, "a task nobody waited for");
        e.SetObserved();
    }

    /// <summary>Records an action in the session log and the list a crash report shows.</summary>
    public static void Note(string action)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {Anonymize(action)}";
        lock (Gate)
        {
            Recent.Enqueue(line);
            while (RecentLimit < Recent.Count)
            {
                Recent.Dequeue();
            }
            try
            {
                session?.WriteLine(line);
            }
            catch (Exception exception) when (exception is IOException or ObjectDisposedException)
            {
                session = null;
            }
        }
    }

    /// <summary>
    /// Writes a crash report for an exception and saves the project beside it. <paramref name="fatal"/>: the app ends.
    /// When the app ends (fatal, or a failure that repeats), the next run shows the report. Returns the report and
    /// whether the caller may go on: false once ten reports have come within five seconds, which means the same
    /// failure is repeating.
    /// </summary>
    public static (CrashReport Report, bool MayContinue) Report(Exception exception, string where, bool fatal = false)
    {
        string stamp = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}";
        bool mayContinue;
        string[] recent;
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            ReportTimes.Add(now);
            ReportTimes.RemoveAll(time => TimeSpan.FromSeconds(5) < now - time);
            mayContinue = !fatal && 10 > ReportTimes.Count;
            recent = [.. Recent];
        }
        string recovery = "(the browser keeps the project)";
        if (null != Folder)
        {
            try
            {
                if (ProjectL5x?.Invoke() is { } l5x)
                {
                    Directory.CreateDirectory(Folder);
                    recovery = Path.Combine(Folder, $"recovery-{stamp}.L5X");
                    File.WriteAllText(recovery, l5x);
                }
                else
                {
                    recovery = "(no project open)";
                }
            }
            catch (Exception saveFailure)
            {
                recovery = $"(not saved: {saveFailure.GetType().Name}: {saveFailure.Message})";
            }
        }
        var builder = new StringBuilder();
        builder.AppendLine($"PLCSim crash report, {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
        builder.AppendLine($"Build: {Build}");
        builder.AppendLine($"Platform: {Platform}");
        builder.AppendLine($"Thrown on: {where}");
        builder.AppendLine($"Project saved as: {recovery}");
        builder.AppendLine();
        builder.AppendLine(exception.ToString());
        builder.AppendLine();
        builder.AppendLine($"The last {recent.Length} actions, oldest first:");
        foreach (string line in recent)
        {
            builder.AppendLine(line);
        }
        string text = Anonymize(builder.ToString());
        string? path = null;
        if (null != Folder)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                path = Path.Combine(Folder, $"crash-{stamp}.txt");
                File.WriteAllText(path, text);
                // The app ends after this report, so the next run shows it.
                if (!mayContinue)
                {
                    File.WriteAllText(Path.Combine(Folder, PendingFile), path);
                }
            }
            catch (Exception writeFailure) when (writeFailure is IOException or UnauthorizedAccessException)
            {
                path = null;
            }
        }
        else if (!mayContinue)
        {
            try
            {
                WorkKeeping.Store?.KeepPendingCrash(text);
            }
            catch (Exception)
            {
                // The report is still shown now; only the next visit's copy is lost.
            }
        }
        Note($"CRASH on {where}: {exception.GetType().Name}: {exception.Message} (report {path ?? "not written to a file"})");
        var report = new CrashReport(path, text);
        try
        {
            Reported?.Invoke(report, mayContinue);
        }
        catch (Exception)
        {
            // A failure while telling the user must not hide the report already written.
        }
        return (report, mayContinue);
    }

    /// <summary>Writes the user's home folder as ~, so a report or log line does not carry the user's name.</summary>
    public static string Anonymize(string text)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return 3 < home.Length ? text.Replace(home, "~", StringComparison.OrdinalIgnoreCase) : text;
    }

    /// <summary>
    /// The address of a new GitHub issue for a report, or for a problem the user reports when <paramref name="report"/>
    /// is null. The issue holds the build, the platform, and as much of the report as fits in an address; the rest of
    /// it is in the report file (or on the clipboard), and the issue asks for it.
    /// </summary>
    public static string IssueUrl(CrashReport? report)
    {
        string title = "PLCSim: " + (null == report ? "" : FirstExceptionLine(report.Text));
        string intro = "**What were you doing when it happened?**\n\n\n\n" +
            (null == report
                ? $"Build: {Build}\nPlatform: {Platform}\n"
                : "The report (PLCSim copied the whole report to the clipboard; if it is cut off below, paste it here or "
                  + "attach the file named under it):\n\n");
        string tail = null == report ? "" : $"\n```\n\nReport file: {report.Path ?? "(not saved to a file)"}\n";
        string Url(string body) => $"{IssuesUrl}?title={Uri.EscapeDataString(title)}&body={Uri.EscapeDataString(body)}";
        if (null == report)
        {
            return Url(intro);
        }
        // Keep as many lines of the report as fit, at whole lines.
        string[] lines = report.Text.Replace("\r", "").Split('\n');
        int count = lines.Length;
        string url = Url(intro + "```\n" + string.Join('\n', lines) + tail);
        while (IssueUrlLimit < url.Length && 1 < count)
        {
            count = count * 3 / 4;
            url = Url(intro + "```\n" + string.Join('\n', lines[..count]) + "\n(cut off here)" + tail);
        }
        return url;
    }

    /// <summary>"InvalidOperationException: the message", from a report's text.</summary>
    private static string FirstExceptionLine(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        int blank = Array.IndexOf(lines, "");
        string line = 0 <= blank && blank + 1 < lines.Length ? lines[blank + 1] : "crash";
        line = line.Replace("System.", "");
        return 120 < line.Length ? line[..117] + "..." : line;
    }

    /// <summary>Opens the log folder in the platform's file browser (desktop only).</summary>
    public static void OpenFolder()
    {
        if (null == Folder)
        {
            return;
        }
        Directory.CreateDirectory(Folder);
        string program = OperatingSystem.IsWindows() ? "explorer.exe" : OperatingSystem.IsMacOS() ? "open" : "xdg-open";
        Process.Start(new ProcessStartInfo(program, $"\"{Folder}\"") { UseShellExecute = false });
    }

    /// <summary>Deletes the oldest files matching a pattern beyond <see cref="KeptFiles"/>.</summary>
    private static void Prune(string pattern)
    {
        foreach (var old in new DirectoryInfo(Folder!).GetFiles(pattern).OrderByDescending(file => file.LastWriteTimeUtc)
                     .Skip(KeptFiles))
        {
            try
            {
                old.Delete();
            }
            catch (IOException)
            {
                // A file in use stays until a later run.
            }
        }
    }
}
