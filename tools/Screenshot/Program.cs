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
// Instruction with structured text, parts and a Micro820 added to the lab station, an empty bench, and a bench with a wired
// Micro820, strings, a timed interrupt, and edits while it runs. Add steps here to check new UI.
string folder = args.Length > 0 ? args[0] : "screenshots";
// "walk" follows the student guide with clicks and typing (Walkthrough.cs), "mistakes" does what they get wrong, and "monkey" with a number clicks and types at random. "logix", "micro", "micro2", and "parts" each render one part, so that copies of the tool can run at the same time; without it, all.
string part = args.Length > 1 ? args[1] : "";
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
var station = window.GetVisualDescendants().OfType<PLCSim.App.StationView>().First();
var ladder = window.GetVisualDescendants().OfType<PLCSim.App.LadderView>().First();
var rungText = window.GetVisualDescendants().OfType<TextBox>().First(box => (box.PlaceholderText ?? "").StartsWith("Rung text", StringComparison.Ordinal));

void Enter(string text)
{
    rungText.Text = text;
    Click("Insert as new rung");
}

void Pick(string button, string choice)
{
    var menu = (MenuFlyout)window.GetVisualDescendants().OfType<Button>().First(b => button == b.Content as string).Flyout!;
    menu.Items.OfType<MenuItem>().SelectMany(item => item.Items.OfType<MenuItem>().Prepend(item)).First(item => choice == item.Header as string).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    Pump(300);
    if ("New" == button && window.GetVisualDescendants().OfType<Button>().Any(b => "Go on without saving" == b.Content as string && b.IsEffectivelyVisible))
    {
        Click("Go on without saving");
        Pump(300);
    }
}

Point StationPoint(double x, double y, double width)
{
    double by = Math.Min(station.Bounds.Width / width, station.Bounds.Height / 330);
    return station.TranslatePoint(new Point(Math.Max(0, (station.Bounds.Width - width * by) / 2) + x * by, y * by), window)!.Value;
}

void Choose820(string entry)
{
    var row = window.GetVisualDescendants().OfType<TextBlock>().First(t => entry == t.Text && t.IsEffectivelyVisible);
    var at = row.TranslatePoint(new Point(4, 4), window)!.Value;
    window.MouseDown(at, MouseButton.Left);
    window.MouseUp(at, MouseButton.Left);
    Pump(100);
}

void Tree(string header)
{
    window.GetVisualDescendants().OfType<TreeViewItem>().Last(item => header == item.Header as string).IsSelected = true;
    Pump(300);
}

if (part is "walk" or "mistakes")
{
    // "walk 1/3", with the folder between them, does the first third of the parts; the thirds can run side by side.
    int[] share = args.Length > 2 ? [.. args[2].Split('/').Select(n => int.Parse(n, System.Globalization.CultureInfo.InvariantCulture))] : [1, 1];
    return new Walkthrough(window, view, Pump, Save) { Share = (share[0] - 1, share[1]) }.Run("mistakes" == part);
}

if ("monkey" == part)
{
    return new Walkthrough(window, view, Pump, Save).Monkey(args.Length > 2 ? int.Parse(args[2], System.Globalization.CultureInfo.InvariantCulture) : 1, 45);
}

if (part is "" or "logix")
{
    Save("1-open.png");
    Click("About");
    Save("2-about.png");
    Click("Close");

    // Run the example and hold DI 2 on the desk box for a moment. The station view draws in design units (1500 x 560)
    // scaled to fit and centered; DI 2 is at (128, 502) in those units.
    Click("Run");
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
    ladder.SelectedRung = 8;
    var ladderScroll = ladder.FindAncestorOfType<ScrollViewer>()!;
    ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
    Pump(300);
    Save("6-end.png");

    // A compare and a compute instruction with expressions, added from the rung text editor in Program mode.
    Click("Program");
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

    // The alarm, bit comparison, and data transition boxes, removed again before the next step.
    tags.Add(new PLCSim.Core.Data.Tag("HighLevel", PLCSim.Core.Data.StructType.Predefined("ALARM_DIGITAL")!));
    tags.Add(new PLCSim.Core.Data.Tag("LevelAlarm", PLCSim.Core.Data.StructType.Predefined("ALARM_ANALOG")!));
    foreach (string control in new[] { "Compare", "Found" })
    {
        tags.Add(new PLCSim.Core.Data.Tag(control, PLCSim.Core.Data.StructType.Control));
    }
    foreach (string array in new[] { "Inputs", "Expected", "Changes" })
    {
        tags.Add(new PLCSim.Core.Data.Tag(array, PLCSim.Core.Data.AtomicType.Dint, 2));
    }
    int beforeAlarms = ladder.Routine!.Rungs.Count;
    ladder.SelectedRung = beforeAlarms - 1;
    foreach (var (name, first, second) in new[]
    {
        ("50-alarms.png", "XIC(Start)ALMD(HighLevel,0,0,0,0,500,0);", "ALMA(LevelAlarm,Level,0,0,0);"),
        ("49-special.png", "XIC(Start)DDT(Inputs[0],Expected[0],Changes[0],Compare,40,0,Found,2,0);", "DTR(Pattern,16#0FFF,Expected[1])OTE(Motor);"),
    })
    {
        rungText.Text = first;
        Click("Insert as new rung");
        rungText.Text = second;
        Click("Insert as new rung");
        ladderScroll.Offset = new Vector(0, ladderScroll.Extent.Height);
        Pump(300);
        Save(name);
    }
    ladder.Routine!.Rungs.RemoveRange(beforeAlarms, ladder.Routine.Rungs.Count - beforeAlarms);
    ladder.SelectedRung = beforeAlarms - 1;
    Pump(200);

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
}

if (part is "" or "micro")
{
    // The menus that start a project and add parts.


    // An added part and a Micro820 with a program at the lab station.
    Pick("New", "CompactLogix lab station");
    Pick("Add part", "Light, green");
    Pick("Add part", "Relay, 24 V coil");
    Pick("Add part", "Micro820 controller...");
    Save("31-micro820-program-choice.png");
    Click("Start/stop example");
    Save("32-micro820-at-the-lab-station.png");

    // An empty bench, and the wired example running with its start button pressed.
    Pick("New", "Empty bench");
    Save("33-empty-bench.png");

    // As a student would: add a Micro820, a button, and a light, wire them by clicking, write a rung from the Toolbox, and run it.
    Pick("Add part", "Micro820 controller...");
    Click("Empty program");
    Pick("Add part", "Pushbutton, normally open");
    Pick("Add part", "Light, green");
    void Lead(Point from, Point to)
    {
        foreach (var end in new[] { from, to })
        {
            var at = StationPoint(end.X, end.Y, 1100);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Pump(50);
        }
    }

    var bench = station.Station!;
    Point Spot(string id) => bench.Added.Where(a => a.Part.Id == id).Select(a => new Point(a.X, a.Y)).Single();
    Point plc = Spot("PLC1"), button = Spot("PB1"), light = Spot("LT1");
    Point In(int i) => new(plc.X + 103 + 26 * i, plc.Y + 18);
    Point Out(int i) => new(plc.X + 103 + 26 * i, plc.Y + 190 - 18);
    var (plus, minus) = (new Point(40, 102), new Point(88, 102));
    Lead(plus, Out(0));   // +DC24
    Lead(minus, Out(1));  // -DC24
    Lead(minus, In(6));   // COM0
    Lead(plus, new Point(button.X + 23, button.Y + 80));
    Lead(new Point(button.X + 69, button.Y + 80), In(7)); // I-04
    Lead(plus, Out(5));   // CM0
    Lead(Out(6), new Point(light.X + 23, light.Y + 80)); // O-00
    Lead(new Point(light.X + 69, light.Y + 80), minus);
    Console.WriteLine("leads: " + string.Join(" ", bench.PatchLeads.Select(l => $"{l.From}>{l.To}")));

    ladder.SelectedRung = 0;
    Choose820("Direct Contact");
    Choose820("Direct Coil");
    Save("37-new-rung.png");
    var rung820 = ladder.Routine!.Rungs[0];
    Console.WriteLine("rung from the Toolbox: " + rung820.Text);
    rungText.Text = "XIC(_IO_EM_DI_04)OTE(_IO_EM_DO_00);";
    Click("Accept rung text");
    Click("Run");
    var press = StationPoint(button.X + 46, button.Y + 44, 1100);
    window.MouseDown(press, MouseButton.Left);
    Pump(300);
    Save("38-first-micro820-program.png");
    Console.WriteLine("light while pressed:  " + ((PLCSim.Core.Station.Light)bench.Part("LT1")).Lit);
    window.MouseUp(press, MouseButton.Left);
    Pump(300);
    Console.WriteLine("light after release:  " + ((PLCSim.Core.Station.Light)bench.Part("LT1")).Lit);

    // Another program for it, a second controller, and then the first one removed with its leads.
    Click("Program");
    Click("Load program...");
    Click("Start/stop example");
    Console.WriteLine($"loaded: {ladder.Routine!.Rungs.Count} rungs, {bench.PatchLeads.Count()} leads kept");
    Pick("Add part", "Micro820 controller...");
    Click("Empty program");
    var corner = StationPoint(plc.X + 60, plc.Y + 100, 1100);
    double shown = Math.Min(station.Bounds.Width / 1100, station.Bounds.Height / Math.Max(330, bench.Added.Max(a => a.Y + a.Kind.Height) + 10));
    corner = station.TranslatePoint(new Point((station.Bounds.Width - 1100 * shown) / 2 + (plc.X + 60) * shown, (plc.Y + 100) * shown), window)!.Value;
    window.MouseDown(corner, MouseButton.Right);
    window.MouseUp(corner, MouseButton.Right);
    Pump(200);
    Save("39-remove-a-controller.png");
    Click("Remove");
    Console.WriteLine($"left: {string.Join(" ", bench.Micro820s.Select(micro => micro.Id))}, {bench.PatchLeads.Count()} lead");
    Pick("New", "Micro820 bench, wired example");
    Pump(300);
    Click("Run");
    var start = StationPoint(130 + 46, 212 + 44, 1100);
    window.MouseDown(start, MouseButton.Left);
    Pump(300);
    window.MouseUp(start, MouseButton.Left);
    Pump(3500);
    Save("34-micro820-running.png");
    foreach (string kind in new[] { "Pushbutton, normally open", "Selector switch", "Light, red", "Relay, 24 V coil", "Potentiometer (knob)", "Voltmeter" })
    {
        Pick("Add part", kind);
    }
    Click("Program");
    Enter("XIC(Start)CTU(Presses,FALSE,5)OTE(TimeLight);");
    Enter("GT(_IO_EM_AI_00,2048)[P_CONTACT(Start)OTL(Motor),XIO(Stop)OTU(Motor)];");
    Save("35-micro820-editing.png");

    // A function block in structured text, a second program that calls it, and an initial value.

    Tree("New function block...");
    var form = window.GetVisualDescendants().OfType<PLCSim.App.MicroBlockPanel>().First();
    form.GetVisualDescendants().OfType<TextBox>().First(box => "Name" == box.PlaceholderText).Text = "PartCounter";
    form.GetVisualDescendants().OfType<TextBox>().First(box => box.AcceptsReturn).Text =
        "Input Part : BOOL\nInput Batch : DINT\nOutput Full : BOOL  // a batch is done\nOutput Total : DINT\nLocal Edge : R_TRIG";
    form.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 1;
    Save("40-function-block.png");
    form.GetVisualDescendants().OfType<Button>().First(b => "OK" == b.Content as string).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Pump(300);
    Tree("Structured text");
    var code = window.GetVisualDescendants().OfType<TextBox>().First(box => box.AcceptsReturn && box.IsEffectivelyVisible);
    code.Text = "Edge(Part);\nIF Edge.Q THEN\n    Total := Total + 1;\nEND_IF;\nFull := Total >= Batch;";
    Click("Accept text");
    Save("41-function-block-text.png");
    window.GetVisualDescendants().OfType<TextBox>().First(box => "New program name" == box.PlaceholderText && box.IsEffectivelyVisible).Text = "Counting";
    Click("Add program");
    var micro = ladder.Controller!;
    micro.Tags.Add(new PLCSim.Core.Data.Tag("Parts", micro.UserTypes.Find("PartCounter")!));
    rungText.Text = "XIC Start PartCounter Parts 5 Count OTE Done";
    Click("Accept rung text");
    Save("42-second-program.png");
    window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "Global Variables" == item.Header as string).IsSelected = true;
    Pump(300);
    window.GetVisualDescendants().OfType<PLCSim.App.TagsView>().First().Select("Count");
    Pump(300);
    Save("36-micro820-variables.png");
}

if (part is "" or "micro2")
{
    // A function block diagram, built from the Toolbox and by clicking pins, running.
    Pick("New", "Micro820 bench, wired example");
    var languages = window.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible && box.ItemsSource is string[] { Length: 3 } l && "Diagram" == l[2]);
    languages.SelectedIndex = 2;
    window.GetVisualDescendants().OfType<TextBox>().First(box => "New program name" == box.PlaceholderText && box.IsEffectivelyVisible).Text = "Drawn";
    Click("Add program");
    var diagram = window.GetVisualDescendants().OfType<PLCSim.App.DiagramView>().First();
    void Block(string entry, double x, double y, string name = "")
    {
        Choose820(entry);
        var node = diagram.Routine!.Diagram.Nodes[^1];
        (node.X, node.Y) = (x, y);
        if (name.Length > 0)
        {
            diagram.GetVisualDescendants().OfType<AutoCompleteBox>().First().Text = name;
            Click("Set");
        }
    }

    Block("Variable or Value", 30, 40, "Motor");
    Block("Variable or Value", 30, 150, "Start");
    Block("Exclusive OR", 200, 60);
    Block("On-Delay Timer", 370, 60, "Drawn_Timer");
    Block("Variable or Value", 210, 170, "T#2s");
    Block("Output Variable", 560, 75);
    var drawn = diagram.Routine!.Diagram;
    Pump(200);
    PinClick(drawn.Nodes[0], "", true, drawn.Nodes[2], "i1");
    PinClick(drawn.Nodes[1], "", true, drawn.Nodes[2], "i2");
    PinClick(drawn.Nodes[2], "o1", true, drawn.Nodes[3], "IN");
    PinClick(drawn.Nodes[4], "", true, drawn.Nodes[3], "PT");
    PinClick(drawn.Nodes[3], "Q", true, drawn.Nodes[5], "");
    void PinClick(PLCSim.Core.Micro800.DiagramNode from, string fromPin, bool output, PLCSim.Core.Micro800.DiagramNode to, string toPin)
    {
        foreach (var at in new[] { diagram.PinPlace(from, fromPin, output, window), diagram.PinPlace(to, toPin, !output, window) })
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Pump(50);
        }
    }

    diagram.Pick(drawn.Nodes[5]);
    diagram.GetVisualDescendants().OfType<AutoCompleteBox>().First().Text = "LongRun";
    Click("Set");
    diagram.GetVisualDescendants().OfType<CheckBox>().First().IsChecked = true;
    Save("44-diagram.png");
    Console.WriteLine("diagram as text: " + diagram.Routine.Text.Replace("\n", " "));
    Click("Run");
    ladder.Controller!.Tags.Find("Motor")!.Ref.SetBool(true);
    var hold = StationPoint(130 + 46, 212 + 44, 1100);
    window.MouseDown(hold, MouseButton.Left);
    Pump(200);
    window.MouseUp(hold, MouseButton.Left);
    Pump(1200);
    Save("45-diagram-running.png");

    // The sorting conveyor, with a metal and a plastic part.
    Pick("New", "Micro820 sorting conveyor");
    Click("Run");
    var belt = (PLCSim.Core.Station.Conveyor)station.Station!.Part("CV1");
    ((PLCSim.Core.Station.Switch)station.Station.Part("SS1")).Actuated = true;
    belt.Place(isMetal: true);
    Pump(1500);
    belt.Place(isMetal: false);
    Pump(2050);
    Save("43-sorting-conveyor.png");
    Pump(6000);
    Console.WriteLine($"slide {belt.OnSlide}, end {belt.OffEnd}");
    Pick("New", "CompactLogix lab station");

    // Characters in ladder, a program in a timed interrupt, and a text program edited while the controller runs.
    Pick("New", "Micro820 bench, wired example");
    Enter("EQU Message 'Motor on' OTE Same");
    Enter("XIC Motor MOV 'Motor on' Message");
    Enter("LEFT Message 5 Short");
    var kinds = window.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible && box.ItemsSource is string[] { Length: 3 } l && "Diagram" == l[2]);
    kinds.SelectedIndex = 1;
    window.GetVisualDescendants().OfType<TextBox>().First(box => "New program name" == box.PlaceholderText && box.IsEffectivelyVisible).Text = "Ticker";
    Click("Add program");
    ladder.Controller!.Tags.Add(new PLCSim.Core.Data.Tag("Ticks", PLCSim.Core.Data.AtomicType.Dint));
    var ticker = window.GetVisualDescendants().OfType<TextBox>().First(box => box.AcceptsReturn && box.IsEffectivelyVisible);
    ticker.Text = "Ticks := Ticks + 1;";
    Click("Accept text");
    Tree("When it runs");
    var runs = window.GetVisualDescendants().OfType<PLCSim.App.MicroRunPanel>().First();
    runs.GetVisualDescendants().OfType<ComboBox>().First().SelectedIndex = 1;
    runs.GetVisualDescendants().OfType<TextBox>().First().Text = "100";
    Save("46-when-it-runs.png");
    runs.GetVisualDescendants().OfType<Button>().First(b => "OK" == b.Content as string).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    Click("Run");
    ladder.Controller!.Tags.Find("Motor")!.Ref.SetBool(true);
    Pump(500);
    Click("Edit online");
    ticker.Text = "Ticks := Ticks + 1000;";
    Click("Accept text");
    Save("47-text-edited-while-running.png");
    long slow = ladder.Controller.Tags.Find("Ticks")!.Ref.GetInteger();
    Click("Finalize edits");
    Pump(500);
    Console.WriteLine($"ticks before the edit {slow}, after {ladder.Controller.Tags.Find("Ticks")!.Ref.GetInteger()}, mode {ladder.Controller.Mode}");
    window.GetVisualDescendants().OfType<TreeViewItem>().First(item => "Ladder" == item.Header as string).IsSelected = true;
    Pump(200);
    ladder.FindAncestorOfType<ScrollViewer>()!.Offset = new Vector(0, 330);
    Pump(200);
    Save("48-strings.png");
}
if (part is "" or "parts")
{
    // Every part that can be added, without power and then working.
    var all = PLCSim.Core.Station.Bench.Create();
    var picture = new PLCSim.App.StationView { Station = all };
    foreach (var kind in PLCSim.Core.Station.PartKind.All.Where(kind => kind.Key is not ("Micro820" or "Conveyor")))
    {
        if (null == kind.WhyNot(all))
        {
            picture.AddPart(kind);
        }
    }
    var gallery = new Window { Width = 1700, Height = 900, Content = picture };
    gallery.Show();
    void SaveParts(string name)
    {
        all.Solve();
        picture.InvalidateVisual();
        Pump(100);
        gallery.CaptureRenderedFrame()!.Save(Path.Combine(folder, name));
        Console.WriteLine(Path.Combine(folder, name));
    }
    SaveParts("49-parts-without-power.png");
    foreach (var terminal in all.Added.SelectMany(added => added.Part.Inside.Append(added.Part)).SelectMany(inner => inner.Terminals).Where(terminal => terminal.IsJack))
    {
        // +24 V on every supply jack and on the inputs that make a part work, 0 V on every common.
        string? rail = terminal.Name is "24V" or "+" or "A1" or "ENA" or "DIR" or "PUL" or "M+" or "FWD" or "SOL" or "FILL" or "HEAT" or "FAN" or "RED" or "GRN" or "DO1" or "DO6"
            || (terminal.Part is PLCSim.Core.Station.DigitDisplay && terminal.Name is ("4" or "1")) || "CY2.OUT" == terminal.ToString() ? "PS.+V"
            : terminal.Name is "0V" or "-" or "A2" or "M-" ? "PS.-V" : null;
        if (null != rail)
        {
            all.TryPatch(rail, terminal.ToString());
        }
    }
    all.Wires.RemoveAll(wire => "PM1.+" == wire.To.ToString());
    all.TryPatch("MD1.TACH", "PM1.+");
    ((PLCSim.Core.Station.ProximitySensor)all.Part("PX1")).ChangeTarget();
    ((PLCSim.Core.Station.BeamSensor)all.Part("PE1")).Blocked = true;
    ((PLCSim.Core.Station.Thumbwheel)all.Part("TW1")).Turn(7);
    ((PLCSim.Core.Station.ChangeoverSwitch)all.Part("LS1")).Actuated = true;
    ((PLCSim.Core.Station.Switch)all.Part("ES1")).Actuated = true;
    all.Parts.OfType<PLCSim.Core.Station.ThreePositionSwitch>().First().Turn(1);
    for (int i = 0; i < 500; ++i)
    {
        all.Solve();
        all.Advance(0.0125);
    }
    all.Solve();
    all.Wires.Clear(); // the leads would cover the parts; one frame still shows them working
    picture.InvalidateVisual();
    Pump(100);
    gallery.CaptureRenderedFrame()!.Save(Path.Combine(folder, "50-parts-working.png"));
    Console.WriteLine(Path.Combine(folder, "50-parts-working.png"));
    gallery.Close();
}
return 0;
