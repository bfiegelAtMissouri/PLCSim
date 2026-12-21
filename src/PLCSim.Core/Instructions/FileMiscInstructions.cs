// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// SIZE (Source, Dimension to Vary, Size): with rung-condition-in true, stores the number of elements in one dimension
/// of the Source array in Size (a SINT, INT, DINT, or REAL). Arithmetic status flags are not affected; rung-condition-out
/// follows rung-condition-in (1756-RM018, SIZE). PLCSim's arrays have one dimension, so Dimension to Vary must be 0,
/// and Source is an array tag or one of its elements.
/// </summary>
public sealed class SizeInElements : Instruction
{
    public override string Mnemonic => "SIZE";
    public override string Title => "Size in Elements";
    public override OperandKind[] Operands => [OperandKind.ArrayTag, OperandKind.Immediate, OperandKind.Destination];
    public override bool IsOutput => true;

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        FileStatistic.CheckDimension(operands[1]) ?? (resolve(operands[2]).IsBoolean ? "SIZE's Size must be a SINT, INT, DINT, or REAL." : null);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var source = context.Resolve(element.Operands[0]);
        int count = source.Buffer.Length / source.Type.Size;
        var size = context.Resolve(element.Operands[2]);
        if (size.IsReal)
        {
            size.SetReal(count);
        }
        else
        {
            size.SetInteger(count);
        }
        return true;
    }
}

/// <summary>
/// AVE and STD (Array, Dimension to Vary, Dest, Control, Length, Position): on a false-to-true rung, the mean (AVE) or
/// the standard deviation (STD, with N - 1 in the divisor) of the .LEN elements that start at Array, stored in Dest.
/// Both run as a FAL in All mode: .EN is set, all the elements are used in one scan, then .POS equals .LEN and .DN is
/// set; while the rung stays true nothing more happens. A .LEN or .POS below 0 is major fault type 4, code 21; a .LEN
/// of 0 sets .DN and .EN without a result. An overflow, or reading past the end of the array, sets .ER and stops; with
/// .ER set the instruction does nothing until the program clears it. A result stored in an integer Dest is rounded
/// (AVE's example: 11.5 stored in a DINT is 12) (1756-RM018, AVE, STD, FAL).
/// On a false rung AVE clears .EN, .ER, .DN, and .POS only when .DN is set and .ER is not (AVE's false-rung flow
/// chart); STD clears them always. Prescan clears .EN and .DN; AVE also clears the other status bits when .ER is
/// clear, and STD clears .ER.
/// </summary>
public sealed class FileStatistic : Instruction
{
    private readonly bool deviation;

    private FileStatistic(bool deviation) => this.deviation = deviation;

    public static FileStatistic Average() => new(false);

    public static FileStatistic StandardDeviation() => new(true);

    public override string Mnemonic => deviation ? "STD" : "AVE";
    public override string Title => deviation ? "Standard Deviation" : "Average";
    public override OperandKind[] Operands =>
    [
        OperandKind.AnyArray, OperandKind.Immediate, OperandKind.Destination, OperandKind.Structure, OperandKind.Immediate,
        OperandKind.Immediate,
    ];
    public override StructType StructureType => StructType.Control;
    public override bool IsOutput => true;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (3, [(4, "LEN"), (5, "POS")]);

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        CheckDimension(operands[1]) ?? CheckNumbers(Mnemonic, resolve(operands[0]));

    /// <summary>PLCSim's arrays have one dimension, so the only dimension to vary is 0.</summary>
    internal static string? CheckDimension(Operand operand) =>
        0 == operand.Constant ? null : "Dimension to Vary must be 0: PLCSim's arrays have one dimension.";

    /// <summary>The Array of AVE, STD, and SRT holds numbers: SINT, INT, DINT, or REAL.</summary>
    internal static string? CheckNumbers(string mnemonic, DataRef first) =>
        first.Type is AtomicType && !first.IsBoolean ? null : $"{mnemonic}'s Array must be an array of SINT, INT, DINT, or REAL, not {first.Type}.";

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var control = context.Resolve(element.Operands[3]);
        var en = control.Member("EN")!.Value;
        var dn = control.Member("DN")!.Value;
        var er = control.Member("ER")!.Value;
        var pos = control.Member("POS")!.Value;
        if (!rungIn)
        {
            if (deviation || (dn.GetBool() && !er.GetBool()))
            {
                en.SetBool(false);
                er.SetBool(false);
                dn.SetBool(false);
                pos.SetInteger(0);
            }
            return false;
        }
        if (er.GetBool() || dn.GetBool())
        {
            return true;
        }
        long length = control.Member("LEN")!.Value.GetInteger();
        if (length < 0 || pos.GetInteger() < 0)
        {
            throw context.Major(4, 21, $"{Mnemonic}'s .LEN ({length}) or .POS ({pos.GetInteger()}) is below 0.");
        }
        en.SetBool(true);
        if (0 == length)
        {
            dn.SetBool(true);
            return true;
        }
        var first = context.Resolve(element.Operands[0]);
        long available = (first.Buffer.Length - first.Offset) / first.Type.Size;
        if (length > available)
        {
            er.SetBool(true);
            pos.SetInteger(available);
            return true;
        }
        var values = new double[length];
        for (int i = 0; i < length; ++i)
        {
            values[i] = new DataRef(first.Buffer, first.Offset + i * first.Type.Size, first.Type).GetNumber();
        }
        double mean = values.Sum() / length;
        double result = mean;
        if (deviation)
        {
            result = Math.Sqrt(values.Sum(x => (x - mean) * (x - mean)) / (length - 1));
        }
        bool overflowBefore = context.Controller.Status.V;
        context.Store(element.Operands[2], Number.FromReal(result));
        if ((context.Controller.Status.V && !overflowBefore) || !double.IsFinite(result))
        {
            er.SetBool(true);
        }
        pos.SetInteger(length);
        dn.SetBool(true);
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var control = context.Resolve(element.Operands[3]);
        control.Member("EN")!.Value.SetBool(false);
        control.Member("DN")!.Value.SetBool(false);
        if (deviation)
        {
            control.Member("ER")!.Value.SetBool(false);
        }
        else if (!control.Member("ER")!.Value.GetBool())
        {
            foreach (string bit in new[] { "EU", "EM", "UL", "IN", "FD" })
            {
                control.Member(bit)!.Value.SetBool(false);
            }
        }
    }
}

/// <summary>
/// SRT (Array, Dimension to Vary, Control, Length, Position): on a false-to-true rung, sorts the .LEN elements that start
/// at Array into ascending order, sets .EN, and sets .DN; while the rung stays true nothing more happens, and a false
/// rung clears .EN and .DN. A .LEN or .POS below 0 sets .ER and is major fault type 4, code 21; a .LEN past the end of
/// the array is major fault type 4, code 20; with .ER set the instruction does not run. Arithmetic status flags are not
/// affected (1756-RM018, SRT). What SRT leaves in .POS is not documented; PLCSim leaves it unchanged (GAPS.md).
/// </summary>
public sealed class Srt : Instruction
{
    public override string Mnemonic => "SRT";
    public override string Title => "Sort";
    public override OperandKind[] Operands =>
        [OperandKind.AnyArray, OperandKind.Immediate, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    public override StructType StructureType => StructType.Control;
    public override bool IsOutput => true;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (2, [(3, "LEN"), (4, "POS")]);

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        FileStatistic.CheckDimension(operands[1]) ?? FileStatistic.CheckNumbers(Mnemonic, resolve(operands[0]));

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var control = context.Resolve(element.Operands[2]);
        var en = control.Member("EN")!.Value;
        if (!rungIn)
        {
            en.SetBool(false);
            control.Member("DN")!.Value.SetBool(false);
            return false;
        }
        var er = control.Member("ER")!.Value;
        if (en.GetBool() || er.GetBool())
        {
            return true;
        }
        en.SetBool(true);
        long length = control.Member("LEN")!.Value.GetInteger();
        long position = control.Member("POS")!.Value.GetInteger();
        if (length < 0 || position < 0)
        {
            er.SetBool(true);
            throw context.Major(4, 21, $"SRT's .LEN ({length}) or .POS ({position}) is below 0.");
        }
        var first = context.Resolve(element.Operands[0]);
        long available = (first.Buffer.Length - first.Offset) / first.Type.Size;
        if (length > available)
        {
            throw context.Major(4, 20, $"SRT's Length ({length}) is past the end of the array ({available} elements from the Array operand).");
        }
        var places = Enumerable.Range(0, (int)length)
            .Select(i => new DataRef(first.Buffer, first.Offset + i * first.Type.Size, first.Type)).ToList();
        if (first.IsReal)
        {
            var sorted = places.Select(p => p.GetReal()).Order().ToList();
            for (int i = 0; i < sorted.Count; ++i)
            {
                places[i].SetReal(sorted[i]);
            }
        }
        else
        {
            var sorted = places.Select(p => p.GetInteger()).Order().ToList();
            for (int i = 0; i < sorted.Count; ++i)
            {
                places[i].SetInteger(sorted[i]);
            }
        }
        control.Member("DN")!.Value.SetBool(true);
        return true;
    }
}
