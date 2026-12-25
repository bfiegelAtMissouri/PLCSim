// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.IO;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>A panel shown over the window for a part of the project (a separate window is not available in the browser
/// version).</summary>
public abstract class ProjectPanel : Border
{
    private readonly TextBlock title = new() { FontSize = 18, FontWeight = FontWeight.SemiBold };

    /// <summary>What is wrong with what was entered.</summary>
    protected TextBlock Problem { get; } = new() { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };

    protected ProjectPanel(params Control[] content)
    {
        IsVisible = false;
        Background = new SolidColorBrush(Color.FromArgb(0x60, 0, 0, 0));
        var stack = new StackPanel { Spacing = 8 };
        stack.Children.Add(title);
        stack.Children.AddRange(content);
        stack.Children.Add(Problem);
        Child = new Border
        {
            Background = Brushes.White,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(18),
            Width = 620,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = stack,
        };
    }

    /// <summary>Raised when the project changed, so the organizer and the rungs must be brought up to date.</summary>
    public event Action? ProjectChanged;

    protected Controller Controller { get; private set; } = null!;

    protected void Open(Controller controller, string heading)
    {
        Controller = controller;
        title.Text = heading;
        Problem.Text = "";
        IsVisible = true;
    }

    protected void Changed() => ProjectChanged?.Invoke();

    /// <summary>True in Program mode; otherwise says so.</summary>
    protected bool MayChange()
    {
        Problem.Text = ControllerMode.Run == Controller.Mode ? "Go to Program mode to make this change." : "";
        return ControllerMode.Run != Controller.Mode;
    }

    protected static StackPanel Line(params Control[] controls)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        foreach (var control in controls)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            line.Children.Add(control);
        }
        return line;
    }

    protected static Button Button(string text, Action action)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => action();
        return button;
    }

    protected static TextBlock Label(string text, double width = double.NaN) => new() { Text = text, Width = width };
}

/// <summary>
/// A task's properties, with what Studio 5000 shows on their Configuration and Monitor tabs: the type, a periodic task's
/// period and priority, and the scan times. A periodic or event task can be added here, with a program for it.
/// </summary>
public sealed class TaskPanel : ProjectPanel
{
    private readonly TextBlock kind;
    private readonly StackPanel periodic;
    private readonly TextBox period;
    private readonly TextBox priority;
    private readonly TextBlock maximum;
    private readonly TextBlock last;
    private readonly TextBlock note;
    private readonly TextBox newName;
    private ControllerTask task = null!;

    public TaskPanel()
        : this(new TextBlock(), new TextBox { Width = 90 }, new TextBox { Width = 60 }, new TextBlock { Width = 90 }, new TextBlock { Width = 90 },
            new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray }, new TextBox { PlaceholderText = "New task name", Width = 220 },
            new StackPanel { Spacing = 8 })
    {
    }

    private TaskPanel(TextBlock kind, TextBox period, TextBox priority, TextBlock maximum, TextBlock last, TextBlock note, TextBox newName, StackPanel periodic)
        : base(kind, periodic, new TextBlock { Text = "Scan times (elapsed time)", FontWeight = FontWeight.SemiBold })
    {
        (this.kind, this.period, this.priority, this.maximum, this.last, this.note, this.newName, this.periodic) =
            (kind, period, priority, maximum, last, note, newName, periodic);
        periodic.Children.Add(Line(Label("Period:"), period, Label("ms"), Label("Priority:"), priority, Label("(lower runs first)"),
            Button("Set", Set), Button("Delete task", Delete)));
        var content = (StackPanel)((Border)Child!).Child!;
        content.Children.Insert(content.Children.Count - 1, Line(Label("Maximum:"), maximum, Button("Reset", () => task.ResetMaxScanTime()), Label("Last:"), last));
        content.Children.Insert(content.Children.Count - 1, note);
        content.Children.Insert(content.Children.Count - 1, Line(newName, Button("Add periodic task", () => Add(TaskKind.Periodic)), Button("Add event task", () => Add(TaskKind.Event))));
        var close = Button("Close", () => IsVisible = false);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        content.Children.Add(close);
    }

    public void Show(Controller controller, ControllerTask shown)
    {
        task = shown;
        Open(controller, $"Task Properties - {task.Name}");
        kind.Text = task.Kind switch
        {
            TaskKind.Periodic => "Type: Periodic. Its programs run once each period.",
            TaskKind.Event => $"Type: Event. EVENT({task.Name}) runs its programs"
                + (task.HasTimeout ? ", and so does its period when nothing has triggered it." : "."),
            _ => "Type: Continuous. Its programs run again as soon as they end.",
        };
        periodic.IsVisible = TaskKind.Continuous != task.Kind;
        period.Text = (task.PeriodMicroseconds / 1000.0).ToString("0.###", CultureInfo.InvariantCulture);
        priority.Text = task.Priority.ToString(CultureInfo.InvariantCulture);
        note.Text = $"PLCSim takes every run of a task to last {controller.ScanMicroseconds / 1000.0:0.###} ms; the time a real scan takes has not been measured yet.";
        Refresh();
    }

    /// <summary>Brings the scan times up to date.</summary>
    public void Refresh()
    {
        if (IsVisible)
        {
            maximum.Text = $"{task.MaxScanMicroseconds / 1000.0:F3} ms";
            last.Text = $"{task.LastScanMicroseconds / 1000.0:F3} ms";
        }
    }

    private void Set()
    {
        if (!MayChange())
        {
            return;
        }
        if (!double.TryParse(period.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) || ms is < 0.1 or > 2_000_000)
        {
            Problem.Text = "The period is 0.1 to 2,000,000 ms.";
            return;
        }
        if (!int.TryParse(priority.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
            || number is < ControllerTask.FirstPriority or > ControllerTask.LastPriority)
        {
            Problem.Text = $"The priority is {ControllerTask.FirstPriority} to {ControllerTask.LastPriority}.";
            return;
        }
        CrashLog.Note($"set task {task.Name} to {ms} ms, priority {number}");
        task.PeriodMicroseconds = (long)Math.Round(ms * 1000);
        task.Priority = number;
    }

    private void Add(TaskKind kind)
    {
        string name = (newName.Text ?? "").Trim();
        if (!MayChange())
        {
            return;
        }
        if (!Core.Data.Tag.IsValidName(name) || Controller.Tasks.Any(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            Problem.Text = $"\"{name}\" is not a new, valid task name.";
            return;
        }
        CrashLog.Note($"add {kind} task {name}");
        var added = new ControllerTask(name, kind);
        Controller.Tasks.Add(added);
        Projects.AddProgram(Controller, name + "Program").Task = added;
        newName.Text = "";
        Changed();
        Show(Controller, added);
    }

    private void Delete()
    {
        if (!MayChange())
        {
            return;
        }
        CrashLog.Note($"delete task {task.Name}");
        foreach (var program in Controller.Programs.Where(p => ReferenceEquals(p.Task, task)))
        {
            program.Task = null;
            program.Scheduled = false;
        }
        Controller.Tasks.Remove(task);
        IsVisible = false;
        Changed();
    }
}

/// <summary>A user-defined data type as text, one member to a line, to make, change, or delete it.</summary>
public sealed class DataTypePanel : ProjectPanel
{
    private readonly TextBox name;
    private readonly TextBox members;
    private readonly Button delete;
    private StructType? type;

    public DataTypePanel()
        : this(new TextBox { PlaceholderText = "Data type name", Width = 300, HorizontalAlignment = HorizontalAlignment.Left },
            new TextBox { AcceptsReturn = true, Height = 260, FontFamily = new FontFamily("Consolas, Menlo, monospace"), PlaceholderText = "Speed : REAL\nCounts : DINT[10]\nRunning : BOOL  // a description" })
    {
    }

    private DataTypePanel(TextBox name, TextBox members)
        : base(name, new TextBlock
        {
            Text = "Members, one to a line: Name : TYPE, or Name : TYPE[10] for an array, and a description after //. The type may be any built-in "
                + "type or another data type of this project. For a string type of another length, write only STRING[20].",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
        }, members)
    {
        this.name = name;
        this.members = members;
        delete = Button("Delete", Delete);
        var buttons = Line(delete, Button("Cancel", () => IsVisible = false), Button("OK", Accept));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        ((StackPanel)((Border)Child!).Child!).Children.Add(buttons);
    }

    /// <summary>Shows a type to change, or with none an empty form for a new one.</summary>
    public void Show(Controller controller, StructType? shown)
    {
        type = shown;
        Open(controller, null == shown ? "New Data Type" : $"Data Type - {shown.Name}");
        name.Text = shown?.Name ?? "";
        name.IsEnabled = null == shown;
        members.Text = null == shown ? "" : UserTypes.Format(shown);
        delete.IsVisible = null != shown;
    }

    private void Accept()
    {
        if (!MayChange())
        {
            return;
        }
        string typeName = (name.Text ?? "").Trim();
        CrashLog.Note($"set data type {typeName}");
        try
        {
            if (null == type && null != Controller.UserTypes.Find(typeName))
            {
                throw new ArgumentException($"A data type named {typeName} already exists.");
            }
            TagEdit.SetUserType(Controller, Controller.UserTypes.Parse(typeName, members.Text ?? ""));
            IsVisible = false;
            Changed();
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            Problem.Text = exception.Message;
        }
    }

    private void Delete()
    {
        if (null == type || !MayChange())
        {
            return;
        }
        var users = TagEdit.UsersOf(Controller, type);
        if (users.Count > 0)
        {
            Problem.Text = $"{type.Name} is in use by {string.Join(", ", users.Take(5))}{(users.Count > 5 ? ", and others" : "")}.";
            return;
        }
        CrashLog.Note($"delete data type {type.Name}");
        TagEdit.DeleteUserType(Controller, type);
        IsVisible = false;
        Changed();
    }
}

/// <summary>An Add-On Instruction's definition as text, one parameter or local tag to a line, to make, change, or delete it.
/// Its logic is edited as a routine.</summary>
public sealed class AddOnPanel : ProjectPanel
{
    private readonly TextBox name;
    private readonly TextBox description;
    private readonly TextBox members;
    private readonly CheckBox prescan;
    private readonly CheckBox enableInFalse;
    private readonly Button delete;
    private readonly ComboBox language;
    private AddOnDefinition? definition;

    public AddOnPanel()
        : this(new TextBox { PlaceholderText = "Add-On Instruction name", Width = 260 }, new TextBox { PlaceholderText = "What it does" },
            new TextBox
            {
                AcceptsReturn = true, Height = 220, FontFamily = new FontFamily("Consolas, Menlo, monospace"),
                PlaceholderText = "Input Speed : REAL\nOutput Fast : BOOL  // a description\nInOut Samples : DINT[10]\nLocal Delay : TIMER",
            },
            new CheckBox { Content = "Use a Prescan routine" }, new CheckBox { Content = "Use an EnableInFalse routine" },
            new ComboBox { ItemsSource = new[] { "Ladder", "Structured text" }, SelectedIndex = 0, Width = 150 })
    {
    }

    private AddOnPanel(TextBox name, TextBox description, TextBox members, CheckBox prescan, CheckBox enableInFalse, ComboBox language)
        : base(Line(name, Label("New routines:"), language), description, new TextBlock
        {
            Text = "Parameters and local tags, one to a line, in the order a rung gives them. Input and Output parameters are copied, and are a BOOL, SINT, "
                + "INT, DINT, or REAL; InOut works on the tag itself; Local tags are only for the logic. Write optional after the type of a parameter a rung "
                + "does not give, and = 5 for a first value.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = Brushes.DimGray,
        }, members, Line(prescan, enableInFalse))
    {
        (this.name, this.description, this.members, this.prescan, this.enableInFalse, this.language) = (name, description, members, prescan, enableInFalse, language);
        delete = Button("Delete", Delete);
        var buttons = Line(delete, Button("Cancel", () => IsVisible = false), Button("OK", Accept));
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        ((StackPanel)((Border)Child!).Child!).Children.Add(buttons);
    }

    /// <summary>Shows a definition to change, or with none an empty form for a new one.</summary>
    public void Show(Controller controller, AddOnDefinition? shown)
    {
        definition = shown;
        Open(controller, null == shown ? "New Add-On Instruction" : $"Add-On Instruction - {shown.Name}");
        name.Text = shown?.Name ?? "";
        name.IsEnabled = null == shown;
        description.Text = shown?.Description ?? "";
        members.Text = shown?.FormatMembers() ?? "";
        prescan.IsChecked = shown?.RunsPrescan ?? false;
        enableInFalse.IsChecked = shown?.RunsEnableInFalse ?? false;
        delete.IsVisible = null != shown;
    }

    private void Accept()
    {
        if (!MayChange())
        {
            return;
        }
        string addOnName = (name.Text ?? "").Trim();
        CrashLog.Note($"set Add-On Instruction {addOnName}");
        try
        {
            if (null == definition && null != Controller.UserTypes.Find(addOnName))
            {
                throw new ArgumentException($"A data type or Add-On Instruction named {addOnName} already exists.");
            }
            var next = new AddOnDefinition(addOnName, AddOnDefinition.ParseMembers(members.Text ?? "", Controller.UserTypes, definition), (description.Text ?? "").Trim())
            {
                RunsPrescan = true == prescan.IsChecked,
                RunsEnableInFalse = true == enableInFalse.IsChecked,
            };
            TagEdit.SetAddOn(Controller, next);
            AddRoutine(next, AddOnDefinition.Logic, true);
            AddRoutine(next, AddOnDefinition.Prescan, next.RunsPrescan);
            AddRoutine(next, AddOnDefinition.EnableInFalse, next.RunsEnableInFalse);
            IsVisible = false;
            Changed();
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
        {
            Problem.Text = exception.Message;
        }
    }

    private void AddRoutine(AddOnDefinition to, string routine, bool wanted)
    {
        if (wanted && null == to.Find(routine))
        {
            to.Body.Routines.Add(1 == language.SelectedIndex
                ? new Routine(routine, RoutineLanguage.StructuredText)
                : new Routine(routine) { Rungs = { new Rung([]) } });
        }
    }

    private void Delete()
    {
        if (null == definition || !MayChange())
        {
            return;
        }
        var users = TagEdit.UsersOf(Controller, definition);
        if (users.Count > 0)
        {
            Problem.Text = $"{definition.Name} is in use by {string.Join(", ", users.Take(5))}{(users.Count > 5 ? ", and others" : "")}.";
            return;
        }
        CrashLog.Note($"delete Add-On Instruction {definition.Name}");
        TagEdit.DeleteAddOn(Controller, definition);
        IsVisible = false;
        Changed();
    }
}

/// <summary>Additions to a project that more than one part of the window makes.</summary>
internal static class Projects
{
    /// <summary>Adds a program with an empty main routine. A number is added to a name already used.</summary>
    public static Core.Program AddProgram(Controller controller, string name)
    {
        string free = name;
        for (int i = 2; controller.Programs.Any(p => string.Equals(p.Name, free, StringComparison.OrdinalIgnoreCase)); ++i)
        {
            free = name + i.ToString(CultureInfo.InvariantCulture);
        }
        var program = new Core.Program(free);
        program.Routines.Add(new Routine(program.MainRoutineName) { Rungs = { new Rung([]) } });
        controller.Programs.Add(program);
        return program;
    }
}

/// <summary>The settings of a 1734-IK counter module, which Studio 5000 has in the module's properties.</summary>
public sealed class CounterPanel : ProjectPanel
{
    private static readonly CounterKind[] Kinds = Enum.GetValues<CounterKind>();

    private readonly ComboBox kind = new() { ItemsSource = Kinds.Select(NameOf).ToList(), Width = 380 };
    private readonly ComboBox filter = new() { ItemsSource = new[] { "50 Hz", "500 Hz", "5 kHz", "50 kHz", "None" }, Width = 120 };
    private readonly ComboBox store = new()
    {
        ItemsSource = new[] { "Nothing", "Store the count", "Store the count, and wait while Z is on", "Store and clear the count, and wait while Z is on", "Store and clear the count" },
        Width = 380,
    };
    private readonly CheckBox invert = new() { Content = "Z works while it is off" };
    private readonly TextBox rollover = new() { Width = 120 };
    private readonly TextBox preset = new() { Width = 120 };
    private readonly TextBox sample = new() { Width = 80 };
    private readonly TextBox rpi = new() { Width = 80 };
    private CounterModule module = null!;

    public CounterPanel()
    {
        const double width = 110;
        var content = (StackPanel)((Border)Child!).Child!;
        Control[] lines =
        [
            Line(Label("It counts:", width), kind),
            Line(Label("Input filter:", width), filter, Label("A signal faster than the filter is not counted.")),
            Line(Label("Input Z does:", width), store),
            Line(Label("", width), invert),
            Line(Label("Rollover:", width), rollover, Label("The count goes from one less than this to 0.")),
            Line(Label("Preset:", width), preset, Label("Bit 1 of Control sets the count to this.")),
            Line(Label("Sample period:", width), sample, Label("ms, for rate measurement")),
            Line(Label("RPI:", width), rpi, Label("ms between updates of the tags")),
            Line(Button("OK", Accept), Button("Cancel", () => IsVisible = false)),
        ];
        for (int i = 0; i < lines.Length; ++i)
        {
            content.Children.Insert(1 + i, lines[i]);
        }
    }

    /// <summary>A kind of counter in words.</summary>
    public static string NameOf(CounterKind kind) => kind switch
    {
        CounterKind.Counter => "Counter: pulses on A, down while B is on",
        CounterKind.EncoderX1 => "Encoder X1: one count each cycle",
        CounterKind.EncoderX2 => "Encoder X2: two counts each cycle",
        CounterKind.EncoderX4 => "Encoder X4: four counts each cycle",
        _ => "Rate measurement: frequency of A",
    };

    public void Show(Controller controller, CounterModule shown)
    {
        module = shown;
        Open(controller, $"1734-IK in slot {module.Slot}");
        var now = module.Settings;
        string Text(long number) => number.ToString(CultureInfo.InvariantCulture);
        kind.SelectedIndex = Array.IndexOf(Kinds, now.Kind);
        filter.SelectedIndex = Array.IndexOf(CounterSettings.Filters, now.FilterHertz);
        store.SelectedIndex = now.StoreMode;
        invert.IsChecked = now.InvertZ;
        (rollover.Text, preset.Text, sample.Text, rpi.Text) = (Text(now.Rollover), Text(now.Preset), Text(now.SampleMilliseconds), Text(now.RpiMilliseconds));
    }

    private void Accept()
    {
        if (!MayChange())
        {
            return;
        }
        static int Number(TextBox box) => int.TryParse(box.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : -1;
        var settings = new CounterSettings(Kinds[kind.SelectedIndex], CounterSettings.Filters[filter.SelectedIndex], store.SelectedIndex, true == invert.IsChecked,
            Number(rollover), Number(preset), Number(sample), Number(rpi));
        Problem.Text = settings.Problem ?? "";
        if (null == settings.Problem)
        {
            CrashLog.Note($"set {module.Name} to {settings.ToWord()}");
            module.Settings = settings;
            IsVisible = false;
            Changed();
        }
    }
}
