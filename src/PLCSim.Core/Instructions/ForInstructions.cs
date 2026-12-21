// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// FOR (Routine Name, Index, Initial Value, Terminal Value, Step Size): with rung-condition-in true, sets Index to the
/// Initial Value and runs the routine again and again, adding the Step Size to Index after each time, until Index is
/// above the Terminal Value (below it for a Step Size under 0). It passes no parameters. More than 25 nested FORs are
/// major fault type 4, code 94. Prescan prescans the routine unless it has been prescanned already. Arithmetic status
/// flags are not affected (1756-RM018, FOR).
/// </summary>
public sealed class For : Instruction
{
    /// <summary>The deepest nesting of FOR instructions the controller allows.</summary>
    public const int NestingLimit = 25;

    public override string Mnemonic => "FOR";
    public override string Title => "For";
    public override OperandKind[] Operands =>
        [OperandKind.Routine, OperandKind.IntegerTag, OperandKind.Integer, OperandKind.Integer, OperandKind.Integer];
    public override bool IsOutput => true;

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        resolve(operands[1]).Type == AtomicType.Dint ? null : "FOR's Index must be a DINT tag.";

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        if (context.ForDepth >= NestingLimit)
        {
            throw context.Major(4, 94, $"FOR instructions are nested more than {NestingLimit} deep.");
        }
        var routine = Jsr.Subroutine(context, element);
        var index = context.Resolve(element.Operands[1]);
        index.SetInteger(context.GetSignExtended(element.Operands[2]));
        ++context.ForDepth;
        try
        {
            while (true)
            {
                long step = context.GetSignExtended(element.Operands[4]);
                long terminal = context.GetSignExtended(element.Operands[3]);
                if (step < 0 ? index.GetInteger() < terminal : index.GetInteger() > terminal)
                {
                    break;
                }
                context.Controller.CountRung();
                context.Controller.RunSubroutine(context.Program!, routine, []);
                if (context.Breaking)
                {
                    break;
                }
                index.SetInteger(index.GetInteger() + step);
            }
        }
        finally
        {
            --context.ForDepth;
            context.Breaking = false;
        }
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var routine = Jsr.Subroutine(context, element);
        if (!context.Prescanned.Contains(routine))
        {
            context.Controller.PrescanSubroutine(context.Program!, routine);
        }
    }
}

/// <summary>
/// BRK: with rung-condition-in true, ends the routine and the innermost FOR that is running, and the scan goes on after
/// that FOR, even from a subroutine the FOR's routine called. With no FOR running it does nothing (1756-RM018, BRK). As
/// for RET, the rest of the BRK's rung still runs (GAPS.md).
/// </summary>
public sealed class Brk : Instruction
{
    public override string Mnemonic => "BRK";
    public override string Title => "Break";
    public override OperandKind[] Operands => [];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn && context.ForDepth > 0)
        {
            context.Breaking = true;
        }
        return rungIn;
    }
}
