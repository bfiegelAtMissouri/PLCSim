// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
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
/// The main view, for practice before using Studio 5000: a toolbar and the online bar (the controller's status
/// lights and mode) at the top, the Controller Organizer at the left, the Toolbox at the right, and the open routines
/// and tag lists as tabs in the middle, with the lab station below them and the selected rung as text at the bottom.
/// A status bar ends the window. The simulated controller and station run in real time on the user interface
/// thread.
/// </summary>
public sealed class MainView : UserControl
{
    /// <summary>A tab in the editor: a routine, or the tags of a program or (with no program) of the controller.</summary>
    private sealed record Document(Core.Program? Program, Routine? Routine, Controller Device)
    {
        public bool IsTags => null == Routine;
    }

    private static readonly IBrush LedOn = new SolidColorBrush(Color.FromRgb(0x22, 0xB0, 0x22));
    private static readonly IBrush LedOff = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
    private static readonly IBrush LedFault = new SolidColorBrush(Color.FromRgb(0xD0, 0x20, 0x20));

    private readonly LadderView ladder = new();
    private readonly Button editOnline = new() { Content = "Edit online" };
    private readonly Button finalizeEdits = new() { Content = "Finalize edits" };
    private readonly Button cancelEdits = new() { Content = "Cancel edits" };
    private readonly TextBlock editsText = Faint("No Edits");
    private readonly OperandEditor operandEditor;
    private readonly StationView stationView = new();
    private readonly ControllerOrganizer organizer = new();
    private readonly Toolbox toolbox = new();
    private Station station = null!;
    private readonly TextBlock modeText = new() { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0), MinWidth = 70 };
    private readonly TextBlock statusText = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock rungPosition = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox rungTextBox = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), PlaceholderText = "Rung text, for example XIC(Start)OTE(Motor);" };
    private readonly TextBox commentBox = new() { PlaceholderText = "Rung comment" };
    private readonly TagsView tagsView = new();
    private readonly Stack<List<(string Text, string Comment)>> undo = new();
    private readonly Stack<List<(string Text, string Comment)>> redo = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private long lastTicks;
    private readonly (Border Led, ControllerStatus Status)[] statusLights;
    private readonly List<Control> logixLights = [];
    private readonly StackPanel tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly ContentControl documentHost = new();
    private readonly Control ladderPanel;
    private readonly List<Document> documents = [];
    private Document? activeDocument;
    private readonly Border overlay = new() { IsVisible = false, Background = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)) };
    private readonly Button openLogFolder = new() { Content = "Open log folder", IsVisible = false };
    private readonly Button reportProblem = new() { Content = "Report a problem", IsVisible = false };
    private readonly TextBlock overlayTitle = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };
    private readonly SelectableTextBlock overlayText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly TaskPanel taskPanel = new();
    private readonly DataTypePanel dataTypePanel = new();
    private readonly AddOnPanel addOnPanel = new();
    private readonly CounterPanel counterPanel = new();
    private readonly MicroProgramPanel microPanel = new();
    private readonly QuestionPanel questionPanel = new();
    private readonly MicroBlockPanel blockPanel = new();
    private readonly MicroRunPanel runPanel = new();
    private readonly TextBlock stationNote = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0) };
    private readonly Button saveButton = new();
    private readonly StructuredTextView textView = new();
    private readonly DiagramView diagramView = new();
    private readonly TextBlock rungTextTitle = new() { FontWeight = FontWeight.SemiBold };
    private readonly StackPanel rungEditor = new() { Spacing = 4 };
    private Core.Program currentProgram = null!;
    private Routine currentRoutine = null!;
    private Controller controller = ExampleProject.Create();
    private string fileName = "Example.L5X";
    private string? keptL5x;
    private long nextKeepTicks;

    /// <summary>The controller status lights of the online bar.</summary>
    private enum ControllerStatus
    {
        RunMode,
        ControllerOk,
        EnergyStorageOk,
        IoOk,
    }

    /// <summary>The version of this build: the date and time it was built.</summary>
    public static string Version =>
        typeof(MainView).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "";

    public MainView()
    {
        var clearFaults = new Button { Content = "Clear faults" };
        var open = new Button { Content = "Open..." };
        ToolTip.SetTip(open, "Open a project: an L5X file, or a bench saved by PLCSim");
        var save = saveButton;
        var newProject = new Button { Content = "New" };
        var runButton = new Button { Content = "Run" };
        var programButton = new Button { Content = "Program" };
        ToolTip.SetTip(runButton, "Put the controller in Run mode (Studio 5000: Remote Run)");
        ToolTip.SetTip(programButton, "Put the controller in Program mode to edit (Studio 5000: Remote Program)");
        runButton.Click += (_, _) =>
        {
            CrashLog.Note("run");
            if (!HasController)
            {
                Tell("There is no controller on the bench yet: click Add part, then Micro820 controller.", Brushes.Firebrick);
                return;
            }
            var errors = controller.GoToRun();
            Report(errors);
            if (0 == errors.Count && OpenRoutine is { } shown && textView.HasDraft(PendingOr(shown)))
            {
                Tell("The text you changed is not in the controller yet. Go to Program mode, click Accept text, and then click Run.", Brushes.Firebrick);
            }
        };
        programButton.Click += (_, _) =>
        {
            CrashLog.Note("program mode");
            controller.GoToProgram();
        };
        clearFaults.Click += (_, _) =>
        {
            CrashLog.Note("clear faults");
            controller.ClearFaults();
        };
        open.Click += (_, _) => AskToDiscard(async () => await OpenAsync());
        save.Click += async (_, _) => await SaveAsync();
        newProject.Flyout = new MenuFlyout
        {
            Items =
            {
                Choice("CompactLogix lab station", () => AskToDiscard(() => Show(NewProject(), "Untitled.L5X"))),
                Choice("Empty bench", () => AskToDiscard(() => ShowBench("Untitled.plcsim"))),
                Choice("Micro820 bench, wired example", () => AskToDiscard(() => ShowBench("Micro820-example.plcsim", L5xFile.SaveBench(Core.Micro800.MicroProjects.CreateExampleBench())))),
                Choice("Micro820 motion bench", () => AskToDiscard(() => ShowBench("Micro820-motion.plcsim", L5xFile.SaveBench(Core.Micro800.MicroProjects.CreateMotionBench())))),
                Choice("Micro820 motor speed control", () => AskToDiscard(() => ShowBench("Micro820-speed.plcsim", L5xFile.SaveBench(Core.Micro800.MicroProjects.CreateSpeedBench())))),
                Choice("Micro820 sorting conveyor", () => AskToDiscard(() => ShowBench("Micro820-sorting.plcsim", L5xFile.SaveBench(Core.Micro800.MicroProjects.CreateSortingBench())))),
            },
        };
        ToolTip.SetTip(newProject, "Start over with the lab station, an empty bench, or a wired example");
        var about = new Button { Content = "About" };
        about.Click += (_, _) => ShowAbout();

        // The online bar: the controller's status lights, the mode, and the mode buttons.
        var lights = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), VerticalAlignment = VerticalAlignment.Center };
        (string Text, ControllerStatus Status)[] lightNames =
        [
            ("Run Mode", ControllerStatus.RunMode), ("Controller OK", ControllerStatus.ControllerOk),
            ("Energy Storage OK", ControllerStatus.EnergyStorageOk), ("I/O OK", ControllerStatus.IoOk),
        ];
        statusLights = new (Border, ControllerStatus)[lightNames.Length];
        for (int i = 0; i < lightNames.Length; ++i)
        {
            var led = new Border { Width = 12, Height = 8, CornerRadius = new CornerRadius(1), Background = LedOff, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
            var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0), Children = { led, new TextBlock { Text = lightNames[i].Text, FontSize = 11 } } };
            if (lightNames[i].Status is ControllerStatus.EnergyStorageOk or ControllerStatus.IoOk)
            {
                logixLights.Add(cell);
            }
            Grid.SetColumn(cell, i / 2);
            Grid.SetRow(cell, i % 2);
            lights.Children.Add(cell);
            statusLights[i] = (led, lightNames[i].Status);
        }
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 4) };
        toolbar.Children.AddRange([newProject, open, save, about, new Separator { Width = 16 }, lights, modeText, programButton, runButton, clearFaults,
            new Separator { Width = 16 }, Faint("No Forces"), editsText, editOnline, finalizeEdits, cancelEdits]);
        var toolbarBorder = new Border { Background = Palette.Toolbar, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Child = toolbar };

        tagsView.CheckProgramMode = CheckProgramMode;
        tagsView.Message += (text, brush) =>
        {
            messageText.Foreground = brush;
            messageText.Text = text;
        };
        tagsView.ValueSet += () => valuesSet = true;
        tagsView.TagsChanged += rungsChanged =>
        {
            if (rungsChanged)
            {
                // The rungs an Undo would bring back use the tag's old name.
                undo.Clear();
                redo.Clear();
            }
            string? message = messageText.Text;
            var brush = messageText.Foreground;
            AfterEdit();
            (messageText.Text, messageText.Foreground) = (message, brush);
        };

        toolbox.ItemChosen += PaletteClicked;
        organizer.RoutineChosen += (program, routine) => OpenDocument(new Document(program, routine, controller));
        organizer.TagsChosen += program => OpenDocument(new Document(program, null, controller));
        organizer.ControllerWanted += Activate;
        organizer.LoadWanted += () => LoadMicroProgram(controller);
        organizer.BlockChosen += (block, function) => blockPanel.Show(controller, block, function);
        blockPanel.ProjectChanged += ProjectChanged;
        organizer.WhenChosen += program => runPanel.Show(controller, program);
        runPanel.ProjectChanged += ProjectChanged;
        organizer.ProgramAdded += AddMicroProgram;
        organizer.ProgramDeleted += DeleteMicroProgram;
        organizer.ProgramMovedUp += MoveMicroProgram;
        organizer.CopyWanted += async () => await CopyProgramAsync();
        organizer.SaveWanted += async () => await SaveFileAsync($"{controller.Name}-program.plcsim", BenchType, L5xFile.Save(controller));
        microPanel.ChooseFile = async () => await PickAsync(BenchType) is { } picked ? L5xFile.LoadMicroProgram(picked.Text, out _) : null;
        organizer.TaskChosen += task => taskPanel.Show(controller, task);
        organizer.DataTypeChosen += type => dataTypePanel.Show(controller, type);
        organizer.HandlerWanted += AddHandler;
        organizer.FaultRoutineToggled += ToggleFaultRoutine;
        taskPanel.ProjectChanged += ProjectChanged;
        dataTypePanel.ProjectChanged += ProjectChanged;
        addOnPanel.ProjectChanged += ProjectChanged;
        organizer.ModuleChosen += module => counterPanel.Show(controller, module);
        organizer.AddOnChosen += definition => addOnPanel.Show(controller, definition);
        textView.CheckProgramMode = CheckMayEdit;
        diagramView.CheckProgramMode = CheckMayEdit;
        diagramView.Message += text => Tell(text);
        textView.Accepted += () => messageText.Text = "";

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
        editOnline.Click += (_, _) => StartOnlineEdits();
        finalizeEdits.Click += (_, _) => FinalizeOnlineEdits();
        cancelEdits.Click += (_, _) => CancelOnlineEdits();
        ToolTip.SetTip(editOnline, "Edit a copy of this program while the controller runs it (Studio 5000: Start Pending Rung Edits; Micro820: Run Mode Change)");
        ToolTip.SetTip(finalizeEdits, "Put the pending edits in the running routine (Studio 5000: Finalize All Edits)");
        ToolTip.SetTip(cancelEdits, "Discard the pending edits");
        organizer.RoutineAdded += AddRoutine;
        organizer.RoutineDeleted += DeleteRoutine;
        var cutButton = new Button { Content = "Cut" };
        var copyButton = new Button { Content = "Copy" };
        var pasteButton = new Button { Content = "Paste" };
        ToolTip.SetTip(cutButton, "Cut the selected instruction, branch, or rung (Ctrl+X)");
        ToolTip.SetTip(copyButton, "Copy the selected instruction, branch, or rung (Ctrl+C)");
        ToolTip.SetTip(pasteButton, "Paste after the selected instruction, or pasted rungs above the selected rung (Ctrl+V)");
        cutButton.Click += async (_, _) => await CopyAsync(cut: true);
        copyButton.Click += async (_, _) => await CopyAsync(cut: false);
        pasteButton.Click += async (_, _) => await PasteAsync();
        var editor = new StackPanel { Spacing = 4, Margin = new Thickness(6) };
        rungEditor.Children.AddRange([
            rungTextTitle,
            rungTextBox, commentBox,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { accept, insert, delete, new Separator { Width = 12 }, undoButton, redoButton, new Separator { Width = 12 }, cutButton, copyButton, pasteButton } },
        ]);
        editor.Children.AddRange([rungEditor, messageText]);

        ladder.SelectionChanged += (_, _) => ShowSelectedRung();
        ladder.OperandClicked += (element, index, area) =>
        {
            if (CheckMayEdit())
            {
                operandEditor!.Open(element, index, area);
            }
        };
        ladder.KeyDown += LadderKeyDown;
        ladder.ElementDropped += ElementDropped;
        ladder.RungsDropped += RungsDropped;
        ladder.BranchEndDropped += (branch, right, to) =>
        {
            CrashLog.Note($"move the {(right ? "right" : "left")} end of a branch");
            if (!CheckMayEdit())
            {
                return;
            }
            BeginEdit();
            var moved = LadderEdit.MoveBranchEnd(to.Rung, branch, right, to.Series, to.Index);
            if (null == moved)
            {
                undo.Pop();
                messageText.Foreground = Brushes.Firebrick;
                messageText.Text = "Drop a branch's end at a place on the wire beside the branch, or on its top leg.";
                return;
            }
            ladder.EditCursor = moved;
            AfterEdit();
        };
        operandEditor = new OperandEditor(ladder);
        operandEditor.Entered += OperandEntered;
        var ladderScroll = new ScrollViewer
        {
            Content = ladder,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        ladderPanel = new Panel { Children = { ladderScroll, operandEditor.Popup } };

        stationView.Changed += () => station.Solve();
        stationView.ControllerChosen += micro =>
        {
            Activate(micro.Controller);
            OpenMain(micro.Controller);
        };
        stationView.SettingsWanted += part => counterPanel.Show(labController!, part.Module);
        stationView.ModuleRemoved += () => organizer.Show(Devices);
        stationView.RemovalAsked += part => questionPanel.Ask($"Remove {part.Part.Label}?",
            $"{part.Part.Label}'s program, variables, and leads go with it. Save program... at the lower left keeps the program in a file.", "Remove", () => RemoveController(part));
        var addPart = new Button { Content = "Add part", FontSize = 12, Padding = new Thickness(8, 2) };
        var parts = new MenuFlyout();
        foreach (var group in Core.Station.PartKind.All.GroupBy(kind => kind.Group))
        {
            var choices = group.Select(kind => Choice(kind.Name, () => AddPart(kind))).ToList();
            foreach (var item in 0 == group.Key.Length ? choices : [new MenuItem { Header = group.Key, ItemsSource = choices }])
            {
                parts.Items.Add(item);
            }
        }
        addPart.Flyout = parts;
        ToolTip.SetTip(addPart, "Add a Micro820 controller, or switches, lights, relays, motors, and other parts, to the station");
        stationView.Message += text =>
        {
            messageText.Foreground = Brushes.DimGray;
            messageText.Text = text;
        };
        var documentArea = new DockPanel();
        var tabs = new Border { Background = Palette.Title, Padding = new Thickness(4, 4, 4, 0), Child = tabStrip };
        DockPanel.SetDock(tabs, Dock.Top);
        documentArea.Children.AddRange([tabs, new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1, 0, 1, 0), Child = documentHost }]);
        var center = new Grid
        {
            RowDefinitions = new RowDefinitions("3*,6,2*,Auto"),
        };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brushes.LightGray };
        var stationBar = new Border
        {
            Background = Palette.Toolbar,
            Padding = new Thickness(6, 3),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { addPart, stationNote } },
        };
        DockPanel.SetDock(stationBar, Dock.Top);
        var stationBorder = new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Child = new DockPanel { Children = { stationBar, stationView } } };
        Grid.SetRow(documentArea, 0);
        Grid.SetRow(splitter, 1);
        Grid.SetRow(stationBorder, 2);
        Grid.SetRow(editor, 3);
        center.Children.AddRange([documentArea, splitter, stationBorder, editor]);

        var statusBar = new Border
        {
            Background = Palette.Title,
            Padding = new Thickness(10, 3),
            Child = new DockPanel
            {
                Children =
                {
                    Docked(rungPosition, Dock.Right),
                    Docked(new TextBlock { Text = "Not affiliated with Rockwell Automation", Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center }, Dock.Right),
                    statusText,
                },
            },
        };
        organizer.Width = 250;
        toolbox.Width = 250;
        var organizerBorder = new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 1, 0), Child = organizer };
        var toolboxBorder = new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1, 0, 0, 0), Child = toolbox };
        var root = new DockPanel();
        DockPanel.SetDock(toolbarBorder, Dock.Top);
        DockPanel.SetDock(statusBar, Dock.Bottom);
        DockPanel.SetDock(organizerBorder, Dock.Left);
        DockPanel.SetDock(toolboxBorder, Dock.Right);
        root.Children.AddRange([toolbarBorder, statusBar, organizerBorder, toolboxBorder, center]);

        // A panel over everything for the About text and the notes from opening a project (a separate window is not
        // available in the browser version).
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        close.Click += (_, _) => overlay.IsVisible = false;
        openLogFolder.Click += (_, _) => CrashLog.OpenFolder();
        reportProblem.Click += async (_, _) => await CrashReportPanel.ReportProblemAsync(this);
        var overlayButtons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { reportProblem, openLogFolder, close } };
        overlay.Child = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(18),
            MaxWidth = 720,
            MaxHeight = 560,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new DockPanel
            {
                Children =
                {
                    Docked(overlayTitle, Dock.Top),
                    Docked(overlayButtons, Dock.Bottom),
                    new ScrollViewer { Content = overlayText, Margin = new Thickness(0, 10) },
                },
            },
        };
        Content = new Panel { Children = { root, overlay, taskPanel, dataTypePanel, addOnPanel, counterPanel, microPanel, questionPanel, blockPanel, runPanel } };

        CrashLog.ProjectL5x = () => ProjectText();
        // A crash report shows in a panel that offers to send it; a crash that ended the last run shows once the
        // window is open.
        AttachedToVisualTree += (_, _) =>
        {
            CrashLog.Reported += OnCrashReported;
            if (CrashLog.TakePreviousCrash() is { } previous)
            {
                Dispatcher.UIThread.Post(() => CrashReportPanel.Show(this, previous, previousRun: true));
            }
        };
        DetachedFromVisualTree += (_, _) => CrashLog.Reported -= OnCrashReported;
        Show(controller, fileName);
        // The example as it opens is not kept: only a change to it, or another project, is the student's work.
        keptL5x = fileName + "\n" + ProjectText();
        RestoreWork();
        DispatcherTimer.Run(Tick, TimeSpan.FromMilliseconds(16));
    }

    private static TextBlock Faint(string text) => new() { Text = text, Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };

    private static Controller NewProject()
    {
        var controller = new Controller(ControllerModel.L16ER) { Name = "Untitled" };
        var program = new Core.Program("MainProgram");
        program.Routines.Add(new Routine("MainRoutine") { Rungs = { new Rung([]) } });
        controller.Programs.Add(program);
        return controller;
    }

    private static Control Docked(Control control, Dock dock)
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    private Core.Program Program => currentProgram;

    /// <summary>The routine being edited: the pending copy when online edits are open, or the routine itself.</summary>
    private Routine Routine => onlineEdits.TryGetValue(currentRoutine, out var edit) ? edit.Pending : currentRoutine;

    private readonly Dictionary<Routine, OnlineEdit> onlineEdits = [];

    /// <summary>The routine of the open tab, or null when the tab is a tag list.</summary>
    private Routine? OpenRoutine => activeDocument?.Routine;

    /// <summary>Whether the open routine can be edited while the controller runs: a program's ladder, and on a Micro820 also its
    /// text, its diagrams, and the bodies of its blocks.</summary>
    private bool CanEditOnline => ControllerMode.Run == controller.Mode && activeDocument is { Routine: { } open, Program.AddOn: null }
        && (RoutineLanguage.Ladder == open.Language || null != controller.Micro820) && !onlineEdits.ContainsKey(open);

    /// <summary>Begins online edits of the open routine: the controller goes on running it while a copy is edited.</summary>
    private void StartOnlineEdits()
    {
        if (!CanEditOnline || OpenRoutine is not { } open)
        {
            return;
        }
        CrashLog.Note($"start online edits of {open.Name}");
        onlineEdits[open] = new OnlineEdit(open);
        ShowEdited(open);
        Tell("Edits are pending: the controller runs the program as it was until Finalize edits.");
    }

    private void FinalizeOnlineEdits()
    {
        if (OpenRoutine is not { } open || !onlineEdits.TryGetValue(open, out var edit))
        {
            return;
        }
        CrashLog.Note($"finalize online edits of {open.Name}");
        if (textView.HasDraft(edit.Pending))
        {
            Tell("Click Accept text first: the text you changed is not in the edits yet.", Brushes.Firebrick);
            return;
        }
        var errors = edit.Finalize(controller, activeDocument!.Program!);
        if (errors.Count > 0)
        {
            Tell("The edits are not in the controller, because of errors:\n" + string.Join("\n", errors.Take(8)), Brushes.Firebrick);
            return;
        }
        onlineEdits.Remove(open);
        ShowEdited(open);
        Tell(ControllerMode.Run == controller.Mode ? "The controller is running the edited program." : "The edits are in the program.", Brushes.DarkGreen);
    }

    private void CancelOnlineEdits()
    {
        if (OpenRoutine is { } open && onlineEdits.Remove(open))
        {
            CrashLog.Note($"cancel online edits of {open.Name}");
            ShowEdited(open);
        }
    }

    /// <summary>Shows the open routine, or its pending copy, in the editor of its language.</summary>
    private void ShowEdited(Routine open)
    {
        if (RoutineLanguage.Ladder == open.Language)
        {
            ShowEditedRungs();
        }
        else
        {
            OpenDocument(activeDocument!);
        }
    }

    private Routine PendingOr(Routine routine) => onlineEdits.TryGetValue(routine, out var edit) ? edit.Pending : routine;

    /// <summary>Shows the routine, or its pending copy, after online edits begin or end.</summary>
    private void ShowEditedRungs()
    {
        int selected = ladder.SelectedRung;
        ladder.Routine = Routine;
        ladder.EditCursor = null;
        ladder.SelectedRung = Math.Min(selected, Routine.Rungs.Count);
        undo.Clear();
        redo.Clear();
        AfterEdit();
    }

    /// <summary>Adds an empty routine to the program of the open tab, or the first program, and opens it.</summary>
    private void AddRoutine(string name, RoutineLanguage language)
    {
        var program = activeDocument?.Program is { AddOn: null } open ? open : controller.Programs[0];
        CrashLog.Note($"add routine {name} to {program.Name}");
        string? problem = !Core.Data.Tag.IsValidName(name) ? $"\"{name}\" is not a valid routine name: use letters, numbers, and underscores, up to 40."
            : program.Routines.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) ? $"{program.Name} already has a routine named {name}."
            : ControllerMode.Run == controller.Mode ? "Go to Program mode to add a routine." : null;
        if (null != problem)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = problem;
            return;
        }
        var routine = new Routine(name, language);
        if (RoutineLanguage.Ladder == language)
        {
            routine.Rungs.Add(new Rung([]));
        }
        program.Routines.Add(routine);
        organizer.Show(Devices);
        OpenDocument(new Document(program, routine, controller));
        messageText.Foreground = Brushes.DimGray;
        messageText.Text = $"{name} runs when a JSR or a FOR in {program.Name} calls it.";
    }

    /// <summary>Deletes the open routine, unless it is its program's main routine.</summary>
    private void DeleteRoutine()
    {
        if (activeDocument is not { Routine: { } routine, Program: { } program } document || !CheckProgramMode())
        {
            return;
        }
        if (null != program.AddOn)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = $"{routine.Name} belongs to the Add-On Instruction {program.Name}; its definition says whether it is used.";
            return;
        }
        if (ReferenceEquals(program.MainRoutine, routine))
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = $"{routine.Name} is the main routine of {program.Name}, so it cannot be deleted.";
            return;
        }
        CrashLog.Note($"delete routine {routine.Name} of {program.Name}");
        program.Routines.Remove(routine);
        onlineEdits.Remove(routine);
        organizer.Show(Devices);
        CloseDocument(document);
        AfterEdit();
        messageText.Foreground = Brushes.DimGray;
        messageText.Text = $"Deleted {routine.Name}. A JSR or FOR that calls it no longer verifies.";
    }

    /// <summary>The lab station's controller, or null when the project is a bench.</summary>
    private Controller? labController;

    /// <summary>The project's controllers: the lab station's, then the Micro820s added.</summary>
    private List<Controller> Devices => [.. null == labController ? [] : new[] { labController }, .. station.Micro820s.Select(micro => micro.Controller)];

    /// <summary>False on a bench with no controller yet; the editor then holds an empty program that belongs to none.</summary>
    private bool HasController => Devices.Contains(controller);

    /// <summary>The project as it is saved.</summary>
    private string ProjectText() => null == labController ? L5xFile.SaveBench(station) : L5xFile.Save(labController, station);

    /// <summary>What the project held when it was opened or last saved (<see cref="State"/>).</summary>
    private string savedState = "";

    /// <summary>True when a tag was given a value since then, which <see cref="State"/> leaves out.</summary>
    private bool valuesSet;

    /// <summary>The project as text without its tags' values, which a running program changes by itself.</summary>
    private string State() => string.Join("\n", station.Micro820s.Select(micro => L5xFile.Save(micro.Controller)).Prepend(ProjectText())
        .Select(text => System.Text.RegularExpressions.Regex.Replace(text, @"<Data\b[^>]*?(/>|>.*?</Data>)|<\?PLCSim-program .*?\?>", "", System.Text.RegularExpressions.RegexOptions.Singleline)));

    private void MarkSaved() => (savedState, valuesSet) = (State(), false);

    /// <summary>Whether the project holds work that is in no file.</summary>
    private bool HasUnsavedWork => valuesSet || onlineEdits.Count > 0 || HasDrafts || State() != savedState;

    /// <summary>Whether text was typed in one of the project's routines and not accepted.</summary>
    private bool HasDrafts
    {
        get
        {
            textView.KeepOnly(Devices.SelectMany(device => device.Programs.Concat(device.UserTypes.AddOns.Select(addOn => addOn.Body)).Concat(device.UserTypes.Blocks.Select(block => block.Body)))
                .SelectMany(program => program.Routines).Concat(onlineEdits.Values.Select(edit => edit.Pending)).ToHashSet());
            return textView.HasDrafts;
        }
    }

    /// <summary>Does something that replaces the project, after asking when that would lose work.</summary>
    private void AskToDiscard(Action go)
    {
        if (!HasUnsavedWork)
        {
            go();
            return;
        }
        questionPanel.Ask("Go on without saving?", $"{fileName} has changes that are not saved, and they would be lost. To keep them, click Cancel and then {saveButton.Content}",
            "Go on without saving", go);
    }

    /// <summary>Whether the window may close now. If work would be lost, asks first, and runs <paramref name="close"/> when the
    /// answer is to go on.</summary>
    public bool MayClose(Action close)
    {
        if (!HasUnsavedWork)
        {
            return true;
        }
        AskToDiscard(() =>
        {
            MarkSaved();
            textView.Clear();
            onlineEdits.Clear();
            close();
        });
        return false;
    }

    private void Show(Controller next, string name, string? l5x = null)
    {
        CrashLog.Note($"show project {name}, {next.Programs.Count} programs");
        if (0 == next.Programs.Count)
        {
            next.Programs.Add(new Core.Program("MainProgram"));
        }
        foreach (var program in next.Programs.Where(p => 0 == p.Routines.Count))
        {
            program.Routines.Add(new Routine(program.MainRoutineName));
        }
        next.SetClock(DateTimeOffset.Now, TimeZoneInfo.Local);
        ShowProject(next, LabStation.Create(next), name, l5x);
    }

    /// <summary>Shows a bench: an empty one, or one that was saved.</summary>
    private List<string> ShowBench(string name, string? xml = null)
    {
        CrashLog.Note($"show bench {name}");
        return ShowProject(null, Core.Station.Bench.Create(), name, xml);
    }

    private List<string> ShowProject(Controller? lab, Station stationNow, string name, string? xml)
    {
        var notes = null == xml ? [] : L5xFile.RestoreStation(xml, stationNow);
        labController = lab;
        station = stationNow;
        fileName = name;
        onlineEdits.Clear();
        textView.Clear();
        documents.Clear();
        activeDocument = null;
        stationView.Station = station;
        stationView.Controller = lab;
        Tell("");
        saveButton.Content = null == lab ? "Save bench..." : "Save L5X...";
        ShowFirstController();
        MarkSaved();
        return notes;
    }

    /// <summary>Opens the first controller's program, or says how to add a controller.</summary>
    private void ShowFirstController()
    {
        organizer.Show(Devices);
        if (Devices.FirstOrDefault() is { } first)
        {
            Activate(first);
            OpenMain(first);
            return;
        }
        controller = Core.Micro800.MicroProjects.Create("None");
        currentProgram = controller.Programs[0];
        currentRoutine = currentProgram.Routines[0];
        documents.Clear();
        activeDocument = null;
        rungEditor.IsVisible = false;
        ShowFamily();
        RefreshTabs();
        documentHost.Content = new TextBlock
        {
            Text = "The bench has a 24 V supply and nothing else yet.\n\nClick Add part below, then Micro820 controller, and choose its program. Add buttons and "
                + "lights the same way, and wire everything by clicking one terminal and then another.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
            Margin = new Thickness(16),
        };
    }

    /// <summary>Makes a controller the one the editor, the Toolbox, and the mode buttons work on.</summary>
    private void Activate(Controller next)
    {
        if (ReferenceEquals(controller, next) && ReferenceEquals(ladder.Controller, next))
        {
            return;
        }
        CrashLog.Note($"open controller {next.Name}");
        controller = next;
        ShowFamily();
    }

    private void ShowFamily()
    {
        ladder.Controller = controller;
        operandEditor.Controller = controller;
        stationView.Active = controller;
        rungTextTitle.Text = null == controller.Micro820 ? "Selected rung as text (Studio 5000's ASCII rung text)" : "Selected rung as text (Connected Components Workbench's LD Text Input)";
        rungTextBox.PlaceholderText = null == controller.Micro820 ? "Rung text, for example XIC(Start)OTE(Motor);" : "Rung text, for example XIC Start OTE Motor";
        ShowToolbox();
        organizer.ShowButtons(HasController ? controller : null);
        foreach (var light in logixLights)
        {
            light.IsVisible = null == controller.Micro820;
        }
    }

    /// <summary>The Toolbox for the open program: a Logix controller's instructions, or a Micro820's for ladder or for a
    /// diagram.</summary>
    private void ShowToolbox()
    {
        toolbox.ShowFamily(micro: null != controller.Micro820, diagram: RoutineLanguage.FunctionBlockDiagram == activeDocument?.Routine?.Language);
        ShowOwnBlocks();
    }

    private void ShowOwnBlocks()
    {
        toolbox.ShowAddOns(controller.UserTypes.AddOns);
        toolbox.ShowBlocks(controller.UserTypes.Blocks);
    }

    private void AddMicroProgram(string name, RoutineLanguage language)
    {
        string? problem = !Core.Data.Tag.IsValidName(name) ? $"\"{name}\" is not a valid program name: use letters, numbers, and underscores, up to 40."
            : controller.Programs.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) || null != controller.FindInstruction(name) ? $"{name} is in use already."
            : ControllerMode.Run == controller.Mode ? "Go to Program mode to add a program." : null;
        if (null != problem)
        {
            Tell(problem, Brushes.Firebrick);
            return;
        }
        CrashLog.Note($"add Micro820 program {name}");
        var added = Core.Micro800.MicroProjects.AddProgram(controller, name, language);
        organizer.Show(Devices);
        OpenDocument(new Document(added, added.Routines[0], controller));
        Tell($"Added {name}, which runs after the programs above it in the list.");
    }

    /// <summary>The Micro820 program of the open tab, when it may be changed; otherwise says why not.</summary>
    private Core.Program? ProgramToChange()
    {
        if (activeDocument?.Program is not { Block: null } open || !ReferenceEquals(activeDocument.Device, controller))
        {
            Tell("Open the program first.", Brushes.Firebrick);
            return null;
        }
        return CheckProgramMode() ? open : null;
    }

    private void DeleteMicroProgram()
    {
        if (ProgramToChange() is not { } open)
        {
            return;
        }
        if (1 == controller.Programs.Count)
        {
            Tell("A controller needs one program.", Brushes.Firebrick);
            return;
        }
        questionPanel.Ask($"Delete {open.Name}?", "Its rungs or text and its local variables go with it.", "Delete", () =>
        {
            CrashLog.Note($"delete Micro820 program {open.Name}");
            controller.Assign(open, null);
            controller.Programs.Remove(open);
            documents.RemoveAll(document => ReferenceEquals(document.Program, open));
            organizer.Show(Devices);
            activeDocument = null;
            OpenMain(controller);
        });
    }

    private void MoveMicroProgram()
    {
        if (ProgramToChange() is { } open && controller.Programs.IndexOf(open) is var at and > 0)
        {
            controller.Programs.RemoveAt(at);
            controller.Programs.Insert(at - 1, open);
            organizer.Show(Devices);
            Tell($"{open.Name} now runs before {controller.Programs[at].Name}.");
        }
    }

    private void OpenMain(Controller device)
    {
        var program = device.Programs[0];
        OpenDocument(new Document(program, program.MainRoutine ?? program.Routines[0], device));
    }

    private void Tell(string text, IBrush? brush = null)
    {
        messageText.Foreground = brush ?? Brushes.DimGray;
        messageText.Text = text;
    }

    private static MenuItem Choice(string text, Action chosen)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => chosen();
        return item;
    }

    private void AddPart(Core.Station.PartKind kind)
    {
        CrashLog.Note($"add part {kind.Key}");
        if (kind.WhyNot(station) is { } problem)
        {
            Tell(problem, Brushes.Firebrick);
            return;
        }
        if (!kind.IsController)
        {
            var added = stationView.AddPart(kind);
            if (added.Part is Core.Station.CounterTerminals counter)
            {
                organizer.Show(Devices);
                Tell($"Added {added.Part.Label}, a 1734-IK in slot {counter.Module.Slot}. Its tags are {counter.Module.InputTag.Name} and {counter.Module.OutputTag!.Name}. Click Settings on it to choose what it counts.");
                return;
            }
            Tell($"Added {added.Part.Label}. Drag it to move it, click two jacks to wire it, and right-click it to remove it.");
            return;
        }
        microPanel.Ask("Add a Micro820 controller", "Choose the program it starts with. You can change or replace it later.", program =>
        {
            var micro = (Core.Station.Micro820Terminals)stationView.AddPart(kind).Part;
            micro.Load(program);
            organizer.Show(Devices);
            Activate(program);
            OpenMain(program);
            Tell($"Added {micro.Label}. Wire the supply to its +DC24 and -DC24 terminals to give it power, then click Run.");
        });
    }

    /// <summary>Gives a Micro820 another program, in place of the one it has.</summary>
    private void LoadMicroProgram(Controller old)
    {
        if (station.Micro820s.FirstOrDefault(m => ReferenceEquals(m.Controller, old)) is not { } micro)
        {
            return;
        }
        microPanel.Ask($"Load a program into {micro.Label}", "It takes the place of the program and variables there now. The wires stay.", program =>
        {
            CrashLog.Note($"load a program into {micro.Label}");
            CloseDocuments(old);
            micro.Load(program);
            organizer.Show(Devices);
            Activate(program);
            OpenMain(program);
        });
    }

    private void RemoveController(Core.Station.AddedPart part)
    {
        CrashLog.Note($"remove {part.Part.Label}");
        var device = ((Core.Station.Micro820Terminals)part.Part).Controller;
        CloseDocuments(device);
        station.RemovePart(part);
        station.Solve();
        if (ReferenceEquals(controller, device) || 0 == documents.Count)
        {
            ShowFirstController();
        }
        else
        {
            organizer.Show(Devices);
        }
        Tell($"Removed {part.Part.Label}.");
    }

    private void CloseDocuments(Controller device)
    {
        documents.RemoveAll(document => ReferenceEquals(document.Device, device));
        if (null != activeDocument && !documents.Contains(activeDocument))
        {
            activeDocument = null;
        }
        RefreshTabs();
    }

    /// <summary>Opens a routine or a tag list in a tab (or goes to its tab if it is open already).</summary>
    private void OpenDocument(Document document)
    {
        CrashLog.Note($"open tab {DocumentTitle(document)}");
        var existing = documents.FirstOrDefault(d => d == document);
        if (null == existing)
        {
            documents.Add(document);
            existing = document;
        }
        activeDocument = existing;
        Activate(existing.Device);
        if (existing.Routine is { } routine)
        {
            if (RoutineLanguage.StructuredText == routine.Language)
            {
                textView.Show(controller, existing.Program!, PendingOr(routine));
                documentHost.Content = textView;
            }
            else if (RoutineLanguage.FunctionBlockDiagram == routine.Language)
            {
                diagramView.Show(controller, existing.Program!, PendingOr(routine));
                documentHost.Content = diagramView;
            }
            else
            {
                ShowRoutine(existing.Program!, routine);
                documentHost.Content = ladderPanel;
            }
        }
        else
        {
            tagsView.Show(controller, existing.Program, DocumentTitle(existing));
            documentHost.Content = tagsView;
        }
        rungEditor.IsVisible = existing.Routine?.Language is null or RoutineLanguage.Ladder;
        ShowToolbox();
        RefreshTabs();
    }

    private void CloseDocument(Document document)
    {
        int index = documents.IndexOf(document);
        documents.Remove(document);
        if (ReferenceEquals(activeDocument, document))
        {
            activeDocument = null;
            if (documents.Count > 0)
            {
                OpenDocument(documents[Math.Min(index, documents.Count - 1)]);
                return;
            }
            documentHost.Content = new TextBlock
            {
                Text = "Open a routine or a list of tags from the Controller Organizer.",
                Foreground = Brushes.DimGray,
                Margin = new Thickness(16),
            };
        }
        RefreshTabs();
    }

    private static string DocumentTitle(Document document) => null != document.Device.Micro820
        ? document switch
        {
            { Routine: not null } => $"{document.Device.Name} - {document.Program!.Name}",
            { Program: { } program } => $"{document.Device.Name} - Local Variables, {program.Name}",
            _ => $"{document.Device.Name} - Global Variables",
        }
        : document switch
        {
            { Routine: { } routine } => $"{document.Program!.Name} - {routine.Name}",
            { Program: { } program } => $"Parameters and Local Tags - {program.Name}",
            _ => $"Controller Tags - {document.Device.Name}",
        };

    private void RefreshTabs()
    {
        tabStrip.Children.Clear();
        foreach (var document in documents)
        {
            bool active = ReferenceEquals(document, activeDocument);
            var close = new Button
            {
                Content = "×",
                Padding = new Thickness(4, 0),
                Margin = new Thickness(6, 0, 0, 0),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
            };
            ToolTip.SetTip(close, "Close this tab");
            close.Click += (_, _) => CloseDocument(document);
            var tab = new Border
            {
                Background = active ? Palette.ActiveTab : Palette.Tab,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Padding = new Thickness(10, 3, 4, 3),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = (document is { IsTags: true, Device.Micro820: null } ? "Tags: " : "") + DocumentTitle(document), FontSize = 13, FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center },
                        close,
                    },
                },
            };
            tab.PointerPressed += (_, _) => OpenDocument(document);
            tabStrip.Children.Add(tab);
        }
    }

    private void ShowRoutine(Core.Program program, Routine routine)
    {
        if (ReferenceEquals(currentRoutine, routine) && ReferenceEquals(ladder.Routine, Routine))
        {
            return;
        }
        currentProgram = program;
        currentRoutine = routine;
        ladder.Program = program;
        ladder.Routine = Routine;
        ladder.SelectedRung = -1;
        ladder.EditCursor = null;
        operandEditor.Program = program;
        rungTextBox.Text = "";
        commentBox.Text = "";
        undo.Clear();
        redo.Clear();
        AfterEdit();
        RefreshAll();
    }

    /// <summary>Brings the window up to date after a change to the project's tasks, programs, or data types.</summary>
    private void ProjectChanged()
    {
        organizer.Show(Devices);
        ShowOwnBlocks();
        // A changed Add-On Instruction or user-defined block is a new definition with the same routines.
        for (int i = documents.Count - 1; i >= 0; --i)
        {
            if (documents[i] is { Routine: { } open } old && (null != old.Program!.AddOn || null != old.Program.Block) && ReferenceEquals(controller, old.Device))
            {
                var body = controller.UserTypes.AddOns.Select(addOn => addOn.Body).Concat(controller.UserTypes.Blocks.Select(block => block.Body)).FirstOrDefault(b => b.Routines.Contains(open));
                if (null == body)
                {
                    CloseDocument(old);
                }
                else if (!ReferenceEquals(body, old.Program))
                {
                    documents[i] = new Document(body, open, controller);
                    if (ReferenceEquals(activeDocument, old))
                    {
                        activeDocument = documents[i];
                        (currentProgram, ladder.Program, operandEditor.Program) = (body, body, body);
                    }
                }
            }
        }
        // Tags of a changed data type are new tags.
        if (activeDocument is { IsTags: true } tags)
        {
            tagsView.Show(controller, tags.Program, DocumentTitle(tags));
        }
        AfterEdit();
    }

    /// <summary>Adds the program for the Controller Fault Handler or the Power-Up Handler and opens its routine.</summary>
    private void AddHandler(bool fault)
    {
        if (!CheckProgramMode())
        {
            return;
        }
        CrashLog.Note(fault ? "add controller fault handler" : "add power-up handler");
        var program = Projects.AddProgram(controller, fault ? "FaultHandler" : "PowerUpHandler");
        program.Scheduled = false;
        if (fault)
        {
            controller.FaultHandlerName = program.Name;
        }
        else
        {
            controller.PowerUpHandlerName = program.Name;
        }
        ProjectChanged();
        OpenDocument(new Document(program, program.Routines[0], controller));
        messageText.Foreground = Brushes.DimGray;
        messageText.Text = (fault ? "This routine runs when a major fault is not cleared by a program's fault routine. " : "This routine runs when the controller powers up in Run. ")
            + "To clear the fault, GSV(Program,THIS,MajorFaultRecord,...), set its type and code to 0, and SSV it back.";
    }

    private void ToggleFaultRoutine()
    {
        if (activeDocument is not { Routine: { } routine, Program: { AddOn: null } program } || !CheckProgramMode())
        {
            return;
        }
        if (ReferenceEquals(program.MainRoutine, routine))
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = $"{routine.Name} is the main routine of {program.Name}, so it cannot be its fault routine.";
            return;
        }
        program.FaultRoutineName = ReferenceEquals(program.FaultRoutine, routine) ? null : routine.Name;
        CrashLog.Note($"fault routine of {program.Name}: {program.FaultRoutineName ?? "none"}");
        organizer.Show(Devices);
        messageText.Foreground = Brushes.DimGray;
        messageText.Text = null == program.FaultRoutineName
            ? $"{program.Name} has no fault routine."
            : $"{routine.Name} runs when an instruction in {program.Name} causes a major fault.";
    }

    private void ShowOverlay(string title, string text, bool about = false)
    {
        reportProblem.IsVisible = about;
        openLogFolder.IsVisible = about && null != CrashLog.Folder;
        overlayTitle.Text = title;
        overlayText.Text = text;
        overlay.IsVisible = true;
    }

    private void ShowAbout() => ShowOverlay($"PLCSim {CrashLog.Build}",
        "PLCSim is not a Rockwell Automation product, and is not affiliated with or endorsed by Rockwell Automation.\n\n"
        + "It simulates the lab's controller (an Allen-Bradley CompactLogix 1769-L16ER-BB1B) and its trainer station, for "
        + "practice with ladder logic before using Studio 5000 and the real controller.\n\n"
        + "This is an early build for feedback. To try it:\n"
        + "  1. The example program is open. Click Run, then press DI 2 on the blue desk box to start the motor circuit and "
        + "DI 3 to stop it. DI 4 counts parts and DI 5 resets the count.\n"
        + "  2. Go back to Program mode and edit the ladder: click an instruction or a spot on a wire, then a button on the "
        + "Toolbox at the right. Click an operand to type a tag name; a new name creates the tag.\n"
        + "  3. Patch the pushbutton and light modules: click a jack, then another jack. Right-click a lead to remove it.\n"
        + "  4. Click Add part above the station to add switches, lights, and Micro820 controllers. New starts an empty bench, or "
        + "a Micro820 already wired.\n"
        + "  5. Open an L5X file exported from Studio 5000 (File > Save As, type L5X). Anything PLCSim cannot run yet is "
        + "listed when the file opens.\n\n"
        + "Some of the station's wiring is a placeholder until it is traced at a lab station, and only part of the "
        + "instruction set is simulated. GAPS.md in the repository lists what is not simulated yet.\n\n"
        + "To report a problem or suggest a change, click Report a problem: it opens a new issue on GitHub with this "
        + "build's version filled in.\n\n"
        + "PLCSim was written in collaboration with the generative AI model Claude Opus 5.5 (Anthropic). MIT License. "
        + "Allen-Bradley, CompactLogix, Logix, and Studio 5000 are trademarks of Rockwell Automation, Inc.", about: true);

    /// <summary>Reports an unexpected error instead of closing the app: writes a crash report (with a recovery copy of
    /// the project on the desktop) and puts the controller in Program mode, so a failing scan does not repeat the error
    /// every frame. Returns false when the same failure keeps repeating and the caller must stop.</summary>
    public bool ReportError(Exception exception, string where)
    {
        try
        {
            controller.GoToProgram();
        }
        catch (Exception)
        {
            // Reporting must not fail.
        }
        return CrashLog.Report(exception, where).MayContinue;
    }

    /// <summary>Shows a crash report (from this thread or any other) in a panel that offers to send it, with the
    /// controller in Program mode.</summary>
    private void OnCrashReported(CrashReport report, bool mayContinue) => Dispatcher.UIThread.Post(() =>
    {
        try
        {
            controller.GoToProgram();
        }
        catch (Exception)
        {
            // Showing the report matters more.
        }
        CrashReportPanel.Show(this, report, previousRun: false, mayContinue);
    });

    /// <summary>Runs the controller for the real time since the last tick (at most 100 ms, so a pause does not
    /// make it race), then updates the display. A timer calls it for each frame; the screenshot tool calls it itself.
    /// Returns false when the same error keeps repeating and the frames must stop.</summary>
    public bool Tick()
    {
        long now = clock.ElapsedTicks;
        long micro = (now - lastTicks) * 1_000_000 / Stopwatch.Frequency;
        lastTicks = now;
        try
        {
            var devices = Devices.ToList();
            foreach (var device in devices)
            {
                if (null != device.Micro820 && !device.HasClock)
                {
                    device.SetClock(DateTimeOffset.Now, TimeZoneInfo.Local);
                }
            }
            // The station's inputs go to the controllers, the controllers run, and their outputs go back to the station.
            // A slow computer takes fewer steps, so that the display keeps up.
            int steps = station.Run(devices, Math.Min(micro, 100_000), Math.Max(1, (int)(RunBudgetSeconds / stepSeconds)));
            double took = (double)(clock.ElapsedTicks - now) / Stopwatch.Frequency / steps;
            stepSeconds += 0.1 * (took - stepSeconds);
            Sound(station.Parts.OfType<Core.Station.Buzzer>().Any(buzzer => buzzer.Sounding && !buzzer.Muted));
            stationView.Animate(micro / 1_000_000.0);
            RefreshAll();
            if (now >= nextKeepTicks)
            {
                nextKeepTicks = now + KeepInterval * Stopwatch.Frequency;
                KeepWork();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Sound(false);
            return ReportError(exception, "while running the controller");
        }
        return true;
    }

    /// <summary>The time a frame may spend on running the station and its controllers in small steps.</summary>
    private const double RunBudgetSeconds = 0.010;

    /// <summary>The average time such a step has taken.</summary>
    private double stepSeconds = 0.0001;

    /// <summary>Whether this view has the buzzer's sound on.</summary>
    private bool sounding;

    /// <summary>Tells the speaker when the station's buzzers start or stop.</summary>
    private void Sound(bool on)
    {
        if (on != sounding)
        {
            sounding = on;
            Sounder.Sound(on);
        }
    }

    /// <summary>Seconds between checks for changes to keep in the work store.</summary>
    private const long KeepInterval = 2;

    /// <summary>Opens the project kept from the last visit, if there is one; a kept project that no longer opens is
    /// left alone and the example opens instead.</summary>
    private void RestoreWork()
    {
        var kept = WorkKeeping.Store?.Load();
        if (null == kept)
        {
            return;
        }
        try
        {
            OpenText(kept.Value.L5x, kept.Value.FileName);
            keptL5x = fileName + "\n" + kept.Value.L5x;
            savedState = ""; // kept in the browser, but perhaps in no file
            messageText.Foreground = Brushes.DimGray;
            messageText.Text = $"Your work from your last visit ({fileName}) is open again; this browser keeps it as you "
                + "work. Save L5X keeps a copy on your computer, and New starts over.";
        }
        catch (Exception exception) when (exception is FormatException or System.Xml.XmlException or OperandException or ArgumentException)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = $"The work kept from your last visit could not be opened ({exception.Message}).";
        }
    }

    /// <summary>Keeps the project in the work store when it has changed since it was last kept.</summary>
    private void KeepWork()
    {
        var store = WorkKeeping.Store;
        if (null == store)
        {
            return;
        }
        string l5x = ProjectText();
        string kept = fileName + "\n" + l5x;
        if (kept != keptL5x && store.Save(l5x, fileName))
        {
            keptL5x = kept;
        }
    }

    /// <summary>Opens a project's text: a saved bench, or an L5X project. Returns notes about what PLCSim cannot run.</summary>
    private List<string> OpenText(string text, string name)
    {
        if (L5xFile.IsBench(text))
        {
            return ShowBench(name, text);
        }
        var loaded = L5xFile.Load(text, out var warnings);
        if (null != loaded.Micro820)
        {
            // A program saved on its own: put it in a Micro820 on a new bench.
            ShowBench(name);
            ((Core.Station.Micro820Terminals)stationView.AddPart(Core.Station.PartKind.For(loaded.Model)).Part).Load(loaded);
            ShowFirstController();
            MarkSaved();
            return warnings;
        }
        Show(loaded, name, text);
        return warnings;
    }

    private void RefreshAll()
    {
        modeText.Text = !controller.IsPowered ? "No Power" : controller.Mode switch
        {
            ControllerMode.Run => "Rem Run",
            ControllerMode.Program => "Rem Prog",
            _ => "Faulted",
        };
        if (null != controller.Micro820)
        {
            modeText.Text = !HasController ? "No controller" : controller.Name + ": " + (!controller.IsPowered ? "No Power" : ControllerMode.Run == controller.Mode && null != controller.Suspension ? $"Suspended ({controller.Suspension})" : controller.Mode.ToString());
        }
        stationNote.Text = stationView.CircuitProblem ?? stationView.Pointed ?? "Click two jacks to add a lead. Right-click a lead or an added part to remove it. Turn a knob with the scroll wheel.";
        stationNote.Foreground = null == stationView.CircuitProblem ? Brushes.DimGray : Brushes.Red;
        modeText.Foreground = controller.Mode switch
        {
            ControllerMode.Run => Brushes.Green,
            ControllerMode.Program => Brushes.DarkBlue,
            _ => Brushes.Red,
        };
        foreach (var (led, status) in statusLights)
        {
            led.Background = !controller.IsPowered || !HasController ? LedOff : status switch
            {
                ControllerStatus.RunMode => ControllerMode.Run == controller.Mode ? LedOn : LedOff,
                ControllerStatus.ControllerOk => null == controller.MajorFault ? LedOn : LedFault,
                _ => LedOn,
            };
        }
        string fault = controller.MajorFault is { } major
            ? (null != controller.Micro820 ? $"Fault: {major.Message} ({major.Where})" : $"Major fault type {major.Type} code {major.Code}: {major.Message} ({major.Where})")
            : controller.MinorFaults.Count > 0 ? $"Minor faults: {controller.MinorFaults.Count}; last: {controller.MinorFaults[^1].Message}" : "";
        statusText.Text = $"{fileName}   {fault}";
        taskPanel.Refresh();
        int rungs = Routine.Rungs.Count;
        int selected = ladder.SelectedRung;
        rungPosition.Text = activeDocument?.Routine is null ? ""
            : selected == rungs ? $"Rung (End) of {rungs}"
            : selected >= 0 ? $"Rung {selected} of {rungs}" : $"{rungs} rung{(1 == rungs ? "" : "s")}";
        bool pending = null != OpenRoutine && onlineEdits.ContainsKey(OpenRoutine);
        editOnline.IsVisible = CanEditOnline;
        finalizeEdits.IsVisible = pending;
        cancelEdits.IsVisible = pending;
        editsText.Text = onlineEdits.Count > 0 ? "Edits Pending" : "No Edits";
        stationView.InvalidateVisual();
        ladder.InvalidateVisual();
        RefreshTags();
    }

    private void RefreshTags()
    {
        if (activeDocument is { IsTags: true })
        {
            tagsView.Refresh();
        }
        else if (RoutineLanguage.FunctionBlockDiagram == activeDocument?.Routine?.Language)
        {
            diagramView.Refresh();
        }
    }

    // Editing -----------------------------------------------------------------------------------------------------

    /// <summary>Whether the ladder may be edited: in Program mode, or in Run once online edits are begun.</summary>
    private bool CheckMayEdit()
    {
        if (ControllerMode.Run == controller.Mode && !(OpenRoutine is { } open && onlineEdits.ContainsKey(open)))
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = CanEditOnline ? "The controller is running: click Edit online to edit this while it runs, or go to Program mode."
                : "The controller is running: go to Program mode to edit this.";
            return false;
        }
        return true;
    }

    private bool CheckProgramMode()
    {
        if (ControllerMode.Run == controller.Mode)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Go to Program mode to make this change.";
            return false;
        }
        return true;
    }

    private List<(string Text, string Comment)> Snapshot() => Routine.Rungs.Select(rung => (rung.Text, rung.Comment)).ToList();

    private void Restore(List<(string Text, string Comment)> snapshot)
    {
        Routine.Rungs.Clear();
        Routine.Rungs.AddRange(snapshot.Select(entry => Rung.Read(entry.Text, entry.Comment)));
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
        CrashLog.Note("undo");
        if (CheckMayEdit() && undo.Count > 0)
        {
            redo.Push(Snapshot());
            Restore(undo.Pop());
        }
    }

    private void Redo()
    {
        CrashLog.Note("redo");
        if (CheckMayEdit() && redo.Count > 0)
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
            var errors = controller.VerifyRung(Program, rung, Routine);
            if (errors.Count > 0)
            {
                ladder.RungErrors[rung] = errors;
            }
        }
        ladder.PendingRungs = onlineEdits.TryGetValue(currentRoutine, out var edit) ? edit.ChangedRungs() : [];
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
            rungTextBox.Text = RungTextOf([rung]);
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
        CrashLog.Note($"toolbox {item}, rung {ladder.SelectedRung}");
        if (!CheckMayEdit())
        {
            return;
        }
        if (RoutineLanguage.FunctionBlockDiagram == activeDocument?.Routine?.Language)
        {
            diagramView.Add(item);
            return;
        }
        if (activeDocument?.Routine is not { Language: RoutineLanguage.Ladder })
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Open a ladder routine to add to it.";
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
            var element = controller.UserTypes.FindAddOn(item) is { } addOn
                ? new InstructionElement(addOn.Name, addOn.Instruction.Operands.Select(_ => "?"))
                : LadderEdit.NewInstruction(controller.FindInstruction(item)!);
            next = LadderEdit.Insert(at, element);
        }
        ladder.EditCursor = next;
        AfterEdit();
        ladder.Focus();
    }

    private void AddRung()
    {
        BeginEdit();
        // A new rung goes after the selected one; with (End) or nothing selected, at the end.
        int index = ladder.SelectedRung >= 0 ? Math.Min(ladder.SelectedRung + 1, Routine.Rungs.Count) : Routine.Rungs.Count;
        var rung = new Rung([]);
        Routine.Rungs.Insert(index, rung);
        ladder.SelectedRung = index;
        ladder.EditCursor = new LadderCursor(rung, rung.Elements, 0);
        AfterEdit();
        ladder.Focus();
    }

    private void DeleteSelection()
    {
        CrashLog.Note($"delete selection, rung {ladder.SelectedRung}");
        if (!CheckMayEdit())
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

    private void OperandEntered(InstructionElement element, int index, string text, NewTag? create)
    {
        CrashLog.Note($"operand {index} of {element.Mnemonic} set to {text}" + (null == create ? "" : $", creating a {create.Type.Name}"));
        if (!CheckMayEdit())
        {
            return;
        }
        if (!LadderEdit.MayHold(element, index, text))
        {
            Tell($"{text.Trim()} cannot be an operand of {element.Mnemonic}. Enter one tag name or number.", Brushes.Firebrick);
            return;
        }
        Core.Data.Tag? created = null;
        try
        {
            created = null == create ? null : new Core.Data.Tag(create.Name, create.Type, create.Dimensions);
        }
        catch (ArgumentException exception)
        {
            Tell(exception.Message, Brushes.Firebrick);
            return;
        }
        BeginEdit();
        if (null != created)
        {
            controller.Tags.Add(created);
        }
        string before = element.OperandTexts.ElementAtOrDefault(index) ?? "?";
        LadderEdit.SetOperand(element, index, text);
        // A pseudo-operand entered in the rung (a timer's preset, a sequencer's position) goes into its structure.
        controller.ApplyEntered(Program, element, index, before);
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
            case Key.C when command:
                _ = CopyAsync(cut: false);
                break;
            case Key.X when command:
                _ = CopyAsync(cut: true);
                break;
            case Key.V when command:
                _ = PasteAsync();
                break;
            case Key.R when command:
                if (CheckMayEdit())
                {
                    AddRung();
                }
                break;
            case Key.Escape:
                ladder.EditCursor = null;
                ladder.InvalidateVisual();
                break;
            case Key.Up when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                ladder.ExtendSelection(ladder.SelectedRung - 1);
                break;
            case Key.Down when e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                ladder.ExtendSelection(ladder.SelectedRung + 1);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void EditRungText(bool replace)
    {
        CrashLog.Note($"{(replace ? "replace" : "insert")} rung text at rung {ladder.SelectedRung}: {rungTextBox.Text}");
        if (!CheckMayEdit())
        {
            return;
        }
        Rung rung;
        try
        {
            rung = ParseRungs(rungTextBox.Text ?? "") is [var only] ? only : throw new FormatException("Enter one rung here. Several rungs can be pasted into the ladder.");
            rung.Comment = commentBox.Text ?? "";
            AddMissingVariables([rung]);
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
        if (0 == controller.VerifyRung(Program, rung, Routine).Count)
        {
            controller.ApplyRungValues(Program, rung);
        }
        AfterEdit();
    }

    /// <summary>What was last copied: Studio 5000's rung text, and for whole rungs their comments, which the text
    /// does not carry. The text also goes to the system clipboard.</summary>
    private string? copiedText;
    private List<(string Text, string Comment)>? copiedRungs;

    /// <summary>
    /// Copies the selected instruction or branch (as its rung text, such as XIC(Start)), or with no instruction
    /// selected the selected rungs (XIC(Start)OTE(Motor);, one rung to a line), to PLCSim's clipboard and the system
    /// clipboard. Cut also deletes them.
    /// </summary>
    /// <summary>Rungs as text: Studio 5000's, or for a Micro820 that of Connected Components Workbench.</summary>
    private string RungTextOf(IReadOnlyList<Rung> rungs) => null != controller.Micro820 ? Core.Micro800.MicroRungText.Format(rungs, controller)
        : string.Join(Environment.NewLine, rungs.Select(rung => rung.Text));

    /// <summary>Reads rungs in either text; the one with parentheses is also what a .plcsim file holds.</summary>
    private List<Rung> ParseRungs(string text) => null != controller.Micro820 && Core.Micro800.MicroRungText.IsThis(text)
        ? Core.Micro800.MicroRungText.Parse(text, controller) is { Count: > 0 } rungs ? rungs : [new Rung([])]
        : [.. RungText.SplitRungs(text).DefaultIfEmpty("").Select(rungText => Rung.Parse(rungText))];

    /// <summary>Makes the variables that entered or pasted Micro820 rungs name and the program does not have.</summary>
    private List<Core.Data.Tag> AddMissingVariables(IReadOnlyList<Rung> rungs) =>
        null == controller.Micro820 || null != Program.Block ? [] : Core.Micro800.MicroRungText.AddMissing(controller, Program, rungs);

    /// <summary>Puts the whole open program on the clipboard, a rung on each line, to paste into Connected Components
    /// Workbench.</summary>
    private async Task CopyProgramAsync()
    {
        if (activeDocument?.Routine is not { } open)
        {
            Tell("Open a program first.", Brushes.Firebrick);
            return;
        }
        bool isText = RoutineLanguage.Ladder != open.Language;
        copiedRungs = isText ? null : [.. open.Rungs.Select(rung => (rung.Text, rung.Comment))];
        copiedText = isText ? open.Text : RungTextOf(open.Rungs);
        CrashLog.Note("copy the program for CCW");
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(copiedText);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            Tell("The clipboard is not available. Select the rungs and copy the text below instead.", Brushes.Firebrick);
            return;
        }
        if (isText)
        {
            Tell(RoutineLanguage.FunctionBlockDiagram == open.Language
                ? "Copied the diagram as the structured text it stands for. In Connected Components Workbench, paste it into a structured text program. Make its variables there."
                : "Copied the text. In Connected Components Workbench, open a structured text program and paste. Make its variables there.");
            return;
        }
        Tell($"Copied {Routine.Rungs.Count} rung{(1 == Routine.Rungs.Count ? "" : "s")}. In Connected Components Workbench, open a ladder program, open LD Text Input above the ladder, and paste. "
            + "Its variables, aliases, and rung comments are not part of the text, so make them there.");
    }

    private async Task CopyAsync(bool cut)
    {
        if (cut && !CheckMayEdit())
        {
            return;
        }
        if (ladder.EditCursor is { Element: not null } cursor)
        {
            copiedText = null != controller.Micro820 ? Core.Micro800.MicroRungText.Format(cursor.Selected, controller) : RungText.FormatElements(cursor.Selected);
            copiedRungs = null;
        }
        else if (ladder.SelectedRungs is var (first, last))
        {
            var rungs = Routine.Rungs.GetRange(first, last - first + 1);
            copiedText = RungTextOf(rungs);
            copiedRungs = rungs.Select(rung => (rung.Text, rung.Comment)).ToList();
        }
        else
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Select an instruction, a branch, or a rung to copy.";
            return;
        }
        CrashLog.Note($"{(cut ? "cut" : "copy")} {copiedText}");
        if (cut && null != copiedRungs)
        {
            DeleteRung();
        }
        else if (cut)
        {
            DeleteSelection();
        }
        messageText.Foreground = Brushes.DimGray;
        messageText.Text = $"{(cut ? "Cut" : "Copied")} {copiedText}";
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(copiedText);
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The system clipboard may be unavailable (a browser can refuse it); PLCSim's own copy still pastes.
        }
    }

    /// <summary>
    /// Pastes rung text: whole rungs (text ending in a semicolon) go above the selected rung, or at the end with
    /// (End) or nothing selected; instructions and branches go after the selected instruction, or at the selected
    /// place on a wire. The text comes from the system clipboard when it holds rung text, so rungs copied from
    /// Studio 5000's ASCII editor paste too; otherwise from PLCSim's own copy.
    /// </summary>
    private async Task PasteAsync()
    {
        if (!CheckMayEdit())
        {
            return;
        }
        string? text = null;
        try
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                text = await clipboard.TryGetTextAsync();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Fall back to PLCSim's own copy.
        }
        text = string.IsNullOrWhiteSpace(text) ? copiedText : text.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "There is nothing to paste: copy an instruction or a rung first.";
            return;
        }
        CrashLog.Note($"paste {text}");
        try
        {
            bool own = text == copiedText;
            if (null != controller.Micro820 ? !own || null != copiedRungs : text.EndsWith(';'))
            {
                var rungs = text == copiedText && null != copiedRungs
                    ? copiedRungs.Select(entry => Rung.Read(entry.Text, entry.Comment)).ToList()
                    : ParseRungs(text);
                var made = AddMissingVariables(rungs);
                BeginEdit();
                int index = ladder.SelectedRung >= 0 ? Math.Min(ladder.SelectedRung, Routine.Rungs.Count) : Routine.Rungs.Count;
                Routine.Rungs.InsertRange(index, rungs);
                ladder.SelectedRung = index;
                ladder.EditCursor = null;
                foreach (var rung in rungs)
                {
                    if (0 == controller.VerifyRung(Program, rung, Routine).Count)
                    {
                        controller.ApplyRungValues(Program, rung);
                    }
                }
                AfterEdit();
                if (made.Count > 0)
                {
                    Tell("Made the variables " + string.Join(", ", made.Select(tag => $"{tag.Name} ({tag.Type.Name})")) + ".");
                }
            }
            else
            {
                var elements = null != controller.Micro820 ? Core.Micro800.MicroRungText.ParseRung(text, controller) : RungText.Parse(text);
                var at = InsertionPoint();
                if (null == at)
                {
                    messageText.Foreground = Brushes.Firebrick;
                    messageText.Text = "Select a rung, an instruction, or a place on a wire to paste into.";
                    return;
                }
                BeginEdit();
                ladder.EditCursor = LadderEdit.Paste(at, elements);
                ladder.SelectedRung = Routine.Rungs.IndexOf(at.Rung);
                AfterEdit();
            }
        }
        catch (FormatException exception)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = $"The clipboard does not hold rung text that PLCSim can paste: {exception.Message}";
        }
        ladder.Focus();
    }

    /// <summary>Deletes the selected rungs (one, or several selected with Shift).</summary>
    private void DeleteRung()
    {
        ladder.EditCursor = null;
        CrashLog.Note($"delete rungs {ladder.SelectedRungs}");
        if (!CheckMayEdit() || ladder.SelectedRungs is not var (first, last))
        {
            return;
        }
        BeginEdit();
        Routine.Rungs.RemoveRange(first, last - first + 1);
        ladder.SelectedRung = Math.Min(first, Routine.Rungs.Count - 1);
        AfterEdit();
    }

    /// <summary>An instruction or branch dragged to a place on a wire: moved there, or copied with Ctrl (Command).</summary>
    private void ElementDropped(LadderCursor from, LadderCursor to, bool copy)
    {
        CrashLog.Note($"{(copy ? "copy" : "move")} {RungText.FormatElements(from.Selected)} by dragging");
        if (!CheckMayEdit())
        {
            return;
        }
        BeginEdit();
        var moved = LadderEdit.Move(from, to, copy);
        if (null == moved)
        {
            undo.Pop();
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "A branch cannot be dropped onto one of its own legs.";
            return;
        }
        ladder.SelectedRung = Routine.Rungs.IndexOf(moved.Rung);
        ladder.EditCursor = moved;
        AfterEdit();
    }

    /// <summary>Rungs dragged by their numbers to stand before another rung: moved, or copied with Ctrl (Command).</summary>
    private void RungsDropped(int first, int last, int to, bool copy)
    {
        CrashLog.Note($"{(copy ? "copy" : "move")} rungs {first} to {last} before rung {to} by dragging");
        if (!CheckMayEdit())
        {
            return;
        }
        BeginEdit();
        int at = LadderEdit.MoveRungs(Routine.Rungs, first, last, to, copy);
        ladder.SelectedRung = at;
        ladder.EditCursor = null;
        if (last > first)
        {
            ladder.ExtendSelection(at + last - first);
        }
        AfterEdit();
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
    private static readonly FilePickerFileType BenchType = new("PLCSim bench or program") { Patterns = ["*.plcsim"] };
    private static readonly FilePickerFileType ProjectType = new("Projects (L5X, plcsim)") { Patterns = ["*.L5X", "*.l5x", "*.plcsim"] };

    /// <summary>Lets the user pick a file and reads it; null when none was picked.</summary>
    private async Task<(string Name, string Text)?> PickAsync(FilePickerFileType type)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return null;
        }
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { FileTypeFilter = [type] });
        if (0 == files.Count)
        {
            return null;
        }
        await using var stream = await files[0].OpenReadAsync();
        using var reader = new StreamReader(stream);
        return (files[0].Name, await reader.ReadToEndAsync());
    }

    private async Task OpenAsync()
    {
        string name = "the file";
        try
        {
            if (await PickAsync(ProjectType) is not { } picked)
            {
                return;
            }
            name = picked.Name;
            var warnings = OpenText(picked.Text, picked.Name);
            if (warnings.Count > 0)
            {
                ShowOverlay($"Opened {picked.Name}",
                    "PLCSim does not support everything in this project yet:\n\n" + string.Join("\n", warnings.Select(w => "- " + w))
                    + (null == labController ? "" : "\n\nSave L5X keeps these parts of the file as they are."));
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // A damaged file, or one that another program holds.
            CrashLog.Note($"could not open {name}: {exception}");
            Tell($"Could not open {name}: {exception.Message}", Brushes.Firebrick);
        }
    }

    /// <summary>Lets the user choose where to save, and writes the text there. Returns the file's name, or null.</summary>
    private async Task<string?> SaveFileAsync(string suggested, FilePickerFileType type, string text)
    {
        if (TopLevel.GetTopLevel(this) is not { } top)
        {
            return null;
        }
        var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            SuggestedFileName = suggested,
            DefaultExtension = ReferenceEquals(type, L5xType) ? "L5X" : "plcsim",
            FileTypeChoices = [type],
        });
        if (null == file)
        {
            return null;
        }
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(text);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            CrashLog.Note($"could not save {file.Name}: {exception}");
            Tell($"Could not save {file.Name}: {exception.Message} Your work is still open here: save it under another name or in another folder.", Brushes.Firebrick);
            return null;
        }
        CrashLog.Note($"saved {file.Name}");
        Tell($"Saved {file.Name}.", Brushes.DarkGreen);
        return file.Name;
    }

    private async Task SaveAsync()
    {
        string state = State();
        if (await SaveFileAsync(fileName, null == labController ? BenchType : L5xType, ProjectText()) is not { } saved)
        {
            return;
        }
        (fileName, savedState, valuesSet) = (saved, state, false);
        if (HasDrafts || onlineEdits.Count > 0)
        {
            Tell($"Saved {saved}, without the {(HasDrafts ? "text you have not accepted (Accept text)" : "online edits that are pending (Finalize edits)")}.", Brushes.Firebrick);
        }
    }
}
