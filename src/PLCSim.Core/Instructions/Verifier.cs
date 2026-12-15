// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>Checks instructions and their operands before a routine runs, as Studio 5000 verifies a routine.</summary>
internal static class Verifier
{
    public static string? Check(InstructionElement element, Program owner, TagScope controller)
    {
        var program = owner.Tags;
        var definition = InstructionSet.Find(element.Mnemonic);
        if (null == definition)
        {
            return $"{element.Mnemonic} is not an instruction PLCSim knows yet.";
        }
        if (definition is Jsr && Jsr.InputCount(element.OperandTexts) < 0)
        {
            return element.OperandTexts.Count < 2
                ? "JSR takes a routine name and the number of input parameters, as in JSR(Routine,0)."
                : $"JSR's second operand is the number of input parameters, 0 to {element.OperandTexts.Count - 2}.";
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
            if (OperandKind.Immediate == kinds[i] && "?" == text.Trim())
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
                operand = Operand.Parse(text);
            }
            catch (OperandException exception)
            {
                return $"{element.Mnemonic} operand {i + 1}: {exception.Message}";
            }
            string? error = CheckKind(definition, kinds[i], operand, program, controller);
            if (null != error)
            {
                return $"{element.Mnemonic} operand {i + 1} ({text}): {error}";
            }
            operands[i] = operand;
        }
        element.Operands = operands;
        element.Definition = definition;
        return null;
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
    /// Where instructions may stand: an LBL must be the first instruction on its rung, and an SBR the first
    /// instruction of its routine (1756-RM003).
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
        }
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
            expression = Expression.Parse(text, definition is Cmp);
        }
        catch (OperandException exception)
        {
            return exception.Message;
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
        if (OperandKind.Integer == kind && operand.IsConstant)
        {
            return operand.IsRealConstant ? "must be an integer, not a REAL value" : null;
        }
        if (operand.IsConstant)
        {
            return OperandKind.Source == kind || OperandKind.Parameter == kind ? null : "must be a tag, not a number";
        }
        DataRef place;
        try
        {
            place = operand.Resolve(program, controller);
        }
        catch (OperandException exception) when (0 != exception.FaultType)
        {
            // An index that is out of range now may be in range when the rung runs.
            return null;
        }
        catch (OperandException exception)
        {
            return exception.Message;
        }
        return kind switch
        {
            OperandKind.Bit => place.IsBoolean ? null : $"must be a BOOL or a bit, not a {place.Type}",
            OperandKind.Structure => place.Type is StructType structure
                && (structure == definition.StructureType
                    || ("RES" == definition.Mnemonic && (structure == StructType.Timer || structure == StructType.Counter)))
                ? null
                : $"must be a {definition.StructureType?.Name ?? "TIMER or COUNTER"}, not a {place.Type}",
            OperandKind.Integer => place.Type is AtomicType { Kind: AtomicKind.Sint or AtomicKind.Int or AtomicKind.Dint }
                && !place.IsBoolean
                ? null
                : $"must be a SINT, INT, or DINT, not a {place.Type}",
            OperandKind.Source or OperandKind.Destination =>
                place.IsBoolean || place.Type is AtomicType ? null : $"must be a number, not a {place.Type}",
            OperandKind.Parameter or OperandKind.ParameterTag => null,
            _ => null,
        };
    }

    /// <summary>
    /// Copies the preset and accumulated values written in timer and counter instructions into their tags, as
    /// Studio 5000 does when the values in the rung are entered (the instruction itself uses the tag's .PRE and .ACC).
    /// </summary>
    public static void ApplyPseudoOperands(Controller controller, Program program, IEnumerable<InstructionElement> elements)
    {
        foreach (var element in elements)
        {
            if (element.Definition is TimerInstruction or CounterInstruction && 3 == element.Operands.Length)
            {
                var structure = element.Operands[0].Resolve(program.Tags, controller.Tags);
                structure.Member("PRE")!.Value.SetInteger((long)element.Operands[1].Constant!.Value);
                structure.Member("ACC")!.Value.SetInteger((long)element.Operands[2].Constant!.Value);
            }
        }
    }
}
