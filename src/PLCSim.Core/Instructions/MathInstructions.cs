// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>A comparison of two sources (EQU, NEQ, LES, LEQ, GRT, GEQ). Mixed REAL and integer operands compare as
/// REAL values.</summary>
public sealed class Compare(string mnemonic, string title, Func<double, double, bool> test) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Source];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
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
/// LIM (Low Limit, Test, High Limit): when Low ≤ High, true while Low ≤ Test ≤ High; when Low &gt; High, true while
/// Test ≥ Low or Test ≤ High (outside the band).
/// </summary>
public sealed class Lim : Instruction
{
    public override string Mnemonic => "LIM";
    public override string Title => "Limit";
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

/// <summary>MOV (Source, Dest): copies Source to Dest when the rung is true.</summary>
public sealed class Mov : Instruction
{
    public override string Mnemonic => "MOV";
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
/// A two-source arithmetic instruction (ADD, SUB, MUL, DIV) with Source A, Source B, and Dest. Integer sources are
/// computed as DINTs: a result outside the DINT range wraps and sets the overflow status. Any REAL source makes the
/// computation REAL.
/// </summary>
public sealed class Arithmetic(string mnemonic, string title, Func<long, long, long?> integer, Func<double, double, double> real)
    : Instruction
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
        if (a.IsReal || b.IsReal)
        {
            context.Store(dest, Number.FromReal(real(a.AsReal, b.AsReal)));
            return true;
        }
        long? result = integer(a.Integer, b.Integer);
        if (null == result)
        {
            // Integer division by zero: minor fault, with Dest set as GAPS.md describes.
            context.Store(dest, Number.FromInteger(-1));
            context.Overflow($"{element.Operands[1].Text} is 0 in {Mnemonic}");
            return true;
        }
        long wide = result.Value;
        int wrapped = unchecked((int)wide);
        context.Store(dest, Number.FromInteger(wrapped));
        if (wrapped != wide)
        {
            context.Overflow($"{Mnemonic} result {wide} is outside the DINT range");
        }
        return true;
    }

    public static Arithmetic Add() => new("ADD", "Add", (a, b) => a + b, (a, b) => a + b);

    public static Arithmetic Sub() => new("SUB", "Subtract", (a, b) => a - b, (a, b) => a - b);

    public static Arithmetic Mul() => new("MUL", "Multiply", (a, b) => a * b, (a, b) => a * b);

    /// <summary>Integer division truncates toward zero.</summary>
    public static Arithmetic Div() => new("DIV", "Divide", (a, b) => 0 == b ? null : a / b, (a, b) => a / b);
}

/// <summary>The instructions PLCSim knows, by mnemonic.</summary>
public static class InstructionSet
{
    private static readonly Dictionary<string, Instruction> all = new Instruction[]
    {
        new Xic(), new Xio(), new Ote(), new Otl(), new Otu(), new Ons(), new Osr(), new Osf(), new Nop(), new Afi(),
        new Ton(), new Tof(), new Rto(), new Ctu(), new Ctd(), new Res(),
        new Compare("EQU", "Equal", (a, b) => a == b),
        new Compare("NEQ", "Not Equal", (a, b) => a != b),
        new Compare("LES", "Less Than", (a, b) => a < b),
        new Compare("LEQ", "Less Than or Equal", (a, b) => a <= b),
        new Compare("GRT", "Greater Than", (a, b) => a > b),
        new Compare("GEQ", "Greater Than or Equal", (a, b) => a >= b),
        new Lim(), new Mov(), new Clr(),
        Arithmetic.Add(), Arithmetic.Sub(), Arithmetic.Mul(), Arithmetic.Div(),
    }.ToDictionary(instruction => instruction.Mnemonic, StringComparer.OrdinalIgnoreCase);

    public static Instruction? Find(string mnemonic) => all.GetValueOrDefault(mnemonic);

    public static IEnumerable<Instruction> All => all.Values;
}
