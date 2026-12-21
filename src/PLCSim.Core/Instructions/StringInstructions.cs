// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Globalization;
using System.Text.RegularExpressions;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// What the ASCII string and conversion instructions share: each works when its rung is true and passes its rung
/// condition on. A Source whose .LEN is above its DATA size is minor fault type 4, code 51, and the instruction does
/// nothing. A result longer than Dest is cut to fit with a minor fault: code 51 for CONCAT, as its flow chart shows,
/// and code 52 for the others, where 1756-RM018 gives the code but not what Dest then holds (GAPS.md).
/// </summary>
public abstract class StringInstruction(string mnemonic, string title, params OperandKind[] operands) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => operands;
    public override bool IsOutput => true;

    /// <summary>Does the instruction's work.</summary>
    protected abstract void Run(ScanContext context, Operand[] operands);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            Run(context, element.Operands);
        }
        return rungIn;
    }

    /// <summary>The characters of a string operand, or null after recording minor fault type 4, code 51 when its .LEN
    /// is not valid.</summary>
    internal static string? Read(ScanContext context, Operand operand)
    {
        string? text = context.Resolve(operand).GetText();
        if (null == text)
        {
            context.Minor(4, 51, $"{operand.Text}.LEN is outside 0 to {context.Resolve(operand).StringSize}.");
        }
        return text;
    }

    /// <summary>Stores a result, cut to Dest's size with a minor fault when it is longer.</summary>
    protected static void Write(ScanContext context, Operand dest, string text, int faultCode = 52)
    {
        int size = context.Resolve(dest).StringSize;
        if (text.Length > size)
        {
            context.Minor(4, faultCode, $"The result ({text.Length} characters) is longer than {dest.Text}.");
            text = text[..size];
        }
        context.Resolve(dest).SetText(text);
    }

    /// <summary>Records minor fault type 4, code 56: a Start or Quantity that is not valid.</summary>
    protected static void Invalid(ScanContext context, string message) => context.Minor(4, 56, message);
}

/// <summary>CONCAT (Source A, Source B, Dest): Source A's characters followed by Source B's (1756-RM018, CONCAT).</summary>
public sealed class Concat() : StringInstruction("CONCAT", "String Concatenate", OperandKind.String, OperandKind.String, OperandKind.String)
{
    protected override void Run(ScanContext context, Operand[] operands)
    {
        if (Read(context, operands[0]) is { } a && Read(context, operands[1]) is { } b)
        {
            Write(context, operands[2], a + b, 51);
        }
    }
}

/// <summary>
/// MID and DELETE (Source, Quantity, Start, Dest): MID copies Quantity characters of Source from position Start (the
/// first is 1) to Dest; DELETE copies all the others. Start must be 1 or more, and Start plus Quantity at most the
/// length of Source plus 1; otherwise minor fault type 4, code 56, and Dest is unchanged (1756-RM018, MID, DELETE).
/// </summary>
public sealed class Substring(bool delete) : StringInstruction(delete ? "DELETE" : "MID",
    delete ? "Delete Characters From String" : "Extract part of String",
    OperandKind.String, OperandKind.Integer, OperandKind.Integer, OperandKind.String)
{
    protected override void Run(ScanContext context, Operand[] operands)
    {
        if (Read(context, operands[0]) is not { } source)
        {
            return;
        }
        long quantity = context.GetSignExtended(operands[1]);
        long start = context.GetSignExtended(operands[2]);
        if (start < 1 || quantity < 0 || start + quantity > source.Length + 1)
        {
            Invalid(context, $"{Mnemonic}: Start {start} and Quantity {quantity} do not fit in {operands[0].Text} ({source.Length} characters).");
            return;
        }
        int from = (int)start - 1;
        Write(context, operands[3], delete ? source.Remove(from, (int)quantity) : source.Substring(from, (int)quantity));
    }
}

/// <summary>
/// INSERT (Source A, Source B, Start, Dest): Source A with Source B's characters put in at position Start. A Start below
/// 1 or past the end of Source A is minor fault type 4, code 56, and Dest is unchanged (1756-RM018, INSERT).
/// </summary>
public sealed class InsertString() : StringInstruction("INSERT", "Insert String into a String",
    OperandKind.String, OperandKind.String, OperandKind.Integer, OperandKind.String)
{
    protected override void Run(ScanContext context, Operand[] operands)
    {
        if (Read(context, operands[0]) is not { } a || Read(context, operands[1]) is not { } b)
        {
            return;
        }
        long start = context.GetSignExtended(operands[2]);
        if (start < 1 || start > a.Length + 1)
        {
            Invalid(context, $"INSERT: Start {start} is not a position in {operands[0].Text} ({a.Length} characters).");
            return;
        }
        Write(context, operands[3], a.Insert((int)start - 1, b));
    }
}

/// <summary>
/// FIND (Source, Search, Start, Result): the position in Source (the first is 1) where Search first stands at or after
/// Start, or 0 when it does not. An empty Source, or a Start outside 1 to the DATA size, is minor fault type 4, code 56,
/// and Result is unchanged. Arithmetic status flags are not affected (1756-RM018, FIND).
/// </summary>
public sealed class FindString() : StringInstruction("FIND", "Find a String",
    OperandKind.String, OperandKind.String, OperandKind.Integer, OperandKind.IntegerTag)
{
    protected override void Run(ScanContext context, Operand[] operands)
    {
        if (Read(context, operands[0]) is not { } source || Read(context, operands[1]) is not { } search)
        {
            return;
        }
        long start = context.GetSignExtended(operands[2]);
        int size = context.Resolve(operands[0]).StringSize;
        if (0 == source.Length || start < 1 || start > size)
        {
            Invalid(context, 0 == source.Length ? $"FIND: {operands[0].Text} is empty." : $"FIND: Start {start} is outside 1 to {size}.");
            return;
        }
        int found = 0 == search.Length || start > source.Length ? -1 : source.IndexOf(search, (int)start - 1, StringComparison.Ordinal);
        context.Resolve(operands[3]).SetInteger(found + 1);
    }
}

/// <summary>UPPER and LOWER (Source, Dest): Source with its letters changed to upper or lower case (1756-RM018).</summary>
public sealed class ChangeCase(bool upper) : StringInstruction(upper ? "UPPER" : "LOWER", upper ? "Upper Case" : "Lower Case",
    OperandKind.String, OperandKind.String)
{
    protected override void Run(ScanContext context, Operand[] operands)
    {
        if (Read(context, operands[0]) is { } source)
        {
            Write(context, operands[1], string.Concat(source.Select(c =>
                upper && char.IsAsciiLetterLower(c) ? (char)(c - 32) : !upper && char.IsAsciiLetterUpper(c) ? (char)(c + 32) : c)));
        }
    }
}

/// <summary>
/// DTOS and RTOS (Source, Dest): a number as characters. DTOS writes an integer, converting a REAL Source to a DINT
/// first. RTOS writes a REAL with nine significant digits, as the reference's example does (15.3001 gives 15.3001003);
/// how the controller writes very large and very small values is in GAPS.md (1756-RM018, DTOS, RTOS).
/// </summary>
public sealed class NumberToString(bool real) : StringInstruction(real ? "RTOS" : "DTOS", real ? "Real to String" : "DINT to String",
    OperandKind.Source, OperandKind.String)
{
    protected override void Run(ScanContext context, Operand[] operands)
    {
        var value = context.GetNumber(operands[0]);
        Write(context, operands[1], real
            ? ((float)value.AsReal).ToString("G9", CultureInfo.InvariantCulture)
            : (value.IsReal ? unchecked((int)(long)Math.Round(value.AsReal, MidpointRounding.ToEven)) : value.Integer).ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>
/// STOD and STOR (Source, Dest): the first number in Source, skipping characters before it other than a minus sign in
/// front of it. STOD takes the digits of a whole number, and STOR a decimal point and digits after it too. Dest is 0
/// when Source has no number. A number beyond Dest's limits is minor fault type 4, code 53, and leaves Dest 0
/// (1756-RM018, STOD, STOR; what Dest holds after that fault is in GAPS.md).
/// </summary>
public sealed partial class StringToNumber(bool real) : StringInstruction(real ? "STOR" : "STOD", real ? "String to Real" : "String To DINT",
    OperandKind.String, OperandKind.Destination)
{
    [GeneratedRegex(@"-?[0-9]+")]
    private static partial Regex Whole();

    [GeneratedRegex(@"-?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?")]
    private static partial Regex Decimal();

    protected override void Run(ScanContext context, Operand[] operands)
    {
        if (Read(context, operands[0]) is not { } source)
        {
            return;
        }
        var match = (real ? Decimal() : Whole()).Match(source);
        double value = match.Success ? double.Parse(match.Value, CultureInfo.InvariantCulture) : 0;
        var dest = context.Resolve(operands[1]);
        double limit = dest.IsReal ? float.MaxValue : dest.IsBoolean ? 1 : Math.Pow(2, 8 * dest.Type.Size - 1) - 1;
        double lowest = dest.IsReal ? -limit : dest.IsBoolean ? 0 : -limit - 1;
        bool fits = value >= lowest && value <= limit;
        context.Store(operands[1], !fits ? Number.FromInteger(0) : real ? Number.FromReal(value) : Number.FromInteger((long)value));
        if (!fits)
        {
            context.Minor(4, 53, $"{match.Value} is beyond the limits of {operands[1].Text}.");
        }
    }
}
