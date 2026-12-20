// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Runtime.InteropServices.JavaScript;
using PLCSim.App;

namespace PLCSim.Browser;

/// <summary>Keeps the open project in the browser's local storage (functions set up in main.js), which stays with
/// this browser on this computer until the student clears the site's data.</summary>
internal sealed partial class BrowserWorkStore : IWorkStore
{
    private const string ProjectKey = "PLCSim.project";
    private const string FileNameKey = "PLCSim.fileName";
    private const string PendingCrashKey = "PLCSim.pendingCrash";

    public (string L5x, string FileName)? Load()
    {
        string? l5x = Get(ProjectKey);
        return string.IsNullOrEmpty(l5x) ? null : (l5x, Get(FileNameKey) ?? "Untitled.L5X");
    }

    public bool Save(string l5x, string fileName) => Set(ProjectKey, l5x) && Set(FileNameKey, fileName);

    public void KeepPendingCrash(string report) => Set(PendingCrashKey, report);

    public string? TakePendingCrash()
    {
        string? report = Get(PendingCrashKey);
        if (!string.IsNullOrEmpty(report))
        {
            Set(PendingCrashKey, "");
        }
        return string.IsNullOrEmpty(report) ? null : report;
    }

    [JSImport("storage.get", "main.js")]
    private static partial string? Get(string key);

    [JSImport("storage.set", "main.js")]
    private static partial bool Set(string key, string value);
}
