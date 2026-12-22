// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;

namespace PLCSim.App;

/// <summary>Asks which program a Micro820 gets, when one is added to a station or a loaded one is to be replaced: an empty
/// program, the start/stop example, or one from a file.</summary>
public sealed class MicroProgramPanel : ProjectPanel
{
    private readonly TextBlock explain;
    private Action<Controller>? chosen;

    public MicroProgramPanel()
        : this(new TextBlock { TextWrapping = TextWrapping.Wrap }, new Button { Content = "Empty program" }, new Button { Content = "Start/stop example" },
            new Button { Content = "From a file..." }, new Button { Content = "Cancel" })
    {
    }

    private MicroProgramPanel(TextBlock explain, Button empty, Button example, Button file, Button cancel)
        : base(explain, Line(empty, example, file, cancel))
    {
        this.explain = explain;
        ToolTip.SetTip(example, "A start/stop circuit with a timer, on inputs 4 and 5 and outputs 0 and 1");
        ToolTip.SetTip(file, "A program or a bench that PLCSim saved (.plcsim)");
        empty.Click += (_, _) => Choose(MicroProjects.Create("PLC"));
        example.Click += (_, _) => Choose(MicroProjects.CreateExample("PLC"));
        file.Click += async (_, _) =>
        {
            try
            {
                if (null != ChooseFile && await ChooseFile() is { } program)
                {
                    Choose(program);
                }
            }
            catch (Exception exception) when (exception is FormatException or System.Xml.XmlException or Core.Data.OperandException or ArgumentException)
            {
                Problem.Text = $"That file cannot be used: {exception.Message}.";
            }
        };
        cancel.Click += (_, _) => IsVisible = false;
    }

    /// <summary>Lets the user pick a file and reads the program in it; null when none was picked.</summary>
    public Func<Task<Controller?>>? ChooseFile { get; set; }

    /// <summary>Asks for a program and passes it on.</summary>
    public void Ask(string heading, string text, Action<Controller> then)
    {
        explain.Text = text;
        chosen = then;
        Open(null!, heading);
    }

    private void Choose(Controller program)
    {
        IsVisible = false;
        chosen?.Invoke(program);
    }
}

/// <summary>Asks before something that cannot be undone.</summary>
public sealed class QuestionPanel : ProjectPanel
{
    private readonly TextBlock explain;
    private readonly Button go;
    private Action? chosen;

    public QuestionPanel()
        : this(new TextBlock { TextWrapping = TextWrapping.Wrap }, new Button(), new Button { Content = "Cancel" })
    {
    }

    private QuestionPanel(TextBlock explain, Button go, Button cancel)
        : base(explain, Line(go, cancel))
    {
        this.explain = explain;
        this.go = go;
        go.Click += (_, _) =>
        {
            IsVisible = false;
            chosen?.Invoke();
        };
        cancel.Click += (_, _) => IsVisible = false;
    }

    public void Ask(string heading, string text, string button, Action then)
    {
        explain.Text = text;
        go.Content = button;
        chosen = then;
        Open(null!, heading);
    }
}

/// <summary>Makes or changes a Micro800 project's user-defined function block or function: its name, its variables as text, and
/// the language of its body.</summary>
public sealed class MicroBlockPanel : ProjectPanel
{
    private readonly TextBox name;
    private readonly TextBox description;
    private readonly TextBox members;
    private readonly ComboBox language;
    private readonly TextBlock explain;
    private readonly Button delete;
    private MicroBlockDefinition? definition;
    private bool function;

    public MicroBlockPanel()
        : this(new TextBox { PlaceholderText = "Name", Width = 220 }, new TextBox { PlaceholderText = "What it does" },
            new TextBox { AcceptsReturn = true, Height = 200, FontFamily = new FontFamily("Consolas, Menlo, monospace") },
            new ComboBox { ItemsSource = new[] { "Ladder", "Structured text" }, SelectedIndex = 0, Width = 150 },
            new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray })
    {
    }

    private MicroBlockPanel(TextBox name, TextBox description, TextBox members, ComboBox language, TextBlock explain)
        : base(Line(name, new TextBlock { Text = "Written in:" }, language), description, explain, members)
    {
        (this.name, this.description, this.members, this.language, this.explain) = (name, description, members, language, explain);
        delete = new Button { Content = "Delete" };
        delete.Click += (_, _) => Delete();
        var cancel = new Button { Content = "Cancel" };
        cancel.Click += (_, _) => IsVisible = false;
        var ok = new Button { Content = "OK" };
        ok.Click += (_, _) => Accept();
        var buttons = Line(delete, cancel, ok);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        ((StackPanel)((Border)Child!).Child!).Children.Add(buttons);
    }

    public void Show(Controller controller, MicroBlockDefinition? shown, bool isFunction)
    {
        definition = shown;
        function = isFunction;
        string kind = isFunction ? "function" : "function block";
        Open(controller, null == shown ? $"New {kind}" : $"{shown.Name}, {kind}");
        name.Text = shown?.Name ?? "";
        name.IsEnabled = null == shown;
        description.Text = shown?.Description ?? "";
        members.Text = shown?.FormatMembers() ?? "";
        members.PlaceholderText = isFunction ? "Input Celsius : REAL\nOutput Fahrenheit : REAL" : "Input Count : BOOL\nInput Limit : DINT\nOutput Full : BOOL\nLocal Edge : R_TRIG\nLocal Total : DINT = 0";
        language.IsEnabled = null == shown;
        language.SelectedIndex = RoutineLanguage.StructuredText == shown?.Routine.Language ? 1 : 0;
        explain.Text = "Variables, one to a line. " + (isFunction
            ? "A function has one Output, with the function's own name, and keeps nothing between calls."
            : "Each use of a function block has an instance, a variable of its type, that keeps all of these from one cycle to the next.")
            + " Write = 5 after a type for an initial value, and // before a description. On a rung, the rung is the first Input when that is a BOOL.";
        delete.IsVisible = null != shown;
    }

    private void Accept()
    {
        if (!MayChange())
        {
            return;
        }
        string blockName = (name.Text ?? "").Trim();
        CrashLog.Note($"set user-defined block {blockName}");
        try
        {
            if (null == definition && null != Controller.FindInstruction(blockName))
            {
                throw new FormatException($"There is an instruction named {blockName} already.");
            }
            var body = definition?.Routine ?? (1 == language.SelectedIndex ? new Routine("Text", RoutineLanguage.StructuredText) : new Routine("Ladder") { Rungs = { new Rung([]) } });
            MicroBlockDefinition.Set(Controller, new MicroBlockDefinition(blockName, function, MicroBlockDefinition.ParseMembers(members.Text ?? "", Controller.UserTypes), body,
                (description.Text ?? "").Trim()));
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
        if (null == definition || !MayChange())
        {
            return;
        }
        var users = MicroBlockDefinition.UsersOf(Controller, definition);
        if (users.Count > 0)
        {
            Problem.Text = $"{definition.Name} is in use by {string.Join(", ", users.Take(5))}{(users.Count > 5 ? ", and others" : "")}.";
            return;
        }
        CrashLog.Note($"delete user-defined block {definition.Name}");
        MicroBlockDefinition.Remove(Controller, definition);
        IsVisible = false;
        Changed();
    }
}
