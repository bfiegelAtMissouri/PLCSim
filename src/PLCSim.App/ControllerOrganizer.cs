// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;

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
        ToolTip.SetTip(add, "Add a routine to the open program, for a JSR or FOR to call");
        ToolTip.SetTip(delete, "Delete the open routine");
        var language = new ComboBox { ItemsSource = new[] { "Ladder", "Text" }, SelectedIndex = 0, FontSize = 12, Width = 92 };
        ToolTip.SetTip(language, "The language of a new routine: ladder or structured text");
        add.Click += (_, _) =>
        {
            RoutineAdded?.Invoke((name.Text ?? "").Trim(), 1 == language.SelectedIndex ? RoutineLanguage.StructuredText : RoutineLanguage.Ladder);
            name.Text = "";
        };
        delete.Click += (_, _) => RoutineDeleted?.Invoke();
        var routines = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4), Children = { name, add, delete } };
        var fault = new Button { Content = "Fault routine on/off", FontSize = 12 };
        var second = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4, Margin = new Thickness(4, 0, 4, 4), Children = { language, fault } };
        ToolTip.SetTip(fault, "Make the open routine its program's fault routine, which runs when an instruction causes a major fault, or an ordinary routine again");
        fault.Click += (_, _) => FaultRoutineToggled?.Invoke();
        DockPanel.SetDock(second, Dock.Bottom);
        DockPanel.SetDock(routines, Dock.Bottom);
        panel.Children.AddRange([title, second, routines, new ScrollViewer { Content = tree, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }]);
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

    /// <summary>Raised with a name and language to add a routine.</summary>
    public event Action<string, RoutineLanguage>? RoutineAdded;

    /// <summary>Raised when an Add-On Instruction's definition is clicked, or New Add-On Instruction (null).</summary>
    public event Action<Core.Instructions.AddOnDefinition?>? AddOnChosen;

    /// <summary>Raised to delete the open routine.</summary>
    public event Action? RoutineDeleted;

    /// <summary>Raised when a set of tags is clicked: a program's, or the controller's (null).</summary>
    public event Action<Core.Program?>? TagsChosen;

    /// <summary>Raised to make the open routine its program's fault routine, or no longer so.</summary>
    public event Action? FaultRoutineToggled;

    /// <summary>Raised when a task is clicked, to show its properties.</summary>
    public event Action<ControllerTask>? TaskChosen;

    /// <summary>Raised when a user-defined data type is clicked, or New data type (null).</summary>
    public event Action<StructType?>? DataTypeChosen;

    /// <summary>Raised when Controller Fault Handler (true) or Power-Up Handler (false) is clicked while it has no
    /// program, to add one.</summary>
    public event Action<bool>? HandlerWanted;

    /// <summary>Builds the tree for a controller's project.</summary>
    public void Show(Controller controller)
    {
        building = true;
        var tasks = Node("Tasks");
        TreeViewItem ProgramNode(Core.Program program)
        {
            var programNode = Node(program.Name);
            programNode.Items.Add(Node("Parameters and Local Tags", () => TagsChosen?.Invoke(program)));
            foreach (var routine in program.Routines)
            {
                string use = ReferenceEquals(program.MainRoutine, routine) ? " (main)" : ReferenceEquals(program.FaultRoutine, routine) ? " (fault)" : "";
                programNode.Items.Add(Node(routine.Name + use, () => RoutineChosen?.Invoke(program, routine)));
            }
            return programNode;
        }
        Core.Program? Named(string? name) => controller.Programs.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
        TreeViewItem HandlerNode(string text, Core.Program? program, bool fault)
        {
            var node = Node(text, null == program ? Panel(() => HandlerWanted?.Invoke(fault)) : null);
            if (null != program)
            {
                node.Items.Add(ProgramNode(program));
            }
            return node;
        }
        var faultHandler = Named(controller.FaultHandlerName);
        var powerUp = Named(controller.PowerUpHandlerName);
        foreach (var task in controller.Tasks)
        {
            string kind = task.Kind switch { TaskKind.Periodic => " (periodic)", TaskKind.Event => " (event)", _ => "" };
            var taskNode = Node(task.Name + kind, Panel(() => TaskChosen?.Invoke(task)));
            foreach (var program in controller.Programs.Where(p => ReferenceEquals(task, controller.TaskOf(p))))
            {
                taskNode.Items.Add(ProgramNode(program));
            }
            tasks.Items.Add(taskNode);
        }
        var unscheduled = Node("Unscheduled");
        foreach (var program in controller.Programs.Where(p => null == controller.TaskOf(p) && p != faultHandler && p != powerUp))
        {
            unscheduled.Items.Add(ProgramNode(program));
        }
        tasks.Items.Add(unscheduled);
        var addOns = Node("Add-On Instructions");
        foreach (var definition in controller.UserTypes.AddOns)
        {
            var node = Node(definition.Name);
            node.Items.Add(Node("Definition", Panel(() => AddOnChosen?.Invoke(definition))));
            foreach (var routine in definition.Body.Routines)
            {
                node.Items.Add(Node(routine.Name, () => RoutineChosen?.Invoke(definition.Body, routine)));
            }
            addOns.Items.Add(node);
        }
        addOns.Items.Add(Node("New Add-On Instruction...", Panel(() => AddOnChosen?.Invoke(null))));
        var types = Node("Data Types");
        foreach (var type in controller.UserTypes.All)
        {
            types.Items.Add(Node(type.Name, Panel(() => DataTypeChosen?.Invoke(type))));
        }
        types.Items.Add(Node("New data type...", Panel(() => DataTypeChosen?.Invoke(null))));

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
        root.Items.Add(HandlerNode("Controller Fault Handler", faultHandler, true));
        root.Items.Add(HandlerNode("Power-Up Handler", powerUp, false));
        root.Items.Add(tasks);
        root.Items.Add(addOns);
        root.Items.Add(types);
        root.Items.Add(io);
        tree.ItemsSource = null;
        tree.Items.Clear();
        tree.Items.Add(root);
        building = false;
    }

    /// <summary>What a node that opens a panel, not a tab, does: the selection is cleared after it, so a second click
    /// opens the panel again.</summary>
    private Action Panel(Action open) => () =>
    {
        open();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => tree.SelectedItem = null);
    };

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
