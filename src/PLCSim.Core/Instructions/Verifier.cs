// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>Checks instructions and their operands before a routine runs, as Studio 5000 verifies a routine.</summary>
internal static class Verifier
{
    public static string? Check(InstructionElement element, Program owner, Controller device, bool inStructuredText = false)
    {
        var controller = device.VisibleTo(owner);
        var program = owner.Tags;
        var definition = device.FindInstruction(element.Mnemonic);
        if (null != owner.AddOn && AddOnInstruction.Unavailable.Contains(element.Mnemonic))
        {
            return $"{element.Mnemonic} cannot be used in an Add-On Instruction.";
        }
        if (null == definition)
        {
            return $"{element.Mnemonic} is not an instruction PLCSim knows yet.";
        }
        if (definition.IsStructuredTextOnly && !inStructuredText)
        {
            return $"{element.Mnemonic} is an instruction for structured text, not for ladder.";
        }
        if (definition is Jsr && Jsr.InputCount(element.OperandTexts) < 0)
        {
            return element.OperandTexts.Count < 2
                ? "JSR takes a routine name and the number of input parameters, as in JSR(Routine,0)."
                : $"JSR's second operand is the number of input parameters, 0 to {element.OperandTexts.Count - 2}.";
        }
        if (definition.CheckForm(element.OperandTexts.Count, inStructuredText) is { } form)
        {
            return form;
        }
        var kinds = definition.OperandsFor(element.OperandTexts);
        if (element.OperandTexts.Count != kinds.Length)
        {
            return $"{element.Mnemonic} takes {kinds.Length} operand{(1 == kinds.Length ? "" : "s")}, not {element.OperandTexts.Count}.";
        }
        var operands = new Operand[kinds.Length];
        for (int i = 0; i < kinds.Length; ++i)
        {
            string text = element.OperandTexts[i];
            if (null != device.Micro820)
            {
                // A Micro800 program writes BOOL values as TRUE and FALSE.
                text = text.Trim().ToUpperInvariant() switch { "TRUE" => "1", "FALSE" => "0", _ => text };
            }
            if ("?" == text.Trim() && definition.IsOptional(i))
            {
                operands[i] = Operand.Parse("0");
                continue;
            }
            // A pseudo-operand not yet entered (a new timer's preset) counts as 0, as the structure's member is.
            if (OperandKind.Immediate == kinds[i] && "?" == text.Trim() && definition.AllPseudoOperands.Any(set => set.Members.Any(m => m.Operand == i)))
            {
                operands[i] = Operand.Parse("0");
                continue;
            }
            if (OperandKind.Routine == kinds[i] || OperandKind.Label == kinds[i])
            {
                string? nameError = OperandKind.Routine == kinds[i] ? CheckRoutine(owner, text) : CheckLabel(text);
                if (null != nameError)
                {
                    return $"{element.Mnemonic} operand {i + 1} ({text}): {nameError}";
                }
                operands[i] = Operand.Parse("0");
                continue;
            }
            if (OperandKind.TaskName == kinds[i])
            {
                if (!device.Tasks.Any(task => string.Equals(task.Name, text.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    return $"{element.Mnemonic} operand {i + 1} ({text}): there is no task of that name";
                }
                operands[i] = Operand.Parse("0");
                continue;
            }
            if (OperandKind.Reference == kinds[i])
            {
                string? wrong;
                try
                {
                    operands[i] = Reference(text, program, controller, out var place, out var dimensions, out bool isWholeArray);
                    wrong = ((AddOnInstruction)definition).CheckReference(i, place, dimensions, isWholeArray);
                }
                catch (OperandException exception)
                {
                    wrong = exception.Message;
                }
                if (null != wrong)
                {
                    return $"{element.Mnemonic} operand {i + 1} ({text}): {wrong}";
                }
                continue;
            }
            if (OperandKind.OutputTag == kinds[i])
            {
                if (!device.Modules.Any(module => string.Equals(module.OutputTag?.Name, text.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    return $"{element.Mnemonic} operand {i + 1} ({text}): must be a module's output tag, such as Local:1:O";
                }
                operands[i] = Operand.Parse("0");
                continue;
            }
            if (OperandKind.SystemName == kinds[i])
            {
                operands[i] = Operand.Parse("0"); // checked together below
                continue;
            }
            if (OperandKind.Mode == kinds[i])
            {
                if (null == ArrayLoop.ParseMode(text))
                {
                    return $"{element.Mnemonic} operand {i + 1} ({text}): must be ALL, INC, or the number of elements for each scan";
                }
                operands[i] = Operand.Parse("0");
                continue;
            }
            if (OperandKind.Choice == kinds[i])
            {
                var choices = definition.Choices(i);
                if (!choices.Contains(text.Trim(), StringComparer.OrdinalIgnoreCase))
                {
                    return $"{element.Mnemonic} operand {i + 1} ({text}): must be {string.Join(", ", choices.SkipLast(1))} or {choices[^1]}";
                }
                operands[i] = Operand.Parse("0");
                continue;
            }
            if (OperandKind.Expression == kinds[i])
            {
                string? problem = CheckExpression(element, definition, text, program, controller);
                if (null != problem)
                {
                    return $"{element.Mnemonic} expression ({text}): {problem}";
                }
                operands[i] = Operand.Parse("0");
                continue;
            }
            Operand operand;
            try
            {
                operand = kinds[i] is OperandKind.ArrayTag or OperandKind.CopySource or OperandKind.CopyTarget ? WholeArray(text, program, controller) : Operand.Parse(text);
            }
            catch (OperandException exception)
            {
                return $"{element.Mnemonic} operand {i + 1}: {exception.Message}";
            }
            string? error = CheckFamily(definition, kinds[i], operand, program, device) ?? CheckKind(definition, kinds[i], operand, program, controller);
            if (null != error)
            {
                return $"{element.Mnemonic} operand {i + 1} ({element.OperandTexts[i]}): {error}";
            }
            operands[i] = operand;
        }
        if (definition is SystemValue systemValue && systemValue.CheckNames(element.OperandTexts, device) is { } nameProblem)
        {
            return nameProblem;
        }
        if (definition.DimensionOperand is var (array, varied) && array >= 0)
        {
            operands[array].ResolveToCheck(program, controller, out var dimensions);
            if (operands[varied].Constant is not { } dimension || dimension < 0 || dimension >= dimensions.Count)
            {
                return $"{element.Mnemonic}'s Dimension to Vary must be {(1 == dimensions.Count ? "0" : $"0 to {dimensions.Count - 1}")} for {element.OperandTexts[array]}.";
            }
        }
        string? problem2 = definition.CheckOperands(operands, operand => operand.ResolveToCheck(program, controller));
        if (null != problem2)
        {
            return problem2;
        }
        element.Operands = operands;
        element.Definition = definition;
        return null;
    }

    /// <summary>What only one controller family has: TIME values on a Micro800, module and status tags on a Logix controller.
    /// A Micro800 coil's or output's variable must be an output or one the user made (2080-RM001).</summary>
    private static string? CheckFamily(Instruction definition, OperandKind kind, Operand operand, TagScope program, Controller device)
    {
        if (null == device.Micro820)
        {
            return operand.IsTimeConstant ? "is a TIME value, which a Logix controller does not have; write milliseconds"
                : null != operand.TextConstant ? "must be a tag, not characters in quotes" : null;
        }
        if (true == operand.BaseName?.Contains(':', StringComparison.Ordinal))
        {
            return $"The variable {operand.BaseName} does not exist.";
        }
        if (OperandKind.BitSource == kind && null != operand.TextConstant)
        {
            return "must be a BOOL variable, TRUE, or FALSE";
        }
        bool writes = kind is OperandKind.Destination or OperandKind.CopyTarget || (OperandKind.Bit == kind && (definition.IsOutput || definition is Micro800.MicroConvert));
        if (!writes || operand.IsConstant)
        {
            return null;
        }
        try
        {
            return device.Micro820.IsReadOnly(operand.ResolveToCheck(program, device.Tags).Buffer) ? "is an input or a system variable, which a program cannot write" : null;
        }
        catch (OperandException)
        {
            return null; // CheckKind reports it
        }
    }

    private static string? CheckRoutine(Program owner, string name)
    {
        return owner.Routines.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
            ? null
            : $"{owner.Name} has no routine named {name}";
    }

    /// <summary>A label name: up to 40 letters, digits, and underscores (1756-RM003, LBL).</summary>
    private static string? CheckLabel(string name) =>
        Tag.IsValidName(name) ? null : "must be a label name: up to 40 letters, numbers, and underscores";

    /// <summary>
    /// Where instructions may stand: an LBL must be the first instruction on its rung, an SBR the first instruction of
    /// its routine (1756-RM003), and an MCR the last instruction of its rung (1756-RM018, MCR).
    /// </summary>
    public static IEnumerable<string> CheckPlacement(Routine routine, int rungIndex)
    {
        var rung = routine.Rungs[rungIndex];
        var first = rung.Elements.FirstOrDefault();
        foreach (var element in rung.Instructions)
        {
            if ("LBL" == element.Mnemonic && !ReferenceEquals(element, first))
            {
                yield return "LBL must be the first instruction on its rung.";
            }
            if ("SBR" == element.Mnemonic && (0 != rungIndex || !ReferenceEquals(element, first)))
            {
                yield return "SBR must be the first instruction of its routine.";
            }
            if ("MCR" == element.Mnemonic && !ReferenceEquals(element, rung.Elements.LastOrDefault()))
            {
                yield return "MCR must be the last instruction of its rung.";
            }
        }
    }

    /// <summary>On a Micro800, a coil or a return ends its wire: nothing may follow it, or a branch that holds one (2080-RM001, Coil and
    /// Return).</summary>
    public static IEnumerable<string> CheckCoils(Rung rung)
    {
        static bool HasCoil(RungElement element) => element is BranchElement branch ? branch.Legs.Any(leg => leg.Any(HasCoil))
            : element is InstructionElement { Mnemonic: "OTE" or "OTL" or "OTU" or "REV_COIL" or "P_COIL" or "N_COIL" or "RET" };
        static bool Followed(List<RungElement> series) => series.SkipLast(1).Any(HasCoil)
            || series.OfType<BranchElement>().SelectMany(branch => branch.Legs).Any(Followed);
        return Followed(rung.Elements) ? ["A coil or a return must be the last thing on its wire. For two of them, put them on the levels of a branch."] : [];
    }

    /// <summary>Label names used more than once in a routine (each must be unique), for the whole routine or only
    /// those on one rung.</summary>
    public static IEnumerable<string> CheckLabels(Routine routine, Rung? only = null)
    {
        var labels = routine.Rungs
            .SelectMany(rung => rung.Instructions.Where(e => "LBL" == e.Mnemonic && 1 == e.OperandTexts.Count)
                .Select(e => (Rung: rung, Name: e.OperandTexts[0])))
            .Where(label => "?" != label.Name)
            .GroupBy(label => label.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);
        foreach (var group in labels)
        {
            if (null == only || group.Any(label => ReferenceEquals(label.Rung, only)))
            {
                yield return $"The label {group.Key} is used {group.Count()} times; each label must be unique in its routine.";
            }
        }
    }

    /// <summary>The index of the rung that starts with LBL(label), or -1.</summary>
    public static int FindLabel(Routine routine, string label) => routine.Rungs.FindIndex(rung =>
        rung.Elements.FirstOrDefault() is InstructionElement { Mnemonic: "LBL" } first
        && 1 == first.OperandTexts.Count
        && string.Equals(first.OperandTexts[0], label, StringComparison.OrdinalIgnoreCase));

    private static string? CheckExpression(InstructionElement element, Instruction definition, string text, TagScope program,
        TagScope controller)
    {
        Expression expression;
        try
        {
            expression = Expression.Parse(text, definition is Cmp or Fsc);
        }
        catch (OperandException exception)
        {
            return exception.Message;
        }
        bool IsString(Operand operand)
        {
            try
            {
                return !operand.IsConstant && operand.ResolveToCheck(program, controller).IsString;
            }
            catch (OperandException)
            {
                return false; // CheckKind reports it
            }
        }
        if (expression.Operands.Any(IsString))
        {
            if (!expression.IsComparisonOfTwoOperands || !expression.Operands.All(IsString))
            {
                return "a STRING tag can only be compared with another STRING tag, as in NameA = NameB";
            }
            expression.ComparesStrings = true;
            element.Expression = expression;
            return null;
        }
        foreach (var operand in expression.Operands)
        {
            string? error = CheckKind(definition, OperandKind.Source, operand, program, controller);
            if (null != error)
            {
                return $"{operand.Text} {error}";
            }
        }
        element.Expression = expression;
        return null;
    }

    private static string? CheckKind(Instruction definition, OperandKind kind, Operand operand, TagScope program,
        TagScope controller)
    {
        if (OperandKind.Immediate == kind)
        {
            return operand.IsConstant ? null : "must be a number";
        }
        if (OperandKind.ArrayTag == kind && !operand.IsElement)
        {
            return "must be an array tag or an element of one, such as Values or Values[0]";
        }
        if (OperandKind.BitSource == kind && operand.IsConstant)
        {
            return !operand.IsRealConstant && operand.Constant is 0 or 1 ? null : "must be a BOOL, 0, or 1";
        }
        if (OperandKind.Integer == kind && operand.IsConstant)
        {
            return operand.IsRealConstant ? "must be an integer, not a REAL value" : null;
        }
        if (operand.IsConstant)
        {
            return kind is OperandKind.Source or OperandKind.SourceOrString or OperandKind.Parameter ? null : "must be a tag, not a number";
        }
        DataRef place;
        try
        {
            place = operand.ResolveToCheck(program, controller);
        }
        catch (OperandException exception)
        {
            return exception.Message;
        }
        return kind switch
        {
            OperandKind.Bit or OperandKind.BitSource => place.IsBoolean ? null : $"must be a BOOL or a bit, not a {place.Type}",
            OperandKind.Structure => place.Type is StructType structure
                && (structure == definition.StructureType || (definition is Res && Res.Resets(structure)))
                ? null
                : $"must be a {definition.StructureType?.Name ?? "TIMER, COUNTER, or CONTROL"}, not a {place.Type}",
            OperandKind.IntegerTag => place.Type is AtomicType { Kind: AtomicKind.Sint or AtomicKind.Int or AtomicKind.Dint }
                && !place.IsBoolean
                ? null
                : $"must be a SINT, INT, or DINT tag, not a {place.Type}",
            OperandKind.Array => operand.IsElement && place.Type == AtomicType.Dint && !place.IsBit
                ? null
                : "must be an element of a DINT array, such as Bits[0]",
            OperandKind.CopySource or OperandKind.CopyTarget => place.IsBit && !operand.IsElement ? "must be a variable or an element, not one bit"
                : place.IsBoolean || place.IsString || place.Type is AtomicType ? null : $"must be a single value, a STRING, or an array of them, not a {place.Type}",
            OperandKind.AnyTag => place.IsBit ? "must be a tag, element, or member, not one bit" : null,
            OperandKind.AnyArray => operand.IsElement && !place.IsBoolean
                ? null
                : "must be an element of a SINT, INT, DINT, REAL, or structure array, such as Queue[0]",
            OperandKind.Integer => place.Type is AtomicType { Kind: AtomicKind.Sint or AtomicKind.Int or AtomicKind.Dint }
                && !place.IsBoolean
                ? null
                : $"must be a SINT, INT, or DINT, not a {place.Type}",
            OperandKind.String => place.IsString ? null : $"must be a STRING, not a {place.Type}",
            OperandKind.SourceOrString => place.IsString || place.IsBoolean || place.Type is AtomicType
                ? null
                : $"must be a number or a STRING, not a {place.Type}",
            OperandKind.Source or OperandKind.Destination =>
                place.IsBoolean || place.Type is AtomicType || (place.IsString && definition is Micro800.MicroInstruction) ? null : $"must be a number, not a {place.Type}",
            OperandKind.Parameter or OperandKind.ParameterTag => null,
            _ => null,
        };
    }

    /// <summary>The argument of an InOut parameter: a tag, or a whole array, which is then held as its first
    /// element.</summary>
    private static Operand Reference(string text, TagScope program, TagScope controller, out DataRef place, out IReadOnlyList<int> dimensions,
        out bool isWholeArray)
    {
        var operand = Operand.Parse(text);
        try
        {
            place = operand.ResolveToCheck(program, controller, out dimensions);
            isWholeArray = false;
            return operand;
        }
        catch (OperandException)
        {
            var first = WholeArray(text, program, controller);
            if (!first.IsElement || first.Text == operand.Text)
            {
                throw;
            }
            place = first.ResolveToCheck(program, controller, out dimensions);
            isWholeArray = true;
            return first;
        }
    }

    /// <summary>SIZE's Source, which may name a whole array (Values); the instruction works from its first element.</summary>
    private static Operand WholeArray(string text, TagScope program, TagScope controller)
    {
        foreach (string first in new[] { "[0]", "[0,0]", "[0,0,0]" })
        {
            try
            {
                var element = Operand.Parse(text.Trim() + first);
                element.ResolveToCheck(program, controller);
                return element;
            }
            catch (OperandException)
            {
                // Not an array of that many dimensions.
            }
        }
        return Operand.Parse(text);
    }

    /// <summary>
    /// Copies the values of an instruction's pseudo-operands after one operand is entered in the editor. The rest of the rung may
    /// not be done yet. A value (a timer's preset) goes into the structure as soon as there is one: a structure entered where
    /// there was none takes the values entered before it. Another structure in its place brings its own values.
    /// </summary>
    /// <param name="before">The operand's text before it was entered.</param>
    public static void ApplyEntered(Controller controller, Program program, InstructionElement element, int index, string before)
    {
        foreach (var (structureIndex, members) in controller.FindInstruction(element.Mnemonic)?.AllPseudoOperands ?? [])
        {
            if (structureIndex < 0 || (index != structureIndex && !members.Any(m => m.Operand == index)) || element.OperandTexts.Count <= members.Max(m => m.Operand))
            {
                continue;
            }
            DataRef structure;
            try
            {
                structure = Operand.Parse(element.OperandTexts[structureIndex]).Resolve(program.Tags, controller.Tags);
            }
            catch (OperandException)
            {
                continue; // no structure yet
            }
            foreach (var (operand, member) in members)
            {
                if (structure.Member(member) is not { } place || (index != structureIndex && index != operand))
                {
                    continue;
                }
                if (index == structureIndex && "?" != before)
                {
                    element.OperandTexts[operand] = place.Format();
                }
                else if (Operand.TryParseNumber(element.OperandTexts[operand], out _, out _) && Operand.Parse(element.OperandTexts[operand]).Constant is { } value)
                {
                    place.SetInteger((long)value);
                }
            }
        }
    }

    /// <summary>
    /// Copies the values written in the rung for an instruction's pseudo-operands into its structure (a timer's preset
    /// and accumulated values, a bit shift's length, a sequencer's length and position), as Studio 5000 does when the
    /// values in the rung are entered (the instruction itself uses the structure's members).
    /// </summary>
    public static void ApplyPseudoOperands(Controller controller, Program program, IEnumerable<InstructionElement> elements)
    {
        foreach (var element in elements)
        {
            foreach (var (structureIndex, members) in element.Definition?.AllPseudoOperands ?? [])
            {
                if (structureIndex < 0 || element.Operands.Length <= members.Max(m => m.Operand))
                {
                    continue;
                }
                DataRef structure;
                try
                {
                    structure = element.Operands[structureIndex].Resolve(program.Tags, controller.Tags);
                }
                catch (OperandException)
                {
                    continue; // an element whose index is out of range now
                }
                foreach (var (operand, member) in members)
                {
                    structure.Member(member)!.Value.SetInteger((long)element.Operands[operand].Constant!.Value);
                }
            }
        }
    }
}
