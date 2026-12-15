// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// MVM (Source, Mask, Dest): copies the bits of Source where Mask has a 1 into Dest, and leaves the other bits of Dest
/// unchanged: Dest = (Dest AND NOT Mask) OR (Source AND Mask). SINT and INT operands convert to 32 bits by zero-fill;
/// arithmetic status flags are affected (1756-RM003, MVM).
/// </summary>
public sealed class Mvm : Instruction
{
    public override string Mnemonic => "MVM";
    public override string Title => "Masked Move";
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.Integer, OperandKind.IntegerTag];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            long source = context.GetZeroFilled(element.Operands[0]);
            long mask = context.GetZeroFilled(element.Operands[1]);
            long dest = context.GetZeroFilled(element.Operands[2]);
            context.StoreBits(element.Operands[2], (dest & ~mask) | (source & mask));
        }
        return rungIn;
    }
}

/// <summary>
/// A bitwise instruction with Source A, Source B, and Dest (AND, OR, XOR). SINT and INT operands convert to 32 bits by
/// zero-fill; arithmetic status flags are affected (1756-RM003).
/// </summary>
public sealed class Bitwise(string mnemonic, string title, Func<long, long, long> operation) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.Integer, OperandKind.IntegerTag];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            long a = context.GetZeroFilled(element.Operands[0]);
            long b = context.GetZeroFilled(element.Operands[1]);
            context.StoreBits(element.Operands[2], operation(a, b));
        }
        return rungIn;
    }

    public static Bitwise And() => new("AND", "Bitwise AND", (a, b) => a & b);

    public static Bitwise Or() => new("OR", "Bitwise OR", (a, b) => a | b);

    public static Bitwise Xor() => new("XOR", "Bitwise Exclusive OR", (a, b) => a ^ b);
}

/// <summary>NOT (Source, Dest): inverts every bit of Source into Dest. A SINT or INT source converts to 32 bits by
/// zero-fill; arithmetic status flags are affected (1756-RM003, NOT).</summary>
public sealed class Not : Instruction
{
    public override string Mnemonic => "NOT";
    public override string Title => "Bitwise NOT";
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.IntegerTag];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.StoreBits(element.Operands[1], ~context.GetZeroFilled(element.Operands[0]));
        }
        return rungIn;
    }
}

/// <summary>
/// BTD (Source, Source Bit, Dest, Dest Bit, Length): copies Length bits of Source, starting at Source Bit, into Dest
/// starting at Dest Bit. Bits that would go past the end of Dest are not saved (they do not wrap to another word),
/// the Source is unchanged, and arithmetic status flags are not affected (1756-RM003, BTD).
/// </summary>
public sealed class Btd : Instruction
{
    public override string Mnemonic => "BTD";
    public override string Title => "Bit Field Distribute";
    public override OperandKind[] Operands =>
        [OperandKind.Integer, OperandKind.Immediate, OperandKind.IntegerTag, OperandKind.Immediate, OperandKind.Immediate];
    public override bool IsOutput => true;

    /// <summary>The number of bits of an integer operand: 8, 16, or 32 (an immediate value has 32).</summary>
    private static int Width(Operand operand, Func<Operand, DataRef> resolve) =>
        operand.IsConstant ? 32 : resolve(operand).Type is AtomicType { Bits: > 0 } atomic ? Math.Min(atomic.Bits, 32) : 32;

    /// <summary>Source Bit and Dest Bit must be bits of their operands (0 to 7 for a SINT, 0 to 15 for an INT, 0 to 31
    /// for a DINT), and Length 1 to 32.</summary>
    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        int sourceWidth = Width(operands[0], resolve);
        int destWidth = Width(operands[2], resolve);
        double sourceBit = operands[1].Constant!.Value;
        double destBit = operands[3].Constant!.Value;
        double length = operands[4].Constant!.Value;
        if (sourceBit < 0 || sourceBit >= sourceWidth)
        {
            return $"BTD's Source Bit must be 0 to {sourceWidth - 1} for this Source.";
        }
        if (destBit < 0 || destBit >= destWidth)
        {
            return $"BTD's Dest Bit must be 0 to {destWidth - 1} for this Dest.";
        }
        return length is < 1 or > 32 ? "BTD's Length must be 1 to 32." : null;
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var ops = element.Operands;
        long source = context.GetZeroFilled(ops[0]);
        int sourceBit = (int)ops[1].Constant!.Value;
        int destBit = (int)ops[3].Constant!.Value;
        int length = (int)ops[4].Constant!.Value;
        var dest = context.Resolve(ops[2]);
        int width = Width(ops[2], context.Resolve);
        long value = dest.GetInteger();
        for (int i = 0; i < length && destBit + i < width; ++i)
        {
            long bit = sourceBit + i < 64 ? (source >> (sourceBit + i)) & 1 : 0;
            value = 0 != bit ? value | (1L << (destBit + i)) : value & ~(1L << (destBit + i));
        }
        dest.SetInteger(value);
        return true;
    }
}

/// <summary>
/// TRUNC (TRN before version 36) (Source, Dest): removes the fractional part of Source without rounding and stores
/// the rest in Dest. Arithmetic status flags are affected (1756-RM003, TRN).
/// </summary>
public sealed class Trunc : Instruction
{
    public override string Mnemonic => "TRUNC";
    public override string Title => "Truncate";
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var source = context.GetNumber(element.Operands[0]);
        var dest = element.Operands[1];
        if (!source.IsReal)
        {
            context.Store(dest, source);
        }
        else if (context.Resolve(dest).IsReal || !double.IsFinite(source.Real))
        {
            context.Store(dest, Number.FromReal(Math.Truncate(source.Real)));
        }
        else
        {
            double whole = Math.Truncate(source.Real);
            context.Store(dest, whole is >= long.MinValue and <= long.MaxValue ? Number.FromInteger((long)whole) : Number.FromReal(whole));
        }
        return true;
    }
}

/// <summary>Binary-coded decimal conversions, shared by TO_BCD and BCD_TO and the CPT functions of the same names.</summary>
public static class Bcd
{
    /// <summary>The largest value TO_BCD converts: eight decimal digits.</summary>
    public const long Largest = 99_999_999;

    /// <summary>What TO_BCD stores for a Source above 99,999,999: 16#9999_9999, of which a SINT or INT Dest keeps
    /// 16#99 or 16#9999 (1756-RM018, TO_BCD).</summary>
    public const long AllNines = 0x9999_9999;

    /// <summary>A value of 0 to 99,999,999 as BCD, four bits per decimal digit (1234 gives 16#1234).</summary>
    public static long From(long value)
    {
        long result = 0;
        for (int shift = 0; value > 0; shift += 4)
        {
            result |= (value % 10) << shift;
            value /= 10;
        }
        return result;
    }

    /// <summary>A BCD value (32 bits) as a decimal value (16#1234 gives 1234). A digit above 9 counts as its value
    /// times its place (GAPS.md).</summary>
    public static long To(long bcd)
    {
        long result = 0;
        long place = 1;
        for (int shift = 0; shift < 32; shift += 4)
        {
            result += ((bcd >> shift) & 0xF) * place;
            place *= 10;
        }
        return result;
    }
}

/// <summary>
/// TO_BCD (TOD before version 36) (Source, Dest): converts Source (0 to 99,999,999) to BCD. A negative Source is a
/// minor fault (type 4, code 4) that clears Dest; a Source above 99,999,999 is the same minor fault and fills Dest with
/// nines (16#9999_9999 in a DINT, 16#9999 in an INT, 16#99 in a SINT) (1756-RM018, TO_BCD). A SINT or INT source
/// converts by zero-fill; arithmetic status flags are affected (1756-RM003, TOD).
/// </summary>
public sealed class ToBcd : Instruction
{
    public override string Mnemonic => "TO_BCD";
    public override string Title => "Convert to BCD";
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.IntegerTag];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        long source = unchecked((int)context.GetZeroFilled(element.Operands[0]));
        if (source < 0)
        {
            context.StoreBits(element.Operands[1], 0);
            context.Overflow($"{element.Operands[0].Text} ({source}) is negative in TO_BCD");
        }
        else if (source > Bcd.Largest)
        {
            context.StoreBits(element.Operands[1], Bcd.AllNines);
            context.Overflow($"{element.Operands[0].Text} ({source}) is more than 99,999,999 in TO_BCD");
        }
        else
        {
            context.StoreBits(element.Operands[1], Bcd.From(source));
        }
        return true;
    }
}

/// <summary>BCD_TO (FRD before version 36) (Source, Dest): converts a BCD Source to a decimal value. A SINT or INT
/// source converts by zero-fill; arithmetic status flags are affected (1756-RM003, FRD).</summary>
public sealed class BcdTo : Instruction
{
    public override string Mnemonic => "BCD_TO";
    public override string Title => "Convert to Integer";
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.IntegerTag];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Store(element.Operands[1], Number.FromInteger(Bcd.To(context.GetZeroFilled(element.Operands[0]))));
        }
        return rungIn;
    }
}

/// <summary>
/// SCP (Input, Input Min, Input Max, Scaled Min, Scaled Max, Output): scales Input along the straight line through
/// (Input Min, Scaled Min) and (Input Max, Scaled Max), as an analog value is scaled to engineering units:
/// Output = (Input - Input Min) x (Scaled Max - Scaled Min) / (Input Max - Input Min) + Scaled Min. The Output is not
/// limited to the scaled range. PLCSim computes with REAL values; with Input Min equal to Input Max it sets S:V and
/// leaves Output unchanged (GAPS.md).
/// </summary>
public sealed class Scp : Instruction
{
    public override string Mnemonic => "SCP";
    public override string Title => "Scale with Parameters";
    public override OperandKind[] Operands =>
        [OperandKind.Source, OperandKind.Source, OperandKind.Source, OperandKind.Source, OperandKind.Source, OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var ops = element.Operands;
        double input = context.GetNumber(ops[0]).AsReal;
        double inMin = context.GetNumber(ops[1]).AsReal;
        double inMax = context.GetNumber(ops[2]).AsReal;
        double scaledMin = context.GetNumber(ops[3]).AsReal;
        double scaledMax = context.GetNumber(ops[4]).AsReal;
        if (inMax == inMin)
        {
            context.Overflow($"SCP's Input Min and Input Max are both {inMin.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
            return true;
        }
        context.Store(ops[5], Number.FromReal((input - inMin) * (scaledMax - scaledMin) / (inMax - inMin) + scaledMin));
        return true;
    }
}
