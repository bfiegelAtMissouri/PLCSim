// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;

namespace PLCSim.App;

/// <summary>
/// The project tree, arranged as in Studio 5000's Controller Organizer: the controller's tags; the tasks with their
/// programs, each program's local tags and routines; and the I/O configuration with the controller's embedded I/O.
/// Clicking a routine or a set of tags opens it in the editor.
/// </summary>
public sealed class ControllerOrganizer : UserControl
{
    private readonly TreeView tree = new() { FontSize = 13 };
    private readonly StackPanel logixButtons = new();
    private readonly StackPanel microButtons = new() { Spacing = 4, Margin = new Thickness(4), IsVisible = false };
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
        logixButtons.Children.AddRange([routines, second]);
        var load = new Button { Content = "Load program...", FontSize = 12 };
        var save = new Button { Content = "Save program...", FontSize = 12 };
        ToolTip.SetTip(load, "Give this Micro820 another program: an empty one, an example, or one from a file");
        ToolTip.SetTip(save, "Save this Micro820's program in a file of its own, to load into another one");
        load.Click += (_, _) => LoadWanted?.Invoke();
        save.Click += (_, _) => SaveWanted?.Invoke();
        var copy = new Button { Content = "Copy program for CCW", FontSize = 12 };
        ToolTip.SetTip(copy, "Copy the open ladder as text, to paste into Connected Components Workbench's LD Text Input. Rungs copied there paste into the ladder here.");
        copy.Click += (_, _) => CopyWanted?.Invoke();
        var programName = new TextBox { PlaceholderText = "New program name", FontSize = 12, Width = 124 };
        var programLanguage = new ComboBox { ItemsSource = new[] { "Ladder", "Text", "Diagram" }, SelectedIndex = 0, FontSize = 12, Width = 92 };
        var addProgram = new Button { Content = "Add program", FontSize = 12 };
        var deleteProgram = new Button { Content = "Delete", FontSize = 12 };
        var moveProgram = new Button { Content = "Move up", FontSize = 12 };
        ToolTip.SetTip(programLanguage, "The language of a new program: ladder, structured text, or function block diagram");
        ToolTip.SetTip(addProgram, "Add a program. The programs run in order, once each cycle");
        ToolTip.SetTip(deleteProgram, "Delete the open program and its local variables");
        ToolTip.SetTip(moveProgram, "Run the open program before the one above it");
        addProgram.Click += (_, _) =>
        {
            ProgramAdded?.Invoke((programName.Text ?? "").Trim(), (RoutineLanguage)programLanguage.SelectedIndex);
            programName.Text = "";
        };
        deleteProgram.Click += (_, _) => ProgramDeleted?.Invoke();
        moveProgram.Click += (_, _) => ProgramMovedUp?.Invoke();
        static StackPanel Row(params Control[] controls)
        {
            var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4 };
            row.Children.AddRange(controls);
            return row;
        }
        microButtons.Children.AddRange([Row(programName, programLanguage), Row(addProgram, deleteProgram, moveProgram), new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 4, Children = { load, save } }, copy]);
        DockPanel.SetDock(logixButtons, Dock.Bottom);
        DockPanel.SetDock(microButtons, Dock.Bottom);
        panel.Children.AddRange([title, logixButtons, microButtons, new ScrollViewer { Content = tree, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto }]);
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

    /// <summary>Raised to show the settings of a counter module.</summary>
    public event Action<Core.IO.CounterModule>? ModuleChosen;

    /// <summary>Raised when a user-defined data type is clicked, or New data type (null).</summary>
    public event Action<StructType?>? DataTypeChosen;

    /// <summary>Raised when Controller Fault Handler (true) or Power-Up Handler (false) is clicked while it has no
    /// program, to add one.</summary>
    public event Action<bool>? HandlerWanted;

    /// <summary>Raised when something of a controller is clicked, before what was clicked is opened.</summary>
    public event Action<Controller>? ControllerWanted;

    /// <summary>Raised to give the open Micro820 another program, or to save the one it has in a file.</summary>
    public event Action? LoadWanted;

    public event Action? SaveWanted;

    /// <summary>Raised when a user-defined block's variables are clicked, or New (null); true for a function.</summary>
    public event Action<Core.Micro800.MicroBlockDefinition?, bool>? BlockChosen;

    /// <summary>Raised to choose when a Micro820 program runs.</summary>
    public event Action<Core.Program>? WhenChosen;

    /// <summary>Raised to add a Micro820 program, to delete the open one, or to move it to run earlier.</summary>
    public event Action<string, RoutineLanguage>? ProgramAdded;

    public event Action? ProgramDeleted;

    public event Action? ProgramMovedUp;

    /// <summary>Raised to copy the open Micro820 program as text for Connected Components Workbench.</summary>
    public event Action? CopyWanted;

    /// <summary>Builds the tree for the project's controllers.</summary>
    public void Show(IReadOnlyList<Controller> controllers)
    {
        building = true;
        tree.ItemsSource = null;
        tree.Items.Clear();
        foreach (var controller in controllers)
        {
            var root = null == controller.Micro820 ? LogixNode(controller) : MicroNode(controller);
            Own(root, controller);
            tree.Items.Add(root);
        }
        if (0 == controllers.Count)
        {
            tree.Items.Add(Node("No controller on the bench"));
        }
        building = false;
    }

    /// <summary>Shows the buttons that go with the open program's controller.</summary>
    public void ShowButtons(Controller? controller)
    {
        logixButtons.IsVisible = null != controller && null == controller.Micro820;
        microButtons.IsVisible = null != controller?.Micro820;
    }

    /// <summary>Makes a controller's nodes open that controller first.</summary>
    private void Own(TreeViewItem node, Controller controller)
    {
        if (node.Tag is Action open)
        {
            node.Tag = (Action)(() =>
            {
                ControllerWanted?.Invoke(controller);
                open();
            });
        }
        foreach (var child in node.Items.OfType<TreeViewItem>())
        {
            Own(child, controller);
        }
    }

    private static string LanguageName(RoutineLanguage language) => language switch
    {
        RoutineLanguage.StructuredText => "Structured text",
        RoutineLanguage.FunctionBlockDiagram => "Diagram",
        _ => "Ladder",
    };

    private TreeViewItem MicroNode(Controller controller)
    {
        var root = Node($"{controller.Name} (Micro820)");
        root.Items.Add(Node("Global Variables", () => TagsChosen?.Invoke(null)));
        var programs = Node("Programs");
        foreach (var program in controller.Programs)
        {
            string when = program.Name == controller.FaultHandlerName ? " (on a fault)" : Controller.InterruptOf(program) is { } interrupt ? $" ({interrupt.Name}, {interrupt.PeriodMicroseconds / 1000} ms)" : "";
            var node = Node(program.Name + when);
            node.Items.Add(Node("When it runs", Panel(() => WhenChosen?.Invoke(program))));
            node.Items.Add(Node("Local Variables", () => TagsChosen?.Invoke(program)));
            foreach (var routine in program.Routines)
            {
                node.Items.Add(Node(LanguageName(routine.Language), () => RoutineChosen?.Invoke(program, routine)));
            }
            programs.Items.Add(node);
        }
        root.Items.Add(programs);
        foreach (bool functions in new[] { false, true })
        {
            var blocks = Node(functions ? "User-Defined Functions" : "User-Defined Function Blocks");
            foreach (var block in controller.UserTypes.Blocks.Where(b => functions == b.IsFunction))
            {
                var node = Node(block.Name);
                node.Items.Add(Node("Variables", Panel(() => BlockChosen?.Invoke(block, block.IsFunction))));
                node.Items.Add(Node(LanguageName(block.Routine.Language), () => RoutineChosen?.Invoke(block.Body, block.Routine)));
                blocks.Items.Add(node);
            }
            blocks.Items.Add(Node(functions ? "New function..." : "New function block...", Panel(() => BlockChosen?.Invoke(null, functions))));
            root.Items.Add(blocks);
        }
        return root;
    }

    private TreeViewItem LogixNode(Controller controller)
    {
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
                Node(module.IsExpansion ? $"[{module.Slot}] {module.Catalog} {module.Name}" : $"[{module.Slot}] {module.Name}",
                    module is Core.IO.CounterModule counter ? Panel(() => ModuleChosen?.Invoke(counter)) : null));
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
        return root;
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
            Foreground = null == open ? Brushes.Black : Palette.OpensTab,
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
