// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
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
/// period and priority, and the scan times. A periodic task can be added here, with a program for it.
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
            new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray }, new TextBox { PlaceholderText = "New periodic task name", Width = 220 },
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
        content.Children.Insert(content.Children.Count - 1, Line(newName, Button("Add periodic task", Add)));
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
            TaskKind.Event => "Type: Event. PLCSim does not run event tasks yet.",
            _ => "Type: Continuous. Its programs run again as soon as they end.",
        };
        periodic.IsVisible = TaskKind.Periodic == task.Kind;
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

    private void Add()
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
        CrashLog.Note($"add periodic task {name}");
        var added = new ControllerTask(name, TaskKind.Periodic);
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
