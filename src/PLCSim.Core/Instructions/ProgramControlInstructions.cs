// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// JSR: runs another routine of the same program once, then goes on after the JSR (1756-RM003, Jump to Subroutine).
/// Written JSR(Routine,InputCount,Input...,Return...): the input parameters are copied into the SBR's tags at the
/// start of the subroutine, and the RET's values into the return parameters when it ends. With rung-condition-in
/// false the subroutine does not run, and its outputs keep their last state. Prescan runs every subroutine, without
/// passing parameters; a recursive call is prescanned only the first time. Major fault type 4, code 31 if the SBR has
/// more input parameters than the JSR passes, or the RET fewer return parameters than the JSR takes. A JSR to the
/// program's fault routine makes a user-defined major fault, type 4 with the first input parameter as its code, or 990
/// without one (1756-RM018, JSR; 1756-PM014), which the fault routine then handles.
/// </summary>
public sealed class Jsr : Instruction
{
    public override string Mnemonic => "JSR";
    public override string Title => "Jump to Subroutine";
    public override OperandKind[] Operands => [OperandKind.Routine, OperandKind.Immediate];
    public override bool IsOutput => true;

    /// <summary>The number of input parameters written in a JSR's second operand ("?" counts as none), or -1 when it
    /// is not a whole number that fits the operands written.</summary>
    public static int InputCount(IReadOnlyList<string> texts)
    {
        if (texts.Count < 2)
        {
            return -1;
        }
        string text = texts[1].Trim();
        if ("?" == text)
        {
            return 0;
        }
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count <= texts.Count - 2
            ? count
            : -1;
    }

    public override OperandKind[] OperandsFor(IReadOnlyList<string> texts)
    {
        int inputs = InputCount(texts);
        if (inputs < 0)
        {
            return Operands;
        }
        return
        [
            OperandKind.Routine, OperandKind.Immediate,
            .. Enumerable.Repeat(OperandKind.Parameter, inputs),
            .. Enumerable.Repeat(OperandKind.ParameterTag, texts.Count - 2 - inputs),
        ];
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var routine = Subroutine(context, element);
        int inputs = InputCount(element.OperandTexts);
        var passed = element.Operands.Skip(2).Take(inputs).Select(context.Pass).ToList();
        if (ReferenceEquals(routine, context.Program!.FaultRoutine) && null == context.Controller.HandledFault)
        {
            int code = passed.Count > 0 && null == passed[0].Bytes ? (int)passed[0].Number.AsReal : 990;
            throw context.Major(4, code, $"JSR({routine.Name}) jumps to the program's fault routine.");
        }
        var returned = context.Controller.RunSubroutine(context.Program!, routine, passed);
        var returns = element.Operands.Skip(2 + inputs).ToArray();
        if (returns.Length > 0 && null != returned)
        {
            if (returned.Count < returns.Length)
            {
                throw context.Major(4, 31,
                    $"The RET in {routine.Name} returns {returned.Count} parameter(s); the JSR takes {returns.Length}.");
            }
            for (int i = 0; i < returns.Length; ++i)
            {
                context.Receive(returns[i], returned[i]);
            }
        }
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element) =>
        context.Controller.PrescanSubroutine(context.Program!, Subroutine(context, element));

    internal static Routine Subroutine(ScanContext context, InstructionElement element)
    {
        string name = element.OperandTexts[0];
        return context.Program?.Routines.FirstOrDefault(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))
            ?? throw context.Major(4, 31, $"There is no routine named {name}.");
    }
}

/// <summary>
/// SBR: the first instruction of a subroutine; copies the calling JSR's input parameters into its own tags, in order
/// (1756-RM003, Subroutine). Major fault type 4, code 31 if the JSR passes fewer input parameters than the SBR has.
/// Rung-condition-out follows rung-condition-in.
/// </summary>
public sealed class Sbr : Instruction
{
    public override string Mnemonic => "SBR";
    public override string Title => "Subroutine Label";
    public override OperandKind[] Operands => [];

    public override OperandKind[] OperandsFor(IReadOnlyList<string> texts) =>
        [.. Enumerable.Repeat(OperandKind.ParameterTag, texts.Count)];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (context.CallInputs is { } inputs && element.Operands.Length > 0)
        {
            if (inputs.Count < element.Operands.Length)
            {
                throw context.Major(4, 31,
                    $"The JSR passes {inputs.Count} input parameter(s); the SBR takes {element.Operands.Length}.");
            }
            for (int i = 0; i < element.Operands.Length; ++i)
            {
                context.Receive(element.Operands[i], inputs[i]);
            }
        }
        return rungIn;
    }
}

/// <summary>
/// RET: with rung-condition-in true, ends the subroutine and hands its return parameters to the calling JSR
/// (1756-RM003, Return). The rest of the subroutine is not scanned. Prescan ignores RET so every rung is prescanned.
/// Major fault type 4, code 31 for a RET in a program's main routine.
/// </summary>
public sealed class Ret : Instruction
{
    public override string Mnemonic => "RET";
    public override string Title => "Return from Subroutine";
    public override OperandKind[] Operands => [];
    public override bool IsOutput => true;

    public override OperandKind[] OperandsFor(IReadOnlyList<string> texts) =>
        [.. Enumerable.Repeat(OperandKind.Parameter, texts.Count)];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        if (0 == context.CallDepth
            || string.Equals(context.Routine?.Name, context.Program?.MainRoutineName, StringComparison.OrdinalIgnoreCase))
        {
            throw context.Major(4, 31, "A RET ran in the main routine; RET belongs in a subroutine that a JSR calls.");
        }
        context.ReturnValues = element.Operands.Select(context.Pass).ToList();
        context.Returning = true;
        return true;
    }
}

/// <summary>
/// JMP: with rung-condition-in true, execution goes on at the rung that starts with the LBL of the same name, forward
/// or backward; the rungs jumped over are not scanned (1756-RM003, Jump to Label), and neither are the instructions
/// after the JMP on its own rung (measured on a lab 1769-L16ER). Major fault type 4, code 42 if the routine has no
/// such label.
/// </summary>
public sealed class Jmp : Instruction
{
    public override string Mnemonic => "JMP";
    public override string Title => "Jump to Label";
    public override OperandKind[] Operands => [OperandKind.Label];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.PendingJump = element.OperandTexts[0];
        }
        return rungIn;
    }
}

/// <summary>LBL: the target of a JMP; it must be the first instruction on its rung, and its name unique in the routine
/// (1756-RM003, Label). Rung-condition-out follows rung-condition-in.</summary>
public sealed class Lbl : Instruction
{
    public override string Mnemonic => "LBL";
    public override string Title => "Label";
    public override OperandKind[] Operands => [OperandKind.Label];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) => rungIn;
}

/// <summary>
/// MCR: each MCR executed with rung-condition-in false toggles the program's override, and while the override is on,
/// every rung runs as if its rung-condition-in were false, so outputs are written false and timers reset. A zone
/// starts with a conditioned MCR and ends with an unconditional one, which is false only while the zone is disabled
/// and so turns the override off again. The override is cleared at the end of each routine, and a subroutine starts
/// without it. An MCR must be the last instruction of its rung; a true MCR does nothing (1756-RM018, MCR).
/// </summary>
public sealed class Mcr : Instruction
{
    public override string Mnemonic => "MCR";
    public override string Title => "Master Control Reset";
    public override OperandKind[] Operands => [];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            context.McrOverride = !context.McrOverride;
        }
        return rungIn;
    }
}

/// <summary>
/// TND: with rung-condition-in true, acts as the end of the routine: a subroutine returns to its calling routine
/// (without return parameters), and a main routine ends, so the controller goes on to the next program
/// (1756-RM018, TND). As for RET, the rest of the TND's rung still runs (GAPS.md).
/// </summary>
public sealed class Tnd : Instruction
{
    public override string Mnemonic => "TND";
    public override string Title => "Temporary End";
    public override OperandKind[] Operands => [];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Returning = true;
        }
        return rungIn;
    }
}

/// <summary>
/// UID and UIE: with rung-condition-in true, UID keeps higher-priority tasks from interrupting the current task and UIE
/// allows them again (1756-RM018, UID/UIE). PLCSim runs one continuous task and nothing else, so no task can interrupt
/// it and both change nothing. Rung-condition-out follows rung-condition-in.
/// </summary>
public sealed class UserInterrupt(bool disable) : Instruction
{
    public override string Mnemonic => disable ? "UID" : "UIE";
    public override string Title => disable ? "User Interrupt Disable" : "User Interrupt Enable";
    public override OperandKind[] Operands => [];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) => rungIn;
}
