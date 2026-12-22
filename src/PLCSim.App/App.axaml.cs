// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;

namespace PLCSim.App;

/// <summary>The application: a main window on the desktop, the main view alone in a browser.</summary>
public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        var view = new MainView();
        // An error on the user interface thread is reported in the window, and the app goes on, so the student's work
        // is not lost.
        Dispatcher.UIThread.UnhandledException += (_, e) =>
        {
            e.Handled = view.ReportError(e.Exception, "in the user interface");
        };
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                desktop.MainWindow = new Window
                {
                    Title = $"PLCSim {MainView.Version}",
                    Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://PLCSim.App/Assets/PLCSim.png"))),
                    Width = 1440,
                    Height = 940,
                    Content = view,
                };
                // Closing the window asks first when work would be lost; the computer shutting down does not wait.
                desktop.MainWindow.Closing += (_, e) =>
                {
                    if (WindowCloseReason.OSShutdown != e.CloseReason && !view.MayClose(desktop.MainWindow.Close))
                    {
                        e.Cancel = true;
                    }
                };
                break;
            case ISingleViewApplicationLifetime singleView:
                singleView.MainView = view;
                break;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
