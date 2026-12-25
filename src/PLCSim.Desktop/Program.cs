// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;

namespace PLCSim.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        PLCSim.App.CrashLog.Start();
        PLCSim.App.CrashLog.Note("start, desktop");
        PLCSim.App.Sounder.Speaker = DesktopSpeaker.Create();
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    /// <summary>Also used by the visual designer.</summary>
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<PLCSim.App.App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
