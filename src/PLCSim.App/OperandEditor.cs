// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>
/// The box that opens over an operand when it is clicked: type a tag name or a number, or pick from the tags of
/// the kind the operand needs. A name that is not yet a tag is created with the data type chosen (the operand's
/// usual type to start), as Studio 5000's New Tag does. A new name written with an index (Bits[0]) creates an array
/// with the number of elements given.
/// </summary>
public sealed class OperandEditor
{
    private readonly Popup popup;
    private readonly TextBlock title = new() { FontWeight = FontWeight.SemiBold };
    private readonly AutoCompleteBox entry = new() { MinWidth = 260, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, MinimumPrefixLength = 0 };
    private readonly TextBlock createText = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox createType = new() { MinWidth = 100 };
    private readonly TextBlock lengthText = new() { Text = "elements", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox createLength = new() { Text = "10", Width = 56 };
    private readonly StackPanel createRow;
    private InstructionElement? element;
    private int index;
    private Func<IEnumerable<string>>? candidates;

    /// <summary>The data types a new tag can have.</summary>
    public static readonly string[] BuiltInTypeNames = ["BOOL", "DINT", "INT", "SINT", "REAL", "TIMER", "COUNTER", "CONTROL", "PID", "STRING", "ALARM_DIGITAL", "ALARM_ANALOG"];

    /// <summary>The data types a new tag in a project can have, then its user-defined ones and
    /// Add-On Instructions, and last the structures of structured text's timers, counters, and one-shots.</summary>
    public static List<string> TypeNames(Controller? controller) => null != controller?.Micro820
        ? [.. Core.Micro800.MicroTypes.All.Select(type => type.Name)]
        : [.. BuiltInTypeNames, .. controller?.UserTypes.All.Select(type => type.Name) ?? [],
            .. controller?.UserTypes.AddOns.Select(addOn => addOn.Name) ?? [], "FBD_TIMER", "FBD_COUNTER", "FBD_ONESHOT",
            "FBD_BIT_FIELD_DISTRIBUTE", "FBD_MASKED_MOVE"];

    /// <summary>Reads array dimensions such as 10 or 4,5: an empty list for no text, or null when they are not
    /// valid.</summary>
    public static int[]? ParseDimensions(string? text)
    {
        string t = (text ?? "").Trim();
        if (0 == t.Length)
        {
            return [];
        }
        var parts = t.Split(',');
        var dimensions = parts.Select(part => int.TryParse(part.Trim(), System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture, out int count) ? count : 0).ToArray();
        return parts.Length > 3 || dimensions.Any(count => count < 1) ? null : dimensions;
    }

    public OperandEditor(Control target)
    {
        var ok = new Button { Content = "OK", IsDefault = true };
        var cancel = new Button { Content = "Cancel" };
        ok.Click += (_, _) => Accept();
        cancel.Click += (_, _) => popup!.IsOpen = false;
        createRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { createText, createType, createLength, lengthText } };
        entry.TextChanged += (_, _) => UpdateCreateRow();
        entry.KeyDown += (_, e) =>
        {
            if (Key.Enter == e.Key)
            {
                Accept();
                e.Handled = true;
            }
            else if (Key.Escape == e.Key)
            {
                popup!.IsOpen = false;
                e.Handled = true;
            }
        };
        popup = new Popup
        {
            PlacementTarget = target,
            Placement = PlacementMode.Bottom,
            IsLightDismissEnabled = true,
            Child = new Border
            {
                Background = Brushes.White,
                BorderBrush = Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10),
                BoxShadow = BoxShadows.Parse("0 2 8 0 #40000000"),
                Child = new StackPanel
                {
                    Spacing = 6,
                    Children = { title, entry, createRow, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, ok } } },
                },
            },
        };
    }

    /// <summary>The popup, to be placed in the visual tree.</summary>
    public Popup Popup => popup;

    public Controller? Controller { get; set; }

    /// <summary>True when the operand being edited is a routine or label name, a number, or an expression, so a new
    /// name does not offer to create a tag.</summary>
    private bool namesNotTags;

    public Core.Program? Program { get; set; }

    /// <summary>Raised when an operand is entered: the instruction, the operand's index, the text, and the tag to
    /// create first (or null).</summary>
    public event Action<InstructionElement, int, string, NewTag?>? Entered;

    public void Open(InstructionElement instruction, int operandIndex, Rect area)
    {
        element = instruction;
        index = operandIndex;
        var definition = Controller?.FindInstruction(instruction.Mnemonic);
        string current = instruction.OperandTexts.ElementAtOrDefault(operandIndex) ?? "?";
        var texts = instruction.OperandTexts.Concat(Enumerable.Repeat("?", Math.Max(0, operandIndex + 1 - instruction.OperandTexts.Count))).ToList();
        var kind = definition?.OperandsFor(texts).ElementAtOrDefault(operandIndex) ?? OperandKind.Source;
        namesNotTags = kind is OperandKind.Routine or OperandKind.Label or OperandKind.Immediate or OperandKind.Expression
            or OperandKind.Choice or OperandKind.Mode or OperandKind.SystemName or OperandKind.OutputTag or OperandKind.TaskName;
        title.Text = $"{instruction.Mnemonic} operand {operandIndex + 1}: {(definition is Core.Micro800.MicroInstruction micro ? DescribeMicro(micro, operandIndex) : Describe(kind, definition, operandIndex))}";
        createType.ItemsSource = TypeNames(Controller);
        createType.SelectedItem = definition is Core.Micro800.MicroInstruction block ? block.TypeFor(operandIndex).Name : DefaultType(kind, definition);
        candidates = () => null == Controller?.Micro820 ? Candidates(kind, definition)
            : Candidates(kind, definition).Where(name => !name.Contains(':', StringComparison.Ordinal));
        entry.ItemsSource = candidates().ToList();
        entry.Text = "?" == current ? "" : current;
        UpdateCreateRow();
        popup.PlacementRect = area;
        popup.IsOpen = true;
        entry.Focus();
    }

    private void UpdateCreateRow()
    {
        string text = (entry.Text ?? "").Trim();
        bool create = IsNewTag(text);
        bool array = text.Contains('[', StringComparison.Ordinal);
        createRow.IsVisible = create;
        createLength.IsVisible = create && array;
        lengthText.IsVisible = create && array;
        createText.Text = create ? $"Create tag {BaseName(text)} as" : "";
    }

    /// <summary>The tag name an operand starts with (Bits for Bits[0]).</summary>
    private static string BaseName(string text)
    {
        int bracket = text.IndexOf('[', StringComparison.Ordinal);
        return bracket < 0 ? text : text[..bracket];
    }

    /// <summary>True when the text names a tag that does not exist yet: a name, or a name with an index for a new
    /// array (Bits[0]).</summary>
    private bool IsNewTag(string text)
    {
        string name = BaseName(text);
        if (name.Length != text.Length && !System.Text.RegularExpressions.Regex.IsMatch(text[name.Length..], @"^\[\d+(,\d+){0,2}\]$"))
        {
            return false;
        }
        if (null != Controller?.Micro820 && text.ToUpperInvariant() is "TRUE" or "FALSE")
        {
            return false;
        }
        return !namesNotTags && null != Controller && null == Program?.AddOn && null == Program?.Block && Tag.IsValidName(name) && !Operand.TryParseNumber(name, out _, out _)
            && null == Controller.Tags.Find(name) && null == Program?.Tags.Find(name)
            && null == Controller.Tags.FindAlias(name) && null == Program?.Tags.FindAlias(name);
    }

    private void Accept()
    {
        if (null == element)
        {
            return;
        }
        string text = (entry.Text ?? "").Trim();
        NewTag? create = null;
        if (IsNewTag(text))
        {
            int[] dimensions = [];
            if (text.Contains('[', StringComparison.Ordinal))
            {
                int indexes = text.Count(c => ',' == c) + 1;
                if (ParseDimensions(createLength.Text) is not { } entered || entered.Length != indexes)
                {
                    createText.Text = 1 == indexes ? "The number of elements must be 1 or more." : $"Give {indexes} dimensions, such as {string.Join(',', Enumerable.Repeat("4", indexes))}.";
                    return;
                }
                dimensions = entered;
            }
            create = new NewTag(BaseName(text), Controller!.UserTypes.Find((string)createType.SelectedItem!)!, dimensions);
        }
        popup.IsOpen = false;
        Entered?.Invoke(element, index, text, create);
    }

    private static string DescribeMicro(Core.Micro800.MicroInstruction block, int index)
    {
        string label = 0 == block.LabelFor(index).Length ? "" : block.LabelFor(index) + ", ";
        string type = block.TypeFor(index).Name;
        if (block.IsOptional(index))
        {
            return $"{label}an output: a {type} variable for it, or empty for none";
        }
        return label + (block.Operands[index] switch
        {
            OperandKind.Structure => $"a {type} instance: a variable that holds this block's state",
            OperandKind.Bit => "a BOOL variable",
            OperandKind.BitSource => "a BOOL variable, TRUE, or FALSE",
            _ when "TIME" == type => "a time such as T#3s or T#500ms, or a TIME variable",
            OperandKind.Destination => $"a variable for the result (a {type}, or the type of the inputs)",
            _ when "STRING" == type => "characters in single quotes, such as 'Ready', or a STRING variable",
            OperandKind.CopySource or OperandKind.CopyTarget => "a variable, an array element, or a whole array by its name",
            OperandKind.AnyTag => $"a {type} variable",
            _ when "REAL" == type => "a number such as 2.5, or a REAL variable",
            _ => "a number or a variable",
        });
    }

    private static string Describe(OperandKind kind, Instruction? definition, int index) => kind switch
    {
        OperandKind.Bit => "a BOOL tag or a bit",
        OperandKind.Structure => definition is Res ? "a TIMER, COUNTER, or CONTROL tag" : $"a {definition?.StructureType?.Name} tag",
        OperandKind.Source => "a number or a numeric tag",
        OperandKind.Destination => "a numeric tag",
        OperandKind.Integer => "an integer or a SINT, INT, or DINT tag",
        OperandKind.Expression => "an expression, such as (Speed * 2) + Offset",
        OperandKind.Routine => "the name of a routine in this program",
        OperandKind.Label => "a label name (letters, numbers, and underscores)",
        OperandKind.Parameter => "a number, or a BOOL, numeric, or structure tag to pass",
        OperandKind.ParameterTag => "a BOOL, numeric, or structure tag to receive a value",
        OperandKind.IntegerTag => "a SINT, INT, or DINT tag",
        OperandKind.Array => "the first element of a DINT array, such as Bits[0]",
        OperandKind.AnyTag => "a tag, array element, or member",
        OperandKind.AnyArray => "the first element of an array, such as Queue[0]",
        OperandKind.ArrayTag => "an array tag, such as Values",
        OperandKind.Mode => "ALL, INC, or the number of elements for each scan",
        OperandKind.SystemName => index switch { 0 => "a class name", 1 => "an instance name", _ => "an attribute name" },
        OperandKind.String => "a STRING tag",
        OperandKind.OutputTag => "a module's output tag, such as Local:1:O",
        OperandKind.SourceOrString => "a number, a numeric tag, or a STRING tag",
        OperandKind.TaskName => "the name of an event task",
        OperandKind.BitSource => "a BOOL tag, 0, or 1",
        OperandKind.Reference => "a tag of the parameter's type (an array without an index)",
        OperandKind.Choice => "one of " + string.Join(", ", definition?.Choices(index) ?? []),
        _ => "a number",
    };

    private static string DefaultType(OperandKind kind, Instruction? definition) => kind switch
    {
        OperandKind.Bit or OperandKind.BitSource => "BOOL",
        OperandKind.String => "STRING",
        OperandKind.Structure => definition?.StructureType?.Name ?? "TIMER",
        OperandKind.Source when definition is Trunc => "REAL",
        _ => "DINT",
    };

    /// <summary>The tags (and members and bits worth listing) that fit an operand of this kind.</summary>
    private IEnumerable<string> Candidates(OperandKind kind, Instruction? definition)
    {
        if (null == Controller || OperandKind.Immediate == kind)
        {
            yield break;
        }
        if (OperandKind.Choice == kind)
        {
            foreach (string choice in definition?.Choices(index) ?? [])
            {
                yield return choice;
            }
            yield break;
        }
        if (OperandKind.TaskName == kind)
        {
            foreach (var task in Controller.Tasks.Where(task => TaskKind.Event == task.Kind))
            {
                yield return task.Name;
            }
            yield break;
        }
        if (OperandKind.BitSource == kind)
        {
            kind = OperandKind.Bit;
        }
        // An Add-On Instruction's logic can use only its own tags and the status flags.
        var shared = null == Program ? Controller.Tags : Controller.VisibleTo(Program);
        if (OperandKind.Reference == kind)
        {
            foreach (string name in (Program?.Tags.Tags ?? []).Concat(shared.Tags).Select(tag => tag.Name).Concat(Program?.Tags.Aliases.Keys ?? []).Concat(shared.Aliases.Keys))
            {
                yield return name;
            }
            yield break;
        }
        if (OperandKind.OutputTag == kind)
        {
            foreach (var module in Controller.Modules.Where(module => null != module.OutputTag))
            {
                yield return module.OutputTag!.Name;
            }
            yield break;
        }
        if (OperandKind.Mode == kind || OperandKind.SystemName == kind)
        {
            var names = OperandKind.Mode == kind ? ArrayLoop.ModeWords
                : (definition as SystemValue)?.Names(index, element!.OperandTexts, Controller) ?? [];
            foreach (string name in names)
            {
                yield return name;
            }
            yield break;
        }
        if (OperandKind.Routine == kind)
        {
            foreach (var routine in Program?.Routines ?? [])
            {
                yield return routine.Name;
            }
            yield break;
        }
        if (OperandKind.Label == kind)
        {
            var labels = (Program?.Routines ?? []).SelectMany(r => r.Rungs).SelectMany(rung => rung.Instructions)
                .Where(e => "LBL" == e.Mnemonic && 1 == e.OperandTexts.Count && "?" != e.OperandTexts[0])
                .Select(e => e.OperandTexts[0]).Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (string label in labels)
            {
                yield return label;
            }
            yield break;
        }
        // Alias tags whose target fits the operand.
        var aliasNames = (Program?.Tags.Aliases.Keys ?? []).Concat(shared.Aliases.Keys).ToList();
        foreach (string alias in aliasNames)
        {
            DataRef target;
            try
            {
                target = Operand.Parse(alias).Resolve(Program?.Tags, Controller.Tags);
            }
            catch (OperandException)
            {
                continue;
            }
            bool fits = kind switch
            {
                OperandKind.Bit => target.IsBoolean,
                OperandKind.Structure => target.Type is StructType && (target.Type == definition?.StructureType
                    || (definition is Res && Res.Resets(target.Type))),
                OperandKind.Array or OperandKind.AnyArray or OperandKind.ArrayTag => false,
                OperandKind.AnyTag => !target.IsBit,
                OperandKind.CopySource or OperandKind.CopyTarget => target.IsString || target.Type is AtomicType,
                OperandKind.String => target.IsString,
                OperandKind.SourceOrString => target.IsString || (target.Type is AtomicType && !target.IsBoolean),
                OperandKind.Integer or OperandKind.IntegerTag => target.Type is AtomicType { IsInteger: true } && !target.IsBoolean,
                _ => target.Type is AtomicType && !target.IsBoolean,
            };
            if (fits)
            {
                yield return alias;
            }
        }
        var tags = (Program?.Tags.Tags ?? []).Concat(shared.Tags);
        foreach (var tag in tags)
        {
            if (tag.IsArray)
            {
                if (OperandKind.ArrayTag == kind || (kind is OperandKind.CopySource or OperandKind.CopyTarget && (tag.Type is AtomicType || tag.Ref.IsString)))
                {
                    yield return tag.Name;
                }
                else if ((OperandKind.Array == kind && tag.Type == AtomicType.Dint) || OperandKind.AnyTag == kind
                    || (OperandKind.AnyArray == kind && tag.Type != AtomicType.Bool))
                {
                    yield return $"{tag.Name}[{string.Join(',', tag.Dimensions.Select(_ => "0"))}]";
                }
                continue;
            }
            if (OperandKind.Array == kind || OperandKind.AnyArray == kind || OperandKind.ArrayTag == kind)
            {
                continue;
            }
            if (OperandKind.AnyTag == kind || (kind is OperandKind.CopySource or OperandKind.CopyTarget && (tag.Type is AtomicType || tag.Ref.IsString)))
            {
                yield return tag.Name;
                continue;
            }
            var place = tag.Ref;
            if (tag.Type is StructType { IsUserDefined: true, StringSize: 0 })
            {
                foreach (string member in Members(tag.Name, place, kind, definition, 0))
                {
                    yield return member;
                }
                continue;
            }
            switch (kind)
            {
                case OperandKind.Bit:
                    if (place.IsBoolean)
                    {
                        yield return tag.Name;
                    }
                    else if (tag.Type is StructType structure)
                    {
                        foreach (var member in structure.Members.Where(m => !m.Hidden))
                        {
                            if (ReferenceEquals(member.Type, AtomicType.Bool))
                            {
                                yield return $"{tag.Name}.{member.Name}";
                            }
                            else if (member.Type is AtomicType { Bits: > 0 } bits && tag.Name.Contains(':', StringComparison.Ordinal))
                            {
                                // Module data words: list each point (Local:1:I.Data.0).
                                for (int bit = 0; bit < Math.Min(bits.Bits, 16); ++bit)
                                {
                                    yield return $"{tag.Name}.{member.Name}.{bit}";
                                }
                            }
                        }
                    }
                    break;
                case OperandKind.String:
                    if (place.IsString)
                    {
                        yield return tag.Name;
                    }
                    break;
                case OperandKind.SourceOrString when place.IsString:
                    yield return tag.Name;
                    break;
                case OperandKind.Structure:
                    if (tag.Type == definition?.StructureType || (definition is Res && Res.Resets(tag.Type)))
                    {
                        yield return tag.Name;
                    }
                    break;
                case OperandKind.Integer or OperandKind.IntegerTag:
                    if (tag.Type is AtomicType { IsInteger: true } && !place.IsBoolean)
                    {
                        yield return tag.Name;
                    }
                    break;
                default:
                    if ((tag.Type is AtomicType && !place.IsBoolean) || (place.IsString && definition is Core.Micro800.MicroInstruction))
                    {
                        yield return tag.Name;
                    }
                    else if (tag.Type is StructType s && (s == StructType.Timer || s == StructType.Counter))
                    {
                        yield return $"{tag.Name}.PRE";
                        yield return $"{tag.Name}.ACC";
                    }
                    break;
            }
        }
    }

    /// <summary>The members of a structure of a user-defined type, and of structures in it, that fit an operand.</summary>
    private static IEnumerable<string> Members(string name, DataRef place, OperandKind kind, Instruction? definition, int depth)
    {
        foreach (var member in ((StructType)place.Type).Members.Where(m => !m.Hidden && 0 == m.Length))
        {
            string path = $"{name}.{member.Name}";
            var part = place.Member(member);
            bool fits = kind switch
            {
                OperandKind.Bit => part.IsBoolean,
                OperandKind.Structure => part.Type is StructType type && (type == definition?.StructureType || (definition is Res && Res.Resets(type))),
                OperandKind.String => part.IsString,
                OperandKind.SourceOrString => part.IsString || (part.Type is AtomicType && !part.IsBoolean),
                OperandKind.Integer or OperandKind.IntegerTag => part.Type is AtomicType { IsInteger: true } && !part.IsBoolean,
                _ => part.Type is AtomicType && !part.IsBoolean,
            };
            if (fits)
            {
                yield return path;
            }
            else if (!part.IsBit && part.Type is StructType { StringSize: 0 } inner && depth < 4)
            {
                if (inner.IsUserDefined)
                {
                    foreach (string deeper in Members(path, part, kind, definition, depth + 1))
                    {
                        yield return deeper;
                    }
                }
                else if (OperandKind.Bit == kind)
                {
                    foreach (var bit in inner.Members.Where(m => !m.Hidden && ReferenceEquals(m.Type, AtomicType.Bool)))
                    {
                        yield return $"{path}.{bit.Name}";
                    }
                }
            }
        }
    }
}

/// <summary>A tag to create when an operand is entered: its name, data type, and array dimensions (none for a single
/// value).</summary>
public sealed record NewTag(string Name, DataType Type, IReadOnlyList<int> Dimensions);
