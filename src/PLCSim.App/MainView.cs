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
    private readonly TextBox rungTextBox = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), PlaceholderText = "Rung text, for example XIC(Start)OTE(Motor);" };
    private readonly TextBox commentBox = new() { PlaceholderText = "Rung comment" };
    private readonly ListBox tagList = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12 };
    private readonly TextBlock tagHeader = new() { FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBox newTagName = new() { PlaceholderText = "New tag name", MinWidth = 200 };
    private readonly ComboBox newTagType = new() { ItemsSource = OperandEditor.TypeNames, SelectedIndex = 0, MinWidth = 100 };
    private readonly TextBox newTagLength = new() { PlaceholderText = "elements", Width = 80 };
    private readonly TextBox newAliasFor = new() { PlaceholderText = "Alias for (optional)", MinWidth = 180 };
    private readonly TextBlock selectedTagText = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox tagDescription = new() { PlaceholderText = "Description", MinWidth = 300 };
    private readonly TextBox tagMember = new() { PlaceholderText = "Member or element, such as .SP or [2]", MinWidth = 240 };
    private readonly TextBox tagValue = new() { PlaceholderText = "Value", Width = 120 };
    private readonly Control tagEditor;
    private bool refreshingTags;
    private string? shownTagName;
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
    private readonly Button openLogFolder = new() { Content = "Open log folder", IsVisible = false };
    private readonly Button reportProblem = new() { Content = "Report a problem", IsVisible = false };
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
        var open = new Button { Content = "Open L5X..." };
        var save = new Button { Content = "Save L5X..." };
        var newProject = new Button { Content = "New" };
        var runButton = new Button { Content = "Run" };
        var programButton = new Button { Content = "Program" };
        ToolTip.SetTip(runButton, "Put the controller in Run mode (Studio 5000: Remote Run)");
        ToolTip.SetTip(programButton, "Put the controller in Program mode to edit (Studio 5000: Remote Program)");
        runButton.Click += (_, _) =>
        {
            CrashLog.Note("run");
            Report(controller.GoToRun());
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

        // The tags tab: a list of the tags in one scope, the selected tag's description and values, and a row to add
        // a tag or an alias tag.
        var addTag = new Button { Content = "Add tag" };
        addTag.Click += (_, _) => AddTag();
        var tagAdder = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 6, 0, 0), Children = { newTagName, newTagType, newTagLength, newAliasFor, addTag } };
        var setDescription = new Button { Content = "Set description" };
        setDescription.Click += (_, _) => SetTagDescription();
        var deleteTag = new Button { Content = "Delete tag" };
        deleteTag.Click += (_, _) => DeleteTag();
        var setValue = new Button { Content = "Set value" };
        setValue.Click += (_, _) => SetTagValue();
        tagMember.TextChanged += (_, _) => ShowTagValue();
        tagValue.KeyDown += (_, e) =>
        {
            if (Key.Enter == e.Key)
            {
                SetTagValue();
                e.Handled = true;
            }
        };
        tagDescription.KeyDown += (_, e) =>
        {
            if (Key.Enter == e.Key)
            {
                SetTagDescription();
                e.Handled = true;
            }
        };
        tagList.SelectionChanged += (_, _) => ShowSelectedTag();
        tagEditor = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 6, 0, 0),
            IsVisible = false,
            Children =
            {
                selectedTagText,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { tagDescription, setDescription, deleteTag } },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { tagMember, tagValue, setValue } },
            },
        };
        var tagsDock = new DockPanel { Margin = new Thickness(8) };
        DockPanel.SetDock(tagHeader, Dock.Top);
        DockPanel.SetDock(tagAdder, Dock.Bottom);
        DockPanel.SetDock(tagEditor, Dock.Bottom);
        tagsDock.Children.AddRange([tagHeader, tagAdder, tagEditor, tagList]);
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
        editor.Children.AddRange([
            new TextBlock { Text = "Selected rung as text (Studio 5000's ASCII rung text)", FontWeight = FontWeight.SemiBold },
            rungTextBox, commentBox,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { accept, insert, delete, new Separator { Width = 12 }, undoButton, redoButton, new Separator { Width = 12 }, cutButton, copyButton, pasteButton } },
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
        ladder.ElementDropped += ElementDropped;
        ladder.RungsDropped += RungsDropped;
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
        taskOverlay.Child = TaskProperties();
        Content = new Panel { Children = { root, overlay, taskOverlay } };

        CrashLog.ProjectL5x = () => L5xFile.Save(controller);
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
        keptL5x = fileName + "\n" + L5xFile.Save(controller);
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

    private Routine Routine => currentRoutine;

    private void Show(Controller next, string name)
    {
        CrashLog.Note($"show project {name}, {next.Programs.Count} programs");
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
        CrashLog.Note($"open tab {DocumentTitle(document)}");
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

    private void ShowOverlay(string title, string text, bool about = false)
    {
        reportProblem.IsVisible = about;
        openLogFolder.IsVisible = about && null != CrashLog.Folder;
        overlayTitle.Text = title;
        overlayText.Text = text;
        overlay.IsVisible = true;
    }

    private void ShowAbout() => ShowOverlay($"PLCSim {CrashLog.Build}",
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
        + "Some of the station's wiring is a placeholder until it is traced at a lab station, and only part of the "
        + "instruction set is simulated. GAPS.md in the repository lists what is not simulated yet.\n\n"
        + "To report a problem or suggest a change, click Report a problem: it opens a new issue on GitHub with this "
        + "build's version filled in.\n\n"
        + "PLCSim was written in collaboration with the generative AI model Claude Opus 5.5 (Anthropic). MIT License. "
        + "Allen-Bradley, CompactLogix, Logix, and Studio 5000 are trademarks of Rockwell Automation, Inc.; PLCSim is not "
        + "affiliated with or endorsed by Rockwell Automation.", about: true);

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
            if (now >= nextKeepTicks)
            {
                nextKeepTicks = now + KeepInterval * Stopwatch.Frequency;
                KeepWork();
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return ReportError(exception, "while running the controller");
        }
        return true;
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
            var loaded = L5xFile.Load(kept.Value.L5x, out _);
            Show(loaded, kept.Value.FileName);
            keptL5x = fileName + "\n" + kept.Value.L5x;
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
        string l5x = L5xFile.Save(controller);
        string kept = fileName + "\n" + l5x;
        if (kept != keptL5x && store.Save(l5x, fileName))
        {
            keptL5x = kept;
        }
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
            // Values change while the controller runs: keep the selection on the same tag, by name.
            string? selected = SelectedTagName;
            refreshingTags = true;
            tagList.ItemsSource = lines;
            tagList.SelectedIndex = null == selected ? -1 : lines.FindIndex(1, line => line.Split(' ', 2)[0] == selected);
            if (tagList.SelectedIndex > 0)
            {
                tagList.ScrollIntoView(tagList.SelectedIndex);
            }
            refreshingTags = false;
            ShowTagValue();
        }
    }

    private static string Describe(Core.Data.Tag tag)
    {
        var place = tag.Ref;
        string value = tag.Type switch
        {
            AtomicType atomic when tag.IsArray => ArrayValues(tag, atomic),
            _ when tag.IsArray => "",
            StructType s when s == StructType.Control =>
                $"LEN {place.Member("LEN")!.Value.GetInteger()} POS {place.Member("POS")!.Value.GetInteger()}{Bits(place, "EN", "DN", "ER", "UL")}",
            StructType s when s == StructType.Timer =>
                $"PRE {place.Member("PRE")!.Value.GetInteger()} ACC {place.Member("ACC")!.Value.GetInteger()}{Bits(place, "EN", "TT", "DN")}",
            StructType s when s == StructType.Counter =>
                $"PRE {place.Member("PRE")!.Value.GetInteger()} ACC {place.Member("ACC")!.Value.GetInteger()}{Bits(place, "CU", "CD", "DN", "OV", "UN")}",
            StructType s when s == StructType.Pid =>
                $"SP {Real(place, "SP")} PV {Real(place, "PV")} OUT {Real(place, "OUT")}%{Bits(place, "EN", "MO", "SWM", "OLH", "OLL")}",
            AtomicType { Kind: AtomicKind.Real } => place.GetReal().ToString("G7", CultureInfo.InvariantCulture),
            AtomicType => place.GetInteger().ToString(CultureInfo.InvariantCulture),
            _ => "",
        };
        string type = tag.IsArray ? $"{tag.Type.Name}[{tag.Length}]" : tag.Type.Name;
        string description = string.IsNullOrWhiteSpace(tag.Description) ? "" : $"   ({tag.Description.ReplaceLineEndings(" ")})";
        return $"{tag.Name,-16} {type,-9} {value}{description}";
    }

    private static string Real(DataRef place, string member) =>
        place.Member(member)!.Value.GetReal().ToString("G5", CultureInfo.InvariantCulture);

    /// <summary>The first elements of an array of numbers, as "{1, 0, 5, ...}".</summary>
    private static string ArrayValues(Core.Data.Tag tag, AtomicType type)
    {
        const int Shown = 8;
        var values = Enumerable.Range(0, Math.Min(tag.Length, Shown)).Select(i =>
        {
            var element = new DataRef(tag.Data, i * type.Size, type);
            return element.IsReal ? element.GetReal().ToString("G7", CultureInfo.InvariantCulture) : element.GetInteger().ToString(CultureInfo.InvariantCulture);
        });
        return "{" + string.Join(", ", values) + (tag.Length > Shown ? ", ..." : "") + "}";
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
        CrashLog.Note("undo");
        if (CheckProgramMode() && undo.Count > 0)
        {
            redo.Push(Snapshot());
            Restore(undo.Pop());
        }
    }

    private void Redo()
    {
        CrashLog.Note("redo");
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
        CrashLog.Note($"toolbox {item}, rung {ladder.SelectedRung}");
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
        CrashLog.Note($"delete selection, rung {ladder.SelectedRung}");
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

    private void OperandEntered(InstructionElement element, int index, string text, NewTag? create)
    {
        CrashLog.Note($"operand {index} of {element.Mnemonic} set to {text}" + (null == create ? "" : $", creating a {create.Type.Name}"));
        if (!CheckProgramMode())
        {
            return;
        }
        BeginEdit();
        if (null != create)
        {
            controller.Tags.Add(new Core.Data.Tag(create.Name, create.Type, create.Length));
        }
        LadderEdit.SetOperand(element, index, text);
        // A pseudo-operand entered in the rung (a timer's preset, a sequencer's position) goes into its structure.
        var definition = InstructionSet.Find(element.Mnemonic);
        if (null != definition && definition.PseudoOperands.Members.Any(m => m.Operand == index)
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
                if (CheckProgramMode())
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

    /// <summary>What was last copied: Studio 5000's rung text, and for whole rungs their comments, which the text
    /// does not carry. The text also goes to the system clipboard.</summary>
    private string? copiedText;
    private List<(string Text, string Comment)>? copiedRungs;

    /// <summary>
    /// Copies the selected instruction or branch (as its rung text, such as XIC(Start)), or with no instruction
    /// selected the selected rungs (XIC(Start)OTE(Motor);, one rung to a line), to PLCSim's clipboard and the system
    /// clipboard. Cut also deletes them.
    /// </summary>
    private async Task CopyAsync(bool cut)
    {
        if (cut && !CheckProgramMode())
        {
            return;
        }
        if (ladder.EditCursor?.Element is { } element)
        {
            copiedText = RungText.FormatElements([element]);
            copiedRungs = null;
        }
        else if (ladder.SelectedRungs is var (first, last))
        {
            var rungs = Routine.Rungs.GetRange(first, last - first + 1);
            copiedText = string.Join(Environment.NewLine, rungs.Select(rung => rung.Text));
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
        if (!CheckProgramMode())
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
            if (text.EndsWith(';'))
            {
                var rungs = text == copiedText && null != copiedRungs
                    ? copiedRungs.Select(entry => Rung.Parse(entry.Text, entry.Comment)).ToList()
                    : RungText.SplitRungs(text).Select(rungText => Rung.Parse(rungText)).ToList();
                BeginEdit();
                int index = ladder.SelectedRung >= 0 ? Math.Min(ladder.SelectedRung, Routine.Rungs.Count) : Routine.Rungs.Count;
                Routine.Rungs.InsertRange(index, rungs);
                ladder.SelectedRung = index;
                ladder.EditCursor = null;
                foreach (var rung in rungs)
                {
                    if (0 == controller.VerifyRung(Program, rung).Count)
                    {
                        controller.ApplyRungValues(Program, rung);
                    }
                }
                AfterEdit();
            }
            else
            {
                var elements = RungText.Parse(text);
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
        if (!CheckProgramMode() || ladder.SelectedRungs is not var (first, last))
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
        CrashLog.Note($"{(copy ? "copy" : "move")} {RungText.FormatElements([from.Element!])} by dragging");
        if (!CheckProgramMode())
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
        if (!CheckProgramMode())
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

    private void AddTag()
    {
        CrashLog.Note($"add tag {newTagName.Text} ({newTagType.SelectedItem}, {newTagLength.Text}, alias for {newAliasFor.Text})");
        string name = (newTagName.Text ?? "").Trim();
        var type = StructType.Predefined((string)newTagType.SelectedItem!)!;
        var scope = activeDocument?.Program?.Tags ?? controller.Tags;
        string target = (newAliasFor.Text ?? "").Trim();
        if (target.Length > 0)
        {
            AddAlias(scope, name, target);
            return;
        }
        string lengthText = (newTagLength.Text ?? "").Trim();
        int length = 0;
        if (lengthText.Length > 0
            && (!int.TryParse(lengthText, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out length) || length < 1))
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = "The number of elements must be 1 or more, or empty for a tag that is not an array.";
            return;
        }
        try
        {
            scope.Add(new Core.Data.Tag(name, type, length));
            newTagName.Text = "";
            newTagLength.Text = "";
            AfterEdit();
        }
        catch (ArgumentException exception)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = exception.Message;
        }
    }

    /// <summary>Adds an alias tag, a second name for another tag or part of one (Start for Local:1:I.Data.2). The
    /// target must already exist, as Studio 5000 requires.</summary>
    private void AddAlias(TagScope scope, string name, string target)
    {
        try
        {
            Operand.Parse(target).Resolve(activeDocument?.Program?.Tags, controller.Tags);
            scope.AddAlias(name, target);
            newTagName.Text = "";
            newAliasFor.Text = "";
            AfterEdit();
            RefreshTags();
        }
        catch (Exception exception) when (exception is ArgumentException or OperandException)
        {
            messageText.Foreground = Brushes.Firebrick;
            messageText.Text = exception.Message;
        }
    }

    /// <summary>The scope of the open tags tab.</summary>
    private TagScope TagTabScope => activeDocument?.Program?.Tags ?? controller.Tags;

    /// <summary>The name of the tag selected in the tag list, or null (the first row is the column headings).</summary>
    private string? SelectedTagName =>
        tagList.SelectedIndex > 0 && tagList.SelectedItem is string line ? line.Split(' ', 2)[0] : null;

    /// <summary>Shows the selected tag's description and value, and the members a structure has.</summary>
    private void ShowSelectedTag()
    {
        if (refreshingTags)
        {
            return;
        }
        string? name = SelectedTagName;
        tagEditor.IsVisible = null != name;
        if (null == name || name == shownTagName)
        {
            shownTagName = name;
            return;
        }
        shownTagName = name;
        var tag = TagTabScope.Find(name);
        string? aliasFor = TagTabScope.FindAlias(name);
        tagDescription.IsEnabled = null != tag;
        tagDescription.Text = tag?.Description ?? "";
        string what = null != aliasFor ? $"{name}, alias for {aliasFor}" : $"{name} ({tag!.Type.Name}{(tag.IsArray ? $"[{tag.Length}]" : "")})";
        string members = tag?.Type is StructType structure
            ? "  Members: " + string.Join(", ", structure.Members.Where(m => !m.Hidden).Select(m => "." + m.Name))
            : tag is { IsArray: true } ? $"  Elements: [0] to [{tag.Length - 1}]" : "";
        selectedTagText.Text = what + members;
        tagMember.Text = "";
        ShowTagValue();
    }

    /// <summary>The place the selected tag and the member box name, or null with the reason in the message line.</summary>
    private DataRef? SelectedPlace(out string? problem)
    {
        problem = null;
        string? name = SelectedTagName;
        if (null == name)
        {
            return null;
        }
        string member = (tagMember.Text ?? "").Trim();
        if (TagTabScope.Find(name) is { IsArray: true } && !member.StartsWith('['))
        {
            problem = "Choose an element of the array, such as [0].";
            return null;
        }
        try
        {
            var place = Operand.Parse(name + member).Resolve(activeDocument?.Program?.Tags, controller.Tags);
            if (place.Type is not AtomicType)
            {
                problem = $"A {place.Type.Name} has no single value: choose one of its members.";
                return null;
            }
            return place;
        }
        catch (OperandException exception)
        {
            problem = exception.Message;
            return null;
        }
    }

    private void ShowTagValue()
    {
        if (SelectedPlace(out _) is { } place && !tagValue.IsFocused)
        {
            tagValue.Text = place.Format();
        }
        else if (!tagValue.IsFocused)
        {
            tagValue.Text = "";
        }
    }

    /// <summary>Sets a value of the selected tag, as Studio 5000's Monitor Tags view does, in either mode.</summary>
    private void SetTagValue()
    {
        CrashLog.Note($"set {SelectedTagName}{tagMember.Text} to {tagValue.Text}");
        var place = SelectedPlace(out string? problem);
        problem ??= place?.SetFromText(tagValue.Text ?? "");
        messageText.Foreground = null == problem ? Brushes.DarkGreen : Brushes.Firebrick;
        messageText.Text = problem ?? $"{SelectedTagName}{(tagMember.Text ?? "").Trim()} is {place?.Format()}.";
        RefreshTags();
    }

    private void SetTagDescription()
    {
        if (SelectedTagName is { } name && TagTabScope.Find(name) is { } tag)
        {
            CrashLog.Note($"describe tag {name}");
            tag.Description = (tagDescription.Text ?? "").Trim();
            RefreshTags();
        }
    }

    /// <summary>Deletes the selected tag (Program mode only). Rungs that use it then show verify errors.</summary>
    private void DeleteTag()
    {
        if (SelectedTagName is not { } name || !CheckProgramMode())
        {
            return;
        }
        CrashLog.Note($"delete tag {name}");
        TagTabScope.Remove(name);
        tagList.SelectedIndex = -1;
        shownTagName = null;
        AfterEdit();
        RefreshTags();
        messageText.Foreground = Brushes.DarkGreen;
        messageText.Text = $"Deleted {name}. Rungs that use it no longer verify until a tag of that name is created.";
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
        CrashLog.Note($"saved {fileName}");
    }
}
