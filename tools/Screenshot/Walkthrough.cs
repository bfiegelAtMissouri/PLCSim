// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Collections;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using PLCSim.App;
using PLCSim.Core.Data;
using PLCSim.Core.Station;

/// <summary>
/// Follows docs/GUIDE.md as a student does, with mouse clicks and typing only, and then makes the mistakes students make. Each
/// step prints "ok" or "WRONG"; the tool's exit code is the number of wrong ones. When the guide changes, change this too.
/// </summary>
internal sealed class Walkthrough(Window window, MainView view, Action<int> pump, Action<string> save)
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    private int wrong;

    private T Find<T>() where T : Visual => view.GetVisualDescendants().OfType<T>().First();

    private LadderView Ladder => Find<LadderView>();

    private PLCSim.Core.Controller Device => (PLCSim.Core.Controller)Field(view, "controller")!;

    private StationView Bench => Find<StationView>();

    private static object? Field(object owner, string name) => owner.GetType().GetField(name, Hidden)!.GetValue(owner);

    private static object? Property(object owner, string name) => owner.GetType().GetProperty(name, Hidden)?.GetValue(owner);

    private string Message => ((TextBlock)Field(view, "messageText")!).Text ?? "";

    private string Mode => ((TextBlock)Field(view, "modeText")!).Text ?? "";

    private void Check(string what, bool right, string detail = "")
    {
        Console.WriteLine($"{(right ? "ok   " : "WRONG")} {what}{(right || 0 == detail.Length ? "" : ": " + detail)}");
        wrong += right ? 0 : 1;
    }

    // The mouse and the keyboard ----------------------------------------------------------------------------------

    private void Press(Visual on, Point at, MouseButton button = MouseButton.Left, bool release = true)
    {
        var top = TopLevel.GetTopLevel(on)!;
        var point = on.TranslatePoint(at, top)!.Value;
        top.MouseMove(point);
        top.MouseDown(point, button);
        if (release)
        {
            top.MouseUp(point, button);
        }
        pump(60);
    }

    private void Click(Control control) => Press(control, new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));

    private Button Button(string text) => view.GetVisualDescendants().OfType<Button>().First(b => text == b.Content as string && b.IsEffectivelyVisible);

    private void Click(string button) => Click(Button(button));

    private void Pick(string button, string choice)
    {
        var owner = Button(button);
        var groups = ((MenuFlyout)owner.Flyout!).Items.OfType<MenuItem>().ToList();
        var group = groups.First(i => choice == i.Header as string || i.Items.OfType<MenuItem>().Any(inner => choice == inner.Header as string));
        var item = choice == group.Header as string ? group : group.Items.OfType<MenuItem>().First(i => choice == i.Header as string);
        for (int tries = 0; tries < 5 && null == TopLevel.GetTopLevel(group); ++tries)
        {
            Click(owner); // the first click may only close another popup
            pump(100);
        }
        if (!ReferenceEquals(group, item))
        {
            Click(group);
            pump(200);
        }
        Click(item);
        pump(200);
        if (Asked)
        {
            Click("Go on without saving");
            pump(200);
        }
    }

    private bool Asked => view.GetVisualDescendants().OfType<QuestionPanel>().Any(panel => panel.IsEffectivelyVisible);

    private void Type(Control into, string text)
    {
        var top = TopLevel.GetTopLevel(into)!;
        top.KeyPress(Avalonia.Input.Key.A, RawInputModifiers.Control, PhysicalKey.A, null);
        top.KeyPress(Avalonia.Input.Key.A, RawInputModifiers.Meta, PhysicalKey.A, null);
        if (0 == text.Length)
        {
            top.KeyPress(Avalonia.Input.Key.Delete, RawInputModifiers.None, PhysicalKey.Delete, null);
        }
        else
        {
            top.KeyTextInput(text);
        }
        pump(60);
    }

    private void Key(Key key, RawInputModifiers modifiers = RawInputModifiers.None, Control? on = null)
    {
        ((null == on ? null : TopLevel.GetTopLevel(on)) ?? window).KeyPress(key, modifiers, PhysicalKey.None, null);
        pump(80);
    }

    private void Tool(string entry)
    {
        var row = Find<Toolbox>().GetVisualDescendants().OfType<TextBlock>().First(t => entry == t.Text && t.IsEffectivelyVisible);
        row.BringIntoView();
        pump(60);
        Click(row);
    }

    private IEnumerable<object> LadderHits(string kind) => ((IEnumerable)Field(Ladder, "hits")!).Cast<object>().Where(h => h.GetType().Name == kind);

    private void ClickRung(int rung)
    {
        var area = (Rect)Property(LadderHits("RungHit").First(h => rung == (int)Property(h, "Rung")!), "Area")!;
        Show(area);
        Press(Ladder, new Point(area.X + 10, area.Y + 10));
    }

    private void Show(Rect area)
    {
        Ladder.BringIntoView(area.Inflate(20));
        pump(60);
    }

    /// <summary>Clicks an operand and types into the box that opens, as a student does.</summary>
    private void Operand(int rung, string mnemonic, int index, string text, bool enter = true, string? type = null, string? length = null)
    {
        var hit = LadderHits("OperandHit").First(h => rung == (int)Property(h, "Rung")! && index == (int)Property(h, "Index")!
            && mnemonic == ((PLCSim.Core.Ladder.InstructionElement)Property(h, "Element")!).Mnemonic);
        var area = (Rect)Property(hit, "Area")!;
        Show(area);
        Press(Ladder, area.Center);
        var editor = (OperandEditor)Field(view, "operandEditor")!;
        if (!editor.Popup.IsOpen)
        {
            Console.WriteLine($"      (no box opened for {mnemonic} operand {index}: {Message})");
            return;
        }
        pump(60);
        var box = (Control)Field(editor, "entry")!;
        Type(box, text);
        if (null != type)
        {
            ((ComboBox)Field(editor, "createType")!).SelectedItem = type;
        }
        if (null != length)
        {
            var size = (Control)Field(editor, "createLength")!;
            Click(size);
            Type(size, length);
        }
        if (enter)
        {
            Key(Avalonia.Input.Key.Enter, on: box);
            if (editor.Popup.IsOpen)
            {
                Key(Avalonia.Input.Key.Enter, on: box); // the first Enter closed the list of tags
            }
        }
    }

    private IEnumerable<object> StationHits(string kind) => ((IEnumerable)Field(Bench, "hits")!).Cast<object>().Where(h => h.GetType().Name == kind);

    private Point OnStation(Point design)
    {
        double scale = (double)Property(Bench, "Scale")!;
        return new Point((double)Property(Bench, "OffsetX")! + design.X * scale, design.Y * scale);
    }

    private Point SwitchAt(string id) => OnStation(((Rect)Property(StationHits("SwitchHit").First(h => id == ((Switch)Property(h, "Switch")!).Id), "Area")!).Center);

    private void Hold(string id, bool down)
    {
        if (down)
        {
            Press(Bench, SwitchAt(id), release: false);
        }
        else
        {
            window.MouseUp(Bench.TranslatePoint(SwitchAt(id), window)!.Value, MouseButton.Left);
        }
        pump(150);
    }

    private void Tap(string id)
    {
        Hold(id, true);
        Hold(id, false);
    }

    private Point Jack(string part, string name) => OnStation(((Rect)Property(StationHits("JackHit").First(h => part == ((Terminal)Property(h, "Terminal")!).Part.Id
        && name == ((Terminal)Property(h, "Terminal")!).Name), "Area")!).Center);

    private void Lead(string from, string to)
    {
        foreach (string jack in new[] { from, to })
        {
            string[] names = jack.Split('.', 2);
            Press(Bench, Jack(names[0], names[1]));
        }
    }

    private bool Lit(string id) => ((Light)Bench.Station!.Part(id)).Lit;

    // The guide ---------------------------------------------------------------------------------------------------

    /// <summary>Which of the parts to do, when several runs share them: the number of this run, and how many there are.</summary>
    public (int Run, int Of) Share { get; init; } = (0, 1);

    private int partsSeen;

    /// <summary>The parts of the walk. Every four begin on a new project, so three runs can share them.</summary>
    private const int PartCount = 12;

    public int Run(bool mistakes)
    {
        if (mistakes)
        {
            Part("mistakes in the ladder", LadderMistakes);
            Part("mistakes in the wiring", WiringMistakes);
            Part("unsaved work", UnsavedWork);
            Part("mistakes in the tags", TagMistakes);
            Console.WriteLine($"{wrong} wrong");
            return wrong;
        }
        Part("the CompactLogix example", Example);
        Part("a first rung", FirstRung);
        Part("a timer", AddTimer);
        Part("the practice problems", Practice);
        Part("the Micro820 example", MicroExample);
        Part("a bench wired by hand", WireABench);
        Part("a return", ReturnEarly);
        Part("a copy", CopyData);
        Part("parts that move", PartsThatMove);
        Part("a motion bench", MotionBench);
        Part("a counter module", CounterModuleAtTheStation);
        Part("a motor's speed", SpeedControl);
        Console.WriteLine($"{wrong} wrong");
        return wrong;
    }

    /// <summary>Clicks, drags, types, and presses keys at random for a time, and checks that nothing crashes and that the project
    /// opens again from its text. The same seed gives the same choices.</summary>
    public int Monkey(int seed, int seconds)
    {
        var random = new Random(seed);
        string[] words = ["Start", "Flash", "1000", "Local:1:I.Data.2", "Local:1:O.Data.0", "Flash.DN", "Many[2]", "?", "", "-5", "1.5", "a b", "(", "\"x\"", "'x'", "T#2s", "_IO_EM_DI_04", "XIC(Start)OTE(Motor);",
            "XIC Start OTE Motor", "[XIC(A),XIC(B)]TON(T1,500,0);", "CPT(D,A+B*2);", "x := x + 1;", "IF a THEN b := 1; END_IF;", "FOR i := 0 TO 10 DO", "TIMER", "99999999999"];
        string[] avoid = ["Open...", "Save L5X...", "Save bench...", "Save program...", "From a file...", "Report on GitHub", "Open log folder", "Report a problem", "Copy report"];
        Key[] keys = [Avalonia.Input.Key.Delete, Avalonia.Input.Key.Enter, Avalonia.Input.Key.Escape, Avalonia.Input.Key.Up, Avalonia.Input.Key.Down, Avalonia.Input.Key.Tab];
        Key[] commands = [Avalonia.Input.Key.Z, Avalonia.Input.Key.Y, Avalonia.Input.Key.C, Avalonia.Input.Key.X, Avalonia.Input.Key.V, Avalonia.Input.Key.R];
        var last = new Queue<string>();
        var end = DateTime.Now.AddSeconds(seconds);
        int steps = 0;
        bool Crashed() => null != CrashLog.Folder && Directory.Exists(CrashLog.Folder) && Directory.GetFiles(CrashLog.Folder, "crash-*").Length > 0;
        while (DateTime.Now < end && !Crashed())
        {
            ++steps;
            string did = "";
            try
            {
                int choice = random.Next(100);
                if (choice < 40)
                {
                    var targets = window.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 4 && c is Avalonia.Controls.Button or TreeViewItem or ComboBox or CheckBox
                        && !avoid.Contains((c as Avalonia.Controls.Button)?.Content as string)).ToList();
                    var target = targets[random.Next(targets.Count)];
                    did = $"click {target.GetType().Name} {(target as ContentControl)?.Content ?? (target as TreeViewItem)?.Header}";
                    if (target is Avalonia.Controls.Button { Flyout: MenuFlyout menu } owner)
                    {
                        var items = menu.Items.OfType<MenuItem>().SelectMany(i => 0 == i.ItemCount ? [i] : i.Items.OfType<MenuItem>()).ToList();
                        var item = items[random.Next(items.Count)];
                        did += $" > {item.Header}";
                        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    }
                    else if (target is Avalonia.Controls.Button button)
                    {
                        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                    }
                    else if (target is TreeViewItem item)
                    {
                        item.IsSelected = true;
                    }
                    else if (target is ComboBox { ItemCount: > 0 } box)
                    {
                        box.SelectedIndex = random.Next(box.ItemCount);
                    }
                }
                else if (choice < 52)
                {
                    var rows = Find<Toolbox>().GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is { Length: > 1 and < 40 } and not "Toolbox").ToList();
                    if (0 == rows.Count)
                    {
                        Find<Toolbox>().GetVisualDescendants().OfType<TextBox>().First().Text = ""; // a search that found nothing
                        continue;
                    }
                    var row = rows[random.Next(rows.Count)];
                    did = $"toolbox {row.Text}";
                    row.BringIntoView();
                    pump(20);
                    Press(row, new Point(3, 3));
                }
                else if (choice < 80)
                {
                    var views = view.GetVisualDescendants().OfType<Control>().Where(c => c is LadderView or StationView or DiagramView && c.IsEffectivelyVisible).ToList();
                    if (0 == views.Count)
                    {
                        continue;
                    }
                    var target = views[random.Next(views.Count)];
                    double height = Math.Min(target.Bounds.Height, 400);
                    var at = new Point(random.NextDouble() * target.Bounds.Width, random.NextDouble() * height);
                    var to = new Point(random.NextDouble() * target.Bounds.Width, random.NextDouble() * height);
                    bool right = 0 == random.Next(12), drag = 0 == random.Next(3);
                    did = $"{(right ? "right " : "")}{(drag ? "drag" : "press")} {target.GetType().Name} {at} {to}";
                    if (target.TranslatePoint(at, window) is { } from && target.TranslatePoint(to, window) is { } until)
                    {
                        var which = right ? MouseButton.Right : MouseButton.Left;
                        window.MouseMove(from);
                        window.MouseDown(from, which);
                        if (drag)
                        {
                            window.MouseMove(until);
                        }
                        window.MouseUp(drag ? until : from, which);
                    }
                }
                else if (choice < 92)
                {
                    string word = words[random.Next(words.Length)];
                    var editor = (OperandEditor)Field(view, "operandEditor")!;
                    if (editor.Popup.IsOpen)
                    {
                        did = $"operand {word}";
                        ((AutoCompleteBox)Field(editor, "entry")!).Text = word;
                        editor.GetType().GetMethod("Accept", Hidden)!.Invoke(editor, []);
                    }
                    else
                    {
                        var boxes = view.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible && !b.IsReadOnly).ToList();
                        var box = boxes[random.Next(boxes.Count)];
                        did = $"type {word} into {box.PlaceholderText}";
                        box.Text = word;
                    }
                }
                else
                {
                    bool command = 0 == random.Next(2);
                    var key = command ? commands[random.Next(commands.Length)] : keys[random.Next(keys.Length)];
                    did = $"key {(command ? "Ctrl+" : "")}{key}";
                    Key(key, command ? RawInputModifiers.Control : RawInputModifiers.None);
                }
                last.Enqueue(did);
                if (last.Count > 25)
                {
                    last.Dequeue();
                }
                pump(10);
                if (0 == steps % 10 && SaveAndOpen() is { } problem)
                {
                    Check("the project opens again", false, problem);
                    break;
                }
            }
            catch (Exception exception)
            {
                Check(did, false, (exception.InnerException ?? exception).ToString());
                break;
            }
        }
        Check($"seed {seed}: {steps} random steps without a crash", !Crashed() && 0 == wrong);
        if (Crashed() || wrong > 0)
        {
            Console.WriteLine("      " + string.Join("\n      ", last));
            foreach (string file in Directory.Exists(CrashLog.Folder) ? Directory.GetFiles(CrashLog.Folder!, "crash-*.txt").Take(1) : [])
            {
                Console.WriteLine(string.Join("\n", File.ReadAllLines(file).Take(22)));
            }
        }
        return wrong;
    }

    /// <summary>Saves the project as text, opens the text, and saves that. Returns how the two differ, or null.</summary>
    private string? SaveAndOpen()
    {
        string text = (string)view.GetType().GetMethod("ProjectText", Hidden)!.Invoke(view, [])!;
        string again;
        if (PLCSim.Core.L5X.L5xFile.IsBench(text))
        {
            var bench = PLCSim.Core.Station.Bench.Create();
            PLCSim.Core.L5X.L5xFile.RestoreStation(text, bench);
            again = PLCSim.Core.L5X.L5xFile.SaveBench(bench);
        }
        else
        {
            var loaded = PLCSim.Core.L5X.L5xFile.Load(text);
            var lab = PLCSim.Core.Station.LabStation.Create(loaded);
            PLCSim.Core.L5X.L5xFile.RestoreStation(text, lab);
            again = PLCSim.Core.L5X.L5xFile.Save(loaded, lab);
        }
        string[] Lines(string t) => t.Split('\n').SelectMany(line => System.Text.RegularExpressions.Regex.Match(line, @"^\s*<\?PLCSim-program (\S+) (\S+)\?>") is { Success: true } m
            ? System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(m.Groups[2].Value.PadRight((m.Groups[2].Value.Length + 3) / 4 * 4, '='))).Split('\n')
                .Where(inner => !inner.Contains("<Data ", StringComparison.Ordinal)) // opening a bench is a power-up, which sets the values that are not retained
            : [line]).ToArray();
        var (a, b) = (Lines(text), Lines(again));
        for (int i = 0; i < Math.Max(a.Length, b.Length); ++i)
        {
            if (a.ElementAtOrDefault(i) != b.ElementAtOrDefault(i))
            {
                return $"line {i}\n   saved  {a.ElementAtOrDefault(i)}\n   again  {b.ElementAtOrDefault(i)}";
            }
        }
        return null;
    }

    private void Part(string name, Action steps)
    {
        if (partsSeen++ * Share.Of / PartCount != Share.Run)
        {
            return;
        }
        Console.WriteLine($"--- {name}");
        try
        {
            steps();
        }
        catch (Exception exception)
        {
            Check(name, false, exception.ToString());
        }
        if (window.GetVisualDescendants().OfType<CrashReportPanel>().Any() || Directory.Exists(CrashLog.Folder) && Directory.GetFiles(CrashLog.Folder, "crash-*").Length > 0)
        {
            Check("no crash report", false, name);
        }
        save($"walk-{name.Replace(' ', '-')}.png");
    }

    private void Example()
    {
        Click("Run");
        Tap("DI2");
        Check("DI 2 turns on DO 0, which stays on", Lit("DO0"));
        pump(3100);
        Check("DO 1 turns on after 3 seconds", Lit("DO1"));
        Tap("DI3");
        Check("DI 3 turns both off", !Lit("DO0") && !Lit("DO1"));
        for (int i = 0; i < 5; ++i)
        {
            Tap("DI4");
        }
        Check("five presses of DI 4 turn on DO 5", Lit("DO5"));
        Tap("DI5");
        Check("DI 5 turns it off", !Lit("DO5"));
    }

    private void FirstRung()
    {
        Pick("New", "CompactLogix lab station");
        ClickRung(0);
        Tool("XIC");
        Tool("OTE");
        Check("XIC and OTE are in the rung", "XIC(?)OTE(?);" == Ladder.Routine!.Rungs[0].Text, Ladder.Routine.Rungs[0].Text);
        Operand(0, "XIC", 0, "Local:1:I.Data.2");
        Operand(0, "OTE", 0, "Local:1:O.Data.0");
        Check("the rung is the guide's", "XIC(Local:1:I.Data.2)OTE(Local:1:O.Data.0);" == Ladder.Routine.Rungs[0].Text, Ladder.Routine.Rungs[0].Text);
        Click("Run");
        Check("it runs", "Rem Run" == Mode, Mode + " " + Message);
        Hold("DI2", true);
        Check("DO 0 is lit while DI 2 is held", Lit("DO0"));
        Hold("DI2", false);
        Check("and dark after", !Lit("DO0"));
    }

    private void AddTimer()
    {
        Click("Program");
        Tool("Rung");
        Tool("XIO");
        Tool("TON");
        Operand(1, "TON", 0, "Flash");
        Operand(1, "TON", 1, "1000");
        Operand(1, "XIO", 0, "Flash.DN");
        Tool("Rung");
        Tool("GE");
        Tool("OTE");
        Operand(2, "GE", 0, "Flash.ACC");
        Operand(2, "GE", 1, "500");
        Operand(2, "OTE", 0, "Local:1:O.Data.1");
        Check("the rungs are the guide's", 3 == Ladder.Routine!.Rungs.Count && "XIO(Flash.DN)TON(Flash,1000,?);" == Ladder.Routine.Rungs[1].Text
            && "GE(Flash.ACC,500)OTE(Local:1:O.Data.1);" == Ladder.Routine.Rungs[2].Text, string.Join(" | ", Ladder.Routine.Rungs.Select(r => r.Text)));
        Check("the preset is in the timer", 1000 == Ladder.Controller!.Tags.Find("Flash")?.Ref.Member("PRE")!.Value.GetInteger(),
            $"{Ladder.Controller.Tags.Find("Flash")?.Ref.Member("PRE")!.Value.GetInteger()}");
        Click("Run");
        Check("it runs", "Rem Run" == Mode, Mode + " " + Message);
        int changes = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < 3000)
        {
            bool before = Lit("DO1");
            pump(50);
            changes += before != Lit("DO1") ? 1 : 0;
        }
        Check("DO 1 flashes", changes is >= 5 and <= 7, $"{changes} changes in 3 seconds");
    }

    private void Practice()
    {
        Click("Program");
        Key(Avalonia.Input.Key.R, RawInputModifiers.Control);
        Tool("XIC");
        Tool("Branch");
        Check("a branch is in the rung", Ladder.Routine!.Rungs[^1].Text.Contains('['), Ladder.Routine.Rungs[^1].Text);
        Click("Delete rung");
        var text = view.GetVisualDescendants().OfType<TextBox>().First(b => (b.PlaceholderText ?? "").StartsWith("Rung text", StringComparison.Ordinal));
        foreach (string rung in new[]
        {
            "XIC(Local:1:I.Data.0)XIC(Local:1:I.Data.1)OTE(Local:1:O.Data.2);", "[XIC(Local:1:I.Data.0),XIC(Local:1:I.Data.1)]OTE(Local:1:O.Data.3);",
            "[XIC(Local:1:I.Data.4),XIC(Local:1:O.Data.4)]XIO(Local:1:I.Data.5)OTE(Local:1:O.Data.4);",
        })
        {
            Click(text);
            Type(text, rung);
            Click("Insert as new rung");
        }
        Click("Run");
        Tap("DI0");
        Check("one switch: DO 3 only", !Lit("DO2") && Lit("DO3"));
        Tap("DI1");
        Check("both switches: DO 2 too", Lit("DO2") && Lit("DO3"));
        Tap("DI4");
        Check("DI 4 turns on DO 4", Lit("DO4"));
        Tap("DI5");
        Check("DI 5 turns it off", !Lit("DO4"));
    }

    private void MicroExample()
    {
        Pick("New", "Micro820 bench, wired example");
        Click("Run");
        Tap("PB1");
        Check("the green light stays on", Lit("LT1") && !Lit("LT2"));
        pump(3100);
        Check("the amber light follows", Lit("LT2"));
        Tap("PB2");
        Check("the red button turns both off", !Lit("LT1") && !Lit("LT2"));
    }

    private void WireABench()
    {
        Pick("New", "Empty bench");
        Pick("Add part", "Micro820 controller...");
        Click("Empty program");
        Pick("Add part", "Pushbutton, normally open");
        Pick("Add part", "Light, green");
        foreach (var (from, to) in new[] { ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PS.-V", "PLC1.COM0"), ("PS.+V", "PB1.A"), ("PB1.B", "PLC1.I-04"), ("PS.+V", "PLC1.CM0"),
            ("PLC1.O-00", "LT1.+"), ("LT1.-", "PS.-V") })
        {
            Lead(from, to);
        }
        Check("eight leads", 8 == Bench.Station!.PatchLeads.Count(), string.Join(" ", Bench.Station.PatchLeads.Select(l => $"{l.From}>{l.To}")));
        ClickRung(0);
        Tool("Direct Contact");
        Tool("Direct Coil");
        Operand(0, "XIC", 0, "_IO_EM_DI_04");
        Operand(0, "OTE", 0, "_IO_EM_DO_00");
        Click("Run");
        Check("it runs", "PLC1: Run" == Mode, Mode + " " + Message);
        Hold("PB1", true);
        Check("the light is lit while the button is held", Lit("LT1"));
        Hold("PB1", false);
        Check("and dark after", !Lit("LT1"));
    }

    /// <summary>Clicks the place on an added part that does something, such as the target of a sensor.</summary>
    private void Act(string id, int index = 0)
    {
        var added = Bench.Station!.Added.First(a => id == a.Part.Id);
        var area = new Rect(added.X, added.Y, added.Kind.Width, added.Kind.Height);
        Press(Bench, OnStation(StationHits("ActionHit").Select(h => (Rect)Property(h, "Area")!).Where(a => area.Contains(a.Center)).ElementAt(index).Center));
    }

    private sealed class CountingSpeaker : ISpeaker
    {
        public int Starts { get; private set; }

        public int Stops { get; private set; }

        public void Start() => ++Starts;

        public void Stop() => ++Stops;
    }

    private void PartsThatMove()
    {
        Pick("New", "Empty bench");
        foreach (string part in new[] { "Inductive sensor (metal only)", "Air cylinder, spring return", "Selector switch, three positions", "Motor with speed control", "Emergency stop", "Pushbuttons and lights" })
        {
            Pick("Add part", part);
        }
        foreach (var (from, to) in new[] { ("PS.+V", "PX1.24V"), ("PS.-V", "PX1.0V"), ("PS.+V", "CY1.24V"), ("PS.-V", "CY1.0V"), ("PX1.OUT", "CY1.SOL"), ("PS.+V", "ES1.A"), ("ES1.B", "SS1.COM"),
            ("PS.+V", "MD1.24V"), ("PS.-V", "MD1.0V"), ("SS1.L", "MD1.REV"), ("SS1.R", "MD1.FWD"), ("CY1.EXT", "BL1_L3.+"), ("BL1_L3.-", "PS.-V") })
        {
            Lead(from, to);
        }
        Check("thirteen leads", 13 == Bench.Station!.PatchLeads.Count());
        Act("PX1");
        pump(1200);
        Check("the sensor sends the cylinder out, and its light comes on", Lit("BL1_L3"));
        Act("PX1");
        pump(1200);
        Check("it springs back with plastic there", !Lit("BL1_L3") && 0 == ((AirCylinder)Bench.Station.Part("CY1")).Position);
        var drive = (MotorDrive)Bench.Station.Part("MD1");
        Act("SS1", 1);
        pump(1500);
        Check("the switch to the right runs the motor", drive.Speed > 0.3, $"{drive.Speed}");
        Act("SS1", 0);
        Act("SS1", 0);
        pump(2000);
        Check("and to the left reverses it", drive.Speed < -0.3, $"{drive.Speed}");
        Tap("ES1");
        pump(3500);
        Check("the emergency stop stops it, and stays in", 0 == drive.Speed && ((Switch)Bench.Station.Part("ES1")).Actuated, $"{drive.Speed}");
        Act("MD1");
        Check("the load goes on", drive.Loaded);

        // A buzzer uses the speaker until it is muted. A stand-in for the speaker counts.
        var speaker = new CountingSpeaker();
        Sounder.Speaker = speaker;
        Pick("Add part", "Buzzer");
        Lead("PS.+V", "BZ1.+");
        Lead("BZ1.-", "PS.-V");
        pump(200);
        Check("the buzzer sounds", (1, 0) == (speaker.Starts, speaker.Stops), $"{speaker.Starts} {speaker.Stops}");
        Act("BZ1");
        pump(200);
        Check("a click mutes it", (1, 1) == (speaker.Starts, speaker.Stops));
        Act("BZ1");
        pump(200);
        Pick("New", "Empty bench");
        pump(200);
        Check("a new bench is silent", (2, 2) == (speaker.Starts, speaker.Stops));
        Sounder.Speaker = null;
    }

    private void CounterModuleAtTheStation()
    {
        Pick("New", "Empty bench");
        Pick("Add part", "1734-IK, for the CompactLogix");
        Check("a bench takes no 1734-IK", 0 == Bench.Station!.Added.Count && Message.Contains("lab station", StringComparison.Ordinal), Message);
        Pick("Add part", "2080-MOT-HSC plug-in, for a Micro820");
        Check("a plug-in needs a Micro820", 0 == Bench.Station.Added.Count && Message.Contains("Micro820", StringComparison.Ordinal), Message);
        Pick("New", "CompactLogix lab station");
        Pick("Add part", "1734-IK, for the CompactLogix");
        Pick("Add part", "Motor with fast encoder");
        Act("CT4", 0);
        pump(100);
        var panel = view.GetVisualDescendants().OfType<CounterPanel>().First();
        Check("its settings open", panel.IsVisible);
        var lists = panel.GetVisualDescendants().OfType<ComboBox>().ToList();
        var rollover = panel.GetVisualDescendants().OfType<TextBox>().First(box => 120 == box.Width);
        Click(rollover);
        Type(rollover, "0");
        Click("OK");
        Check("a rollover of 0 is refused", panel.IsVisible);
        Click(rollover);
        Type(rollover, "16777215");
        lists[0].SelectedIndex = 3; // encoder X4
        lists[1].SelectedIndex = 2; // 5 kHz
        Click("OK");
        Check("the settings are taken", !panel.IsVisible);
        foreach (string lead in new[] { "TB.24V>ME1.24V", "TB.0V>ME1.0V", "ME1.A>CT4.A", "ME1.B>CT4.B", "ME1.0V>CT4.Aret", "CT4.Aret>CT4.Bret", "TB.24V>ME1.M+", "ME1.0V>ME1.M-" })
        {
            Lead(lead.Split('>')[0], lead.Split('>')[1]);
        }
        ClickRung(0);
        Tool("GE");
        Tool("OTE");
        Operand(0, "GE", 0, "Local:4:I.PresentData");
        Operand(0, "GE", 1, "20000");
        Operand(0, "OTE", 0, "Local:1:O.Data.0");
        ClickRung(0);
        Tool("Rung");
        Tool("XIC");
        Tool("OTE");
        Operand(1, "XIC", 0, "Local:1:I.Data.4");
        Operand(1, "OTE", 0, "Local:4:O.Control.0");
        // The motor has turned since it was wired; start the count again.
        Click("Run");
        Tap("DI4");
        pump(2000);
        long count = ((CounterTerminals)Bench.Station!.Part("CT4")).Module.Present;
        Check("the module counts the encoder", count is > 4000 and < 20000, $"{count}");
        Check("the light waits for the count", !Lit("DO0"));
        pump(5000);
        Check("and comes on", Lit("DO0"));
        save("counter-module.png");
        Tap("DI4");
        pump(200);
        Check("the button clears the count", !Lit("DO0"));
    }

    private void SpeedControl()
    {
        Pick("New", "Micro820 motor speed control");
        Click("Run");
        Press(Bench, SwitchAt("SS1"));
        pump(5000);
        var motor = (EncoderMotor)Bench.Station!.Part("ME1");
        Check("the motor reaches the speed of the knob", Math.Abs(motor.Speed - 0.51) < 0.03, $"{motor.Speed:0.00}");
        Act("ME1", 0);
        pump(5000);
        Check("and comes back to it with a load on", motor.Loaded && Math.Abs(motor.Speed - 0.51) < 0.03, $"{motor.Speed:0.00}");
        save("speed-control.png");
    }

    private void MotionBench()
    {
        Pick("New", "Micro820 motion bench");
        Click("Run");
        var slide = (StepperSlide)Bench.Station!.Part("SM1");
        for (int i = 0; i < 12; ++i)
        {
            Act("EN1", 1);
        }
        pump(2800);
        Tap("PB1");
        pump(2900);
        Check("the slide goes home", 0 == slide.Position, $"{slide.Position}");
        Tap("PB2");
        pump(1700);
        Check("and to the 12 steps set with the encoder", (12, 0) == (slide.Position, slide.LostSteps), $"{slide.Position}, {slide.LostSteps} lost");
        Check("the servo's arm follows", Math.Abs(((ServoArm)Bench.Station.Part("SV1")).Angle - 21.1) < 0.3);
    }

    private void ReturnEarly()
    {
        Pick("New", "Micro820 bench, wired example");
        ClickRung(0);
        Tool("Rung");
        Tool("Reverse Contact");
        Tool("Return");
        Operand(1, "XIO", 0, "Stop");
        Check("the return is the guide's, after the first rung", "XIO(Stop)RET();" == Ladder.Routine!.Rungs[1].Text, string.Join(" | ", Ladder.Routine.Rungs.Select(r => r.Text)));
        Click("Run");
        Tap("PB1");
        Check("the green light turns on", Lit("LT1"), Mode + " " + Message);
        Hold("PB2", true);
        Check("the motor is off and its light stays on", Lit("LT1") && false == Ladder.Controller!.Tags.Find("Motor")!.Ref.GetBool());
        Hold("PB2", false);
        Check("the light goes off when the button is let go", !Lit("LT1"));
    }

    private void CopyData()
    {
        Click("Program");
        int rung = Ladder.Routine!.Rungs.Count;
        ClickRung(rung - 1);
        Tool("Rung");
        Tool("Direct Contact");
        Tool("Copy");
        Operand(rung, "XIC", 0, "Start");
        Operand(rung, "COP", 0, "Copy1");
        Operand(rung, "COP", 1, "Speed", type: "REAL");
        Operand(rung, "COP", 2, "0");
        Operand(rung, "COP", 3, "Words[0]", type: "UINT", length: "2");
        Operand(rung, "COP", 4, "0");
        Operand(rung, "COP", 5, "2");
        Operand(rung, "COP", 6, "FALSE");
        Check("the copy is the guide's", "XIC(Start)COP(Copy1,Speed,0,Words[0],0,2,FALSE);" == Ladder.Routine.Rungs[^1].Text, Ladder.Routine.Rungs[^1].Text);
        save("walk-copy-rung.png");
        var tags = Ladder.Controller!.Tags;
        Check("the new variables have their types", "COP" == tags.Find("Copy1")?.Type.Name && "REAL" == tags.Find("Speed")?.Type.Name && "UINT" == tags.Find("Words")?.Type.Name && 2 == tags.Find("Words")!.Dimensions[0]);
        Tree("Global Variables");
        var list = (ListBox)Field(Find<TagsView>(), "list")!;
        Check("no Logix status flags in a Micro820's variables", !list.Items.Cast<TagRow>().Any(row => row.TagName.StartsWith("S:", StringComparison.Ordinal)));
        void Scroll(string name)
        {
            list.ScrollIntoView(list.Items.Cast<TagRow>().First(row => name == row.TagName)); // as a student scrolls the list
            pump(100);
        }
        Scroll("Speed");
        Click(Find<TagsView>().GetVisualDescendants().OfType<TextBlock>().First(t => "Speed" == t.Text && t.IsEffectivelyVisible));
        var value = view.GetVisualDescendants().OfType<TextBox>().First(box => "Value" == box.PlaceholderText && box.IsEffectivelyVisible);
        Click(value);
        Type(value, "1.5");
        Check("the value is typed", "1.5" == value.Text, value.Text ?? "");
        Press(Button("Set value"), new Point(10, 10), release: false);
        pump(150); // a person holds the button a moment
        Check("and stays while the button is pressed", "1.5" == value.Text, value.Text ?? "");
        window.MouseUp(Button("Set value").TranslatePoint(new Point(10, 10), window)!.Value, MouseButton.Left);
        pump(60);
        Check("Speed is 1.5", 1.5f == tags.Find("Speed")!.Ref.GetReal(), Message);
        Click("Run");
        Tap("PB1");
        long Word(int i) => tags.Find("Words")!.Data[2 * i] + 256 * tags.Find("Words")!.Data[2 * i + 1];
        Check("the words are 0 and 16320", 0 == Word(0) && 16320 == Word(1), $"{Word(0)} {Word(1)} {Mode} {Message}");
        Scroll("Words");
        var words = Find<TagsView>().GetVisualDescendants().OfType<TextBlock>().First(t => "Words" == t.Text && t.IsEffectivelyVisible);
        var arrow = words.GetVisualAncestors().OfType<Grid>().First().GetVisualDescendants().OfType<TextBlock>().First(t => t != words && t.Text is "▸" or "▾" or "+" or "▶" or "►");
        Click(arrow);
        list.ScrollIntoView(list.Items.Count - 1);
        pump(150);
        Check("the arrow shows the two elements", list.Items.Cast<TagRow>().Any(row => "Words" == row.TagName && "[1]" == row.Path && "16320" == row.Value));
    }

    // Mistakes ----------------------------------------------------------------------------------------------------

    private void LadderMistakes()
    {
        Pick("New", "CompactLogix lab station");
        ClickRung(0);
        Tool("XIC");
        Tool("OTE");
        Click("Run");
        Check("missing tags: Run says why", "Rem Prog" == Mode && Message.Contains("missing", StringComparison.Ordinal), Mode + " " + Message);
        // Text that is not an operand must not get into the rung, or the project could not be opened again.
        foreach (string bad in new[] { "a b", "Start)", "Start;", "Start,Stop", "(", "[", "\"", "'", "2x", "Start OTE(Motor", "Tag[", "Tag[1", "Tag.", ".DN", "Local:9:I.Data.0", "Local:1:I.Data.99", "é", "1/0", "<&>" })
        {
            Operand(0, "XIC", 0, bad);
            string rung = Ladder.Routine!.Rungs[0].Text;
            Key(Avalonia.Input.Key.Escape, on: (Control)Field(Field(view, "operandEditor")!, "entry")!);
            string? problem = Reopen();
            Console.WriteLine($"      {rung}   {Message.ReplaceLineEndings(" ")}");
            Check($"\"{bad}\" as a tag: the project still opens", null == problem, $"{rung} {problem}");
            Click("Run");
            Check($"\"{bad}\" as a tag: Run says why not", "Rem Prog" == Mode && Message.Length > 0, Mode + " " + Message);
            Click("Program");
        }
        Operand(0, "XIC", 0, "Start");
        Operand(0, "OTE", 0, "Start");
        Check("a new name makes a BOOL", "BOOL" == Ladder.Controller!.Tags.Find("Start")?.Type.Name);
        Operand(0, "OTE", 0, "");
        Check("an emptied operand is a ? again", Ladder.Routine!.Rungs[0].Text.Contains("OTE(?)", StringComparison.Ordinal), Ladder.Routine.Rungs[0].Text);
        Key(Avalonia.Input.Key.Escape, on: (Control)Field(Field(view, "operandEditor")!, "entry")!);
        var text = view.GetVisualDescendants().OfType<TextBox>().First(b => (b.PlaceholderText ?? "").StartsWith("Rung text", StringComparison.Ordinal));
        foreach (string bad in new[] { "XIC(Start)OTE(Start", "XIC Start OTE Start", "HELLO(1);", "[XIC(Start);", "XIC(Start))OTE(Start);", ")))", "XIC();", "TON(Start);", "XIC(Start)OTE(Start);XIC(Start);", ";;;", "\u0000" })
        {
            Click(text);
            Type(text, bad);
            Click("Accept rung text");
            string? problem = Reopen();
            Console.WriteLine($"      {Ladder.Routine!.Rungs[0].Text}   {Message.ReplaceLineEndings(" ")}");
            Check($"\"{bad}\" as rung text: the project still opens", null == problem, $"{Ladder.Routine!.Rungs[0].Text} {problem}");
            Check($"\"{bad}\" as rung text: a message", Message.Length > 0);
        }
        Click(text);
        Type(text, "XIC(Local:1:I.Data.2)OTE(Local:1:O.Data.0);");
        Click("Accept rung text");
        Click("Run");
        Click(text);
        Type(text, "XIC(Local:1:I.Data.3)OTE(Local:1:O.Data.0);");
        Click("Accept rung text");
        Check("editing in Run is refused with a reason", Message.Contains("running", StringComparison.Ordinal) && Ladder.Routine!.Rungs[0].Text.Contains("Data.2", StringComparison.Ordinal), Message);
        Click("Program");
        Click("Delete rung");
        Click("Delete rung");
        Click("Run");
        Check("a routine with no rungs runs", "Rem Run" == Mode, Mode + " " + Message);
        Click("Program");
        for (int i = 0; i < 40; ++i)
        {
            Click("Undo");
        }
        for (int i = 0; i < 40; ++i)
        {
            Click("Redo");
        }
        Check("Undo and Redo past the ends do nothing bad", 0 == Ladder.Routine!.Rungs.Count, $"{Ladder.Routine.Rungs.Count} rungs");
    }

    /// <summary>Saves the project to text and opens it again beside this one. Returns what went wrong, or null.</summary>
    private string? Reopen()
    {
        try
        {
            string text = (string)view.GetType().GetMethod("ProjectText", Hidden)!.Invoke(view, [])!;
            var again = PLCSim.Core.L5X.L5xFile.Load(text);
            var before = Ladder.Routine!.Rungs.Select(r => r.Text);
            var after = again.Programs[0].Routines[0].Rungs.Select(r => r.Text).ToList();
            return before.SequenceEqual(after) ? null : "reopened as " + string.Join(" | ", after);
        }
        catch (Exception exception)
        {
            return (exception.InnerException ?? exception).Message;
        }
    }

    private void UnsavedWork()
    {
        bool Closes() => view.MayClose(() => { });
        void Cancel()
        {
            Check("a question is asked", Asked);
            save("walk-question.png");
            Click("Cancel");
        }
        Pick("New", "CompactLogix lab station");
        Check("a new project closes without a question", Closes());
        Click("Run");
        Tap("DI2");
        Tap("DI0");
        Check("so does one that only ran", Closes());
        Click("Program");
        ClickRung(0);
        Tool("NOP");
        Check("a changed rung is unsaved work", !Closes());
        Cancel();
        Check("Cancel keeps it", "NOP();" == Ladder.Routine!.Rungs[0].Text, Ladder.Routine.Rungs[0].Text);
        Pick("New", "Micro820 bench, wired example");
        Check("a wired example closes without a question", Closes());
        Click("Run");
        pump(500);
        Check("so does one that only ran", Closes());
        Pick("Add part", "Light, red");
        Check("an added part is unsaved work", !Closes());
        Cancel();

        // Text typed and not accepted is still there after a look at another tab.
        Pick("New", "CompactLogix lab station");
        var name = view.GetVisualDescendants().OfType<TextBox>().First(box => "New routine name" == box.PlaceholderText && box.IsEffectivelyVisible);
        Click(name);
        Type(name, "Words");
        view.GetVisualDescendants().OfType<ComboBox>().First(box => box.IsEffectivelyVisible && box.ItemsSource is IEnumerable items && items.Cast<object>().SequenceEqual(["Ladder", "Text"])).SelectedIndex = 1;
        Click("Add");
        TextBox Editor() => Find<StructuredTextView>().GetVisualDescendants().OfType<TextBox>().First();
        Click(Editor());
        Type(Editor(), "// half done");
        Tree("MainRoutine (main)");
        Tree("Words");
        Check("typed text is still there after another tab", "// half done" == Editor().Text, Editor().Text ?? "");
        Click("Run");
        Check("Run says that the text is not in the controller", Message.Contains("Accept text", StringComparison.Ordinal), Message);
        Check("and it is unsaved work", !Closes());
        Cancel();
    }

    private void Tree(string header)
    {
        var item = view.GetVisualDescendants().OfType<TreeViewItem>().First(i => header == i.Header as string);
        Press(item, new Point(40, 8));
        pump(150);
    }

    private void TagMistakes()
    {
        Pick("New", "CompactLogix lab station");
        Tree("Controller Tags");
        TextBox Box(string placeholder) => view.GetVisualDescendants().OfType<TextBox>().First(box => placeholder == box.PlaceholderText && box.IsEffectivelyVisible);
        void Enter(string box, string text)
        {
            Click(Box(box));
            Type(Box(box), text);
        }
        foreach (string bad in new[] { "", "1st", "a b", "Local:1:I", "Double__Under", new string('x', 60), "S:FS", "<b>" })
        {
            int before = Device.Tags.Tags.Count();
            Enter("New tag name", bad);
            Click("Add tag");
            Check($"\"{bad}\" is refused as a tag name", before == Device.Tags.Tags.Count() && Message.Length > 0, Message);
        }
        Enter("New tag name", "Good");
        Click("Add tag");
        Enter("New tag name", "good");
        Click("Add tag");
        Check("a second tag of the same name is refused", Message.Contains("good", StringComparison.OrdinalIgnoreCase) && Device.Tags.Tags.Count(t => "good" == t.Name.ToLowerInvariant()) == 1, Message);
        foreach (string size in new[] { "0", "-1", "x", "2000000000", "2000000000,2000000000,2000000000", "1,2,3,4" })
        {
            int before = Device.Tags.Tags.Count();
            Enter("New tag name", "Many");
            var count = (TextBox)Field(Find<TagsView>(), "newLength")!;
            Click(count);
            Type(count, size);
            Click("Add tag");
            Check($"{size} elements are refused", before == Device.Tags.Tags.Count(), Message);
            Click(count);
            Type(count, "");
        }
        Console.WriteLine("      " + Message);
    }

    private void WiringMistakes()
    {
        Pick("New", "Empty bench");
        Click("Run");
        Check("Run with no controller says why", Message.Contains("no controller", StringComparison.Ordinal), Message);
        Pick("Add part", "Micro820 controller...");
        Click("Start/stop example");
        Click("Run");
        Check("no wires: the controller has no power", Mode.Contains("No Power", StringComparison.Ordinal), Mode);
        Check("and Run says so", Message.Contains("power", StringComparison.OrdinalIgnoreCase), Message);
        Lead("PS.+V", "PS.-V");
        pump(200);
        Check("a short circuit is reported", null != Bench.CircuitProblem);
        Press(Bench, OnStation(new Point(65, 40)));
        pump(100);
        Pick("New", "Micro820 bench, wired example");
        Click("Run");
        Press(Bench, Jack("PB1", "A"));
        Key(Avalonia.Input.Key.Escape);
        Press(Bench, Jack("LT1", "+"));
        Key(Avalonia.Input.Key.Escape);
        int leads = Bench.Station!.PatchLeads.Count();
        Lead("PB1.A", "PB1.A");
        Check("a lead from a jack to itself is not made", leads == Bench.Station.PatchLeads.Count());
        Press(Bench, OnStation(new Point(130 + 260 + 46, 212 + 20)), MouseButton.Right);
        Check("a right click removes a light and its leads", leads > Bench.Station.PatchLeads.Count(), Message);
        Tap("PB1");
        Check("the program goes on without it", "PLC1: Run" == Mode, Mode);
    }
}
