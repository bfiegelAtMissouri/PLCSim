// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Micro800;

namespace PLCSim.App;

/// <summary>
/// The editor of a function block diagram: the drawing, a bar for what is selected (a variable's name, a block's instance, its
/// number of inputs, a wire's negation), and the errors. A Toolbox entry adds a block; clicking one pin and then another
/// connects them; dragging moves a block; right-clicking a block or wire deletes it. The number on each block is its place in
/// the order they work in. The diagram can also be shown as the structured text it stands for.
/// </summary>
public sealed class DiagramView : UserControl
{
    private readonly DiagramCanvas canvas;
    private readonly TextBlock what = new() { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
    private readonly AutoCompleteBox text = new() { MinWidth = 200, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0 };
    private readonly Button set = new() { Content = "Set" };
    private readonly Button more = new() { Content = "More inputs" };
    private readonly Button fewer = new() { Content = "Fewer inputs" };
    private readonly Button negate = new() { Content = "Negate" };
    private readonly Button delete = new() { Content = "Delete" };
    private readonly CheckBox showText = new() { Content = "Show as structured text" };
    private readonly SelectableTextBlock asText = new() { FontFamily = new FontFamily("Consolas, Menlo, monospace"), FontSize = 12, IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock result = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly Stack<string> undo = new();
    private readonly Stack<string> redo = new();
    private readonly Dictionary<(int Node, string Pin), Func<string?>> watches = [];
    private readonly HashSet<int> wrong = [];
    private Controller? controller;
    private Core.Program? program;
    private Routine? routine;

    public DiagramView()
    {
        canvas = new DiagramCanvas(this);
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(8, 6, 8, 2), MinHeight = 32,
            Children = { what, text, set, more, fewer, negate, delete, showText },
        };
        set.Click += (_, _) => SetText();
        text.KeyDown += (_, e) =>
        {
            if (Key.Enter == e.Key)
            {
                SetText();
                e.Handled = true;
            }
        };
        more.Click += (_, _) => Inputs(1);
        fewer.Click += (_, _) => Inputs(-1);
        negate.Click += (_, _) => Edit(() =>
        {
            int at = Diagram!.Wires.ToList().IndexOf(SelectedWire!);
            Diagram.Negate(SelectedWire!);
            SelectedWire = Diagram.Wires[at];
        });
        delete.Click += (_, _) => DeleteSelected();
        showText.IsCheckedChanged += (_, _) => asText.IsVisible = true == showText.IsChecked;
        var bottom = new StackPanel { Children = { bar, new ScrollViewer { Content = new StackPanel { Margin = new Thickness(8, 0, 8, 6), Spacing = 4, Children = { result, asText } }, MaxHeight = 130 } } };
        DockPanel.SetDock(bottom, Dock.Bottom);
        Content = new DockPanel
        {
            Background = Brushes.White,
            Children =
            {
                bottom,
                new ScrollViewer
                {
                    Content = canvas,
                    HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
                },
            },
        };
    }

    /// <summary>Asks whether the project may be edited.</summary>
    public Func<bool>? CheckProgramMode { get; set; }

    /// <summary>Raised with a message for the message line.</summary>
    public event Action<string>? Message;

    public Routine? Routine => routine;

    /// <summary>Selects a node.</summary>
    public void Pick(DiagramNode node) => Select(node, null);

    /// <summary>Where a pin is in a window, for a tool that clicks it.</summary>
    public Point PinPlace(DiagramNode node, string pin, bool output, Visual window) => canvas.TranslatePoint(canvas.PinAt(node, pin, output), window) ?? default;

    internal Controller? Controller => controller;

    internal MicroDiagram? Diagram => routine?.Diagram;

    internal DiagramNode? SelectedNode { get; private set; }

    internal DiagramWire? SelectedWire { get; private set; }

    internal bool IsWrong(DiagramNode node) => wrong.Contains(node.Id);

    public void Show(Controller controller, Core.Program program, Routine routine)
    {
        if (!ReferenceEquals(this.routine, routine))
        {
            undo.Clear();
            redo.Clear();
            Select(null, null);
        }
        (this.controller, this.program, this.routine) = (controller, program, routine);
        Check();
        ShowSelected();
    }

    /// <summary>Redraws with the values of now.</summary>
    public void Refresh() => canvas.InvalidateVisual();

    /// <summary>The value on an output while the controller runs, or null.</summary>
    internal string? ValueOf(DiagramNode node, string pin) =>
        ControllerMode.Run == controller?.Mode && watches.TryGetValue((node.Id, pin), out var watch) ? watch() : null;

    // Editing -----------------------------------------------------------------------------------------------------

    /// <summary>Makes a change, which Undo can take back, and checks the diagram.</summary>
    internal bool Edit(Action change)
    {
        if (null == Diagram || false == CheckProgramMode?.Invoke())
        {
            return false;
        }
        undo.Push(Diagram.ToXml().ToString());
        redo.Clear();
        change();
        Check();
        ShowSelected();
        return true;
    }

    private void Restore(Stack<string> from, Stack<string> to)
    {
        if (null == Diagram || 0 == from.Count || false == CheckProgramMode?.Invoke())
        {
            return;
        }
        to.Push(Diagram.ToXml().ToString());
        Diagram.CopyFrom(MicroDiagram.FromXml(System.Xml.Linq.XElement.Parse(from.Pop())));
        Select(null, null);
        Check();
    }

    public void Undo() => Restore(undo, redo);

    public void Redo() => Restore(redo, undo);

    /// <summary>Adds a block, or an Input or Output, from the Toolbox: beside the selected one, or at the first free
    /// place.</summary>
    public void Add(string kind)
    {
        CrashLog.Note($"add {kind} to a diagram");
        Edit(() =>
        {
            var taken = Diagram!.Nodes.Select(node => canvas.AreaOf(node).Inflate(8)).ToList();
            double x = DiagramNode.Input == kind ? 30 : DiagramNode.Output == kind ? 560 : null == SelectedNode ? 240 : canvas.AreaOf(SelectedNode).Right + 70;
            double y = null == SelectedNode || DiagramNode.Input == kind ? 30 : SelectedNode.Y;
            var added = Diagram.Add(kind, x, y);
            while (taken.Any(area => area.Intersects(canvas.AreaOf(added))))
            {
                added.Y += 10;
            }
            SelectedNode = added;
            SelectedWire = null;
        });
        canvas.Focus();
    }

    internal void Connect(DiagramNode from, string fromPin, DiagramNode to, string toPin) =>
        Edit(() =>
        {
            SelectedWire = Diagram!.Connect(from.Id, fromPin, to.Id, toPin);
            SelectedNode = null;
        });

    internal void DeleteSelected()
    {
        if (null == SelectedNode && null == SelectedWire)
        {
            return;
        }
        Edit(() =>
        {
            if (null != SelectedNode)
            {
                Diagram!.Remove(SelectedNode);
            }
            else
            {
                Diagram!.Remove(SelectedWire!);
            }
            SelectedNode = null;
            SelectedWire = null;
        });
    }

    private void Inputs(int by) => Edit(() => Diagram!.SetInputCount(SelectedNode!, SelectedNode!.InputCount + by));

    /// <summary>Gives the selected node its variable, value, or instance. A name that does not exist is made, when its type is
    /// plain from what it is connected to.</summary>
    private void SetText()
    {
        if (SelectedNode is not { } node)
        {
            return;
        }
        string entered = (text.Text ?? "").Trim();
        string? made = null;
        bool changed = Edit(() =>
        {
            node.Text = 0 == entered.Length ? "?" : entered;
            bool missing = Core.Data.Tag.IsValidName(entered) && null == program!.Block && entered.ToUpperInvariant() is not ("TRUE" or "FALSE")
                && !controller!.Tags.Contains(entered) && !program.Tags.Contains(entered);
            if (missing && Diagram!.TypeFor(node, controller!, program!) is { } type)
            {
                controller!.Tags.Add(new Core.Data.Tag(entered, type));
                made = $"Made the variable {entered} ({type.Name}).";
            }
            else if (missing)
            {
                made = $"There is no variable {entered} yet. Connect it first, and then Set makes it with the right type.";
            }
        });
        if (changed && null != made)
        {
            Message?.Invoke(made);
        }
    }

    internal void Select(DiagramNode? node, DiagramWire? wire)
    {
        SelectedNode = node;
        SelectedWire = wire;
        ShowSelected();
        canvas.InvalidateVisual();
    }

    private void ShowSelected()
    {
        bool instance = null != SelectedNode && SelectedNode.IsBlock && null != controller && null != MicroDiagram.InstanceType(SelectedNode, controller);
        bool named = null != SelectedNode && (instance || !SelectedNode.IsBlock);
        what.Text = null != SelectedWire ? "Wire" : null == SelectedNode ? "Click a Toolbox entry to add it. Click two pins to connect them."
            : instance ? $"{SelectedNode.Kind} instance:" : !SelectedNode.IsBlock ? (DiagramNode.Input == SelectedNode.Kind ? "Variable or value:" : "Variable:") : SelectedNode.Kind;
        text.IsVisible = set.IsVisible = named;
        if (named)
        {
            text.ItemsSource = Names(instance ? MicroDiagram.InstanceType(SelectedNode!, controller!) : null).ToList();
            text.Text = "?" == SelectedNode!.Text ? "" : SelectedNode.Text;
        }
        bool grows = null != SelectedNode && MicroDiagram.TakesMore(SelectedNode.Kind);
        more.IsVisible = grows && SelectedNode!.InputCount < 8;
        fewer.IsVisible = grows && SelectedNode!.InputCount > 2;
        negate.IsVisible = null != SelectedWire;
        delete.IsVisible = null != SelectedWire || null != SelectedNode;
    }

    /// <summary>The variables that fit: instances of a type, or single values.</summary>
    private IEnumerable<string> Names(DataType? type)
    {
        foreach (var scope in new[] { program?.Tags, controller?.Tags })
        {
            foreach (var tag in scope?.Tags.Where(tag => !tag.Name.StartsWith("S:", StringComparison.Ordinal)) ?? [])
            {
                if (null == type ? tag.Type is AtomicType : ReferenceEquals(tag.Type, type))
                {
                    yield return tag.Name;
                }
            }
            foreach (string alias in null == type ? scope?.Aliases.Keys ?? [] : [])
            {
                yield return alias;
            }
        }
    }

    /// <summary>Verifies the diagram, shows its errors and its text, and gets the values on its wires ready to show.</summary>
    private void Check()
    {
        if (null == routine || null == controller || null == program)
        {
            return;
        }
        var errors = controller.VerifyText(program, routine);
        wrong.Clear();
        wrong.UnionWith(Diagram!.Nodes.Where(node => node.Order > 0 && errors.Any(error => error.Line == node.Order)).Select(node => node.Id));
        result.Foreground = errors.Count > 0 ? Brushes.Firebrick : Brushes.DarkGreen;
        result.Text = errors.Count > 0 ? string.Join('\n', errors.Select(error => (error.Line > 0 ? $"Number {error.Line}: " : "") + error.Message)) : "The diagram verifies with no errors.";
        asText.Text = 0 == routine.Text.Length ? "(nothing yet)" : routine.Text;
        watches.Clear();
        foreach (var node in Diagram.Nodes.Where(node => DiagramNode.Output != node.Kind))
        {
            foreach (var pin in MicroDiagram.Pins(node, controller)?.Outputs ?? [])
            {
                if (Diagram.Watch(node, pin.Name, program, controller) is { } watch)
                {
                    watches[(node.Id, pin.Name)] = watch;
                }
            }
        }
        canvas.InvalidateMeasure();
        canvas.InvalidateVisual();
    }
}

/// <summary>The drawing of a function block diagram.</summary>
internal sealed class DiagramCanvas : Control
{
    private const double Header = 34;
    private const double Row = 20;
    private const double PinRadius = 5;

    private static readonly Typeface Font = new("Inter");
    private static readonly Typeface Bold = new("Inter", FontStyle.Normal, FontWeight.SemiBold);
    private static readonly IBrush On = new SolidColorBrush(Color.FromRgb(0x22, 0xC0, 0x22));

    private readonly DiagramView owner;
    private (DiagramNode Node, string Pin, bool IsOutput)? pending;
    private DiagramNode? moving;
    private Point grabbed;
    private (double X, double Y) start;
    private Point pointer;

    public DiagramCanvas(DiagramView owner)
    {
        this.owner = owner;
        Focusable = true;
    }

    private (IReadOnlyList<DiagramPin> Inputs, IReadOnlyList<DiagramPin> Outputs) PinsOf(DiagramNode node) =>
        null == owner.Controller ? ([], []) : MicroDiagram.Pins(node, owner.Controller) ?? ([], []);

    public Rect AreaOf(DiagramNode node)
    {
        if (!node.IsBlock)
        {
            return new Rect(node.X, node.Y, Math.Max(90, 16 + Text(node.Text, 12, Font, Brushes.Black).Width), 24);
        }
        var (inputs, outputs) = PinsOf(node);
        double widest = Math.Max(Text(node.Kind, 12, Bold, Brushes.Black).Width + 34, "?" == node.Text ? 0 : Text(node.Text, 11, Font, Brushes.Black).Width + 16);
        double names = inputs.Select(p => Text(p.Name, 11, Font, Brushes.Black).Width).DefaultIfEmpty(0).Max() + outputs.Select(p => Text(p.Name, 11, Font, Brushes.Black).Width).DefaultIfEmpty(0).Max();
        return new Rect(node.X, node.Y, Math.Max(100, Math.Max(widest, names + 40)), Header + Row * Math.Max(1, Math.Max(inputs.Count, outputs.Count)) + 4);
    }

    public Point PinAt(DiagramNode node, string pin, bool output)
    {
        var area = AreaOf(node);
        if (!node.IsBlock)
        {
            return new Point(output ? area.Right : area.X, area.Center.Y);
        }
        var (inputs, outputs) = PinsOf(node);
        int at = Math.Max(0, (output ? outputs : inputs).ToList().FindIndex(p => p.Name == pin));
        return new Point(output ? area.Right : area.X, area.Y + Header + Row * at + Row / 2);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double right = 0;
        double bottom = 0;
        foreach (var node in owner.Diagram?.Nodes ?? [])
        {
            var area = AreaOf(node);
            right = Math.Max(right, area.Right);
            bottom = Math.Max(bottom, area.Bottom);
        }
        return new Size(Math.Max(right + 120, double.IsInfinity(availableSize.Width) ? 800 : availableSize.Width), Math.Max(bottom + 60, double.IsInfinity(availableSize.Height) ? 300 : availableSize.Height));
    }

    // Pointer -----------------------------------------------------------------------------------------------------

    private (DiagramNode Node, string Pin, bool IsOutput)? PinHit(Point point)
    {
        foreach (var node in owner.Diagram!.Nodes)
        {
            var (inputs, outputs) = PinsOf(node);
            foreach (var (pin, output) in inputs.Select(p => (p, false)).Concat(outputs.Select(p => (p, true))))
            {
                var at = PinAt(node, pin.Name, output);
                if (Math.Abs(at.X - point.X) <= 9 && Math.Abs(at.Y - point.Y) <= 9)
                {
                    return (node, pin.Name, output);
                }
            }
        }
        return null;
    }

    private DiagramNode? NodeHit(Point point) => owner.Diagram!.Nodes.LastOrDefault(node => AreaOf(node).Contains(point));

    private DiagramWire? WireHit(Point point) => owner.Diagram!.Wires.FirstOrDefault(wire =>
        Curve(wire).Zip(Curve(wire).Skip(1)).Any(part => Distance(point, part.First, part.Second) < 6));

    private static double Distance(Point p, Point a, Point b)
    {
        double length = (b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y);
        double t = 0 == length ? 0 : Math.Clamp(((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y)) / length, 0, 1);
        return Math.Sqrt(Math.Pow(p.X - a.X - t * (b.X - a.X), 2) + Math.Pow(p.Y - a.Y - t * (b.Y - a.Y), 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        if (null == owner.Diagram)
        {
            return;
        }
        var point = e.GetPosition(this);
        var node = NodeHit(point);
        var wire = WireHit(point);
        e.Handled = true;
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            pending = null;
            if (null != wire || null != node)
            {
                owner.Select(null != node ? node : null, null != node ? null : wire);
                owner.DeleteSelected();
            }
            return;
        }
        if (PinHit(point) is { } pin)
        {
            if (pending is { } first && first.IsOutput != pin.IsOutput)
            {
                var (from, to) = first.IsOutput ? (first, pin) : (pin, first);
                pending = null;
                owner.Connect(from.Node, from.Pin, to.Node, to.Pin);
            }
            else
            {
                pending = pin;
            }
            InvalidateVisual();
            return;
        }
        pending = null;
        owner.Select(node, null == node ? wire : null);
        if (null != node)
        {
            moving = node;
            grabbed = point;
            start = (node.X, node.Y);
            e.Pointer.Capture(this);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        pointer = e.GetPosition(this);
        if (null != moving)
        {
            moving.X = Math.Max(0, start.X + pointer.X - grabbed.X);
            moving.Y = Math.Max(0, start.Y + pointer.Y - grabbed.Y);
            InvalidateVisual();
        }
        else if (null != pending)
        {
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (moving is not { } node)
        {
            return;
        }
        moving = null;
        e.Pointer.Capture(null);
        var end = (X: Math.Round(node.X / 5) * 5, Y: Math.Round(node.Y / 5) * 5);
        (node.X, node.Y) = start;
        if (Math.Abs(end.X - start.X) + Math.Abs(end.Y - start.Y) > 4)
        {
            // Undo goes back to where it was. A place decides the order only between blocks that do not wait for each other.
            owner.Edit(() => (node.X, node.Y) = end);
        }
        InvalidateMeasure();
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        bool command = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        switch (e.Key)
        {
            case Key.Delete or Key.Back:
                owner.DeleteSelected();
                break;
            case Key.Z when command && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
            case Key.Y when command:
                owner.Redo();
                break;
            case Key.Z when command:
                owner.Undo();
                break;
            case Key.Escape:
                pending = null;
                owner.Select(null, null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    // Drawing -----------------------------------------------------------------------------------------------------

    private static FormattedText Text(string text, double size, Typeface face, IBrush brush) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, brush);

    /// <summary>Points along a wire: out to the right, over, and in from the left; one that goes back runs below.</summary>
    private List<Point> Curve(DiagramWire wire)
    {
        if (owner.Diagram!.Find(wire.From) is not { } from || owner.Diagram.Find(wire.To) is not { } to)
        {
            return [];
        }
        var a = PinAt(from, wire.FromPin, output: true);
        var b = PinAt(to, wire.ToPin, output: false);
        if (b.X >= a.X + 20)
        {
            double middle = (a.X + b.X) / 2;
            return [a, new Point(middle, a.Y), new Point(middle, b.Y), b];
        }
        double below = Math.Max(AreaOf(from).Bottom, AreaOf(to).Bottom) + 12;
        return [a, new Point(a.X + 14, a.Y), new Point(a.X + 14, below), new Point(b.X - 14, below), new Point(b.X - 14, b.Y), b];
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.White, new Rect(Bounds.Size));
        if (null == owner.Diagram)
        {
            return;
        }
        foreach (var wire in owner.Diagram.Wires)
        {
            var points = Curve(wire);
            string? value = owner.Diagram.Find(wire.From) is { } source ? owner.ValueOf(source, wire.FromPin) : null;
            bool selected = ReferenceEquals(wire, owner.SelectedWire);
            var pen = new Pen(selected ? Palette.Selection : "TRUE" == value ? On : Brushes.Gray, selected || "TRUE" == value ? 2.5 : 1.5);
            for (int i = 1; i < points.Count; ++i)
            {
                context.DrawLine(pen, points[i - 1], points[i]);
            }
            if (wire.Negated && points.Count > 0)
            {
                context.DrawEllipse(Brushes.White, new Pen(Brushes.Black, 1.5), points[^1] - new Vector(9, 0), 4, 4);
            }
        }
        foreach (var node in owner.Diagram.Nodes)
        {
            Draw(context, node);
        }
        if (pending is { } from)
        {
            var at = PinAt(from.Node, from.Pin, from.IsOutput);
            context.DrawLine(new Pen(Palette.Selection, 1.5, new DashStyle([4, 3], 0)), at, pointer);
            context.DrawEllipse(null, new Pen(Palette.Selection, 2), at, 8, 8);
        }
    }

    private void Draw(DrawingContext context, DiagramNode node)
    {
        var area = AreaOf(node);
        bool selected = ReferenceEquals(node, owner.SelectedNode);
        var outline = new Pen(selected ? Palette.Selection : owner.IsWrong(node) ? Brushes.Firebrick : Palette.BoxOutline, selected || owner.IsWrong(node) ? 2 : 1);
        var (inputs, outputs) = PinsOf(node);
        if (node.IsBlock)
        {
            context.DrawRectangle(Palette.Box, outline, area, 4, 4);
            context.FillRectangle(Palette.BoxHeader, new Rect(area.X + 1, area.Y + 1, area.Width - 2, Header - 4));
            var title = Text(node.Kind, 12, Bold, Brushes.Black);
            bool instance = null != owner.Controller && null != MicroDiagram.InstanceType(node, owner.Controller);
            context.DrawText(title, new Point(area.Center.X - title.Width / 2, area.Y + (instance ? 15 : 8)));
            if (instance)
            {
                var name = Text(node.Text, 11, Font, "?" == node.Text ? Brushes.Firebrick : Brushes.Black);
                context.DrawText(name, new Point(area.Center.X - name.Width / 2, area.Y + 2));
            }
        }
        else
        {
            context.DrawRectangle(Palette.Comment, outline, area, 12, 12);
            var name = Text(node.Text, 12, Font, "?" == node.Text ? Brushes.Firebrick : Brushes.Black);
            context.DrawText(name, new Point(area.Center.X - name.Width / 2, area.Center.Y - name.Height / 2));
        }
        if (node.Order > 0 && DiagramNode.Input != node.Kind)
        {
            var order = Text(node.Order.ToString(CultureInfo.InvariantCulture), 9, Font, Brushes.DimGray);
            context.DrawText(order, new Point(area.X + 4, area.Y - 12));
        }
        foreach (var (pin, output) in inputs.Select(p => (p, false)).Concat(outputs.Select(p => (p, true))))
        {
            var at = PinAt(node, pin.Name, output);
            if (node.IsBlock)
            {
                var name = Text(pin.Name, 11, Font, Brushes.DimGray);
                context.DrawText(name, new Point(output ? at.X - 9 - name.Width : at.X + 9, at.Y - name.Height / 2));
            }
            context.DrawEllipse(Brushes.White, new Pen(Brushes.DimGray, 1.2), at, PinRadius, PinRadius);
            if (output && owner.ValueOf(node, pin.Name) is { } value && !(DiagramNode.Input == node.Kind && value == node.Text))
            {
                var shown = Text(value, 10, Bold, "TRUE" == value ? Brushes.DarkGreen : Brushes.SteelBlue);
                context.DrawText(shown, new Point(at.X + 8, at.Y - 14));
            }
        }
    }
}
