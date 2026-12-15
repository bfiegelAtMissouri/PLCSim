// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;

namespace PLCSim.App;

/// <summary>
/// The session log and crash reports. On the desktop, each run writes a session log (its recent actions and the
/// framework's warnings) to <see cref="Folder"/>; an exception that nothing caught writes a crash report there with the
/// exception, the last <see cref="RecentLimit"/> actions, and the version and platform, and saves the open project
/// beside it as an L5X recovery file. The folder keeps the newest <see cref="KeptFiles"/> files of each kind. The
/// browser version has no folder: the report is kept in memory and shown, and the project is already kept in the
/// browser's storage (<see cref="WorkKeeping"/>).
/// </summary>
public static class CrashLog
{
    /// <summary>How many recent actions a crash report lists.</summary>
    public const int RecentLimit = 300;

    /// <summary>How many session logs, crash reports, and recovery files the folder keeps, each kind.</summary>
    public const int KeptFiles = 20;

    private static readonly object Gate = new();
    private static readonly Queue<string> Recent = new();
    private static readonly List<DateTime> ReportTimes = [];
    private static StreamWriter? session;

    /// <summary>The folder for logs (PLCSim/logs in the user's local application data), or null in the browser,
    /// where nothing is written to files. Tests point it at a folder of their own.</summary>
    public static string? Folder { get; set; } = OperatingSystem.IsBrowser()
        ? null
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PLCSim", "logs");

    /// <summary>The session log's path, once <see cref="Start"/> has run on the desktop.</summary>
    public static string? SessionPath { get; private set; }

    /// <summary>Gives the open project as L5X text, for the recovery file; set by the main view.</summary>
    public static Func<string?>? ProjectL5x { get; set; }

    /// <summary>The version the app reports.</summary>
    public static string Version => Assembly.GetExecutingAssembly()
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "";

    /// <summary>Opens the session log and catches exceptions that no code catches, on any thread.</summary>
    public static void Start()
    {
        if (null != Folder)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                Prune("session-*.log");
                Prune("crash-*.txt");
                Prune("recovery-*.L5X");
                SessionPath = Path.Combine(Folder, $"session-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                session = new StreamWriter(SessionPath, false, Encoding.UTF8) { AutoFlush = true };
                session.WriteLine($"PLCSim {Version} on {Platform}");
                // The framework logs its warnings to Trace (LogToTrace); they go to the session log too.
                Trace.Listeners.Add(new TextWriterTraceListener(session));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                session = null;
                SessionPath = null;
            }
        }
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                Report(exception, "a background thread (the app ends)");
            }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Report(e.Exception, "a task nobody waited for");
            e.SetObserved();
        };
    }

    /// <summary>Records an action in the session log and the list a crash report shows.</summary>
    public static void Note(string action)
    {
        string line = $"{DateTime.Now:HH:mm:ss.fff} {action}";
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
    /// Writes a crash report for an exception and saves the project beside it. Returns the report's text, its path
    /// (null when it was not written to a file), and whether the caller may go on: false once ten reports have come
    /// within five seconds, which means the same failure is repeating.
    /// </summary>
    public static (string Text, string? Path, bool MayContinue) Report(Exception exception, string where)
    {
        string stamp = $"{DateTime.Now:yyyyMMdd-HHmmss-fff}";
        bool mayContinue;
        string[] recent;
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            ReportTimes.Add(now);
            ReportTimes.RemoveAll(time => TimeSpan.FromSeconds(5) < now - time);
            mayContinue = 10 > ReportTimes.Count;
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
        var text = new StringBuilder();
        text.AppendLine($"PLCSim {Version} crash report, {DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}");
        text.AppendLine($"Platform: {Platform}");
        text.AppendLine($"Thrown on: {where}");
        text.AppendLine($"Project saved as: {recovery}");
        text.AppendLine();
        text.AppendLine(exception.ToString());
        text.AppendLine();
        text.AppendLine($"The last {recent.Length} actions, oldest first:");
        foreach (string line in recent)
        {
            text.AppendLine(line);
        }
        string? path = null;
        if (null != Folder)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                path = Path.Combine(Folder, $"crash-{stamp}.txt");
                File.WriteAllText(path, text.ToString());
            }
            catch (Exception writeFailure) when (writeFailure is IOException or UnauthorizedAccessException)
            {
                path = null;
            }
        }
        Note($"CRASH on {where}: {exception.GetType().Name}: {exception.Message} (report {path ?? "not written to a file"})");
        return (text.ToString(), path, mayContinue);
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

    private static string Platform =>
        $"{RuntimeInformation.OSDescription} ({RuntimeInformation.ProcessArchitecture}), .NET {Environment.Version}";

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
