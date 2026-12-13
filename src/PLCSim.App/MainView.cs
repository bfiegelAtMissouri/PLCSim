// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using PLCSim.Core.Station;

namespace PLCSim.App;

/// <summary>
/// The main view: a toolbar with the controller's mode, the tags at the left, the ladder editor (an instruction
/// toolbar above the routine), the lab station below it, and the selected rung as text at the bottom. The simulated
/// controller and station run in real time on the user interface thread.
/// </summary>
public sealed class MainView : UserControl
{
    /// <summary>The instruction toolbar's tabs, named as in Studio 5000's language element toolbar.</summary>
    private static readonly (string Tab, string[] Items)[] Palette =
    [
        ("Favorites", ["Rung", "Branch", "Leg", "XIC", "XIO", "OTE", "OTL", "OTU", "ONS", "TON", "CTU", "RES"]),
        ("Bit", ["XIC", "XIO", "OTE", "OTL", "OTU", "ONS", "OSR", "OSF"]),
        ("Timer/Counter", ["TON", "TOF", "RTO", "CTU", "CTD", "RES"]),
        ("Compare", ["EQU", "NEQ", "LES", "LEQ", "GRT", "GEQ", "LIM"]),
        ("Compute/Math", ["ADD", "SUB", "MUL", "DIV"]),
        ("Move/Logical", ["MOV", "CLR"]),
        ("Program Control", ["NOP", "AFI"]),
    ];

    private readonly LadderView ladder = new();
    private readonly OperandEditor operandEditor;
    private readonly StationView stationView = new();
    private Station station = null!;
    private readonly TextBlock modeText = new() { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    private readonly TextBlock statusText = new() { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox rungTextBox = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), Watermark = "Rung text, for example XIC(Start)OTE(Motor);" };
    private readonly TextBox commentBox = new() { Watermark = "Rung comment" };
    private readonly ListBox tagList = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12 };
    private readonly TextBox newTagName = new() { Watermark = "New tag name" };
    private readonly ComboBox newTagType = new() { ItemsSource = new[] { "BOOL", "DINT", "INT", "SINT", "REAL", "TIMER", "COUNTER" }, SelectedIndex = 0, MinWidth = 100 };
    private readonly Stack<List<(string Text, string Comment)>> undo = new();
    private readonly Stack<List<(string Text, string Comment)>> redo = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private long lastTicks;
    private Controller controller = ExampleProject.Create();
    private string fileName = "Example.L5X";

    public MainView()
    {
        var clearFaults = new Button { Content = "Clear faults" };
        var open = new Button { Content = "Open L5X..." };
        var save = new Button { Content = "Save L5X..." };
        var newProject = new Button { Content = "New" };
        var runButton = new Button { Content = "Run" };
        var programButton = new Button { Content = "Program" };
        runButton.Click += (_, _) => Report(controller.GoToRun());
        programButton.Click += (_, _) => controller.GoToProgram();
        clearFaults.Click += (_, _) => controller.ClearFaults();
        open.Click += async (_, _) => await OpenAsync();
        save.Click += async (_, _) => await SaveAsync();
        newProject.Click += (_, _) => Show(NewProject(), "Untitled.L5X");

        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6) };
        toolbar.Children.AddRange([newProject, open, save, new Separator { Width = 12 }, programButton, runButton, clearFaults, modeText, statusText]);

        // Tags.
        var addTag = new Button { Content = "Add tag" };
        addTag.Click += (_, _) => AddTag();
        var tagsPanel = new DockPanel { Margin = new Thickness(6), Width = 280 };
        var tagHeader = new TextBlock { Text = "Controller tags", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var tagAdder = new StackPanel { Spacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        tagAdder.Children.AddRange([newTagName, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { newTagType, addTag } }]);
        DockPanel.SetDock(tagHeader, Dock.Top);
        DockPanel.SetDock(tagAdder, Dock.Bottom);
        tagsPanel.Children.AddRange([tagHeader, tagAdder, tagList]);

        // The instruction toolbar.
        var tabs = new TabControl { Margin = new Thickness(4, 0), Padding = new Thickness(0) };
        foreach (var (tab, items) in Palette)
        {
            var row = new WrapPanel { Margin = new Thickness(0, 2) };
            foreach (string item in items)
            {
                string tip = item switch
                {
                    "Rung" => "Add a rung below the selected one (Ctrl+R)",
                    "Branch" => "Add a branch around the selected instruction, or at the selected place",
                    "Leg" => "Add a leg to the selected branch",
                    _ => $"{item}: {InstructionSet.Find(item)?.Title}",
                };
                var button = new Button { Content = item, Margin = new Thickness(1), MinWidth = 46, FontSize = 12, Padding = new Thickness(6, 3) };
                ToolTip.SetTip(button, tip);
                button.Click += (_, _) => PaletteClicked(item);
                row.Children.Add(button);
            }
            tabs.Items.Add(new TabItem { Header = tab, Content = row, FontSize = 13 });
        }

        // Rung text editor.
        var accept = new Button { Content = "Accept rung text" };
        var insert = new Button { Content = "Insert as new rung" };
        var delete = new Button { Content = "Delete rung" };
        var undoButton = new Button { Content = "Undo" };
        var redoButton = new Button { Content = "Redo" };
        accept.Click += (_, _) => EditRungText(replace: true);
        insert.Click += (_, _) => EditRungText(replace: false);
        delete.Click += (_, _) => DeleteRung();
        undoButton.Click += (_, _) => Undo();
        redoButton.Click += (_, _) => Redo();
        var editor = new StackPanel { Spacing = 4, Margin = new Thickness(6) };
        editor.Children.AddRange([
            new TextBlock { Text = "Selected rung as text (Studio 5000's ASCII rung text)", FontWeight = FontWeight.SemiBold },
            rungTextBox, commentBox,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { accept, insert, delete, new Separator { Width = 12 }, undoButton, redoButton } },
            messageText,
        ]);

        ladder.SelectionChanged += (_, _) => ShowSelectedRung();
        ladder.OperandClicked += (element, index, area) =>
        {
            if (CheckProgramMode())
            {
                operandEditor!.Open(element, index, area);
            }
        };
        ladder.KeyDown += LadderKeyDown;
        operandEditor = new OperandEditor(ladder);
        operandEditor.Entered += OperandEntered;
        var ladderScroll = new ScrollViewer
        {
            Content = ladder,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var ladderPanel = new Panel { Children = { ladderScroll, operandEditor.Popup } };

        stationView.Changed += () => station.Solve();
        stationView.Message += text =>
        {
            messageText.Foreground = Brushes.DimGray;
            messageText.Text = text;
        };
        var center = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,6,Auto,Auto"),
        };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brushes.LightGray };
        var stationBorder = new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Child = stationView };
        Grid.SetRow(tabs, 0);
        Grid.SetRow(ladderPanel, 1);
        Grid.SetRow(splitter, 2);
        Grid.SetRow(stationBorder, 3);
        Grid.SetRow(editor, 4);
        center.Children.AddRange([tabs, ladderPanel, splitter, stationBorder, editor]);

        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(tagsPanel, Dock.Left);
        root.Children.AddRange([toolbar, tagsPanel, center]);
        Content = root;

        Show(controller, fileName);
        DispatcherTimer.Run(Tick, TimeSpan.FromMilliseconds(16));
    }

    private static Controller NewProject()
    {
        var controller = new Controller(ControllerModel.L16ER) { Name = "Untitled" };
        var program = new Core.Program("MainProgram");
        program.Routines.Add(new Routine("MainRoutine") { Rungs = { new Rung([]) } });
        controller.Programs.Add(program);
        return controller;
    }

    private Core.Program Program => controller.Programs[0];

    private Routine Routine => Program.MainRoutine ?? Program.Routines[0];

    private void Show(Controller next, string name)
    {
        controller = next;
        fileName = name;
        ladder.Controller = controller;
        ladder.Program = Program;
        ladder.Routine = Routine;
        ladder.SelectedRung = -1;
        ladder.EditCursor = null;
        operandEditor.Controller = controller;
        operandEditor.Program = Program;
        undo.Clear();
        redo.Clear();
        station = LabStation.Create(controller);
        stationView.Station = station;
        stationView.Controller = controller;
        AfterEdit();
        RefreshAll();
    }

    /// <summary>Runs the controller for the real time since the last tick (at most 100 ms, so a pause does not
    /// make it race), then updates the display.</summary>
    private bool Tick()
    {
        long now = clock.ElapsedTicks;
        long micro = (now - lastTicks) * 1_000_000 / Stopwatch.Frequency;
        lastTicks = now;
        // The station's inputs go to the controller, the controller runs, and its outputs go back to the station.
        station.Solve();
        controller.Advance(Math.Min(micro, 100_000));
        station.Solve();
        stationView.Animate(micro / 1_000_000.0);
        RefreshAll();
        return true;
    }

    private void RefreshAll()
    {
        modeText.Text = controller.Mode switch
        {
            ControllerMode.Run => "RUN",
            ControllerMode.Program => "PROGRAM",
            _ => "FAULTED",
        };
        modeText.Foreground = controller.Mode switch
        {
            ControllerMode.Run => Brushes.Green,
            ControllerMode.Program => Brushes.DarkBlue,
            _ => Brushes.Red,
        };
        string fault = controller.MajorFault is { } major
            ? $"Major fault type {major.Type} code {major.Code}: {major.Message} ({major.Where})"
            : controller.MinorFaults.Count > 0 ? $"Minor faults: {controller.MinorFaults.Count}; last: {controller.MinorFaults[^1].Message}" : "";
        statusText.Text = $"{fileName}   scans: {controller.ScanCount}   time: {controller.Now / 1_000_000.0:F1} s   {fault}";
        stationView.InvalidateVisual();
        ladder.InvalidateVisual();
        RefreshTags();
    }

    private void RefreshTags()
    {
        var lines = controller.Tags.Tags.Where(tag => Core.Data.Tag.IsValidName(tag.Name)).Concat(Program.Tags.Tags).Select(Describe).ToList();
        if (tagList.ItemsSource is not List<string> old || !old.SequenceEqual(lines))
        {
            object? selected = tagList.SelectedItem;
            tagList.ItemsSource = lines;
            tagList.SelectedItem = selected;
        }
    }

    private static string Describe(Core.Data.Tag tag)
    {
        var place = tag.Ref;
        string value = tag.Type switch
        {
            _ when tag.IsArray => $"[{tag.Length}]",
            StructType s when s == StructType.Timer =>
                $"PRE {place.Member("PRE")!.Value.GetInteger()} ACC {place.Member("ACC")!.Value.GetInteger()}{Bits(place, "EN", "TT", "DN")}",
            StructType s when s == StructType.Counter =>
                $"PRE {place.Member("PRE")!.Value.GetInteger()} ACC {place.Member("ACC")!.Value.GetInteger()}{Bits(place, "CU", "CD", "DN", "OV", "UN")}",
            AtomicType { Kind: AtomicKind.Real } => place.GetReal().ToString("G7", CultureInfo.InvariantCulture),
            AtomicType => place.GetInteger().ToString(CultureInfo.InvariantCulture),
            _ => "",
        };
        return $"{tag.Name,-14} {tag.Type.Name,-7} {value}";
    }

    private static string Bits(DataRef place, params string[] names) =>
        string.Concat(names.Where(name => place.Member(name)!.Value.GetBool()).Select(name => " ." + name));

    // Editing -----------------------------------------------------------------------------------------------------

    private bool CheckProgramMode()
    {
        if (ControllerMode.Run == controller.Mode)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Go to Program mode to edit (editing while running is not supported yet).";
            return false;
        }
        return true;
    }

    private List<(string Text, string Comment)> Snapshot() => Routine.Rungs.Select(rung => (rung.Text, rung.Comment)).ToList();

    private void Restore(List<(string Text, string Comment)> snapshot)
    {
        Routine.Rungs.Clear();
        Routine.Rungs.AddRange(snapshot.Select(entry => Rung.Parse(entry.Text, entry.Comment)));
        ladder.EditCursor = null;
        ladder.SelectedRung = Math.Min(ladder.SelectedRung, Routine.Rungs.Count - 1);
        AfterEdit();
    }

    /// <summary>Records the routine as it is before an edit, so Undo can return to it.</summary>
    private void BeginEdit()
    {
        undo.Push(Snapshot());
        redo.Clear();
    }

    private void Undo()
    {
        if (CheckProgramMode() && undo.Count > 0)
        {
            redo.Push(Snapshot());
            Restore(undo.Pop());
        }
    }

    private void Redo()
    {
        if (CheckProgramMode() && redo.Count > 0)
        {
            undo.Push(Snapshot());
            Restore(redo.Pop());
        }
    }

    /// <summary>Verifies the routine after an edit, marks rungs with errors, and redraws.</summary>
    private void AfterEdit()
    {
        ladder.RungErrors.Clear();
        foreach (var rung in Routine.Rungs)
        {
            var errors = controller.VerifyRung(Program, rung);
            if (errors.Count > 0)
            {
                ladder.RungErrors[rung] = errors;
            }
        }
        ladder.InvalidateMeasure();
        ladder.InvalidateVisual();
        ShowSelectedRung();
    }

    private void ShowSelectedRung()
    {
        int index = ladder.SelectedRung;
        if (index >= 0 && index < Routine.Rungs.Count)
        {
            var rung = Routine.Rungs[index];
            rungTextBox.Text = rung.Text;
            commentBox.Text = rung.Comment;
            if (ladder.RungErrors.TryGetValue(rung, out var errors))
            {
                messageText.Foreground = Brushes.Firebrick;
                messageText.Text = $"Rung {index}: " + string.Join("\n", errors);
            }
            else
            {
                messageText.Foreground = Brushes.DimGray;
                messageText.Text = $"Rung {index} verifies with no errors.";
            }
        }
        else
        {
            int errorRungs = ladder.RungErrors.Count;
            messageText.Foreground = errorRungs > 0 ? Brushes.Firebrick : Brushes.DimGray;
            messageText.Text = errorRungs > 0
                ? $"{errorRungs} rung{(1 == errorRungs ? " has" : "s have")} errors (marked e). Select a rung to see them."
                : "The routine verifies with no errors.";
        }
    }

    /// <summary>The place an inserted instruction goes: the cursor, or the end of the selected rung.</summary>
    private LadderCursor? InsertionPoint()
    {
        if (null != ladder.EditCursor)
        {
            return ladder.EditCursor;
        }
        if (ladder.SelectedRung >= 0 && ladder.SelectedRung < Routine.Rungs.Count)
        {
            var rung = Routine.Rungs[ladder.SelectedRung];
            return new LadderCursor(rung, rung.Elements, rung.Elements.Count);
        }
        return null;
    }

    private void PaletteClicked(string item)
    {
        if (!CheckProgramMode())
        {
            return;
        }
        if ("Rung" == item)
        {
            AddRung();
            return;
        }
        var at = InsertionPoint();
        if (null == at)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Select a rung, an instruction, or a place on a wire first.";
            return;
        }
        LadderCursor? next;
        if ("Branch" == item)
        {
            BeginEdit();
            next = LadderEdit.AddBranch(at);
        }
        else if ("Leg" == item)
        {
            if (at.Element is not BranchElement branch)
            {
                messageText.Foreground = Brushes.Firebrick;
                messageText.Text = "Select a branch first (click its left or right side).";
                return;
            }
            BeginEdit();
            next = LadderEdit.AddLeg(at.Rung, branch);
        }
        else
        {
            BeginEdit();
            var element = LadderEdit.NewInstruction(item);
            next = LadderEdit.Insert(at, element);
        }
        ladder.EditCursor = next;
        AfterEdit();
        ladder.Focus();
    }

    private void AddRung()
    {
        BeginEdit();
        int index = ladder.SelectedRung >= 0 ? ladder.SelectedRung + 1 : Routine.Rungs.Count;
        var rung = new Rung([]);
        Routine.Rungs.Insert(index, rung);
        ladder.SelectedRung = index;
        ladder.EditCursor = new LadderCursor(rung, rung.Elements, 0);
        AfterEdit();
        ladder.Focus();
    }

    private void DeleteSelection()
    {
        if (!CheckProgramMode())
        {
            return;
        }
        if (null != ladder.EditCursor)
        {
            BeginEdit();
            var next = LadderEdit.Delete(ladder.EditCursor);
            if (null == next)
            {
                undo.Pop();
                return;
            }
            ladder.EditCursor = next;
            AfterEdit();
        }
        else
        {
            DeleteRung();
        }
    }

    private void OperandEntered(InstructionElement element, int index, string text, DataType? create)
    {
        if (!CheckProgramMode())
        {
            return;
        }
        BeginEdit();
        if (null != create)
        {
            controller.Tags.Add(new Core.Data.Tag(text, create));
        }
        LadderEdit.SetOperand(element, index, text);
        // A timer's or counter's preset or accumulated value entered in the rung goes into its tag.
        var definition = InstructionSet.Find(element.Mnemonic);
        if (definition is TimerInstruction or CounterInstruction && index > 0
            && ladder.EditCursor?.Rung is { } rung && 0 == controller.VerifyRung(Program, rung).Count)
        {
            controller.ApplyInstructionValues(Program, element);
        }
        AfterEdit();
        ladder.Focus();
    }

    private void LadderKeyDown(object? sender, KeyEventArgs e)
    {
        bool command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            case Key.Delete:
            case Key.Back:
                DeleteSelection();
                break;
            case Key.Z when command && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
            case Key.Y when command:
                Redo();
                break;
            case Key.Z when command:
                Undo();
                break;
            case Key.R when command:
                if (CheckProgramMode())
                {
                    AddRung();
                }
                break;
            case Key.Escape:
                ladder.EditCursor = null;
                ladder.InvalidateVisual();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void EditRungText(bool replace)
    {
        if (!CheckProgramMode())
        {
            return;
        }
        Rung rung;
        try
        {
            rung = Rung.Parse(rungTextBox.Text ?? "", commentBox.Text ?? "");
        }
        catch (FormatException exception)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = exception.Message;
            return;
        }
        BeginEdit();
        int index = ladder.SelectedRung;
        var rungs = Routine.Rungs;
        if (replace && index >= 0 && index < rungs.Count)
        {
            rungs[index] = rung;
        }
        else
        {
            index = index >= 0 && index < rungs.Count ? index + 1 : rungs.Count;
            rungs.Insert(index, rung);
        }
        ladder.SelectedRung = index;
        ladder.EditCursor = null;
        if (0 == controller.VerifyRung(Program, rung).Count)
        {
            controller.ApplyRungValues(Program, rung);
        }
        AfterEdit();
    }

    private void DeleteRung()
    {
        if (!CheckProgramMode() || ladder.SelectedRung < 0 || ladder.SelectedRung >= Routine.Rungs.Count)
        {
            return;
        }
        BeginEdit();
        Routine.Rungs.RemoveAt(ladder.SelectedRung);
        ladder.SelectedRung = Math.Min(ladder.SelectedRung, Routine.Rungs.Count - 1);
        ladder.EditCursor = null;
        AfterEdit();
    }

    private void AddTag()
    {
        string name = (newTagName.Text ?? "").Trim();
        var type = StructType.Predefined((string)newTagType.SelectedItem!)!;
        try
        {
            controller.Tags.Add(new Core.Data.Tag(name, type));
            newTagName.Text = "";
            AfterEdit();
        }
        catch (ArgumentException exception)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = exception.Message;
        }
    }

    private void Report(List<string> errors)
    {
        if (errors.Count > 0)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = string.Join("\n", errors.Take(8));
        }
    }

    private static readonly FilePickerFileType L5xType = new("Studio 5000 project export (L5X)") { Patterns = ["*.L5X", "*.l5x"] };

    private async Task OpenAsync()
    {
        var top = TopLevel.GetTopLevel(this);
        if (null == top)
        {
            return;
        }
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [L5xType] });
        if (files.Count == 0)
        {
            return;
        }
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            using var reader = new StreamReader(stream);
            Show(L5xFile.Load(await reader.ReadToEndAsync()), files[0].Name);
        }
        catch (Exception exception) when (exception is FormatException or System.Xml.XmlException or OperandException or ArgumentException)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = $"Could not open {files[0].Name}: {exception.Message}";
        }
    }

    private async Task SaveAsync()
    {
        var top = TopLevel.GetTopLevel(this);
        if (null == top)
        {
            return;
        }
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = fileName,
            DefaultExtension = "L5X",
            FileTypeChoices = [L5xType],
        });
        if (null == file)
        {
            return;
        }
        await using var stream = await file.OpenWriteAsync();
        await using var writer = new StreamWriter(stream);
        await writer.WriteAsync(L5xFile.Save(controller));
        fileName = file.Name;
    }
}
