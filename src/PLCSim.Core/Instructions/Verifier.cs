// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>Checks instructions and their operands before a routine runs, as Studio 5000 verifies a routine.</summary>
internal static class Verifier
{
    public static string? Check(InstructionElement element, TagScope program, TagScope controller)
    {
        var definition = InstructionSet.Find(element.Mnemonic);
        if (null == definition)
        {
            return $"{element.Mnemonic} is not an instruction PLCSim knows yet.";
        }
        var kinds = definition.Operands;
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
            return OperandKind.Source == kind ? null : "must be a tag, not a number";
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
