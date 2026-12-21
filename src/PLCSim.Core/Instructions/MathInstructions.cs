// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>A comparison of two sources (EQ, NE, LT, LE, GT, GE; EQU, NEQ, LES, LEQ, GRT, and GEQ before Logix
/// Designer version 36). Mixed REAL and integer operands compare as REAL values. Two STRING tags compare character by
/// character by their ASCII codes, as in a telephone directory, so case matters (1756-RM018).</summary>
public sealed class Compare(string mnemonic, string title, Func<double, double, bool> test) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => [OperandKind.SourceOrString, OperandKind.SourceOrString];

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        bool IsString(Operand operand) => !operand.IsConstant && resolve(operand).IsString;
        return IsString(operands[0]) == IsString(operands[1]) ? null : $"{mnemonic} compares two numbers or two STRING tags, not one of each.";
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        if (!element.Operands[0].IsConstant && context.Resolve(element.Operands[0]).IsString)
        {
            return StringInstruction.Read(context, element.Operands[0]) is { } first
                && StringInstruction.Read(context, element.Operands[1]) is { } second
                && test(string.CompareOrdinal(first, second), 0);
        }
        var a = context.GetNumber(element.Operands[0]);
        var b = context.GetNumber(element.Operands[1]);
        if (!a.IsReal && !b.IsReal)
        {
            return test(a.Integer, b.Integer);
        }
        return test(a.AsReal, b.AsReal);
    }
}

/// <summary>
/// LIMIT (LIM before version 36) (Low Limit, Test, High Limit): when Low ≤ High, true while Low ≤ Test ≤ High; when Low &gt; High, true while
/// Test ≥ Low or Test ≤ High (outside the band).
/// </summary>
public sealed class Lim : Instruction
{
    public override string Mnemonic => "LIMIT";
    public override string Title => "Limit Test";
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Source, OperandKind.Source];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        double low = context.GetNumber(element.Operands[0]).AsReal;
        double test = context.GetNumber(element.Operands[1]).AsReal;
        double high = context.GetNumber(element.Operands[2]).AsReal;
        return low <= high ? low <= test && test <= high : test >= low || test <= high;
    }
}

/// <summary>MOVE (MOV before version 36) (Source, Dest): copies Source to Dest when the rung is true.</summary>
public sealed class Mov : Instruction
{
    public override string Mnemonic => "MOVE";
    public override string Title => "Move";
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Store(element.Operands[1], context.GetNumber(element.Operands[0]));
        }
        return rungIn;
    }
}

/// <summary>CLR (Dest): sets Dest to 0 when the rung is true.</summary>
public sealed class Clr : Instruction
{
    public override string Mnemonic => "CLR";
    public override string Title => "Clear";
    public override OperandKind[] Operands => [OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Store(element.Operands[0], Number.FromInteger(0));
        }
        return rungIn;
    }
}

/// <summary>
/// A two-source arithmetic instruction (ADD, SUB, MUL, DIV, MOD) with Source A, Source B, and Dest. Integer sources
/// are computed as DINTs: a result outside the DINT range wraps and sets the overflow status. Any REAL source makes the
/// computation REAL. DIV and MUL into a REAL destination compute a REAL result even from integer sources, as the
/// reference's DIV example shows and a lab 1769-L16ER shows for MUL (an integer destination truncates the quotient).
/// </summary>
/// <remarks>
/// A divisor of zero (DIV and MOD) is a minor fault, type 4, code 4. With all-integer operands the destination is set
/// to Source A; with a REAL operand the REAL result is infinite, which a REAL destination holds and an integer
/// destination receives as -1 (positive) or 0 (negative), as 1756-RM003 tabulates.
/// </remarks>
public sealed class Arithmetic(string mnemonic, string title, Func<long, long, long?> integer, Func<double, double, double> real,
    bool realIntoRealDest = false, Func<long, long, bool>? carry = null) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Source, OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var a = context.GetNumber(element.Operands[0]);
        var b = context.GetNumber(element.Operands[1]);
        var dest = element.Operands[2];
        if (a.IsReal || b.IsReal || (realIntoRealDest && context.Resolve(dest).IsReal))
        {
            context.Store(dest, Number.FromReal(real(a.AsReal, b.AsReal)));
            return true;
        }
        long? result = integer(a.Integer, b.Integer);
        if (null == result)
        {
            // Integer division by zero: minor fault, and Dest is set to Source A.
            context.Store(dest, a);
            context.Overflow($"{element.Operands[1].Text} is 0 in {Mnemonic}");
            return true;
        }
        StoreDint(context, dest, result.Value, Mnemonic);
        if (null != carry && carry(a.Integer, b.Integer))
        {
            context.Controller.Status.C = true;
        }
        return true;
    }

    /// <summary>Stores an integer result computed as a DINT: a value outside the DINT range wraps and sets the
    /// overflow status.</summary>
    internal static void StoreDint(ScanContext context, Operand dest, long wide, string mnemonic)
    {
        int wrapped = unchecked((int)wide);
        context.Store(dest, Number.FromInteger(wrapped));
        if (wrapped != wide)
        {
            context.Overflow($"{mnemonic} result {wide} is outside the DINT range");
        }
    }

    /// <summary>
    /// ADD with integer operands sets S:C on a carry out of the most significant bit (1756-RM018, Math status flags),
    /// taken here as bit 31 of the DINT the sum is computed in: the two values added as unsigned 32-bit numbers exceed
    /// 32 bits (GAPS.md).
    /// </summary>
    public static Arithmetic Add() => new("ADD", "Add", (a, b) => a + b, (a, b) => a + b,
        carry: (a, b) => (ulong)unchecked((uint)a) + unchecked((uint)b) > uint.MaxValue);

    /// <summary>SUB with integer operands sets S:C on a borrow (1756-RM018, Monitor Status Flags): Source B, as an
    /// unsigned 32-bit number, is larger than Source A (GAPS.md).</summary>
    public static Arithmetic Sub() => new("SUB", "Subtract", (a, b) => a - b, (a, b) => a - b,
        carry: (a, b) => unchecked((uint)a) < unchecked((uint)b));

    /// <summary>MUL into a REAL destination computes a REAL product even from integer sources: on a lab 1769-L16ER,
    /// MUL(100000,100000,RealTag) stores 1.0e10, not the wrapped DINT product.</summary>
    public static Arithmetic Mul() => new("MUL", "Multiply", (a, b) => a * b, (a, b) => a * b, realIntoRealDest: true);

    /// <summary>Integer division truncates toward zero.</summary>
    public static Arithmetic Div() => new("DIV", "Divide", (a, b) => 0 == b ? null : a / b, (a, b) => a / b, realIntoRealDest: true);

    /// <summary>MOD: Dest = Source A - (TRN(Source A / Source B) * Source B), the remainder with the sign of Source A.</summary>
    public static Arithmetic Mod() => new("MOD", "Modulo", (a, b) => 0 == b ? null : a % b,
        (a, b) => 0 == b ? a / b : a - Math.Truncate(a / b) * b);
}
