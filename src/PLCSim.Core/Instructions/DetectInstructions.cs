// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>DTR (Source, Mask, Reference): goes on along the rung for one scan when the bits of Source that Mask lets through have
/// changed, and keeps them in Reference. A false rung and prescan also store them, so a change made then does not count
/// (1756-RM018).</summary>
public sealed class DataTransition : Instruction
{
    public override string Mnemonic => "DTR";
    public override string Title => "Data Transition";
    public override OperandKind[] Operands => [OperandKind.Integer, OperandKind.Integer, OperandKind.IntegerTag];
    public override string[] OperandLabels => ["Source", "Mask", "Reference"];

    private static bool Store(ScanContext context, InstructionElement element)
    {
        long mask = context.GetSignExtended(element.Operands[1]);
        long now = context.GetSignExtended(element.Operands[0]) & mask;
        var reference = context.Resolve(element.Operands[2]);
        bool changed = now != (reference.GetInteger() & mask);
        reference.SetInteger(now);
        return changed;
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn) => Store(context, element) && rungIn;

    public override void Prescan(ScanContext context, InstructionElement element) => Store(context, element);
}

/// <summary>
/// FBC and DDT (Source, Reference, Result, Cmp. Control, Length, Position, Result Control, Length, Position): when the rung goes
/// true, compare the bits of two DINT arrays and put the numbers of those that differ in Result. With .IN set, each time finds
/// the next one only. DDT also makes the Reference bit equal to the Source bit. Follows the flow charts of 1756-RM018.
/// </summary>
public sealed class CompareBits(bool updatesReference) : Instruction
{
    public override string Mnemonic => updatesReference ? "DDT" : "FBC";
    public override string Title => updatesReference ? "Diagnostic Detect" : "File Bit Comparison";
    public override bool IsOutput => true;
    public override StructType StructureType => StructType.Control;
    public override OperandKind[] Operands =>
        [OperandKind.Array, OperandKind.Array, OperandKind.Array, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate, OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    public override string[] OperandLabels => ["Source", "Reference", "Result", "Cmp. Control", "Length", "Position", "Result Control", "Length", "Position"];
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (3, [(4, "LEN"), (5, "POS")]);
    public override IEnumerable<(int Structure, (int Operand, string Member)[] Members)> AllPseudoOperands => [PseudoOperands, (6, [(7, "LEN"), (8, "POS")])];

    private static void Rest(ScanContext context, InstructionElement element)
    {
        var compare = context.Resolve(element.Operands[3]);
        var result = context.Resolve(element.Operands[6]);
        compare.Member("EN")!.Value.SetBool(false);
        compare.Member("FD")!.Value.SetBool(false);
        if (compare.Member("DN")!.Value.GetBool())
        {
            foreach (var control in new[] { compare, result })
            {
                control.Member("DN")!.Value.SetBool(false);
                control.Member("POS")!.Value.SetInteger(0);
            }
        }
    }

    public override void Prescan(ScanContext context, InstructionElement element) => Rest(context, element);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            Rest(context, element);
            return false;
        }
        var source = context.Resolve(element.Operands[0]);
        var reference = context.Resolve(element.Operands[1]);
        var found = context.Resolve(element.Operands[2]);
        var compare = context.Resolve(element.Operands[3]);
        var result = context.Resolve(element.Operands[6]);
        DataRef C(string name) => compare.Member(name)!.Value;
        DataRef R(string name) => result.Member(name)!.Value;
        if (C("EN").GetBool())
        {
            return true;
        }
        C("EN").SetBool(true);
        if (C("DN").GetBool())
        {
            return true;
        }
        C("ER").SetBool(false);
        C("FD").SetBool(false);
        long length = C("LEN").GetInteger();
        if (length <= 0 || C("POS").GetInteger() < 0)
        {
            C("ER").SetBool(true);
            return true;
        }
        long Bits(DataRef array) => 8L * (array.End - array.Offset);
        DataRef Bit(DataRef array, long position) => array with { Offset = array.Offset + 4 * (int)(position / 32), Bit = (int)(position % 32) };
        while (true)
        {
            context.Controller.CountRung();
            long position = C("POS").GetInteger();
            long limit = Math.Min(Bits(source), Bits(reference));
            if (position > limit || (position == limit && position < length))
            {
                C("ER").SetBool(true);
                throw context.Major(4, 20, $"{Mnemonic} compares {length} bits, and an array has {limit} from the element given.");
            }
            if (position >= length)
            {
                C("POS").SetInteger(length);
                C("DN").SetBool(true);
                return true;
            }
            bool bit = Bit(source, position).GetBool();
            if (bit != Bit(reference, position).GetBool())
            {
                C("FD").SetBool(true);
                if (updatesReference)
                {
                    Bit(reference, position).SetBool(bit);
                }
                if (R("DN").GetBool())
                {
                    R("DN").SetBool(false);
                    R("POS").SetInteger(0);
                }
                long at = R("POS").GetInteger();
                if (at < 0 || R("LEN").GetInteger() <= 0)
                {
                    C("ER").SetBool(true);
                    return true;
                }
                context.Element(found, at).SetInteger(position); // past the array: major fault type 4, code 20
                R("POS").SetInteger(at + 1);
                bool full = at + 1 >= R("LEN").GetInteger();
                if (full)
                {
                    R("DN").SetBool(true);
                }
                if (full || C("IN").GetBool())
                {
                    C("POS").SetInteger(position + 1);
                    return true;
                }
            }
            C("POS").SetInteger(position + 1);
        }
    }
}

/// <summary>BTDT and MVMT, for structured text: copy Target to Dest, and then the bits of Source that a bit field or a mask gives
/// (1756-RM018).</summary>
public sealed class MoveWithTarget(bool bitField) : FunctionInstruction(bitField ? "BTDT" : "MVMT", bitField ? "Bit Field Distribute with Target" : "Masked Move with Target",
    bitField ? FunctionTypes.BitField : FunctionTypes.MaskedMove)
{
    protected override void Initialize(ScanContext context, DataRef tag)
    {
    }

    protected override void Run(ScanContext context, DataRef tag)
    {
        uint target = (uint)Integer(tag, "Target");
        uint source = (uint)Integer(tag, "Source");
        uint mask;
        if (bitField)
        {
            var (from, to, length) = (Integer(tag, "SourceBit"), Integer(tag, "DestBit"), Integer(tag, "Length"));
            if (from is < 0 or > 31 || to is < 0 or > 31 || length is < 1 or > 32)
            {
                Integer(tag, "Dest", (int)target); // no field to move
                return;
            }
            mask = (uint)(((1UL << (int)length) - 1) << (int)to);
            source = (uint)((ulong)(source >> (int)from) << (int)to);
        }
        else
        {
            mask = (uint)Integer(tag, "Mask");
        }
        Integer(tag, "Dest", (int)((target & ~mask) | (source & mask)));
    }
}
