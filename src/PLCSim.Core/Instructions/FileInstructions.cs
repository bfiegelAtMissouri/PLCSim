// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Buffers.Binary;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// COP (Source, Dest, Length): copies Length elements of Dest's data type, byte for byte, from Source to Dest. The
/// copy goes forward one byte at a time, so a copy into the next element of the same array repeats the first element
/// (the reference's example 5), and it stops at the end of the Dest array or tag without a fault. Source and Dest
/// should be the same data type; arithmetic status flags are not affected (1756-RM003, COP). What a Source shorter
/// than the copy gives for the rest is "unpredictable"; PLCSim stops at the end of the Source tag (GAPS.md). CPS is the
/// same copy made without interruption, so I/O updates and other tasks cannot change Source or Dest part way through
/// (1756-RM018, COP and CPS); PLCSim updates I/O only between scans, so the two behave the same.
/// </summary>
public sealed class Cop(bool synchronous = false) : Instruction
{
    public override string Mnemonic => synchronous ? "CPS" : "COP";
    public override string Title => synchronous ? "File Synchronous Copy" : "File Copy";
    /// <summary>Length is a SINT, INT, or DINT, immediate or tag (1756-RM018, COP).</summary>
    public override OperandKind[] Operands => [OperandKind.AnyTag, OperandKind.AnyTag, OperandKind.Integer];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var source = context.Resolve(element.Operands[0]);
        var dest = context.Resolve(element.Operands[1]);
        long elements = context.GetSignExtended(element.Operands[2]);
        long bytes = Math.Min(Math.Max(0, elements) * dest.Type.Size, dest.Buffer.Length - dest.Offset);
        for (long i = 0; i < bytes && source.Offset + i < source.Buffer.Length; ++i)
        {
            dest.Buffer[dest.Offset + i] = source.Buffer[source.Offset + i];
        }
        return true;
    }
}

/// <summary>
/// FLL (Source, Dest, Length): fills Length elements starting at Dest with Source. A SINT, INT, DINT, or REAL Dest
/// receives Source converted to its type (an integer keeps the low bits that fit: a DINT 16#1234_5678 fills a SINT
/// with 16#78); a structure Dest is filled with Source's bytes, repeated, unconverted. The fill stops at the end of
/// the Dest array or tag without a fault; arithmetic status flags are not affected (1756-RM003, FLL). Length is a SINT,
/// INT, or DINT, immediate or tag (1756-RM018, FLL).
/// </summary>
public sealed class Fll : Instruction
{
    public override string Mnemonic => "FLL";
    public override string Title => "File Fill";
    public override OperandKind[] Operands => [OperandKind.Source, OperandKind.AnyTag, OperandKind.Integer];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var sourceOperand = element.Operands[0];
        var dest = context.Resolve(element.Operands[1]);
        long elements = context.GetSignExtended(element.Operands[2]);
        long end = Math.Min(dest.Offset + Math.Max(0, elements) * dest.Type.Size, dest.Buffer.Length);
        if (dest.Type is AtomicType atomic && !dest.IsBit)
        {
            var value = context.GetNumber(sourceOperand);
            for (long offset = dest.Offset; offset + atomic.Size <= end; offset += atomic.Size)
            {
                var place = new DataRef(dest.Buffer, (int)offset, atomic);
                if (place.IsReal)
                {
                    place.SetReal((float)value.AsReal);
                }
                else
                {
                    place.SetInteger(value.IsReal ? (long)Math.Round(value.Real, MidpointRounding.ToEven) : value.Integer);
                }
            }
            return true;
        }
        byte[] pattern = SourceBytes(context, sourceOperand);
        for (long offset = dest.Offset, i = 0; offset < end; ++offset, ++i)
        {
            dest.Buffer[offset] = pattern[i % pattern.Length];
        }
        return true;
    }

    /// <summary>Source's bytes in its own type: an immediate integer as a DINT, an immediate REAL as a REAL.</summary>
    private static byte[] SourceBytes(ScanContext context, Operand operand)
    {
        if (operand.IsConstant)
        {
            var bytes = new byte[4];
            if (operand.IsRealConstant)
            {
                BinaryPrimitives.WriteSingleLittleEndian(bytes, (float)operand.Constant!.Value);
            }
            else
            {
                BinaryPrimitives.WriteInt32LittleEndian(bytes, unchecked((int)(long)operand.Constant!.Value));
            }
            return bytes;
        }
        var place = context.Resolve(operand);
        return place.IsBit ? [place.GetBool() ? (byte)1 : (byte)0] : place.Buffer.AsSpan(place.Offset, place.Type.Size).ToArray();
    }
}

/// <summary>
/// BSL and BSR (Array, Control, Source Bit, Length): on a false-to-true rung, shift the Length bits that start at bit
/// 0 of Array one position, across DINTs, following the true-rung flow chart of 1756-RM018. .EN is set and the other
/// status bits cleared; then .LEN of 0 sets .DN, sets .POS to 0, and copies Source Bit to .UL; a negative .LEN sets
/// .ER; a .LEN past the end of the array is major fault type 4, code 20. Otherwise BSL moves the uppermost bit to .UL,
/// shifts the rest left, and loads Source Bit into bit 0; BSR moves bit 0 to .UL, shifts the rest right, and loads
/// Source Bit into the uppermost bit; .DN is set and .POS set to .LEN. While the rung stays true nothing more happens.
/// A false rung and prescan clear .EN, .DN, .ER, and .POS. The Length in the rung is the CONTROL's .LEN.
/// </summary>
public sealed class BitShift(bool left) : Instruction
{
    public override string Mnemonic => left ? "BSL" : "BSR";
    public override string Title => left ? "Bit Shift Left" : "Bit Shift Right";
    public override OperandKind[] Operands => [OperandKind.Array, OperandKind.Structure, OperandKind.Bit, OperandKind.Immediate];
    public override StructType StructureType => StructType.Control;
    public override bool IsOutput => true;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (1, [(3, "LEN")]);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var control = context.Resolve(element.Operands[1]);
        var en = control.Member("EN")!.Value;
        if (!rungIn)
        {
            Clear(control);
            return false;
        }
        if (en.GetBool())
        {
            return true;
        }
        en.SetBool(true);
        foreach (string bit in OtherBits)
        {
            control.Member(bit)!.Value.SetBool(false);
        }
        long length = control.Member("LEN")!.Value.GetInteger();
        bool source = context.GetBool(element.Operands[2]);
        if (0 == length)
        {
            control.Member("DN")!.Value.SetBool(true);
            control.Member("POS")!.Value.SetInteger(0);
            control.Member("UL")!.Value.SetBool(source);
            return true;
        }
        if (length < 0)
        {
            control.Member("ER")!.Value.SetBool(true);
            return true;
        }
        var first = context.Resolve(element.Operands[0]);
        long size = (first.Buffer.Length - first.Offset) * 8L;
        if (length > size)
        {
            throw context.Major(4, 20, $"{Mnemonic}'s Length ({length}) is past the end of the array ({size} bits).");
        }
        int n = (int)length;
        bool unloaded;
        if (left)
        {
            unloaded = Get(first, n - 1);
            for (int i = n - 1; i > 0; --i)
            {
                Set(first, i, Get(first, i - 1));
            }
            Set(first, 0, source);
        }
        else
        {
            unloaded = Get(first, 0);
            for (int i = 0; i < n - 1; ++i)
            {
                Set(first, i, Get(first, i + 1));
            }
            Set(first, n - 1, source);
        }
        control.Member("UL")!.Value.SetBool(unloaded);
        control.Member("DN")!.Value.SetBool(true);
        control.Member("POS")!.Value.SetInteger(length);
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element) =>
        Clear(context.Resolve(element.Operands[1]));

    /// <summary>The CONTROL's status bits other than .EN, all cleared when a shift starts.</summary>
    private static readonly string[] OtherBits = ["EU", "DN", "EM", "ER", "UL", "IN", "FD"];

    private static void Clear(DataRef control)
    {
        control.Member("EN")!.Value.SetBool(false);
        control.Member("DN")!.Value.SetBool(false);
        control.Member("ER")!.Value.SetBool(false);
        control.Member("POS")!.Value.SetInteger(0);
    }

    private static bool Get(DataRef first, int bit) => 0 != ((first.Buffer[first.Offset + bit / 8] >> (bit % 8)) & 1);

    private static void Set(DataRef first, int bit, bool value)
    {
        int index = first.Offset + bit / 8;
        byte mask = (byte)(1 << (bit % 8));
        first.Buffer[index] = value ? (byte)(first.Buffer[index] | mask) : (byte)(first.Buffer[index] & ~mask);
    }
}

/// <summary>
/// The shared parts of SQO and SQL, following the true-rung flow chart of 1756-RM018: with .LEN of 0 or less or a
/// negative .POS, .EN and .ER are set and .DN is set only when .POS equals .LEN. Otherwise, on a false-to-true rung,
/// .EN is set, .ER and .DN cleared, and .POS goes to the next step (back to 1 at .LEN or beyond); while the rung stays
/// true, .DN is cleared and .POS stays. Then .DN is set when .POS equals .LEN, a .POS beyond .LEN sets .ER without a
/// move, and otherwise the step's move happens, on every true scan. Prescan sets .EN so that the first scan does not
/// step; a false rung clears .EN. The Length and Position in the rung are the CONTROL's .LEN and .POS.
/// </summary>
public abstract class SequencerStep : Instruction
{
    public override StructType StructureType => StructType.Control;
    public override bool IsOutput => true;

    /// <summary>The index of the Control operand.</summary>
    protected abstract int ControlIndex { get; }

    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands =>
        (ControlIndex, [(ControlIndex + 1, "LEN"), (ControlIndex + 2, "POS")]);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var control = context.Resolve(element.Operands[ControlIndex]);
        var en = control.Member("EN")!.Value;
        if (!rungIn)
        {
            en.SetBool(false);
            return false;
        }
        var er = control.Member("ER")!.Value;
        var dn = control.Member("DN")!.Value;
        var posRef = control.Member("POS")!.Value;
        long length = control.Member("LEN")!.Value.GetInteger();
        long position = posRef.GetInteger();
        if (length <= 0 || position < 0)
        {
            dn.SetBool(position == length);
            en.SetBool(true);
            er.SetBool(true);
            return true;
        }
        if (en.GetBool())
        {
            // The rung stayed true: .POS stays where it is and the move repeats.
            dn.SetBool(false);
        }
        else
        {
            en.SetBool(true);
            er.SetBool(false);
            dn.SetBool(false);
            position = position < length ? position + 1 : 1;
            posRef.SetInteger(position);
        }
        if (position == length)
        {
            dn.SetBool(true);
        }
        else if (position > length)
        {
            er.SetBool(true);
            return true;
        }
        Transfer(context, element, context.Resolve(element.Operands[0]), position);
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element) =>
        context.Resolve(element.Operands[ControlIndex]).Member("EN")!.Value.SetBool(true);

    /// <summary>Moves the step's data, at Array[.POS] counted from the Array operand.</summary>
    protected abstract void Transfer(ScanContext context, InstructionElement element, DataRef first, long position);
}

/// <summary>
/// SQO (Array, Mask, Dest, Control, Length, Position): steps to the next position and moves Array[.POS] through Mask
/// into Dest: Dest = (Dest AND NOT Mask) OR (Array[.POS] AND Mask). A SINT or INT Mask converts by sign extension;
/// arithmetic status flags are not affected (1756-RM018, SQO). The flow chart's check of .POS against the array size
/// applies to ControlLogix 5580 controllers only; here a .POS beyond the end of the array is major fault type 4, code
/// 20, as for any index outside an array (GAPS.md).
/// </summary>
public sealed class Sqo : SequencerStep
{
    public override string Mnemonic => "SQO";
    public override string Title => "Sequencer Output";
    public override OperandKind[] Operands =>
        [OperandKind.Array, OperandKind.Integer, OperandKind.IntegerTag, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    protected override int ControlIndex => 3;

    protected override void Transfer(ScanContext context, InstructionElement element, DataRef first, long position)
    {
        long step = context.Element(first, position).GetInteger();
        long mask = context.GetSignExtended(element.Operands[1]);
        var dest = context.Resolve(element.Operands[2]);
        dest.SetInteger((dest.GetInteger() & ~mask) | (step & mask));
    }
}

/// <summary>
/// SQL (Array, Source, Control, Length, Position): steps to the next position and loads Source into Array[.POS]. A
/// .POS beyond the end of the array is major fault type 4, code 20. A SINT or INT Source converts by sign extension;
/// arithmetic status flags are not affected (1756-RM018, SQL).
/// </summary>
public sealed class Sql : SequencerStep
{
    public override string Mnemonic => "SQL";
    public override string Title => "Sequencer Load";
    public override OperandKind[] Operands =>
        [OperandKind.Array, OperandKind.Integer, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    protected override int ControlIndex => 2;

    protected override void Transfer(ScanContext context, InstructionElement element, DataRef first, long position)
    {
        context.Element(first, position).SetInteger(context.GetSignExtended(element.Operands[1]));
    }
}

/// <summary>
/// SQI (Array, Mask, Source, Control, Length, Position): true when Source and Array[.POS] are equal in the bits that
/// are 1 in Mask, following the true-rung flow chart of 1756-RM018: .ER is cleared, then with .LEN of 0 or less, a
/// negative .POS, .POS greater than .LEN, or .POS greater than the array's size, .ER is set and the rung goes false. A
/// SINT or INT Mask is zero extended to a DINT; a SINT or INT Source converts by sign extension. Arithmetic status flags
/// are not affected. A false rung does nothing.
/// </summary>
public sealed class Sqi : Instruction
{
    public override string Mnemonic => "SQI";
    public override string Title => "Sequencer Input";
    public override OperandKind[] Operands =>
        [OperandKind.Array, OperandKind.Integer, OperandKind.Integer, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    public override StructType StructureType => StructType.Control;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (3, [(4, "LEN"), (5, "POS")]);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var control = context.Resolve(element.Operands[3]);
        var er = control.Member("ER")!.Value;
        long length = control.Member("LEN")!.Value.GetInteger();
        long position = control.Member("POS")!.Value.GetInteger();
        var first = context.Resolve(element.Operands[0]);
        long size = (first.Buffer.Length - first.Offset) / first.Type.Size;
        bool error = length <= 0 || position < 0 || position > length || position > size;
        er.SetBool(error);
        if (error)
        {
            return false;
        }
        long mask = context.GetZeroExtended(element.Operands[1]);
        long source = context.GetSignExtended(element.Operands[2]);
        long step = context.Element(first, position).GetInteger();
        return (source & mask) == (step & mask);
    }
}
