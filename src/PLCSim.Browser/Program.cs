// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Browser;
using Avalonia.Media;

[assembly: SupportedOSPlatform("browser")]

namespace PLCSim.Browser;

/// <summary>The browser version: the main view alone, filling the page.</summary>
internal static class Program
{
    private static Task Main(string[] args)
    {
        // The store first: CrashLog.Start reads the report of a crash that ended the last visit from it.
        PLCSim.App.WorkKeeping.Store = new BrowserWorkStore();
        PLCSim.App.Sounder.Speaker = new BrowserSpeaker();
        PLCSim.App.CrashLog.Start();
        PLCSim.App.CrashLog.Note("start, browser");
        return AppBuilder.Configure<PLCSim.App.App>()
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "avares://Avalonia.Fonts.Inter/Assets#Inter" })
            .StartBrowserAppAsync("out");
    }
}
