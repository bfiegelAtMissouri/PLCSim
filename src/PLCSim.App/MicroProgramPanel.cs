// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia.Controls;
using Avalonia.Media;
using PLCSim.Core;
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
