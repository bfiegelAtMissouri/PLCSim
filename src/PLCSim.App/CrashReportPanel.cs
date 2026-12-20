// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace PLCSim.App;

/// <summary>
/// Tells the student about a crash and offers to send the report: Report on GitHub copies the report and opens a new
/// issue with it, Copy report copies it, and Open log folder shows the report file and the recovery copy of the project.
/// It is drawn in the window's overlay layer, so it works in the browser too, where there are no separate windows.
/// </summary>
public sealed class CrashReportPanel : Border
{
    private readonly TopLevel topLevel;
    private readonly CrashReport report;
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray };

    private CrashReportPanel(TopLevel topLevel, CrashReport report, bool previousRun, bool mayContinue)
    {
        this.topLevel = topLevel;
        this.report = report;
        Background = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0));
        string title = previousRun ? "PLCSim closed after an error the last time it ran"
            : mayContinue ? "PLCSim hit an error"
            : "PLCSim hit the same error repeatedly, so the simulation has stopped";
        string state = previousRun ? ""
            : mayContinue ? "The controller was put in Program mode, and your project is still open. "
            : "Save your project with Save L5X, then restart PLCSim. ";
        string saved = null != report.Path
            ? $"The report was saved as {report.Path}, with a copy of your project beside it."
            : OperatingSystem.IsBrowser()
                ? "This browser keeps your project; saving it with Save L5X is still a good idea. The report is below."
                : "The report could not be saved to a file, but it is below.";
        string explain = $"{state}{saved} Please send it with Report on GitHub: it copies the report and opens a new issue "
            + "on GitHub (a free GitHub account is needed). Add what you were doing, then submit the issue. Your name and "
            + "files are not in the report; it shows the error, the build, and your last actions in PLCSim.";

        var text = new TextBox
        {
            Text = report.Text,
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas, Menlo, monospace"),
            FontSize = 11,
            Height = 260,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(text, ScrollBarVisibility.Auto);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        var github = new Button { Content = "Report on GitHub" };
        github.Click += async (_, _) => await ReportOnGitHubAsync();
        buttons.Children.Add(github);
        var copy = new Button { Content = "Copy report" };
        copy.Click += async (_, _) =>
        {
            await CopyAsync();
            status.Text = "The report is on the clipboard.";
        };
        buttons.Children.Add(copy);
        if (!OperatingSystem.IsBrowser() && null != report.Path)
        {
            var folder = new Button { Content = "Open log folder" };
            folder.Click += (_, _) =>
            {
                try
                {
                    CrashLog.OpenFolder();
                }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException)
                {
                    status.Text = $"The log folder is {CrashLog.Folder}.";
                }
            };
            buttons.Children.Add(folder);
        }
        var close = new Button { Content = "Close", IsDefault = true };
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);

        Child = new Border
        {
            Background = Brushes.White,
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(20, 16),
            Margin = new Thickness(16),
            MaxWidth = 760,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 12,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = explain, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Black },
                    text,
                    status,
                    buttons,
                },
            },
        };
        KeyDown += (_, e) =>
        {
            if (Key.Escape != e.Key)
            {
                return;
            }
            Close();
            e.Handled = true;
        };
    }

    /// <summary>Raised when the panel closes.</summary>
    public event Action? Closed;

    /// <summary>
    /// Shows the panel over <paramref name="visual"/>'s window. <paramref name="previousRun"/>: the crash ended the
    /// last run. <paramref name="mayContinue"/> false: the same failure keeps repeating and the simulation has stopped.
    /// Returns null when the visual is not in a window.
    /// </summary>
    public static CrashReportPanel? Show(Visual visual, CrashReport report, bool previousRun, bool mayContinue = true)
    {
        if (TopLevel.GetTopLevel(visual) is not { } topLevel || OverlayLayer.GetOverlayLayer(topLevel) is not { } layer)
        {
            return null;
        }
        var panel = new CrashReportPanel(topLevel, report, previousRun, mayContinue)
        {
            Width = layer.Bounds.Width,
            Height = layer.Bounds.Height,
        };
        void Fit(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (Visual.BoundsProperty != e.Property)
            {
                return;
            }
            panel.Width = layer.Bounds.Width;
            panel.Height = layer.Bounds.Height;
        }
        layer.PropertyChanged += Fit;
        panel.Closed += () => layer.PropertyChanged -= Fit;
        layer.Children.Add(panel);
        return panel;
    }

    /// <summary>Opens a new issue for a problem the student reports (About, Report a problem), with the build and
    /// platform.</summary>
    public static async Task ReportProblemAsync(Visual visual)
    {
        if (TopLevel.GetTopLevel(visual) is { } topLevel)
        {
            await topLevel.Launcher.LaunchUriAsync(new Uri(CrashLog.IssueUrl(null)));
        }
    }

    private async Task CopyAsync()
    {
        if (topLevel.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(report.Text);
        }
    }

    private async Task ReportOnGitHubAsync()
    {
        await CopyAsync();
        bool opened = await topLevel.Launcher.LaunchUriAsync(new Uri(CrashLog.IssueUrl(report)));
        status.Text = opened
            ? "The report is on the clipboard, and GitHub's new-issue page is open in your browser."
            : $"The report is on the clipboard. Open {CrashLog.IssuesUrl} in a browser and paste it there.";
    }

    private void Close()
    {
        if (Parent is Panel parent)
        {
            parent.Children.Remove(this);
        }
        Closed?.Invoke();
    }
}
