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
// program running with DI 2 pressed (the motor circuit sealed in), the controller tags tab, a toolbox search, the end of
// the routine, a rung with CMP, MEQ, and CPT, the task properties, JMP, LBL, and JSR, copy and paste, and the bit
// shift, sequencer, and masked move boxes with the analog panel's meter following its knob. Add steps here to check
// new UI.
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

// The controller's tags in a tab, opened from the Controller Organizer.
var tagsNode = window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "Controller Tags" == item.Header as string);
tagsNode.IsSelected = true;
Pump(300);
Save("4-tags.png");

// Back to the routine, with the toolbox searched for timers.
window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "MainRoutine (main)" == item.Header as string).IsSelected = true;
var search = window.GetVisualDescendants().OfType<TextBox>().First(box => "Search" == box.Watermark);
search.Text = "tim";
Pump(300);
Save("5-toolbox-search.png");

// The end of the routine: the counter rungs and the (End) marker, selected.
search.Text = "";
var ladder = window.GetVisualDescendants().OfType<PLCSim.App.LadderView>().First();
ladder.SelectedRung = 8;
var ladderScroll = ladder.FindAncestorOfType<ScrollViewer>()!;
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("6-end.png");

// A compare and a compute instruction with expressions, added from the rung text editor in Program mode.
Click("Program");
var rungText = window.GetVisualDescendants().OfType<TextBox>().First(box => (box.Watermark ?? "").StartsWith("Rung text", StringComparison.Ordinal));
rungText.Text = "CMP(Parts.ACC * 2 >= 4)MEQ(Parts.ACC,16#0F,3)CPT(RunTimer.PRE,Parts.ACC * 1000 + 500);";
Click("Insert as new rung");
Click("Run");
Pump(500);
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("7-expressions.png");

// The continuous task's properties (scan times), opened from MainTask in the Controller Organizer.
window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "MainTask" == item.Header as string).IsSelected = true;
Pump(300);
Save("8-task-properties.png");

// Program control: a JMP over a rung to its LBL, and a JSR box with an input and a return parameter (Program mode,
// so the JSR does not run).
window.GetVisualDescendants().OfType<Button>().Last(button => "Close" == button.Content as string).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
Click("Program");
rungText.Text = "XIC(Start)JMP(Skip);";
Click("Insert as new rung");
rungText.Text = "LBL(Skip)JSR(MainRoutine,1,Parts.ACC,RunTimer.PRE);";
Click("Insert as new rung");
Pump(300);
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("9-program-control.png");

// Copy and paste: the JMP rung copied and pasted above itself, then its XIC copied and pasted after itself.
ladder.SelectedRung = 9;
ladder.EditCursor = null;
Click("Copy");
Click("Paste");
var pastedRung = view.FindDescendantOfType<PLCSim.App.LadderView>()!.Routine!.Rungs[9];
ladder.EditCursor = PLCSim.Core.Ladder.LadderCursor.Select(pastedRung, pastedRung.Elements[0]);
Click("Copy");
Click("Paste");
Pump(300);
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("10-copy-paste.png");

// A bit shift, a sequencer output, and a masked move, with their tags (an array and two CONTROLs) made first; then
// Run with the analog panel on and its knob turned, so the meter follows (the example's SCP rung). The JSR rung of
// step 9 calls its own routine, so it is removed first.
ladder.Routine!.Rungs.RemoveAll(rung => rung.Text.Contains("JSR", StringComparison.Ordinal));
var tags = ladder.Controller!.Tags;
tags.Add(new PLCSim.Core.Data.Tag("Bits", PLCSim.Core.Data.AtomicType.Dint, 2));
tags.Add(new PLCSim.Core.Data.Tag("Shift", PLCSim.Core.Data.StructType.Control));
tags.Add(new PLCSim.Core.Data.Tag("Steps", PLCSim.Core.Data.AtomicType.Dint, 4));
tags.Add(new PLCSim.Core.Data.Tag("Seq", PLCSim.Core.Data.StructType.Control));
tags.Add(new PLCSim.Core.Data.Tag("Pattern", PLCSim.Core.Data.AtomicType.Dint));
ladder.SelectedRung = ladder.Routine!.Rungs.Count - 1;
rungText.Text = "XIC(Start)BSL(Bits[0],Shift,Start,8);";
Click("Insert as new rung");
rungText.Text = "XIC(Motor)SQO(Steps[0],16#FF,Pattern,Seq,3,0)MVM(Pattern,16#0F,RunTimer.PRE);";
Click("Insert as new rung");
var analogPanel = (PLCSim.Core.Station.AnalogPanel)station.Station!.Part("ANALOG");
analogPanel.On = true;
analogPanel.Knob = 0.7;
Click("Run");
window.MouseDown(point, MouseButton.Left);
Pump(300);
window.MouseUp(point, MouseButton.Left);
Pump(1000);
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("11-shift-sequencer-analog.png");
