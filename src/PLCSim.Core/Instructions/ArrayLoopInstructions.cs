// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// What FAL and FSC share: an expression worked out once for each element of an array, with .POS (used as the array's
/// index in the expression) stepping from its value when the instruction starts to .LEN - 1 (1756-RM018, FAL and FSC
/// flow charts). The Mode says how the elements are spread over scans: ALL does every element in one scan; a number
/// does that many each scan once started, whatever the rung does; INC does one element at each false-to-true rung.
/// .EN is set while the instruction works or its rung is true, and .DN once the last element is done; a false rung
/// after that clears .EN, .ER, .DN, and .POS. While .ER is set the instruction does nothing. A .LEN of 0 sets .DN;
/// a .LEN or .POS below 0 is major fault type 4, code 21. .POS stays at the last element worked on, as the flow
/// charts show; the text of 1756-RM018 says .POS = .LEN (GAPS.md). Arithmetic status flags are not affected.
/// </summary>
public abstract class ArrayLoop : Instruction
{
    public override StructType StructureType => StructType.Control;
    public override bool IsOutput => true;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (0, [(1, "LEN"), (2, "POS")]);

    /// <summary>The words Mode may be; it may also be a number of elements for each scan.</summary>
    public static readonly string[] ModeWords = ["ALL", "INC"];

    /// <summary>Reads a Mode operand: the number of elements for each scan, 0 for ALL, -1 for INC, or null when it is
    /// none of those.</summary>
    public static int? ParseMode(string text) => text.Trim().ToUpperInvariant() switch
    {
        "ALL" => 0,
        "INC" => -1,
        var number => int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0 ? count : null,
    };

    /// <summary>Works on the element .POS names. Returns true to stop there.</summary>
    protected abstract bool Step(ScanContext context, InstructionElement element, DataRef control);

    /// <summary>True when the instruction is held: .ER is set, or for FSC .IN.</summary>
    protected virtual bool IsHeld(DataRef control) => control.Member("ER")!.Value.GetBool();

    /// <summary>Clears what a new pass over elements starts by clearing (FSC's .FD).</summary>
    protected virtual void Begin(DataRef control)
    {
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var status = context.Controller.Status;
        var (n, z, v, c) = (status.N, status.Z, status.V, status.C);
        try
        {
            Run(context, element, rungIn);
        }
        finally
        {
            (status.N, status.Z, status.V, status.C) = (n, z, v, c);
        }
        return rungIn;
    }

    private void Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        var control = context.Resolve(element.Operands[0]);
        if (IsHeld(control))
        {
            return;
        }
        var en = control.Member("EN")!.Value;
        var dn = control.Member("DN")!.Value;
        var pos = control.Member("POS")!.Value;
        var started = control.Member("EX")!.Value;
        int mode = ParseMode(element.OperandTexts[3])!.Value;
        if (rungIn)
        {
            if (dn.GetBool())
            {
                return;
            }
        }
        else if (dn.GetBool())
        {
            en.SetBool(false);
            dn.SetBool(false);
            started.SetBool(false);
            control.Member("ER")!.Value.SetBool(false);
            pos.SetInteger(0);
            return;
        }
        else if (mode < 0)
        {
            en.SetBool(false);
            return;
        }
        else if (0 == mode || !en.GetBool())
        {
            return; // only a numerical mode under way goes on with its rung false
        }

        long length = control.Member("LEN")!.Value.GetInteger();
        long position = pos.GetInteger();
        if (length < 0 || position < 0)
        {
            throw context.Major(4, 21, $"{Mnemonic}'s .LEN ({length}) or .POS ({position}) is below 0.");
        }
        if (0 == length)
        {
            Begin(control);
            dn.SetBool(true);
            en.SetBool(true);
            return;
        }
        if (mode < 0 && en.GetBool())
        {
            return; // INC works only when its rung goes from false to true
        }
        // .POS holds the element last worked on, so a pass that goes on starts at the next one.
        if (mode < 0 ? started.GetBool() : en.GetBool())
        {
            ++position;
        }
        Begin(control);
        if (position >= length)
        {
            pos.SetInteger(Math.Max(0, position - 1));
            dn.SetBool(true);
            en.SetBool(rungIn);
            return;
        }
        en.SetBool(true);
        if (mode < 0)
        {
            started.SetBool(true);
        }
        long end = 0 == mode ? length : Math.Min(length, position + Math.Abs((long)mode));
        while (true)
        {
            context.Controller.CountRung(); // a mistaken Length can be in the billions
            pos.SetInteger(position);
            bool stop = Step(context, element, control);
            if (stop || position + 1 >= end)
            {
                break;
            }
            ++position;
        }
        if (position + 1 == length)
        {
            dn.SetBool(true);
            en.SetBool(rungIn);
        }
    }
}

/// <summary>
/// FAL (Control, Length, Position, Mode, Dest, Expression): stores the expression in Dest for each element, as CPT does
/// once. An overflow sets .ER and stops the instruction until the program clears .ER (1756-RM018, FAL).
/// </summary>
public sealed class Fal : ArrayLoop
{
    public override string Mnemonic => "FAL";
    public override string Title => "File Arithmetic and Logic";
    public override OperandKind[] Operands =>
    [
        OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate, OperandKind.Mode, OperandKind.Destination,
        OperandKind.Expression,
    ];

    protected override bool Step(ScanContext context, InstructionElement element, DataRef control)
    {
        var status = context.Controller.Status;
        var dest = element.Operands[4];
        var result = element.Expression!.Evaluate(context, out string? overflow, context.Resolve(dest).IsReal);
        context.Store(dest, result);
        if (null != overflow && !status.V)
        {
            context.Overflow($"{overflow} in FAL");
        }
        if (status.V)
        {
            control.Member("ER")!.Value.SetBool(true);
        }
        return status.V;
    }
}

/// <summary>
/// FSC (Control, Length, Position, Mode, Expression): looks for the first element that makes the expression true. When
/// it finds one it sets .FD and .IN and stops with .POS at that element; clearing .IN lets the search go on at the next
/// element. An overflow in the expression is minor fault type 4, code 4, and does not change .ER (1756-RM018, FSC).
/// </summary>
public sealed class Fsc : ArrayLoop
{
    public override string Mnemonic => "FSC";
    public override string Title => "File Search and Compare";
    public override OperandKind[] Operands =>
        [OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate, OperandKind.Mode, OperandKind.Expression];

    protected override bool IsHeld(DataRef control) => base.IsHeld(control) || control.Member("IN")!.Value.GetBool();

    protected override void Begin(DataRef control) => control.Member("FD")!.Value.SetBool(false);

    protected override bool Step(ScanContext context, InstructionElement element, DataRef control)
    {
        var result = element.Expression!.Evaluate(context, out string? overflow);
        if (null != overflow)
        {
            context.Overflow($"{overflow} in FSC");
        }
        if (0 == result.AsReal)
        {
            return false;
        }
        control.Member("FD")!.Value.SetBool(true);
        control.Member("IN")!.Value.SetBool(true);
        return true;
    }
}
