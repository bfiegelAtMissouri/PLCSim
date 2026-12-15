// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// What the FIFO and LIFO instructions share: a CONTROL whose .LEN is the most elements the stack holds and whose .POS
/// is how many it holds now, the empty and full bits that follow .POS, and copying an element with conversion.
/// </summary>
public abstract class StackInstruction : Instruction
{
    public override StructType StructureType => StructType.Control;
    public override bool IsOutput => true;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (2, [(3, "LEN"), (4, "POS")]);

    /// <summary>The CONTROL bit that keeps a load or unload from repeating while the rung stays true: .EN for a load,
    /// .EU for an unload.</summary>
    protected abstract string EnableBit { get; }

    /// <summary>The index of the array operand (FIFO or LIFO) and of the value operand (Source or Dest).</summary>
    protected abstract int ArrayIndex { get; }

    protected abstract int ValueIndex { get; }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var control = context.Resolve(element.Operands[2]);
        var enable = control.Member(EnableBit)!.Value;
        if (!rungIn)
        {
            enable.SetBool(false);
            Refresh(control);
            return false;
        }
        if (enable.GetBool())
        {
            Refresh(control);
            return true;
        }
        enable.SetBool(true);
        var em = control.Member("EM")!.Value;
        var dn = control.Member("DN")!.Value;
        long length = control.Member("LEN")!.Value.GetInteger();
        long position = control.Member("POS")!.Value.GetInteger();
        if (length <= 0 || position < 0)
        {
            em.SetBool(true);
            dn.SetBool(true);
            return true;
        }
        em.SetBool(false);
        dn.SetBool(false);
        Transfer(context, element, control, length, position);
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var control = context.Resolve(element.Operands[2]);
        control.Member(EnableBit)!.Value.SetBool(true);
        Refresh(control);
    }

    /// <summary>The load or unload, after the enable bit is set and .EM and .DN are cleared.</summary>
    protected abstract void Transfer(ScanContext context, InstructionElement element, DataRef control, long length, long position);

    /// <summary>
    /// Sets .EM and .DN from .POS, as the prescan, false-rung, and rung-stays-true paths of the flow charts do: both
    /// set with .LEN of 0 or less or a negative .POS; otherwise .EM when .POS is 0 and .DN when .POS is .LEN or more.
    /// </summary>
    protected static void Refresh(DataRef control)
    {
        long length = control.Member("LEN")!.Value.GetInteger();
        long position = control.Member("POS")!.Value.GetInteger();
        bool invalid = length <= 0 || position < 0;
        control.Member("EM")!.Value.SetBool(invalid || 0 == position);
        control.Member("DN")!.Value.SetBool(invalid || position >= length);
    }

    /// <summary>The number of elements from the array operand's element to the end of its tag.</summary>
    protected static long Size(DataRef first) => (first.Buffer.Length - first.Offset) / first.Type.Size;

    /// <summary>
    /// Copies one value to another: between numbers, converted to the destination's type (an integer keeps the low
    /// bits that fit, so a smaller integer widens by sign extension; a REAL stored in an integer rounds, ties to even);
    /// between structures, byte for byte. Arithmetic status flags are not affected.
    /// </summary>
    protected static void Copy(DataRef from, DataRef to)
    {
        if (to.Type is AtomicType && from.Type is AtomicType)
        {
            if (to.IsReal)
            {
                to.SetReal(from.IsReal ? from.GetReal() : from.GetInteger());
            }
            else
            {
                to.SetInteger(from.IsReal ? (long)Math.Round(from.GetReal(), MidpointRounding.ToEven) : from.GetInteger());
            }
            return;
        }
        int size = Math.Min(from.Type.Size, to.Type.Size);
        Array.Copy(from.Buffer, from.Offset, to.Buffer, to.Offset, size);
    }

    /// <summary>Stores an immediate value or a tag's value in an element, converted as <see cref="Copy"/> does.</summary>
    protected static void Store(ScanContext context, Operand source, DataRef to)
    {
        if (!source.IsConstant)
        {
            Copy(context.Resolve(source), to);
            return;
        }
        var value = context.GetNumber(source);
        if (to.IsReal)
        {
            to.SetReal((float)value.AsReal);
        }
        else
        {
            to.SetInteger(value.IsReal ? (long)Math.Round(value.Real, MidpointRounding.ToEven) : value.Integer);
        }
    }

    /// <summary>Sets every byte of an element to 0.</summary>
    protected static void Clear(DataRef place) => Array.Clear(place.Buffer, place.Offset, place.Type.Size);

    /// <summary>The value operand and the array's elements must be the same kind: numbers, or the same structure.</summary>
    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        if (operands.Count <= Math.Max(ArrayIndex, ValueIndex) || operands[ArrayIndex].IsConstant)
        {
            return null;
        }
        DataRef array;
        try
        {
            array = resolve(operands[ArrayIndex]);
        }
        catch (OperandException)
        {
            return null;
        }
        if (operands[ValueIndex].IsConstant)
        {
            return array.Type is StructType ? $"{array.Type} elements cannot be loaded from a number" : null;
        }
        DataRef value;
        try
        {
            value = resolve(operands[ValueIndex]);
        }
        catch (OperandException)
        {
            return null;
        }
        if (value.IsBoolean)
        {
            return $"{operands[ValueIndex].Text} must be a number or a structure, not a BOOL";
        }
        bool numbers = array.Type is AtomicType && value.Type is AtomicType;
        return numbers || array.Type == value.Type
            ? null
            : $"{operands[ValueIndex].Text} ({value.Type}) and the array's elements ({array.Type}) must both be numbers or the same structure";
    }
}

/// <summary>
/// FFL (Source, FIFO, Control, Length, Position): on a false-to-true rung, adds Source at the end of the FIFO: .POS
/// goes up by one and Source is stored in FIFO[.POS - 1]; when the FIFO is already full (.POS would pass .LEN), .POS
/// stays and nothing is loaded. .DN is set when .POS reaches .LEN and .EM when .POS is 0. An element past the end of
/// the array is major fault type 4, code 20. Prescan sets .EN so the first scan does not load (1756-RM018, FFL).
/// </summary>
public sealed class Ffl : StackInstruction
{
    public override string Mnemonic => "FFL";
    public override string Title => "FIFO Load";
    public override OperandKind[] Operands =>
        [OperandKind.Parameter, OperandKind.AnyArray, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    protected override string EnableBit => "EN";
    protected override int ArrayIndex => 1;
    protected override int ValueIndex => 0;

    protected override void Transfer(ScanContext context, InstructionElement element, DataRef control, long length, long position)
    {
        Load(context, element, control, length, position);
    }

    /// <summary>The load that FFL and LFL share (their flow charts are the same).</summary>
    internal static void Load(ScanContext context, InstructionElement element, DataRef control, long length, long position)
    {
        var posRef = control.Member("POS")!.Value;
        ++position;
        if (position >= length)
        {
            control.Member("DN")!.Value.SetBool(true);
        }
        if (position > length)
        {
            return;
        }
        posRef.SetInteger(position);
        Store(context, element.Operands[0], context.Element(context.Resolve(element.Operands[1]), position - 1));
    }
}

/// <summary>
/// FFU (FIFO, Dest, Control, Length, Position): on a false-to-true rung, takes the first element of the FIFO: Dest
/// gets FIFO[0], .POS goes down by one, and the elements FIFO[1] to FIFO[.LEN - 1] each move down one place (the last
/// keeps its value). From an empty FIFO (.POS of 0), Dest gets 0. .EM is set when the FIFO becomes empty; a .POS past
/// .LEN is first set to .LEN. A .LEN past the end of the array is major fault type 4, code 20. Prescan sets .EU so the
/// first scan does not unload (1756-RM018, FFU).
/// </summary>
public sealed class Ffu : StackInstruction
{
    public override string Mnemonic => "FFU";
    public override string Title => "FIFO Unload";
    public override OperandKind[] Operands =>
        [OperandKind.AnyArray, OperandKind.ParameterTag, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    protected override string EnableBit => "EU";
    protected override int ArrayIndex => 0;
    protected override int ValueIndex => 1;

    protected override void Transfer(ScanContext context, InstructionElement element, DataRef control, long length, long position)
    {
        var posRef = control.Member("POS")!.Value;
        if (position <= 1)
        {
            control.Member("EM")!.Value.SetBool(true);
        }
        if (position > length)
        {
            position = length;
            posRef.SetInteger(position);
        }
        var first = context.Resolve(element.Operands[0]);
        if (length > Size(first))
        {
            throw context.Major(4, 20, $"FFU's Length ({length}) is past the end of the array ({Size(first)} elements).");
        }
        var dest = context.Resolve(element.Operands[1]);
        if (position < 1)
        {
            Clear(dest);
            return;
        }
        Copy(first, dest);
        posRef.SetInteger(position - 1);
        for (long i = 1; i < length; ++i)
        {
            Copy(context.Element(first, i), context.Element(first, i - 1));
        }
    }
}

/// <summary>
/// LFL (Source, LIFO, Control, Length, Position): on a false-to-true rung, adds Source at the top of the LIFO, as FFL
/// does: .POS goes up by one and Source is stored in LIFO[.POS - 1], unless the LIFO is already full (1756-RM018,
/// LFL).
/// </summary>
public sealed class Lfl : StackInstruction
{
    public override string Mnemonic => "LFL";
    public override string Title => "LIFO Load";
    public override OperandKind[] Operands =>
        [OperandKind.Parameter, OperandKind.AnyArray, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    protected override string EnableBit => "EN";
    protected override int ArrayIndex => 1;
    protected override int ValueIndex => 0;

    protected override void Transfer(ScanContext context, InstructionElement element, DataRef control, long length, long position) =>
        Ffl.Load(context, element, control, length, position);
}

/// <summary>
/// LFU (LIFO, Dest, Control, Length, Position): on a false-to-true rung, takes the top of the LIFO: .POS goes down by
/// one, Dest gets LIFO[.POS], and that element is set to 0. From an empty LIFO (.POS of 0), Dest gets 0. .EM is set
/// when the LIFO becomes empty; a .POS past .LEN is first set to .LEN. A .LEN past the end of the array is major fault
/// type 4, code 20. Prescan sets .EU so the first scan does not unload. This follows the 1756-RM003 flow chart and the
/// example of both editions; 1756-RM018's chart steps .POS up first (GAPS.md).
/// </summary>
public sealed class Lfu : StackInstruction
{
    public override string Mnemonic => "LFU";
    public override string Title => "LIFO Unload";
    public override OperandKind[] Operands =>
        [OperandKind.AnyArray, OperandKind.ParameterTag, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    protected override string EnableBit => "EU";
    protected override int ArrayIndex => 0;
    protected override int ValueIndex => 1;

    protected override void Transfer(ScanContext context, InstructionElement element, DataRef control, long length, long position)
    {
        var posRef = control.Member("POS")!.Value;
        if (position <= 1)
        {
            control.Member("EM")!.Value.SetBool(true);
        }
        var dest = context.Resolve(element.Operands[1]);
        if (position < 1)
        {
            Clear(dest);
            return;
        }
        if (position > length)
        {
            position = length;
        }
        --position;
        posRef.SetInteger(position);
        var first = context.Resolve(element.Operands[0]);
        if (length > Size(first))
        {
            throw context.Major(4, 20, $"LFU's Length ({length}) is past the end of the array ({Size(first)} elements).");
        }
        var top = context.Element(first, position);
        Copy(top, dest);
        Clear(top);
    }
}
