// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// A one-source math instruction with Source and Dest (ABS, NEG, SQRT). An integer source is computed as a DINT; a
/// REAL source as a REAL. SQRT takes the square root of the absolute value of a negative source; into an integer
/// destination it truncates the root of an integer source and rounds the root of a REAL source, and into a REAL
/// destination it keeps the fraction (1756-RM003, SQR).
/// </summary>
public sealed class UnaryMath(string mnemonic, string title, Func<long, long> integer, Func<double, double> real,
    bool realIntoRealDest = false) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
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
        if (source.IsReal || (realIntoRealDest && context.Resolve(dest).IsReal))
        {
            context.Store(dest, Number.FromReal(real(source.AsReal)));
        }
        else
        {
            Arithmetic.StoreDint(context, dest, integer(source.Integer), Mnemonic);
        }
        return true;
    }

    public static UnaryMath Abs() => new("ABS", "Absolute Value", Math.Abs, Math.Abs);

    public static UnaryMath Neg() => new("NEG", "Negate", value => -value, value => -value);

    public static UnaryMath Sqrt() => new("SQRT", "Square Root", value => (long)Math.Sqrt(Math.Abs((double)value)),
        value => Math.Sqrt(Math.Abs(value)), realIntoRealDest: true);
}

/// <summary>
/// A math function with Source and Dest that always computes a REAL result (SIN, COS, TAN in radians; ASIN, ACOS,
/// ATAN giving radians; LN; LOG; DEG, Source*180/pi, and RAD, Source*pi/180, from 1756-RM018 Math Conversion).
/// A source outside the function's valid range stores a value with no finite REAL form, which sets the overflow
/// status and records minor fault type 4, code 4:
/// <list type="bullet">
/// <item>ASIN or ACOS of a source outside -1 to 1 stores NaN (1756-RM018, ASIN and ACOS).</item>
/// <item>LN or LOG of 0 stores negative infinity, as a lab 1769-L16ER does for LN(0); of a negative source, NaN
/// (GAPS.md).</item>
/// <item>SIN, COS, or TAN of a source outside -205887.4 to 205887.4 (1756-RM003) stores positive infinity, as a lab
/// 1769-L16ER does for SIN(300000.0) (GAPS.md).</item>
/// </list>
/// </summary>
public sealed class RealFunction(string mnemonic, string title, Func<double, double> function, Func<double, bool> valid,
    Func<double, double>? invalidResult = null) : Instruction
{
    private const double TrigonometricLimit = 205887.4;

    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        double source = context.GetNumber(element.Operands[0]).AsReal;
        double result = valid(source) || null == invalidResult ? function(source) : invalidResult(source);
        context.Store(element.Operands[1], Number.FromReal(result));
        return true;
    }

    private static bool Trigonometric(double x) => x is >= -TrigonometricLimit and <= TrigonometricLimit;

    private static bool Unit(double x) => x is >= -1 and <= 1;

    private static double Infinite(double _) => double.PositiveInfinity;

    private static double NotANumber(double _) => double.NaN;

    private static double LogOfZeroOrLess(double x) => 0 == x ? double.NegativeInfinity : double.NaN;

    public static IEnumerable<RealFunction> All() =>
    [
        new("SIN", "Sine", Math.Sin, Trigonometric, Infinite),
        new("COS", "Cosine", Math.Cos, Trigonometric, Infinite),
        new("TAN", "Tangent", Math.Tan, Trigonometric, Infinite),
        new("ASIN", "Arcsine", Math.Asin, Unit, NotANumber),
        new("ACOS", "Arccosine", Math.Acos, Unit, NotANumber),
        new("ATAN", "Arctangent", Math.Atan, _ => true),
        new("LN", "Natural Log", Math.Log, x => x > 0, LogOfZeroOrLess),
        new("LOG", "Log Base 10", Math.Log10, x => x > 0, LogOfZeroOrLess),
        new("DEG", "Radians To Degrees", x => x * 180.0 / Math.PI, _ => true),
        new("RAD", "Degrees To Radians", x => x * Math.PI / 180.0, _ => true),
    ];
}

/// <summary>
/// EXPT (XPY before version 36) (Source X, Source Y, Dest): X to the power Y. X**0 is 1 and 0**Y is 0. A negative X
/// with a fractional Y is a minor fault (type 4, code 4) and leaves Dest unchanged. Integer sources into an integer
/// destination are computed with integers (see GAPS.md for a negative exponent).
/// </summary>
public sealed class Expt : Instruction
{
    public override string Mnemonic => "EXPT";
    public override string Title => "X To Power Of Y";
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.Source, OperandKind.Destination];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var x = context.GetNumber(element.Operands[0]);
        var y = context.GetNumber(element.Operands[1]);
        var dest = element.Operands[2];
        if (x.IsReal || y.IsReal || context.Resolve(dest).IsReal)
        {
            double result = Expression.RealPower(x.AsReal, y.AsReal);
            if (double.IsNaN(result))
            {
                context.Overflow($"{element.Operands[0].Text} is negative and {element.Operands[1].Text} is not an integer in EXPT");
                return true;
            }
            context.Store(dest, Number.FromReal(result));
            return true;
        }
        Arithmetic.StoreDint(context, dest, Expression.IntegerPower(x.Integer, y.Integer), Mnemonic);
        return true;
    }
}

/// <summary>
/// MEQ (Source, Mask, Compare): true when Source and Compare are equal in the bits that are 1 in Mask. SINT and INT
/// tags convert to 32 bits by zero-fill (1756-RM003, MEQ). Arithmetic status flags are not affected.
/// </summary>
public sealed class Meq : Instruction
{
    public override string Mnemonic => "MEQ";
    public override string Title => "Mask Equal";
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.Integer, OperandKind.Integer];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        long source = context.GetZeroFilled(element.Operands[0]);
        long mask = context.GetZeroFilled(element.Operands[1]);
        long compare = context.GetZeroFilled(element.Operands[2]);
        return (source & mask) == (compare & mask);
    }
}

/// <summary>CPT (Dest, Expression): evaluates the expression and stores the result in Dest when the rung is true. A
/// REAL Dest makes the whole expression REAL (1756-RM018, CPT), so CPT(Ratio, 7/2) stores 3.5.</summary>
public sealed class Cpt : Instruction
{
    public override string Mnemonic => "CPT";
    public override string Title => "Compute";
    public override OperandKind[] Operands => [OperandKind.Destination, OperandKind.Expression];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var result = element.Expression!.Evaluate(context, out string? overflow, context.Resolve(element.Operands[0]).IsReal);
        context.Store(element.Operands[0], result);
        if (null != overflow)
        {
            context.Overflow($"{overflow} in CPT");
        }
        return true;
    }
}

/// <summary>
/// CMP (Expression): true when the expression is true. An expression without a comparison is true when its value is
/// not zero (1756-RM003, CMP).
/// </summary>
public sealed class Cmp : Instruction
{
    public override string Mnemonic => "CMP";
    public override string Title => "Compare";
    public override OperandKind[] Operands => [OperandKind.Expression];

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var result = element.Expression!.Evaluate(context, out string? overflow);
        if (null != overflow)
        {
            context.Overflow($"{overflow} in CMP");
        }
        return 0 != result.AsReal;
    }
}
