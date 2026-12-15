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
/// The main view, laid out as Studio 5000 Logix Designer is: a toolbar and the online bar (the controller's status
/// lights and mode) at the top, the Controller Organizer at the left, the Toolbox at the right, and the open routines
/// and tag lists as tabs in the middle, with the lab station below them and the selected rung as text at the bottom.
/// A blue status bar ends the window. The simulated controller and station run in real time on the user interface
/// thread.
/// </summary>
public sealed class MainView : UserControl
{
    /// <summary>A tab in the editor: a routine, or the tags of a program or (with no program) of the controller.</summary>
    private sealed record Document(Core.Program? Program, Routine? Routine)
    {
        public bool IsTags => null == Routine;
    }

    private static readonly IBrush ActiveTabFill = new SolidColorBrush(Color.FromRgb(0xFF, 0xF0, 0xB8));
    private static readonly IBrush TabFill = new SolidColorBrush(Color.FromRgb(0xE4, 0xE8, 0xEF));
    private static readonly IBrush StatusBarFill = new SolidColorBrush(Color.FromRgb(0x1E, 0x6F, 0xD9));
    private static readonly IBrush LedOn = new SolidColorBrush(Color.FromRgb(0x22, 0xB0, 0x22));
    private static readonly IBrush LedOff = new SolidColorBrush(Color.FromRgb(0xB8, 0xB8, 0xB8));
    private static readonly IBrush LedFault = new SolidColorBrush(Color.FromRgb(0xD0, 0x20, 0x20));

    private readonly LadderView ladder = new();
    private readonly OperandEditor operandEditor;
    private readonly StationView stationView = new();
    private readonly ControllerOrganizer organizer = new();
    private readonly Toolbox toolbox = new();
    private Station station = null!;
    private readonly TextBlock modeText = new() { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0), MinWidth = 70 };
    private readonly TextBlock statusText = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock rungPosition = new() { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox rungTextBox = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), Watermark = "Rung text, for example XIC(Start)OTE(Motor);" };
    private readonly TextBox commentBox = new() { Watermark = "Rung comment" };
    private readonly ListBox tagList = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12 };
    private readonly TextBlock tagHeader = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBox newTagName = new() { Watermark = "New tag name", MinWidth = 200 };
    private readonly ComboBox newTagType = new() { ItemsSource = new[] { "BOOL", "DINT", "INT", "SINT", "REAL", "TIMER", "COUNTER" }, SelectedIndex = 0, MinWidth = 100 };
    private readonly Stack<List<(string Text, string Comment)>> undo = new();
    private readonly Stack<List<(string Text, string Comment)>> redo = new();
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private long lastTicks;
    private readonly (Border Led, ControllerStatus Status)[] statusLights;
    private readonly StackPanel tabStrip = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly ContentControl documentHost = new();
    private readonly Control ladderPanel;
    private readonly Control tagsPanel;
    private readonly List<Document> documents = [];
    private Document? activeDocument;
    private readonly Border overlay = new() { IsVisible = false, Background = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)) };
    private readonly TextBlock overlayTitle = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };
    private readonly SelectableTextBlock overlayText = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border taskOverlay = new() { IsVisible = false, Background = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0)) };
    private readonly TextBlock maxScan = new() { FontFamily = new FontFamily("monospace") };
    private readonly TextBlock lastScan = new() { FontFamily = new FontFamily("monospace") };
    private readonly TextBlock scanNote = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 8, 0, 4) };
    private Core.Program currentProgram = null!;
    private Routine currentRoutine = null!;
    private Controller controller = ExampleProject.Create();
    private string fileName = "Example.L5X";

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
        var open = new Button { Content = "Open L5X..." };
        var save = new Button { Content = "Save L5X..." };
        var newProject = new Button { Content = "New" };
        var runButton = new Button { Content = "Run" };
        var programButton = new Button { Content = "Program" };
        ToolTip.SetTip(runButton, "Put the controller in Run mode (Studio 5000: Remote Run)");
        ToolTip.SetTip(programButton, "Put the controller in Program mode to edit (Studio 5000: Remote Program)");
        runButton.Click += (_, _) => Report(controller.GoToRun());
        programButton.Click += (_, _) => controller.GoToProgram();
        clearFaults.Click += (_, _) => controller.ClearFaults();
        open.Click += async (_, _) => await OpenAsync();
        save.Click += async (_, _) => await SaveAsync();
        newProject.Click += (_, _) => Show(NewProject(), "Untitled.L5X");
        var about = new Button { Content = "About" };
        about.Click += (_, _) => ShowAbout();

        // The online bar: status lights as Studio 5000 shows them, the mode, and the mode buttons.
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
            Grid.SetColumn(cell, i / 2);
            Grid.SetRow(cell, i % 2);
            lights.Children.Add(cell);
            statusLights[i] = (led, lightNames[i].Status);
        }
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(6, 4) };
        toolbar.Children.AddRange([newProject, open, save, about, new Separator { Width = 16 }, lights, modeText, programButton, runButton, clearFaults,
            new Separator { Width = 16 }, Faint("No Forces"), Faint("No Edits")]);
        var toolbarBorder = new Border { Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF6)), BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Child = toolbar };

        // The tags tab: a list of the tags in one scope, with a row to add a tag.
        var addTag = new Button { Content = "Add tag" };
        addTag.Click += (_, _) => AddTag();
        var tagAdder = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { newTagName, newTagType, addTag } };
        var tagsDock = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(tagHeader, Dock.Top);
        DockPanel.SetDock(tagAdder, Dock.Bottom);
        tagsDock.Children.AddRange([tagHeader, tagAdder, tagList]);
        tagsPanel = tagsDock;

        toolbox.ItemChosen += PaletteClicked;
        organizer.RoutineChosen += (program, routine) => OpenDocument(new Document(program, routine));
        organizer.TagsChosen += program => OpenDocument(new Document(program, null));
        organizer.TaskChosen += () =>
        {
            RefreshTaskProperties();
            taskOverlay.IsVisible = true;
        };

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
        ladderPanel = new Panel { Children = { ladderScroll, operandEditor.Popup } };

        stationView.Changed += () => station.Solve();
        stationView.Message += text =>
        {
            messageText.Foreground = Brushes.DimGray;
            messageText.Text = text;
        };
        var documentArea = new DockPanel();
        var tabs = new Border { Background = new SolidColorBrush(Color.FromRgb(0x3B, 0x55, 0x84)), Padding = new Thickness(4, 4, 4, 0), Child = tabStrip };
        DockPanel.SetDock(tabs, Dock.Top);
        documentArea.Children.AddRange([tabs, new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1, 0, 1, 0), Child = documentHost }]);
        var center = new Grid
        {
            RowDefinitions = new RowDefinitions("3*,6,2*,Auto"),
        };
        var splitter = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = Brushes.LightGray };
        var stationBorder = new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(0, 0, 0, 1), Child = stationView };
        Grid.SetRow(documentArea, 0);
        Grid.SetRow(splitter, 1);
        Grid.SetRow(stationBorder, 2);
        Grid.SetRow(editor, 3);
        center.Children.AddRange([documentArea, splitter, stationBorder, editor]);

        var statusBar = new Border
        {
            Background = StatusBarFill,
            Padding = new Thickness(10, 3),
            Child = new DockPanel { Children = { Docked(rungPosition, Dock.Right), statusText } },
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
                    Docked(close, Dock.Bottom),
                    new ScrollViewer { Content = overlayText, Margin = new Thickness(0, 10) },
                },
            },
        };
        taskOverlay.Child = TaskProperties();
        Content = new Panel { Children = { root, overlay, taskOverlay } };

        Show(controller, fileName);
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

    private Routine Routine => currentRoutine;

    private void Show(Controller next, string name)
    {
        controller = next;
        fileName = name;
        if (0 == controller.Programs.Count)
        {
            controller.Programs.Add(new Core.Program("MainProgram"));
        }
        foreach (var program in controller.Programs.Where(p => 0 == p.Routines.Count))
        {
            program.Routines.Add(new Routine(program.MainRoutineName));
        }
        ladder.Controller = controller;
        operandEditor.Controller = controller;
        station = LabStation.Create(controller);
        stationView.Station = station;
        stationView.Controller = controller;
        organizer.Show(controller);
        documents.Clear();
        activeDocument = null;
        var first = controller.Programs[0];
        OpenDocument(new Document(first, first.MainRoutine ?? first.Routines[0]));
    }

    /// <summary>Opens a routine or a tag list in a tab (or goes to its tab if it is open already).</summary>
    private void OpenDocument(Document document)
    {
        var existing = documents.FirstOrDefault(d => d == document);
        if (null == existing)
        {
            documents.Add(document);
            existing = document;
        }
        activeDocument = existing;
        if (existing.Routine is { } routine)
        {
            ShowRoutine(existing.Program!, routine);
            documentHost.Content = ladderPanel;
        }
        else
        {
            tagList.ItemsSource = null;
            tagHeader.Text = DocumentTitle(existing);
            documentHost.Content = tagsPanel;
            RefreshTags();
        }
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

    private string DocumentTitle(Document document) => document switch
    {
        { Routine: { } routine } => $"{document.Program!.Name} - {routine.Name}",
        { Program: { } program } => $"Parameters and Local Tags - {program.Name}",
        _ => $"Controller Tags - {controller.Name}",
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
                Background = active ? ActiveTabFill : TabFill,
                CornerRadius = new CornerRadius(3, 3, 0, 0),
                Padding = new Thickness(10, 3, 4, 3),
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        new TextBlock { Text = (document.IsTags ? "Tags: " : "") + DocumentTitle(document), FontSize = 13, FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center },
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
        if (ReferenceEquals(currentRoutine, routine) && ReferenceEquals(ladder.Routine, routine))
        {
            return;
        }
        currentProgram = program;
        currentRoutine = routine;
        ladder.Program = program;
        ladder.Routine = routine;
        ladder.SelectedRung = -1;
        ladder.EditCursor = null;
        operandEditor.Program = program;
        undo.Clear();
        redo.Clear();
        AfterEdit();
        RefreshAll();
    }

    /// <summary>
    /// The continuous task's properties, as Studio 5000 shows them on the Monitor tab of the task's properties: the
    /// maximum and last scan times, and a button that resets the maximum.
    /// </summary>
    private Border TaskProperties()
    {
        var reset = new Button { Content = "Reset" };
        reset.Click += (_, _) =>
        {
            controller.ResetMaxScanTime();
            RefreshTaskProperties();
        };
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, IsDefault = true };
        close.Click += (_, _) => taskOverlay.IsVisible = false;
        var times = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            Margin = new Thickness(0, 6, 0, 0),
        };
        void Cell(Control control, int row, int column)
        {
            control.Margin = new Thickness(0, 3, 16, 3);
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            times.Children.Add(control);
        }
        Cell(new TextBlock { Text = "Maximum:" }, 0, 0);
        Cell(maxScan, 0, 1);
        Cell(reset, 0, 2);
        Cell(new TextBlock { Text = "Last:" }, 1, 0);
        Cell(lastScan, 1, 1);
        return new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(18),
            MaxWidth = 560,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Task Properties - MainTask", FontSize = 18, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = "Monitor", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) },
                    new TextBlock { Text = "Scan times (elapsed time):" },
                    times,
                    scanNote,
                    close,
                },
            },
        };
    }

    private void RefreshTaskProperties()
    {
        maxScan.Text = $"{controller.MaxScanMicroseconds / 1000.0:F3} ms";
        lastScan.Text = $"{controller.LastScanMicroseconds / 1000.0:F3} ms";
        scanNote.Text = $"PLCSim takes every scan of the continuous task to last {controller.ScanMicroseconds / 1000.0:0.###} ms; "
            + "the time a real scan takes has not been measured yet.";
    }

    private void ShowOverlay(string title, string text)
    {
        overlayTitle.Text = title;
        overlayText.Text = text;
        overlay.IsVisible = true;
    }

    private void ShowAbout() => ShowOverlay($"PLCSim {Version}",
        "A simulator of the lab's Allen-Bradley CompactLogix controller (1769-L16ER-BB1B) and its trainer station, for "
        + "writing and testing ladder logic without the controller or Rockwell's software.\n\n"
        + "This is an early build for feedback. To try it:\n"
        + "  1. The example program is open. Click Run, then press DI 2 on the blue desk box to start the motor circuit and "
        + "DI 3 to stop it. DI 4 counts parts and DI 5 resets the count.\n"
        + "  2. Go back to Program mode and edit the ladder: click an instruction or a spot on a wire, then a button on the "
        + "Toolbox at the right. Click an operand to type a tag name; a new name creates the tag.\n"
        + "  3. Patch the LabVolt modules: click a jack, then another jack. Right-click a lead to remove it.\n"
        + "  4. Open an L5X file exported from Studio 5000 (File > Save As, type L5X). Anything PLCSim cannot run yet is "
        + "listed when the file opens.\n\n"
        + "Some of the station's wiring is a placeholder until the lab's wiring list is in hand, and only a first set of "
        + "instructions is simulated. GAPS.md in the repository lists what is not simulated yet.\n\n"
        + "PLCSim was written in collaboration with the generative AI model Claude Opus 5.5 (Anthropic). MIT License. "
        + "Allen-Bradley, CompactLogix, Logix, and Studio 5000 are trademarks of Rockwell Automation, Inc.; PLCSim is not "
        + "affiliated with or endorsed by Rockwell Automation.");

    /// <summary>Reports an unexpected error instead of closing the app; the controller goes to Program mode so a
    /// failing scan does not repeat the error every frame.</summary>
    public void ReportError(Exception exception, string where)
    {
        try
        {
            controller.GoToProgram();
        }
        catch (Exception)
        {
            // Reporting must not fail.
        }
        ShowOverlay("Something went wrong",
            $"PLCSim hit an unexpected error {where}, and the controller was put in Program mode. Your project is still "
            + "open; saving it now is a good idea.\n\nPlease send this text with a description of what you were doing:\n\n"
            + $"PLCSim {Version}\n{exception}");
    }

    /// <summary>Runs the controller for the real time since the last tick (at most 100 ms, so a pause does not
    /// make it race), then updates the display.</summary>
    private bool Tick()
    {
        long now = clock.ElapsedTicks;
        long micro = (now - lastTicks) * 1_000_000 / Stopwatch.Frequency;
        lastTicks = now;
        try
        {
            // The station's inputs go to the controller, the controller runs, and its outputs go back to the station.
            station.Solve();
            controller.Advance(Math.Min(micro, 100_000));
            station.Solve();
            stationView.Animate(micro / 1_000_000.0);
            RefreshAll();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            ReportError(exception, "while running the controller");
        }
        return true;
    }

    private void RefreshAll()
    {
        modeText.Text = controller.Mode switch
        {
            ControllerMode.Run => "Rem Run",
            ControllerMode.Program => "Rem Prog",
            _ => "Faulted",
        };
        modeText.Foreground = controller.Mode switch
        {
            ControllerMode.Run => Brushes.Green,
            ControllerMode.Program => Brushes.DarkBlue,
            _ => Brushes.Red,
        };
        foreach (var (led, status) in statusLights)
        {
            led.Background = status switch
            {
                ControllerStatus.RunMode => ControllerMode.Run == controller.Mode ? LedOn : LedOff,
                ControllerStatus.ControllerOk => null == controller.MajorFault ? LedOn : LedFault,
                _ => LedOn,
            };
        }
        string fault = controller.MajorFault is { } major
            ? $"Major fault type {major.Type} code {major.Code}: {major.Message} ({major.Where})"
            : controller.MinorFaults.Count > 0 ? $"Minor faults: {controller.MinorFaults.Count}; last: {controller.MinorFaults[^1].Message}" : "";
        statusText.Text = $"{fileName}   {fault}";
        if (taskOverlay.IsVisible)
        {
            RefreshTaskProperties();
        }
        int rungs = Routine.Rungs.Count;
        int selected = ladder.SelectedRung;
        rungPosition.Text = activeDocument?.Routine is null ? ""
            : selected == rungs ? $"Rung (End) of {rungs}"
            : selected >= 0 ? $"Rung {selected} of {rungs}" : $"{rungs} rung{(1 == rungs ? "" : "s")}";
        stationView.InvalidateVisual();
        ladder.InvalidateVisual();
        RefreshTags();
    }

    /// <summary>Lists the tags of the open tags tab: the controller's, or one program's.</summary>
    private void RefreshTags()
    {
        if (activeDocument is not { IsTags: true } document)
        {
            return;
        }
        var scope = document.Program?.Tags ?? controller.Tags;
        var lines = new List<string> { $"{"Name",-16} {"Data Type",-9} Value" };
        lines.AddRange(scope.Tags.Where(tag => Core.Data.Tag.IsValidName(tag.Name)).Select(Describe)
            .Concat(scope.Aliases.Select(alias => $"{alias.Key,-16} {"alias",-9} {alias.Value}")));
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
        return $"{tag.Name,-16} {tag.Type.Name,-9} {value}";
    }

    private static string Bits(DataRef place, params string[] names) =>
        string.Concat(names.Where(name => place.Member(name)!.Value.GetBool()).Select(name => " ." + name));

    // Editing -----------------------------------------------------------------------------------------------------

    private bool CheckProgramMode()
    {
        if (ControllerMode.Run == controller.Mode)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Go to Program mode to edit (Studio 5000's online editing is not supported yet).";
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
        if (activeDocument?.Routine is null)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "Open a routine to add to it.";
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
        var scope = activeDocument?.Program?.Tags ?? controller.Tags;
        try
        {
            scope.Add(new Core.Data.Tag(name, type));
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
            var loaded = L5xFile.Load(await reader.ReadToEndAsync(), out var warnings);
            Show(loaded, files[0].Name);
            if (warnings.Count > 0)
            {
                ShowOverlay($"Opened {files[0].Name}",
                    "PLCSim does not support everything in this project yet. It opened with these left out:\n\n"
                    + string.Join("\n", warnings.Select(w => "- " + w)));
            }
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
