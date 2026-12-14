// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

// Renders the window in a few states and saves each as a PNG: the window as it opens, the About panel, and the example
// program running with DI 2 pressed (the motor circuit sealed in). Add steps here to check new UI.
string folder = args.Length > 0 ? args[0] : "screenshots";
Directory.CreateDirectory(folder);
AppBuilder.Configure<PLCSim.App.App>().UseSkia().WithInterFont()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .SetupWithoutStarting();
var view = new PLCSim.App.MainView();
var window = new Window { Width = 1440, Height = 940, Content = view };
window.Show();

void Pump(int milliseconds)
{
    var end = DateTime.Now.AddMilliseconds(milliseconds);
    while (DateTime.Now < end)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Thread.Sleep(10);
    }
}

void Save(string name)
{
    string path = Path.Combine(folder, name);
    window.CaptureRenderedFrame()!.Save(path);
    Console.WriteLine(path);
}

void Click(string text)
{
    var button = window.GetVisualDescendants().OfType<Button>().First(b => text == b.Content as string && b.IsEffectivelyVisible);
    button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Pump(200);
}

Pump(300);
Save("1-open.png");
Click("About");
Save("2-about.png");
Click("Close");

// Run the example and hold DI 2 on the desk box for a moment. The station view draws in design units (1500 x 560)
// scaled to fit and centered; DI 2 is at (128, 502) in those units.
Click("Run");
var station = window.GetVisualDescendants().OfType<PLCSim.App.StationView>().First();
double scale = Math.Min(station.Bounds.Width / 1500, station.Bounds.Height / 560);
double offset = Math.Max(0, (station.Bounds.Width - 1500 * scale) / 2);
var point = station.TranslatePoint(new Point(offset + 128 * scale, 502 * scale), window)!.Value;
window.MouseDown(point, MouseButton.Left);
Pump(300);
window.MouseUp(point, MouseButton.Left);
Pump(1500);
Save("3-running.png");
