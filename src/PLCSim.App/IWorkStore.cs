// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.App;

/// <summary>
/// A place that keeps the open project between visits, so a student's work survives a reload or a closed tab in the
/// browser version. The browser host provides one backed by the browser's local storage; the desktop version has none,
/// and saves only through Save L5X.
/// </summary>
public interface IWorkStore
{
    /// <summary>The project last kept, as L5X text, and its file name; null when nothing is kept.</summary>
    (string L5x, string FileName)? Load();

    /// <summary>Keeps the project. Returns false when the store refused it (for example, when it is full or the
    /// browser blocks storage).</summary>
    bool Save(string l5x, string fileName);

    /// <summary>Keeps the report of a crash that ends the app, so the next visit can show it.</summary>
    void KeepPendingCrash(string report)
    {
    }

    /// <summary>The report kept by <see cref="KeepPendingCrash"/>, removed from the store; null when there is none.</summary>
    string? TakePendingCrash() => null;
}

/// <summary>The host's work store. It is kept apart from the view's classes so the host can set it before Avalonia
/// starts without making any user interface objects.</summary>
public static class WorkKeeping
{
    /// <summary>Where the open project is kept between visits, or null when the host keeps nothing.</summary>
    public static IWorkStore? Store { get; set; }
}
