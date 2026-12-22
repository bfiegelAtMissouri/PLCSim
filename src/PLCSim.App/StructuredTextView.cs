// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;

namespace PLCSim.App;

/// <summary>
/// A structured text routine: its text with line numbers, and below it the verify errors by line. The routine changes
/// when Accept (or Ctrl+Enter) is chosen in Program mode, so a half-written statement does not stop the controller from
/// going to Run.
/// </summary>
public sealed class StructuredTextView : UserControl
{
    private const double LineHeight = 18;
    private static readonly FontFamily Mono = new("Consolas, Menlo, monospace");

    private readonly TextBox text = new()
    {
        AcceptsReturn = true, AcceptsTab = true, FontFamily = Mono, FontSize = 13, LineHeight = LineHeight, TextWrapping = TextWrapping.NoWrap,
        BorderThickness = new Thickness(0), VerticalAlignment = VerticalAlignment.Stretch, Padding = new Thickness(6, 6),
    };
    private readonly TextBlock numbers = new()
    {
        FontFamily = Mono, FontSize = 13, LineHeight = LineHeight, Foreground = Brushes.DimGray, TextAlignment = TextAlignment.Right, Width = 44,
        Padding = new Thickness(0, 6, 8, 6),
    };
    private readonly TextBlock result = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Button accept = new() { Content = "Accept text" };
    private readonly Button revert = new() { Content = "Undo changes" };
    private Controller? controller;
    private Core.Program? program;
    private Routine? routine;

    /// <summary>Text typed in the routines and not accepted yet, so that it is still there when a routine's tab is opened
    /// again.</summary>
    private readonly Dictionary<Routine, string> drafts = [];

    public StructuredTextView()
    {
        accept.Click += (_, _) => Accept();
        revert.Click += (_, _) => Load();
        text.TextChanged += (_, _) => ShowState();
        text.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (Key.Enter == e.Key && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
            {
                Accept();
                e.Handled = true;
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        ToolTip.SetTip(accept, "Put the text in the routine (Ctrl+Enter)");
        var bar = new DockPanel { Margin = new Thickness(8, 6) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top, Children = { accept, revert } };
        DockPanel.SetDock(buttons, Dock.Left);
        result.Margin = new Thickness(12, 4, 0, 0);
        bar.Children.AddRange([buttons, new ScrollViewer { Content = result, MaxHeight = 84 }]);
        var gutter = new Border { Background = Palette.Gutter, Child = numbers };
        DockPanel.SetDock(gutter, Dock.Left);
        // The text box does not scroll by itself, so that the line numbers scroll with it.
        ScrollViewer.SetVerticalScrollBarVisibility(text, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(text, Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled);
        var page = new DockPanel { Children = { gutter, text } };
        DockPanel.SetDock(bar, Dock.Bottom);
        Content = new DockPanel
        {
            Background = Brushes.White,
            Children = { bar, new ScrollViewer { Content = page, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto } },
        };
    }

    /// <summary>Raised when the routine's text changed.</summary>
    public event Action? Accepted;

    /// <summary>Asks whether the project may be edited.</summary>
    public Func<bool>? CheckProgramMode { get; set; }

    public void Show(Controller controller, Core.Program program, Routine routine)
    {
        bool same = ReferenceEquals(this.routine, routine);
        KeepDraft();
        (this.controller, this.program, this.routine) = (controller, program, routine);
        if (!same || routine.Text == Entered)
        {
            Load();
        }
        if (!same && drafts.TryGetValue(routine, out string? draft))
        {
            text.Text = draft;
        }
        ShowState();
    }

    /// <summary>Whether any text has been typed and not accepted.</summary>
    public bool HasDrafts
    {
        get
        {
            KeepDraft();
            return drafts.Count > 0;
        }
    }

    /// <summary>Whether a routine's text has been typed and not accepted.</summary>
    public bool HasDraft(Routine open) => HasDrafts && drafts.ContainsKey(open);

    /// <summary>Forgets what was typed in routines the project no longer has, or in online edits that were cancelled.</summary>
    public void KeepOnly(ISet<Routine> open)
    {
        KeepDraft();
        foreach (var gone in drafts.Keys.Where(draft => !open.Contains(draft)).ToList())
        {
            drafts.Remove(gone);
        }
        if (null != routine && !open.Contains(routine))
        {
            routine = null;
        }
    }

    /// <summary>Forgets what was typed and not accepted, when another project is opened.</summary>
    public void Clear()
    {
        routine = null;
        drafts.Clear();
        text.Text = "";
    }

    private void KeepDraft()
    {
        if (null == routine)
        {
            return;
        }
        if (Entered == routine.Text.ReplaceLineEndings("\n"))
        {
            drafts.Remove(routine);
        }
        else
        {
            drafts[routine] = Entered;
        }
    }

    private string Entered => (text.Text ?? "").ReplaceLineEndings("\n");

    private void Load()
    {
        text.Text = routine?.Text ?? "";
        ShowState();
    }

    private void Accept()
    {
        if (null == routine || false == CheckProgramMode?.Invoke())
        {
            return;
        }
        CrashLog.Note($"accept structured text of {program!.Name}/{routine.Name}");
        routine.Text = Entered;
        ShowState();
        Accepted?.Invoke();
    }

    /// <summary>Shows the line numbers, whether the text has been accepted, and the errors of the accepted text.</summary>
    private void ShowState()
    {
        numbers.Text = string.Join('\n', Enumerable.Range(1, Entered.Count(c => '\n' == c) + 1));
        if (null == routine)
        {
            return;
        }
        bool changed = routine.Text != Entered;
        accept.IsEnabled = changed;
        revert.IsEnabled = changed;
        if (changed)
        {
            result.Foreground = Brushes.DimGray;
            result.Text = "The text is changed. Accept text puts it in the routine and verifies it.";
            return;
        }
        var errors = controller!.VerifyText(program!, routine);
        result.Foreground = errors.Count > 0 ? Brushes.Firebrick : Brushes.DarkGreen;
        result.Text = errors.Count > 0 ? string.Join('\n', errors.Select(error => $"Line {error.Line}: {error.Message}")) : "The routine verifies with no errors.";
    }
}
