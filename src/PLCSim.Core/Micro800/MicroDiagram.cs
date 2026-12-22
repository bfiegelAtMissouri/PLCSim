// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Xml.Linq;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.StructuredText;

namespace PLCSim.Core.Micro800;

/// <summary>An input or output of a block in a diagram. A type of null takes the type of what is connected.</summary>
public sealed record DiagramPin(string Name, DataType? Type);

/// <summary>Something in a function block diagram: a variable or value read (Input), a variable written (Output), or a
/// block.</summary>
public sealed class DiagramNode(int id, string kind, double x, double y)
{
    public const string Input = "Input";
    public const string Output = "Output";

    public int Id { get; } = id;

    /// <summary>Input, Output, or the block's mnemonic (TON, ADD, AND, or a user-defined block's name).</summary>
    public string Kind { get; } = kind;

    /// <summary>The variable or value of an Input or Output, or the instance of a function block.</summary>
    public string Text { get; set; } = "?";

    public double X { get; set; } = x;

    public double Y { get; set; } = y;

    /// <summary>The number of inputs of a block that takes more than two (AND, OR, ADD, MUL).</summary>
    public int InputCount { get; set; } = 2;

    /// <summary>When the node works in a cycle, from 1, after the diagram has been checked; 0 when nothing uses it.</summary>
    public int Order { get; internal set; }

    public bool IsBlock => Kind is not (Input or Output);
}

/// <summary>A wire from a node's output to another's input. A negated one gives the opposite of a BOOL.</summary>
public sealed record DiagramWire(int From, string FromPin, int To, string ToPin, bool Negated = false);

/// <summary>
/// A function block diagram. It runs as the structured text it stands for: each function block instance and each Output is a
/// statement, and the functions and operators before it are its expression. A statement comes after the ones whose results it
/// uses; where that leaves a choice, or in a loop through function blocks, the upper one comes first, then the one to the
/// left. 2080-RM001 does not give CCW's order (GAPS.md).
/// </summary>
public sealed class MicroDiagram
{
    private readonly List<DiagramNode> nodes = [];
    private readonly List<DiagramWire> wires = [];

    public IReadOnlyList<DiagramNode> Nodes => nodes;

    public IReadOnlyList<DiagramWire> Wires => wires;

    /// <summary>The operators on BOOL values, which ladder does with contacts.</summary>
    private static readonly HashSet<string> Logic = ["AND", "OR", "XOR", "NOT"];

    /// <summary>The operators that structured text writes between values, by mnemonic.</summary>
    private static readonly Dictionary<string, string> Between = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AND"] = "AND", ["OR"] = "OR", ["XOR"] = "XOR", ["ADD"] = "+", ["SUB"] = "-", ["MUL"] = "*", ["DIV"] = "/",
        ["EQ"] = "=", ["NE"] = "<>", ["LT"] = "<", ["LE"] = "<=", ["GT"] = ">", ["GE"] = ">=",
    };

    /// <summary>True for a block that can have more than two inputs (2080-RM001).</summary>
    public static bool TakesMore(string kind) => kind.ToUpperInvariant() is "AND" or "OR" or "ADD" or "MUL";

    // Editing -----------------------------------------------------------------------------------------------------

    public DiagramNode Add(string kind, double x, double y)
    {
        var node = new DiagramNode(1 + nodes.Select(n => n.Id).DefaultIfEmpty(0).Max(), kind, x, y);
        nodes.Add(node);
        return node;
    }

    public DiagramNode? Find(int id) => nodes.FirstOrDefault(node => node.Id == id);

    public void Remove(DiagramNode node)
    {
        nodes.Remove(node);
        wires.RemoveAll(wire => wire.From == node.Id || wire.To == node.Id);
    }

    /// <summary>Connects an output to an input. An input has one wire, so another one to it goes.</summary>
    public DiagramWire Connect(int from, string fromPin, int to, string toPin, bool negated = false)
    {
        wires.RemoveAll(wire => wire.To == to && wire.ToPin == toPin);
        var added = new DiagramWire(from, fromPin, to, toPin, negated);
        wires.Add(added);
        return added;
    }

    public void Remove(DiagramWire wire) => wires.Remove(wire);

    /// <summary>Turns a wire's negation on or off.</summary>
    public void Negate(DiagramWire wire) => wires[wires.IndexOf(wire)] = wire with { Negated = !wire.Negated };

    /// <summary>Removes the wires to inputs a node no longer has.</summary>
    public void SetInputCount(DiagramNode node, int count)
    {
        node.InputCount = Math.Clamp(count, 2, 8);
        wires.RemoveAll(wire => wire.To == node.Id && wire.ToPin.StartsWith('i') && int.TryParse(wire.ToPin[1..], out int pin) && pin > node.InputCount);
    }

    // Pins --------------------------------------------------------------------------------------------------------

    /// <summary>A node's inputs and outputs, or null for a block the controller does not have.</summary>
    public static (IReadOnlyList<DiagramPin> Inputs, IReadOnlyList<DiagramPin> Outputs)? Pins(DiagramNode node, Controller controller)
    {
        IReadOnlyList<DiagramPin> Several(DataType? type) => [.. Enumerable.Range(1, node.InputCount).Select(i => new DiagramPin($"i{i}", type))];
        switch (node.Kind.ToUpperInvariant())
        {
            case "INPUT":
                return ([], [new DiagramPin("", null)]);
            case "OUTPUT":
                return ([new DiagramPin("", null)], []);
            case "NOT":
                return ([new DiagramPin("i1", AtomicType.Bool)], [new DiagramPin("o1", AtomicType.Bool)]);
            case "AND" or "OR":
                return (Several(AtomicType.Bool), [new DiagramPin("o1", AtomicType.Bool)]);
            case "XOR":
                return ([new DiagramPin("i1", AtomicType.Bool), new DiagramPin("i2", AtomicType.Bool)], [new DiagramPin("o1", AtomicType.Bool)]);
        }
        switch (controller.FindInstruction(node.Kind))
        {
            case MicroFunction function:
                DiagramPin Pin(int i) => new(function.OperandLabels[i], function.TakesAnyType(i) ? null : function.VariableType(i));
                int last = function.OperandLabels.Length - 1;
                return (TakesMore(node.Kind) ? Several(null) : [.. Enumerable.Range(0, last).Select(Pin)], [Pin(last)]);
            case MicroNamedFunction named:
                return ([.. named.Inputs.Select(input => new DiagramPin(input.Name, input.Type))], [new DiagramPin("", named.Result)]);
            case MicroCompare:
                return ([new DiagramPin("i1", null), new DiagramPin("i2", null)], [new DiagramPin("o1", AtomicType.Bool)]);
            case MicroConvert convert:
                return ([new DiagramPin("i1", null)], [new DiagramPin("o1", convert.To)]);
            case UserBlockInstruction user:
                return ([.. user.Inputs.Select(m => new DiagramPin(m.Name, m.Type))],
                    [.. user.Definition.Members.Where(m => MicroUsage.Output == m.Usage).Select(m => new DiagramPin(m.Name, m.Type))]);
            case MicroInstruction { StructureType: { } type } block:
                bool enabled = block.OperandLabels.Length > 1 && type.Members[0].Name == block.OperandLabels[1];
                var inputs = block.OperandLabels.Skip(1).Prepend(enabled ? "" : type.Members[0].Name).Where(name => name.Length > 0).ToList();
                return ([.. inputs.Select(name => new DiagramPin(name, type.Find(name)?.Type))],
                    [.. type.Members.Where(m => !m.Hidden && !inputs.Contains(m.Name) && m.Type is AtomicType).Select(m => new DiagramPin(m.Name, m.Type))]);
            default:
                return null;
        }
    }

    /// <summary>The type of a node's instances when it is a function block, or null.</summary>
    public static StructType? InstanceType(DiagramNode node, Controller controller) =>
        node.IsBlock && !Logic.Contains(node.Kind.ToUpperInvariant()) ? (controller.FindInstruction(node.Kind) as MicroInstruction)?.StructureType : null;

    // Text --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// The structured text a diagram stands for, a statement on each line, and the node each line comes from. What is wrong
    /// with the diagram itself is added to the errors, with the node; the text's own errors show when it is compiled.
    /// </summary>
    public string ToText(Controller controller, List<(DiagramNode Node, string Message)> errors, out List<DiagramNode> lines)
    {
        foreach (var node in nodes)
        {
            node.Order = 0;
        }
        var pins = nodes.ToDictionary(node => node, node => Pins(node, controller));
        var text = new List<string>();
        var order = new List<DiagramNode>();
        int next = 0;

        bool IsStatement(DiagramNode node) => DiagramNode.Output == node.Kind || null != InstanceType(node, controller);

        // The function blocks whose results an input of a node uses.
        IEnumerable<DiagramNode> Before(DiagramNode node, HashSet<DiagramNode> path) => wires.Where(wire => wire.To == node.Id).Select(wire => Find(wire.From)!)
            .SelectMany(source => IsStatement(source) ? [source] : path.Add(source) ? Before(source, path) : []);

        var waiting = nodes.Where(IsStatement).OrderBy(node => node.Y).ThenBy(node => node.X).ToList();
        while (waiting.Count > 0)
        {
            // The first one that waits for no other; in a loop, the first one.
            var now = waiting.FirstOrDefault(node => !Before(node, []).Any(used => used != node && waiting.Contains(used))) ?? waiting[0];
            waiting.Remove(now);
            string? statement = Statement(now);
            now.Order = ++next;
            if (null != statement)
            {
                text.Add(statement);
                order.Add(now);
            }
        }
        lines = order;
        return string.Join('\n', text);

        string? Statement(DiagramNode node)
        {
            if (pins[node] is not { } shape)
            {
                errors.Add((node, $"There is no block named {node.Kind}."));
                return null;
            }
            if ("?" == node.Text || 0 == node.Text.Trim().Length)
            {
                errors.Add((node, DiagramNode.Output == node.Kind ? "An output has no variable." : $"A {node.Kind} has no instance: give it a name."));
                return null;
            }
            var values = shape.Inputs.Select(pin => Value(node, pin.Name, node.Text, [])).ToList();
            return values.Contains(null) ? null
                : DiagramNode.Output == node.Kind ? $"{node.Text} := {Bare(values[0]!)};" : $"{node.Text}({string.Join(", ", values.Select(v => Bare(v!)))});";
        }

        // What comes to an input, or null after an error. An input of a function block with no wire keeps its value.
        string? Value(DiagramNode node, string pin, string? instance, List<DiagramNode> path)
        {
            if (wires.FirstOrDefault(wire => wire.To == node.Id && wire.ToPin == pin) is not { } wire)
            {
                if (null != instance && null != InstanceType(node, controller)?.Find(pin))
                {
                    return $"{instance}.{pin}";
                }
                errors.Add((node, node.IsBlock ? $"The input {pin} of a {node.Kind} has no wire." : $"Nothing is connected to the output {node.Text}."));
                return null;
            }
            string? value = Result(Find(wire.From)!, wire.FromPin, path);
            return null != value && wire.Negated ? $"(NOT {value})" : value;
        }

        string? Result(DiagramNode node, string pin, List<DiagramNode> path)
        {
            if (DiagramNode.Input == node.Kind)
            {
                node.Order = 0 == node.Order ? ++next : node.Order;
                if ("?" != node.Text)
                {
                    return node.Text;
                }
                errors.Add((node, "An input has no variable or value."));
                return null;
            }
            if (IsStatement(node))
            {
                return $"{node.Text}.{pin}";
            }
            if (path.Contains(node))
            {
                errors.Add((node, $"The {node.Kind} is part of a loop that has no function block in it, so it would wait for itself."));
                return null;
            }
            if (pins[node] is not { } shape)
            {
                errors.Add((node, $"There is no block named {node.Kind}."));
                return null;
            }
            var values = shape.Inputs.Select(input => Value(node, input.Name, null, [.. path, node])).ToList();
            node.Order = 0 == node.Order ? ++next : node.Order;
            string kind = node.Kind.ToUpperInvariant();
            return values.Contains(null) ? null
                : "NOT" == kind ? $"(NOT {values[0]})"
                : "MOVE" == kind ? values[0]
                : "NEG" == kind ? $"(-{values[0]})"
                : Between.TryGetValue(kind, out string? op) ? "(" + string.Join($" {op} ", values) + ")"
                : $"{node.Kind}({string.Join(", ", values.Select(v => Bare(v!)))})";
        }
    }

    /// <summary>An expression without the parentheses around all of it.</summary>
    private static string Bare(string text)
    {
        if (!text.StartsWith('(') || !text.EndsWith(')'))
        {
            return text;
        }
        int depth = 0;
        bool quoted = false;
        for (int i = 0; i < text.Length; ++i)
        {
            quoted ^= '\'' == text[i];
            depth += quoted ? 0 : '(' == text[i] ? 1 : ')' == text[i] ? -1 : 0;
            if (0 == depth && i < text.Length - 1)
            {
                return text;
            }
        }
        return text[1..^1];
    }

    /// <summary>The expression of one output of a block, to show its value while the controller runs; null when working it out
    /// could change something, or it has an error.</summary>
    public string? Expression(DiagramNode node, string pin, Controller controller)
    {
        if (null != InstanceType(node, controller))
        {
            return "?" == node.Text ? null : $"{node.Text}.{pin}";
        }
        bool Repeats(DiagramNode n, HashSet<DiagramNode> path) => path.Add(n) && n.Kind.ToUpperInvariant() is not ("RAND" or "TND" or "STIS" or "UID" or "UIE")
            && null == controller.UserTypes.FindBlock(n.Kind)
            && wires.Where(wire => wire.To == n.Id).Select(wire => Find(wire.From)!).Where(source => null == InstanceType(source, controller)).All(source => Repeats(source, [.. path]));
        if (DiagramNode.Output == node.Kind || !Repeats(node, []))
        {
            return null;
        }
        // The value on the wire that a watched output would have.
        var probe = new MicroDiagram();
        probe.nodes.AddRange(nodes.Select(n => new DiagramNode(n.Id, n.Kind, n.X, n.Y) { Text = n.Text, InputCount = n.InputCount }));
        probe.wires.AddRange(wires);
        foreach (var other in probe.nodes.Where(n => DiagramNode.Output == n.Kind).ToList())
        {
            probe.Remove(other);
        }
        var watched = probe.Add(DiagramNode.Output, 0, 0);
        watched.Text = "Watched";
        probe.Connect(node.Id, pin, watched.Id, "");
        string text = probe.ToText(controller, [], out var lines);
        int at = lines.IndexOf(watched);
        return at < 0 ? null : text.Split('\n')[at]["Watched := ".Length..^1];
    }

    /// <summary>What shows the value of one output of a block as the controller runs, or null when there is none to show.</summary>
    public Func<string?>? Watch(DiagramNode node, string pin, Program program, Controller controller) =>
        Expression(node, pin, controller) is { } expression ? MicroText.Watch(expression, program, controller) : null;

    /// <summary>The errors of a diagram by the order number its nodes show, or by 0 for a node nothing uses. Without errors it
    /// is ready to run.</summary>
    internal ICompiledText? Compile(Program program, Controller controller, List<(int Line, string Message)> errors, out string source)
    {
        var wrong = new List<(DiagramNode Node, string Message)>();
        source = ToText(controller, wrong, out var lines);
        errors.AddRange(wrong.Select(error => (error.Node.Order, error.Message)));
        var mistakes = new List<(int Line, string Message)>();
        var compiled = MicroText.Compile(source, program, controller, mistakes);
        errors.AddRange(mistakes.Select(mistake => (lines.ElementAtOrDefault(mistake.Line - 1)?.Order ?? 0, mistake.Message)));
        return 0 == wrong.Count ? compiled : null;
    }

    // Files -------------------------------------------------------------------------------------------------------

    public XElement ToXml() => new("FBDContent",
        nodes.Select(node => new XElement("Node", new XAttribute("Id", node.Id), new XAttribute("Kind", node.Kind), new XAttribute("Text", node.Text),
            new XAttribute("X", node.X.ToString("0", CultureInfo.InvariantCulture)), new XAttribute("Y", node.Y.ToString("0", CultureInfo.InvariantCulture)),
            2 == node.InputCount ? null : new XAttribute("Inputs", node.InputCount))),
        wires.Select(wire => new XElement("Wire", new XAttribute("From", wire.From), new XAttribute("FromPin", wire.FromPin), new XAttribute("To", wire.To),
            new XAttribute("ToPin", wire.ToPin), wire.Negated ? new XAttribute("Negated", "true") : null)));

    public static MicroDiagram FromXml(XElement? element)
    {
        var diagram = new MicroDiagram();
        foreach (var node in element?.Elements("Node") ?? [])
        {
            diagram.nodes.Add(new DiagramNode((int)node.Attribute("Id")!, (string)node.Attribute("Kind")!, (double)node.Attribute("X")!, (double)node.Attribute("Y")!)
            {
                Text = (string?)node.Attribute("Text") ?? "?",
                InputCount = Math.Clamp((int?)node.Attribute("Inputs") ?? 2, 2, 8),
            });
        }
        foreach (var wire in element?.Elements("Wire") ?? [])
        {
            var (from, to) = ((int)wire.Attribute("From")!, (int)wire.Attribute("To")!);
            if (null != diagram.Find(from) && null != diagram.Find(to))
            {
                diagram.wires.Add(new DiagramWire(from, (string?)wire.Attribute("FromPin") ?? "", to, (string?)wire.Attribute("ToPin") ?? "", "true" == (string?)wire.Attribute("Negated")));
            }
        }
        return diagram;
    }

    /// <summary>Makes this diagram the same as another, to undo an edit.</summary>
    public void CopyFrom(MicroDiagram other)
    {
        nodes.Clear();
        nodes.AddRange(other.nodes);
        wires.Clear();
        wires.AddRange(other.wires);
    }

    // Variables ---------------------------------------------------------------------------------------------------

    /// <summary>The type a new variable for a node would need: a block's instance type, or the type of the pin or variable at the
    /// other end of its wire. Null when nothing says.</summary>
    public DataType? TypeFor(DiagramNode node, Controller controller, Program program)
    {
        if (node.IsBlock)
        {
            return InstanceType(node, controller);
        }
        var wire = wires.FirstOrDefault(w => DiagramNode.Output == node.Kind ? w.To == node.Id : w.From == node.Id);
        if (null == wire)
        {
            return null;
        }
        if (wire.Negated)
        {
            return AtomicType.Bool;
        }
        var (otherId, otherPin) = DiagramNode.Output == node.Kind ? (wire.From, wire.FromPin) : (wire.To, wire.ToPin);
        var other = Find(otherId)!;
        var shape = Pins(other, controller);
        var pin = (DiagramNode.Output == node.Kind ? shape?.Outputs : shape?.Inputs)?.FirstOrDefault(p => p.Name == otherPin);
        if (pin?.Type is { } type)
        {
            return type;
        }
        // The type of another value at the same block.
        foreach (var beside in wires.Where(w => w.To == other.Id && w != wire).Select(w => Find(w.From)!).Append(other).Where(n => DiagramNode.Input == n.Kind || DiagramNode.Output == n.Kind))
        {
            if (MicroText.TypeOf(beside.Text, program, controller) is { } known)
            {
                return known;
            }
        }
        return null;
    }
}
