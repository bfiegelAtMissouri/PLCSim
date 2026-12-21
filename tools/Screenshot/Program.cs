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
// shift, sequencer, and masked move boxes with the analog panel's meter following its knob, the PID and FIFO boxes,
// the tag editor setting a PID setpoint, several rungs selected, a rung and an instruction being dragged, and the panel
// a crash report opens, the array loop, FOR, GSV, and string boxes, online edits, a branch's end being dragged, the
// station with its power off, a data type, a tag of it, a periodic task, the fault handler, and an Add-On
// Instruction with structured text. Add steps here to check new UI.
string folder = args.Length > 0 ? args[0] : "screenshots";
Directory.CreateDirectory(folder);
// Crash reports from the harness go beside the pictures, not to the user's log folder.
PLCSim.App.CrashLog.Folder = Path.Combine(Path.GetFullPath(folder), "logs");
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
        view.Tick(); // Avalonia's headless platform can stop its timers after a mouse click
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
var search = window.GetVisualDescendants().OfType<TextBox>().First(box => "Search" == box.PlaceholderText);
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
var rungText = window.GetVisualDescendants().OfType<TextBox>().First(box => (box.PlaceholderText ?? "").StartsWith("Rung text", StringComparison.Ordinal));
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
window.GetVisualDescendants().OfType<Button>().First(button => "Close" == button.Content as string && button.IsEffectivelyVisible).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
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
// Run with the analog panel on and its knob turned, so the meter follows (the example's MOVE rung). The JSR rung of
// step 9 calls its own routine, so it is removed first, with the JMP rungs that jump to its label.
ladder.Routine!.Rungs.RemoveAll(rung => rung.Text.Contains("JSR", StringComparison.Ordinal) || rung.Text.Contains("JMP", StringComparison.Ordinal));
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

// The station with its power switched off at the analog panel's rocker, then on again: the controller goes back to Run.
analogPanel.On = false;
Pump(300);
Save("23-power-off.png");
Console.WriteLine($"power off: controller powered {ladder.Controller!.IsPowered}");
analogPanel.On = true;
Pump(300);
Console.WriteLine($"power on:  controller powered {ladder.Controller!.IsPowered}, mode {ladder.Controller.Mode}");

// A PID loop and a FIFO load, then the controller tags tab with the PID tag selected and its setpoint entered.
Click("Program");
tags.Add(new PLCSim.Core.Data.Tag("Loop", PLCSim.Core.Data.StructType.Pid));
tags.Add(new PLCSim.Core.Data.Tag("Level", PLCSim.Core.Data.AtomicType.Real));
tags.Add(new PLCSim.Core.Data.Tag("Drive", PLCSim.Core.Data.AtomicType.Real));
tags.Add(new PLCSim.Core.Data.Tag("Queue", PLCSim.Core.Data.AtomicType.Dint, 5));
tags.Add(new PLCSim.Core.Data.Tag("Fifo", PLCSim.Core.Data.StructType.Control));
ladder.SelectedRung = ladder.Routine!.Rungs.Count - 1;
rungText.Text = "PID(Loop,Level,0,Drive,0,0,0);";
Click("Insert as new rung");
rungText.Text = "XIC(Start)FFL(Pattern,Queue[0],Fifo,5,0);";
Click("Insert as new rung");
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("12-pid-fifo.png");

// An MCR zone with a swap of bytes, an average, a sort, and a size, removed again before the next step.
tags.Add(new PLCSim.Core.Data.Tag("Readings", PLCSim.Core.Data.AtomicType.Dint, 4));
tags.Add(new PLCSim.Core.Data.Tag("Mean", PLCSim.Core.Data.AtomicType.Real));
tags.Add(new PLCSim.Core.Data.Tag("Count", PLCSim.Core.Data.AtomicType.Dint));
tags.Add(new PLCSim.Core.Data.Tag("Average", PLCSim.Core.Data.StructType.Control));
tags.Add(new PLCSim.Core.Data.Tag("Sorting", PLCSim.Core.Data.StructType.Control));
int beforeFileMisc = ladder.Routine!.Rungs.Count;
ladder.SelectedRung = beforeFileMisc - 1;
foreach (string text in new[]
{
    "XIC(Start)MCR();", "SWPB(Pattern,HIGHLOW,Count);", "AVE(Readings[0],0,Mean,Average,4,0);",
    "SRT(Readings[0],0,Sorting,4,0)SIZE(Readings,0,Count);", "MCR();", "XIC(Motor)TND();",
})
{
    rungText.Text = text;
    Click("Insert as new rung");
}
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("18-file-misc-program-control.png");
ladder.Routine!.Rungs.RemoveRange(beforeFileMisc, ladder.Routine.Rungs.Count - beforeFileMisc);
ladder.SelectedRung = beforeFileMisc - 1;
Pump(200);
window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "Controller Tags" == item.Header as string).IsSelected = true;
Pump(300);
var tagsView = window.GetVisualDescendants().OfType<PLCSim.App.TagsView>().First();
tagsView.Toggle("RunTimer");
tagsView.Select("Loop");
Pump(200);
window.GetVisualDescendants().OfType<TextBox>().First(box => (box.PlaceholderText ?? "").StartsWith("Member", StringComparison.Ordinal)).Text = ".SP";
window.GetVisualDescendants().OfType<TextBox>().First(box => "Value" == box.PlaceholderText).Text = "40";
Click("Set value");
window.GetVisualDescendants().OfType<TextBox>().First(box => "Description" == box.PlaceholderText).Text = "Tank level loop";
Click("Set description");
Pump(300);
Save("13-tag-editing.png");

// Several rungs selected with Shift, then rung 0 dragged by its number to stand before rung 2 (printed before and
// after).
window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "MainRoutine (main)" == item.Header as string).IsSelected = true;
Pump(300);
ladderScroll.Offset = new Vector(0, 0);
Pump(200);
ladder.SelectedRung = 1;
ladder.ExtendSelection(3);
Pump(200);
Save("14-rungs-selected.png");
string Order() => string.Join(" | ", ladder.Routine!.Rungs.Take(4).Select(rung => rung.Text.Length > 24 ? rung.Text[..24] : rung.Text));
Console.WriteLine("before drag: " + Order());
ladder.SelectedRung = 0;
Pump(100);
var grab = ladder.TranslatePoint(new Point(30, 40), window)!.Value;
var drop = ladder.TranslatePoint(new Point(30, 420), window)!.Value;
window.MouseDown(grab, MouseButton.Left);
Pump(50);
window.MouseMove(new Point(grab.X, grab.Y + 60), RawInputModifiers.LeftMouseButton);
window.MouseMove(drop, RawInputModifiers.LeftMouseButton);
Pump(200);
Save("15-dragging-rung.png");
window.MouseUp(drop, MouseButton.Left);
Pump(200);
Console.WriteLine("after drag:  " + Order());

// An instruction dragged: rung 0's contact (centered at 388, 143 in the window) dropped on its coil (1092, 143), so
// it moves to after the coil (printed before and after; Undo puts it back).
Console.WriteLine("rung 0 before instruction drag: " + ladder.Routine!.Rungs[0].Text);
var contactPoint = new Point(388, 143);
var coilPoint = new Point(1092, 143);
window.MouseDown(contactPoint, MouseButton.Left);
window.MouseMove(new Point(contactPoint.X + 40, contactPoint.Y), RawInputModifiers.LeftMouseButton);
window.MouseMove(coilPoint, RawInputModifiers.LeftMouseButton);
Pump(100);
Save("16-dragging-instruction.png");
window.MouseUp(coilPoint, MouseButton.Left);
Pump(100);
Console.WriteLine("rung 0 after instruction drag:  " + ladder.Routine!.Rungs[0].Text);
Click("Undo");
Console.WriteLine("rung 0 after Undo:              " + ladder.Routine!.Rungs[0].Text);

// Undo the rung drag too, so the branch is on rung 0 again.
Click("Undo");

// The array loop, FOR, GSV, and string instructions, with their tags and a routine for the FOR to call, then Run.
void Enter(string text)
{
    rungText.Text = text;
    Click("Insert as new rung");
}
tags.Add(new PLCSim.Core.Data.Tag("Loops", PLCSim.Core.Data.StructType.Control));
tags.Add(new PLCSim.Core.Data.Tag("Clock", PLCSim.Core.Data.AtomicType.Dint, 7));
tags.Add(new PLCSim.Core.Data.Tag("Total", PLCSim.Core.Data.AtomicType.Dint));
tags.Add(new PLCSim.Core.Data.Tag("Hour", PLCSim.Core.Data.StructType.String));
tags.Add(new PLCSim.Core.Data.Tag("Label", PLCSim.Core.Data.StructType.String));
tags.Add(new PLCSim.Core.Data.Tag("Title", PLCSim.Core.Data.StructType.String));
tags.Find("Label")!.Ref.SetText("Hour: ");
window.GetVisualDescendants().OfType<TextBox>().First(box => "New routine name" == box.PlaceholderText).Text = "Fill";
Click("Add");
Enter("MOVE(Pattern,Steps[Pattern]);");
window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "MainRoutine (main)" == item.Header as string).IsSelected = true;
Pump(200);
int beforeLoops = ladder.Routine!.Rungs.Count;
ladder.SelectedRung = beforeLoops - 1;
Enter("XIC(Motor)FAL(Loops,4,0,ALL,Readings[Loops.POS],Steps[Loops.POS] * 2);");
Enter("FOR(Fill,Pattern,0,3,1);");
Enter("GSV(WallClockTime,,LocalDateTime,Clock[0])DTOS(Clock[3],Hour)CONCAT(Label,Hour,Title);");
Click("Run");
Pump(500);
ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
Pump(300);
Save("19-loops-clock-strings.png");

// Online edits: rung 1 changed while the controller runs, with a branch selected (its end handles) on rung 0.
Click("Edit online");
ladder.SelectedRung = 1;
rungText.Text = "XIC(Motor)XIC(Start)OTE(RunLight);";
Click("Accept rung text");
var firstRung = ladder.Routine!.Rungs[0];
ladder.SelectedRung = 0;
ladder.EditCursor = PLCSim.Core.Ladder.LadderCursor.Select(firstRung, firstRung.Elements[0]);
ladderScroll.Offset = new Vector(0, 0);
Pump(300);
Save("20-online-edits.png");
Click("Finalize edits");
Console.WriteLine($"after Finalize: {ladder.Controller!.Mode}, rung 1 {ladder.Controller.Programs[0].Routines[0].Rungs[1].Text}");
Click("Program");

// A branch's right end dragged out past the contact beside it (printed before and after), then two instructions
// selected together with Shift.
double WireOf(PLCSim.Core.Ladder.Rung rung) => 10 + 42 + (string.IsNullOrWhiteSpace(rung.Comment) ? 0 : 26 + 16 * (rung.Comment.Length / 110));
firstRung = ladder.Routine!.Rungs[0];
ladder.EditCursor = PLCSim.Core.Ladder.LadderCursor.Select(firstRung, firstRung.Elements[0]);
Pump(200);
Console.WriteLine("rung 0 before branch drag: " + firstRung.Text);
double wire = WireOf(firstRung);
var branchEnd = ladder.TranslatePoint(new Point(64 + 16 + 160, wire), window)!.Value;
var pastContact = ladder.TranslatePoint(new Point(64 + 16 + 160 + 112 + 20, wire), window)!.Value;
window.MouseDown(branchEnd, MouseButton.Left);
window.MouseMove(new Point(branchEnd.X + 40, branchEnd.Y), RawInputModifiers.LeftMouseButton);
window.MouseMove(pastContact, RawInputModifiers.LeftMouseButton);
Pump(100);
Save("21-dragging-branch-end.png");
window.MouseUp(pastContact, MouseButton.Left);
Pump(100);
Console.WriteLine("rung 0 after branch drag:  " + ladder.Routine!.Rungs[0].Text);
Click("Undo");
firstRung = ladder.Routine!.Rungs[0];
ladder.EditCursor = PLCSim.Core.Ladder.LadderCursor.Select(firstRung, firstRung.Elements[0]);
var contact = ladder.TranslatePoint(new Point(64 + 16 + 160 + 56, wire + 14), window)!.Value;
window.MouseDown(contact, MouseButton.Left, RawInputModifiers.Shift);
window.MouseUp(contact, MouseButton.Left, RawInputModifiers.Shift);
Pump(200);
Save("22-several-selected.png");
Console.WriteLine($"selected together: {ladder.EditCursor?.Selected.Count}");

// A data type made from its text, a tag of an array of it and a two-dimensional array opened in the tag grid, and a
// periodic task's properties.
void Choose(string node)
{
    window.GetVisualDescendants().OfType<TreeViewItem>().First(item => node == item.Header as string).IsSelected = true;
    Pump(300);
}
Choose("New data type...");
window.GetVisualDescendants().OfType<TextBox>().First(box => "Data type name" == box.PlaceholderText).Text = "Tank";
window.GetVisualDescendants().OfType<TextBox>().First(box => box.AcceptsReturn && box.IsEffectivelyVisible).Text =
    "Full : BOOL  // the high float switch\nLow : BOOL\nLevel : REAL\nFill : TIMER\nSamples : DINT[4]";
Pump(200);
Save("24-data-type.png");
Click("OK");
tags.Add(new PLCSim.Core.Data.Tag("Tanks", ladder.Controller!.UserTypes.Find("Tank")!, 2));
tags.Add(new PLCSim.Core.Data.Tag("Recipe", PLCSim.Core.Data.AtomicType.Dint, [2, 3]));
Choose("Controller Tags");
tagsView.Toggle("Tanks");
tagsView.Toggle("Tanks[1]");
tagsView.Toggle("Recipe");
tagsView.Select("Tanks[1].Level");
Pump(300);
Save("25-user-type-tags.png");
Choose("MainTask");
window.GetVisualDescendants().OfType<TextBox>().First(box => "New task name" == box.PlaceholderText).Text = "Fast";
Click("Add periodic task");
Save("26-periodic-task.png");
Click("Close");
Choose("Controller Fault Handler");
Save("27-fault-handler.png");

// An Add-On Instruction with its definition, its logic in structured text, and a rung that uses it.
Choose("New Add-On Instruction...");
window.GetVisualDescendants().OfType<TextBox>().First(box => "Add-On Instruction name" == box.PlaceholderText).Text = "Scale";
window.GetVisualDescendants().OfType<TextBox>().First(box => "What it does" == box.PlaceholderText).Text = "Scales a raw value to engineering units";
window.GetVisualDescendants().OfType<TextBox>().First(box => box.AcceptsReturn && box.IsEffectivelyVisible).Text =
    "Input Raw : DINT  // counts\nInput Span : REAL optional = 100\nOutput Percent : REAL\nOutput High : BOOL";
window.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible && box.ItemsSource is string[] { Length: 2 } items && "Structured text" == items[1]).SelectedIndex = 1;
Pump(200);
Save("28-add-on-definition.png");
Click("OK");
Choose("Logic");
var program = window.GetVisualDescendants().OfType<TextBox>().First(box => box.AcceptsReturn && box.IsEffectivelyVisible);
program.Text = "// Raw is 0 to 10,000 counts.\nPercent := Raw / 10000.0 * Span;\nIF Percent > 90 THEN\n    High := 1;\nELSE\n    High := Raw;\nEND_IF;";
Click("Accept text");
Save("29-structured-text-error.png");
program.Text = program.Text!.Replace("High := Raw", "High := 0");
Click("Accept text");
tags.Add(new PLCSim.Core.Data.Tag("LevelScale", ladder.Controller!.UserTypes.Find("Scale")!));
window.GetVisualDescendants().OfType<TreeViewItem>().Where(item => "MainRoutine (main)" == item.Header as string).ElementAt(1).IsSelected = true;
Pump(300);
ladder.SelectedRung = 0;
Enter("Scale(LevelScale,AnalogIn,Level,TimeLight);");
Click("Run");
Pump(500);
ladderScroll.Offset = new Vector(0, 180);
Pump(300);
Save("30-add-on-rung.png");
Click("Program");

// A crash report: the panel that offers to send it.
PLCSim.App.CrashLog.Note("screenshot harness: raise a test crash");
PLCSim.App.CrashLog.Report(new InvalidOperationException("A test crash from the screenshot harness"), "the screenshot harness");
Pump(300);
Save("17-crash-report.png");
