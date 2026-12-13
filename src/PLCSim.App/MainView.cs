// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>
/// The main view: a toolbar with the controller's mode, the tags at the left, the ladder routine in the middle with
/// a rung editor below it, and the trainer's inputs and outputs at the right. The simulated controller runs in real
/// time on the user interface thread.
/// </summary>
public sealed class MainView : UserControl
{
    private readonly LadderView ladder = new();
    private readonly TrainerPanel trainer = new();
    private readonly TextBlock modeText = new() { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    private readonly TextBlock statusText = new() { Foreground = Brushes.DimGray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0) };
    private readonly TextBlock messageText = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Firebrick, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBox rungTextBox = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), Watermark = "Rung text, for example XIC(Start)OTE(Motor);" };
    private readonly TextBox commentBox = new() { Watermark = "Rung comment" };
    private readonly ListBox tagList = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12 };
    private readonly TextBox newTagName = new() { Watermark = "New tag name" };
    private readonly ComboBox newTagType = new() { ItemsSource = new[] { "BOOL", "DINT", "INT", "SINT", "REAL", "TIMER", "COUNTER" }, SelectedIndex = 0, MinWidth = 100 };
    private readonly Button runButton = new() { Content = "Run" };
    private readonly Button programButton = new() { Content = "Program" };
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

        // Rung editor.
        var accept = new Button { Content = "Accept rung" };
        var insert = new Button { Content = "Insert rung below" };
        var delete = new Button { Content = "Delete rung" };
        accept.Click += (_, _) => EditRung(replace: true);
        insert.Click += (_, _) => EditRung(replace: false);
        delete.Click += (_, _) => DeleteRung();
        var editor = new StackPanel { Spacing = 4, Margin = new Thickness(6) };
        editor.Children.AddRange([
            new TextBlock { Text = "Rung editor (Studio 5000 rung text; edit in Program mode)", FontWeight = FontWeight.SemiBold },
            rungTextBox, commentBox,
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { accept, insert, delete } },
            messageText,
        ]);

        ladder.RungClicked += SelectRung;
        var ladderScroll = new ScrollViewer
        {
            Content = ladder,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };

        var center = new DockPanel();
        DockPanel.SetDock(editor, Dock.Bottom);
        center.Children.AddRange([editor, ladderScroll]);

        trainer.Width = 290;
        var root = new DockPanel();
        DockPanel.SetDock(toolbar, Dock.Top);
        DockPanel.SetDock(tagsPanel, Dock.Left);
        DockPanel.SetDock(trainer, Dock.Right);
        root.Children.AddRange([toolbar, tagsPanel, trainer, center]);
        Content = root;

        Show(controller, fileName);
        DispatcherTimer.Run(Tick, TimeSpan.FromMilliseconds(16));
    }

    private static Controller NewProject()
    {
        var controller = new Controller(ControllerModel.L16ER) { Name = "Untitled" };
        var program = new Core.Program("MainProgram");
        program.Routines.Add(new Routine("MainRoutine") { Rungs = { Rung.Parse("NOP();") } });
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
        trainer.Show(controller);
        Report(controller.Verify());
        RefreshAll();
    }

    /// <summary>Runs the controller for the real time since the last tick (at most 100 ms, so a pause does not
    /// make it race), then updates the display.</summary>
    private bool Tick()
    {
        long now = clock.ElapsedTicks;
        long micro = (now - lastTicks) * 1_000_000 / Stopwatch.Frequency;
        lastTicks = now;
        controller.Advance(Math.Min(micro, 100_000));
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
        trainer.Refresh();
        ladder.InvalidateVisual();
        RefreshTags();
    }

    private void RefreshTags()
    {
        var lines = new List<string>();
        foreach (var tag in controller.Tags.Tags.Where(tag => Core.Data.Tag.IsValidName(tag.Name)).Concat(Program.Tags.Tags))
        {
            lines.Add(Describe(tag));
        }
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

    private void SelectRung(int index)
    {
        ladder.SelectedRung = index;
        if (index >= 0 && index < Routine.Rungs.Count)
        {
            rungTextBox.Text = Routine.Rungs[index].Text;
            commentBox.Text = Routine.Rungs[index].Comment;
        }
        ladder.InvalidateVisual();
    }

    private bool CheckProgramMode()
    {
        if (ControllerMode.Run == controller.Mode)
        {
            messageText.Text = "Go to Program mode to edit (online editing is not supported yet).";
            return false;
        }
        return true;
    }

    private void EditRung(bool replace)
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
            messageText.Text = exception.Message;
            return;
        }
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
        var errors = controller.Verify();
        if (0 == errors.Count)
        {
            controller.ApplyRungValues(Program, rung);
        }
        Report(errors);
        ladder.InvalidateMeasure();
    }

    private void DeleteRung()
    {
        if (!CheckProgramMode() || ladder.SelectedRung < 0 || ladder.SelectedRung >= Routine.Rungs.Count)
        {
            return;
        }
        Routine.Rungs.RemoveAt(ladder.SelectedRung);
        ladder.SelectedRung = -1;
        Report(controller.Verify());
        ladder.InvalidateMeasure();
    }

    private void AddTag()
    {
        string name = (newTagName.Text ?? "").Trim();
        var type = StructType.Predefined((string)newTagType.SelectedItem!)!;
        try
        {
            controller.Tags.Add(new Core.Data.Tag(name, type));
            newTagName.Text = "";
            Report(controller.Verify());
        }
        catch (ArgumentException exception)
        {
            messageText.Text = exception.Message;
        }
    }

    private void Report(List<string> errors)
    {
        messageText.Foreground = errors.Count > 0 ? Brushes.Firebrick : Brushes.DimGray;
        messageText.Text = errors.Count > 0 ? string.Join("\n", errors.Take(8)) : "The project verifies with no errors.";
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
