// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Micro800;

/// <summary>
/// COP: copies bytes from Src to Dest at each scan while the rung (Enable) is on, whatever their types are, so that a REAL can go
/// to two UINTs and back. Src and Dest are variables, elements, or whole arrays; the offsets count elements of each, and Length
/// counts elements of Dest. A STRING goes only to a STRING or to USINTs, in which it is a byte with its length and then its
/// characters. Sts says how it went; a copy that cannot be done changes nothing (2080-RM001, COP).
/// </summary>
public sealed class MicroCopy() : MicroInstruction("COP", "Copy", "COP", ("Instance", OperandKind.Structure), ("Src", OperandKind.CopySource),
    ("SrcOffset", OperandKind.Source), ("Dest", OperandKind.CopyTarget), ("DestOffset", OperandKind.Source), ("Length", OperandKind.Source), ("Swap", OperandKind.BitSource))
{
    private enum Status
    {
        Disabled,
        Done,
        SpareBytes,
        Truncated,
        BadLength,
        StringMismatch,
        SourceTooSmall,
        DestTooSmall,
        BadSourceOffset,
        BadDestOffset,
    }

    public override StructType StructureType => MicroTypes.Copy;
    public override (string Label, string Member)[] ShownMembers => [("Sts", "Sts")];

    public override DataType VariableType(int operand) => 0 == operand ? StructureType : StructureType.Find(OperandLabels[operand])?.Type ?? AtomicType.Dint;

    public override bool IsOutput => true;

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        operands.Select((operand, i) => OperandKind.Source == Operands[i] ? Mismatch(operand, AtomicType.Uint, resolve) : null).FirstOrDefault(problem => null != problem);

    /// <summary>The elements from the one an operand names to the end of its array, or one variable.</summary>
    private readonly record struct Elements(DataRef First, DataType Type, int Count, int ArrayStart, int ArrayLength, int Index)
    {
        /// <summary>The bytes an element takes in a copy: one for a BOOL (GAPS.md).</summary>
        public int Size => ReferenceEquals(Type, AtomicType.Bool) ? 1 : Type.Size;

        public DataRef this[int i] => First.IsBit ? DataRef.ElementOf(First.Buffer, ArrayStart, AtomicType.Bool, ArrayLength, Index + i)
            : new DataRef(First.Buffer, First.Offset + i * Type.Size, Type);
    }

    private static Elements Find(ScanContext context, Operand operand)
    {
        var first = context.Resolve(operand);
        if (!operand.IsElement)
        {
            return new Elements(first, first.Type, 1, 0, 0, 0);
        }
        if (!first.IsBit)
        {
            return new Elements(first, first.Type, (first.End - first.Offset) / first.Type.Size, 0, 0, 0);
        }
        operand.Resolve(context.Program?.Tags, context.Controller.Tags, out var dimensions);
        int length = dimensions.Aggregate(1, (all, one) => all * one);
        int start = first.End - DataType.ArraySize(AtomicType.Bool, length);
        int index = 8 * (first.Offset - start) + first.Bit;
        return new Elements(first, AtomicType.Bool, length - index, start, length, index);
    }

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        var block = context.Resolve(element.Operands[0]);
        var status = Status.Disabled;
        if (rungIn)
        {
            long Input(int operand)
            {
                long value = context.GetNumber(element.Operands[operand]).Integer;
                block.Member(OperandLabels[operand])!.Value.SetInteger(value);
                return value;
            }
            var (from, to, count) = (Input(2), Input(4), Input(5));
            bool swap = 0 != Input(6);
            status = Copy(Find(context, element.Operands[1]), (int)from, Find(context, element.Operands[3]), (int)to, (int)count, swap);
        }
        block.Member("Enable")!.Value.SetBool(rungIn);
        block.Member("Sts")!.Value.SetInteger((long)status);
        return rungIn;
    }

    private static Status Copy(Elements source, int from, Elements dest, int to, int count, bool swap)
    {
        var (fromText, toText) = (MicroTypes.IsText(source.Type), MicroTypes.IsText(dest.Type));
        if ((fromText && !toText && !ReferenceEquals(dest.Type, AtomicType.Usint)) || (toText && !fromText && !ReferenceEquals(source.Type, AtomicType.Usint)))
        {
            return Status.StringMismatch;
        }
        if (0 == count)
        {
            return Status.BadLength;
        }
        if (from >= source.Count)
        {
            return Status.BadSourceOffset;
        }
        if (to >= dest.Count)
        {
            return Status.BadDestOffset;
        }
        if (count > dest.Count - to)
        {
            return Status.DestTooSmall;
        }
        return fromText && toText ? CopyStrings(source, from, dest, to, count)
            : fromText ? StringsToBytes(source, from, dest, to, count)
            : toText ? BytesToStrings(source, from, dest, to, count)
            : CopyBytes(source, from, dest, to, count, swap);
    }

    private static Status CopyBytes(Elements source, int from, Elements dest, int to, int count, bool swap)
    {
        int needed = count * dest.Size;
        if (needed > (long)(source.Count - from) * source.Size)
        {
            return Status.SourceTooSmall;
        }
        byte[] bytes = Read(source, from, (needed + source.Size - 1) / source.Size);
        // The type that has bytes to swap; when both have, Dest's (GAPS.md).
        int unit = dest.Size > 1 ? dest.Size : source.Size;
        for (int i = 0; swap && i + unit <= needed; i += unit)
        {
            Array.Reverse(bytes, i, unit);
        }
        for (int i = 0; i < count; ++i)
        {
            var place = dest[to + i];
            if (place.IsBoolean)
            {
                place.SetBool(0 != bytes[i]);
            }
            else
            {
                Array.Copy(bytes, i * dest.Size, place.Buffer, place.Offset, dest.Size);
            }
        }
        return Status.Done;
    }

    /// <summary>The bytes of some elements, apart from them, so that a copy within one array reads what was there before.</summary>
    private static byte[] Read(Elements source, int from, int count)
    {
        byte[] bytes = new byte[count * source.Size];
        for (int i = 0; i < count; ++i)
        {
            var place = source[from + i];
            if (place.IsBoolean)
            {
                bytes[i] = (byte)(place.GetBool() ? 1 : 0);
            }
            else
            {
                Array.Copy(place.Buffer, place.Offset, bytes, i * source.Size, source.Size);
            }
        }
        return bytes;
    }

    private static Status CopyStrings(Elements source, int from, Elements dest, int to, int count)
    {
        if (count > source.Count - from)
        {
            return Status.SourceTooSmall;
        }
        string[] texts = [.. Enumerable.Range(from, count).Select(i => source[i].GetText() ?? "")];
        for (int i = 0; i < count; ++i)
        {
            dest[to + i].SetText(texts[i]);
        }
        return Status.Done;
    }

    /// <summary>Writes strings one after another until Length bytes are used or there are no more. One that does not fit is cut
    /// short, with the length of what is there.</summary>
    private static Status StringsToBytes(Elements source, int from, Elements dest, int to, int count)
    {
        var bytes = new List<byte>();
        bool cut = false;
        for (int i = from; i < source.Count && bytes.Count < count; ++i)
        {
            byte[] text = Encoding.Latin1.GetBytes(source[i].GetText() ?? "");
            int fits = Math.Min(text.Length, count - bytes.Count - 1);
            cut |= fits < text.Length;
            bytes.Add((byte)fits);
            bytes.AddRange(text.Take(fits));
        }
        for (int i = 0; i < bytes.Count; ++i)
        {
            dest[to + i].SetInteger(bytes[i]);
        }
        return cut ? Status.Truncated : bytes.Count < count ? Status.SpareBytes : Status.Done;
    }

    private static Status BytesToStrings(Elements source, int from, Elements dest, int to, int count)
    {
        byte[] bytes = Read(source, from, source.Count - from);
        var texts = new List<string>();
        for (int at = 0; texts.Count < count;)
        {
            if (at >= bytes.Length || at + 1 + bytes[at] > bytes.Length)
            {
                return Status.SourceTooSmall;
            }
            texts.Add(Encoding.Latin1.GetString(bytes, at + 1, bytes[at]));
            at += 1 + bytes[at];
        }
        for (int i = 0; i < count; ++i)
        {
            dest[to + i].SetText(texts[i]);
        }
        return texts.Any(text => text.Length > MicroTypes.StringCapacity) ? Status.Truncated : Status.Done;
    }
}
