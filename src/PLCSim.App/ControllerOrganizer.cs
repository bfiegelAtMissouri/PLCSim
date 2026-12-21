// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PLCSim.Core;

namespace PLCSim.App;

/// <summary>
/// The project tree, modeled on Studio 5000's Controller Organizer: the controller's tags; the tasks with their
/// programs, each program's local tags and routines; and the I/O configuration with the controller's embedded I/O.
/// Clicking a routine or a set of tags opens it in the editor.
/// </summary>
public sealed class ControllerOrganizer : UserControl
{
    private readonly TreeView tree = new() { FontSize = 13 };
    private bool building;

    public ControllerOrganizer()
    {
        var panel = new DockPanel();
        var title = Toolbox.PaneHeader("Controller Organizer");
        DockPanel.SetDock(title, Dock.Top);
        var name = new TextBox { PlaceholderText = "New routine name", FontSize = 12, Width = 124 };
        var add = new Button { Content = "Add", FontSize = 12 };
        var delete = new Button { Content = "Delete", FontSize = 12 };
        ToolTip.SetTip(add, "Add a ladder routine to the open program, for a JSR or FOR to call");
        ToolTip.SetTip(delete, "Delete the open routine");
        add.Click += (_, _) =>
        {
            RoutineAdded?.Invoke((name.Text ?? "").Trim());
            name.Text = "";
        };
        delete.Click += (_, _) => RoutineDeleted?.Invoke();
        var routines = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4), Children = { name, add, delete } };
        DockPanel.SetDock(routines, Dock.Bottom);
        panel.Children.AddRange([title, routines, new ScrollViewer { Content = tree, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }]);
        Content = panel;
        tree.SelectionChanged += (_, e) =>
        {
            if (!building && e.AddedItems.Count > 0 && e.AddedItems[0] is TreeViewItem { Tag: Action open })
            {
                open();
            }
        };
    }

    /// <summary>Raised when a routine is clicked.</summary>
    public event Action<Core.Program, Routine>? RoutineChosen;

    /// <summary>Raised with a name to add a routine.</summary>
    public event Action<string>? RoutineAdded;

    /// <summary>Raised to delete the open routine.</summary>
    public event Action? RoutineDeleted;

    /// <summary>Raised when a set of tags is clicked: a program's, or the controller's (null).</summary>
    public event Action<Core.Program?>? TagsChosen;

    /// <summary>Raised when the continuous task is clicked, to show its properties.</summary>
    public event Action? TaskChosen;

    /// <summary>Builds the tree for a controller's project.</summary>
    public void Show(Controller controller)
    {
        building = true;
        var tasks = Node("Tasks");
        // The task opens a panel, not a tab: clear the selection so a second click opens it again.
        var mainTask = Node(controller.TaskName, () =>
        {
            TaskChosen?.Invoke();
            Avalonia.Threading.Dispatcher.UIThread.Post(() => tree.SelectedItem = null);
        });
        var unscheduled = Node("Unscheduled");
        foreach (var program in controller.Programs)
        {
            var programNode = Node(program.Name);
            programNode.Items.Add(Node("Parameters and Local Tags", () => TagsChosen?.Invoke(program)));
            foreach (var routine in program.Routines)
            {
                bool main = ReferenceEquals(program.MainRoutine, routine);
                programNode.Items.Add(Node(routine.Name + (main ? " (main)" : ""), () => RoutineChosen?.Invoke(program, routine)));
            }
            (program.Scheduled ? mainTask : unscheduled).Items.Add(programNode);
        }
        tasks.Items.Add(mainTask);
        tasks.Items.Add(unscheduled);

        var embedded = Node("Embedded I/O");
        var expansion = Node("Expansion I/O");
        foreach (var module in controller.Modules)
        {
            (module.IsExpansion ? expansion : embedded).Items.Add(
                Node(module.IsExpansion ? $"[{module.Slot}] {module.Catalog} {module.Name}" : $"[{module.Slot}] {module.Name}"));
        }
        var controllerNode = Node($"{controller.Model.Catalog} {controller.Name}");
        controllerNode.Items.Add(embedded);
        controllerNode.Items.Add(expansion);
        var io = Node("I/O Configuration");
        io.Items.Add(controllerNode);

        var root = Node($"Controller {controller.Name}");
        root.Items.Add(Node("Controller Tags", () => TagsChosen?.Invoke(null)));
        root.Items.Add(tasks);
        root.Items.Add(io);
        tree.ItemsSource = null;
        tree.Items.Clear();
        tree.Items.Add(root);
        building = false;
    }

    private static TreeViewItem Node(string header, Action? open = null)
    {
        var node = new TreeViewItem
        {
            Header = header,
            IsExpanded = true,
            Tag = open,
            Foreground = null == open ? Brushes.Black : new SolidColorBrush(Color.FromRgb(0x10, 0x30, 0x70)),
            Padding = new Thickness(0),
            MinHeight = 22,
        };
        // Avalonia 12's Fluent theme puts 12 pixels on each side of the expand chevron, which pushes deep nodes out of
        // the pane; a narrow margin keeps the tree as compact as Studio 5000's. The template reads the margin as a
        // static resource, so it is set on the template part itself.
        node.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Panel>("PART_ExpandCollapseChevronContainer") is { } chevron)
            {
                chevron.Margin = new Thickness(2, 0, 4, 0);
            }
        };
        return node;
    }
}
