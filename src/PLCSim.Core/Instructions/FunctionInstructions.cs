// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// The structures of the instructions that structured text has in place of ladder's timers, counters, and one-shots, and
/// those instructions (1756-RM018: TONR, TOFR, RTOR, CTUD, OSRI, OSFI). Each works on one tag, whose members are its
/// inputs and outputs. The layout of the structures, and the hidden members that keep an instruction's history, are
/// PLCSim's (GAPS.md); L5X files give their values by name.
/// </summary>
public static class FunctionTypes
{
    private static Action<DataRef> Enabled => place => place.Member("EnableIn")!.Value.SetBool(true);

    /// <summary>FBD_TIMER, for TONR, TOFR, and RTOR.</summary>
    public static readonly StructType Timer = new("FBD_TIMER", 32,
    [
        new("Bits", AtomicType.Dint, 0, Hidden: true),
        new("EnableIn", AtomicType.Bool, 0, 0),
        new("TimerEnable", AtomicType.Bool, 0, 1),
        new("PRE", AtomicType.Dint, 4),
        new("Reset", AtomicType.Bool, 0, 2),
        new("EnableOut", AtomicType.Bool, 0, 3),
        new("ACC", AtomicType.Dint, 8),
        new("EN", AtomicType.Bool, 0, 4),
        new("TT", AtomicType.Bool, 0, 5),
        new("DN", AtomicType.Bool, 0, 6),
        new("Status", AtomicType.Dint, 12),
        new("InstructFault", AtomicType.Bool, 12, 0),
        new("PresetInv", AtomicType.Bool, 12, 1),
        new("LastTime", AtomicType.Lint, 16, Hidden: true),
        new("Remainder", AtomicType.Dint, 24, Hidden: true),
    ], Enabled) { WritesMembers = true, HasKnownLayout = false };

    private static StructType Move(string name, params string[] inputs) => AlarmTypes.Layout(name,
        [("EnableIn", AtomicType.Bool, false), .. inputs.Select(input => (input, (DataType)AtomicType.Dint, false)), ("EnableOut", AtomicType.Bool, false), ("Dest", AtomicType.Dint, false)], Enabled);

    /// <summary>FBD_BIT_FIELD_DISTRIBUTE, for BTDT.</summary>
    public static readonly StructType BitField = Move("FBD_BIT_FIELD_DISTRIBUTE", "Source", "SourceBit", "Length", "DestBit", "Target");

    /// <summary>FBD_MASKED_MOVE, for MVMT.</summary>
    public static readonly StructType MaskedMove = Move("FBD_MASKED_MOVE", "Source", "Mask", "Target");

    /// <summary>FBD_COUNTER, for CTUD.</summary>
    public static readonly StructType Counter = new("FBD_COUNTER", 12,
    [
        new("Bits", AtomicType.Dint, 0, Hidden: true),
        new("EnableIn", AtomicType.Bool, 0, 0),
        new("CUEnable", AtomicType.Bool, 0, 1),
        new("CDEnable", AtomicType.Bool, 0, 2),
        new("PRE", AtomicType.Dint, 4),
        new("Reset", AtomicType.Bool, 0, 3),
        new("EnableOut", AtomicType.Bool, 0, 4),
        new("ACC", AtomicType.Dint, 8),
        new("CU", AtomicType.Bool, 0, 5),
        new("CD", AtomicType.Bool, 0, 6),
        new("DN", AtomicType.Bool, 0, 7),
        new("OV", AtomicType.Bool, 0, 8),
        new("UN", AtomicType.Bool, 0, 9),
        new("LastUp", AtomicType.Bool, 0, 10, Hidden: true),
        new("LastDown", AtomicType.Bool, 0, 11, Hidden: true),
    ], Enabled) { WritesMembers = true, HasKnownLayout = false };

    /// <summary>FBD_ONESHOT, for OSRI and OSFI.</summary>
    public static readonly StructType OneShot = new("FBD_ONESHOT", 4,
    [
        new("Bits", AtomicType.Dint, 0, Hidden: true),
        new("EnableIn", AtomicType.Bool, 0, 0),
        new("InputBit", AtomicType.Bool, 0, 1),
        new("EnableOut", AtomicType.Bool, 0, 2),
        new("OutputBit", AtomicType.Bool, 0, 3),
        new("LastInput", AtomicType.Bool, 0, 4, Hidden: true),
    ], Enabled) { WritesMembers = true, HasKnownLayout = false };
}

/// <summary>An instruction for structured text that works on one structure.</summary>
public abstract class FunctionInstruction(string mnemonic, string title, StructType type) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override OperandKind[] Operands => [OperandKind.Structure];
    public override StructType StructureType => type;

    /// <summary>True, so a ladder rung with one does not verify.</summary>
    public override bool IsStructuredTextOnly => true;

    protected static bool Bit(DataRef tag, string member) => tag.Member(member)!.Value.GetBool();

    protected static void Bit(DataRef tag, string member, bool value) => tag.Member(member)!.Value.SetBool(value);

    protected static long Integer(DataRef tag, string member) => tag.Member(member)!.Value.GetInteger();

    protected static void Integer(DataRef tag, string member, long value) => tag.Member(member)!.Value.SetInteger(value);

    protected abstract void Run(ScanContext context, DataRef tag);

    /// <summary>Sets the history so that an input must go from false to true, or true to false, to count.</summary>
    protected abstract void Initialize(ScanContext context, DataRef tag);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var tag = context.Resolve(element.Operands[0]);
        Bit(tag, "EnableIn", rungIn);
        Bit(tag, "EnableOut", rungIn);
        if (rungIn)
        {
            Run(context, tag);
        }
        return rungIn;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var tag = context.Resolve(element.Operands[0]);
        Bit(tag, "EnableIn", false);
        Bit(tag, "EnableOut", false);
        Initialize(context, tag);
    }
}

/// <summary>
/// TONR, TOFR, and RTOR: timers with a TimerEnable input and a Reset input (1756-RM018). TONR counts while TimerEnable is
/// set and clears when it is not; RTOR keeps its .ACC and .DN until Reset; TOFR counts while TimerEnable is clear, with
/// .DN set until .ACC reaches .PRE. A .PRE below 0 sets InstructFault and PresetInv, and the timer does not run.
/// </summary>
public sealed class FunctionTimer(string mnemonic, string title, bool offDelay, bool retentive) : FunctionInstruction(mnemonic, title, FunctionTypes.Timer)
{
    protected override void Initialize(ScanContext context, DataRef tag)
    {
        Integer(tag, "LastTime", context.Now);
        Integer(tag, "Remainder", 0);
        if (!retentive)
        {
            Bit(tag, "EN", false);
            Bit(tag, "TT", false);
            Bit(tag, "DN", false);
            if (!offDelay)
            {
                Integer(tag, "ACC", 0);
            }
        }
    }

    protected override void Run(ScanContext context, DataRef tag)
    {
        long elapsed = context.Now - Integer(tag, "LastTime") + Integer(tag, "Remainder");
        Integer(tag, "LastTime", context.Now);
        Integer(tag, "Remainder", 0);
        long preset = Integer(tag, "PRE");
        Bit(tag, "InstructFault", preset < 0);
        Bit(tag, "PresetInv", preset < 0);
        if (preset < 0)
        {
            return;
        }
        if (Bit(tag, "Reset"))
        {
            Bit(tag, "EN", false);
            Bit(tag, "TT", false);
            Bit(tag, "DN", false);
            Integer(tag, "ACC", offDelay ? preset : 0);
            return;
        }
        bool enable = Bit(tag, "TimerEnable");
        bool was = Bit(tag, "EN");
        Bit(tag, "EN", enable);
        if (enable == offDelay)
        {
            // At rest: TONR and TOFR start over, RTOR holds.
            Bit(tag, "TT", false);
            if (!retentive)
            {
                Integer(tag, "ACC", 0);
                Bit(tag, "DN", offDelay);
            }
            return;
        }
        if (offDelay && !was && !Bit(tag, "TT"))
        {
            return; // TOFR times only after TimerEnable has been set and cleared
        }
        long accumulated = Integer(tag, "ACC");
        if (accumulated < preset && was == enable)
        {
            accumulated += elapsed / 1000;
            Integer(tag, "Remainder", elapsed % 1000);
            Integer(tag, "ACC", accumulated);
        }
        bool done = accumulated >= preset;
        Bit(tag, "TT", !done);
        Bit(tag, "DN", done != offDelay);
    }
}

/// <summary>CTUD: counts up when CUEnable goes from false to true, and then down when CDEnable does (1756-RM018).</summary>
public sealed class FunctionCounter() : FunctionInstruction("CTUD", "Count Up/Down", FunctionTypes.Counter)
{
    protected override void Initialize(ScanContext context, DataRef tag)
    {
        Bit(tag, "LastUp", true);
        Bit(tag, "LastDown", true);
    }

    protected override void Run(ScanContext context, DataRef tag)
    {
        if (Bit(tag, "Reset"))
        {
            foreach (string bit in new[] { "LastUp", "LastDown", "CU", "CD", "DN", "OV", "UN" })
            {
                Bit(tag, bit, false);
            }
            Integer(tag, "ACC", 0);
            return;
        }
        bool up = Bit(tag, "CUEnable");
        bool down = Bit(tag, "CDEnable");
        long count = Integer(tag, "ACC");
        if (up && !Bit(tag, "LastUp") && ++count > int.MaxValue)
        {
            count = int.MinValue;
            Bit(tag, "OV", true);
        }
        if (down && !Bit(tag, "LastDown") && --count < int.MinValue)
        {
            count = int.MaxValue;
            Bit(tag, "UN", true);
        }
        Integer(tag, "ACC", count);
        Bit(tag, "LastUp", up);
        Bit(tag, "LastDown", down);
        Bit(tag, "CU", up);
        Bit(tag, "CD", down);
        Bit(tag, "DN", count >= Integer(tag, "PRE"));
    }
}

/// <summary>OSRI and OSFI: OutputBit is set for one execution when InputBit goes from false to true (OSRI) or from true to
/// false (OSFI) (1756-RM018).</summary>
public sealed class FunctionOneShot(bool falling) : FunctionInstruction(falling ? "OSFI" : "OSRI",
    falling ? "One Shot Falling with Input" : "One Shot Rising with Input", FunctionTypes.OneShot)
{
    protected override void Initialize(ScanContext context, DataRef tag) => Bit(tag, "LastInput", !falling);

    protected override void Run(ScanContext context, DataRef tag)
    {
        bool input = Bit(tag, "InputBit");
        Bit(tag, "OutputBit", input != Bit(tag, "LastInput") && input != falling);
        Bit(tag, "LastInput", input);
    }
}
