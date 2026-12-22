// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Micro800;

/// <summary>
/// An instruction block of a Micro800 ladder (2080-RM001, LD instruction blocks). The rung is the block's first BOOL input,
/// or an EN input added to a block that has none: with EN false the block does nothing. The rung goes on with the block's
/// first BOOL output, or with an added ENO that has the state of EN. The other inputs are the operands; other outputs of a
/// function block are read by name from its instance (Delay.ET).
/// </summary>
public abstract class MicroInstruction(string mnemonic, string title, string box, params (string Label, OperandKind Kind)[] operands) : Instruction
{
    public override string Mnemonic => mnemonic;
    public override string Title => title;
    public override string BoxTitle => box;
    public override OperandKind[] Operands { get; } = [.. operands.Select(o => o.Kind)];
    public override string[] OperandLabels { get; } = [.. operands.Select(o => o.Label)];

    /// <summary>The type a new variable for an operand gets.</summary>
    public virtual DataType VariableType(int operand) => OperandKind.Structure == Operands[operand] ? StructureType!
        : Operands[operand] is OperandKind.Bit or OperandKind.BitSource ? AtomicType.Bool : AtomicType.Dint;

    protected static bool IsTrue(ScanContext context, Operand operand) => 0 != context.GetNumber(operand).Integer;

    /// <summary>Why an operand cannot be used where a type is needed, or null when it can. The controller does not convert:
    /// a tag must have the type itself, and a number must be written as one of that type.</summary>
    protected static string? Mismatch(Operand operand, DataType type, Func<Operand, DataRef> resolve)
    {
        if (!operand.IsConstant)
        {
            var place = resolve(operand);
            var has = place.IsBoolean ? AtomicType.Bool : place.Type;
            return ReferenceEquals(has, type) ? null : $"{operand.Text} is a {has.Name}, and this input or output needs a {type.Name} (an ANY_TO block converts)";
        }
        if (ReferenceEquals(type, AtomicType.Time))
        {
            return operand.IsTimeConstant ? null : $"{operand.Text} must be written as a time, such as T#3s or T#500ms";
        }
        if (operand.IsTimeConstant)
        {
            return $"{operand.Text} is a TIME, and this input needs a {type.Name}";
        }
        if (ReferenceEquals(type, AtomicType.Real))
        {
            return operand.IsRealConstant ? null : $"{operand.Text} must be written with a decimal point ({operand.Text}.0), since this input needs a REAL";
        }
        var atomic = (AtomicType)type;
        if (operand.IsRealConstant)
        {
            return $"{operand.Text} is a REAL, and this input needs a {type.Name}";
        }
        return operand.Constant >= atomic.Minimum && operand.Constant <= atomic.Maximum ? null
            : $"{operand.Text} is outside a {type.Name}'s range, {atomic.Minimum} to {atomic.Maximum}";
    }

    /// <summary>The type the operands of a block that takes several types share: that of the first tag among them.</summary>
    protected static DataType? SharedType(IEnumerable<Operand> operands, Func<Operand, DataRef> resolve) =>
        operands.FirstOrDefault(o => !o.IsConstant) is { } tag ? resolve(tag) is var place && place.IsBoolean ? AtomicType.Bool : place.Type : null;

    /// <summary>Stores a result. An integer too large for the type keeps the bits that fit (GAPS.md).</summary>
    protected static void Store(ScanContext context, Operand operand, Number value)
    {
        var place = context.Resolve(operand);
        if (place.IsReal)
        {
            place.SetReal((float)value.AsReal);
        }
        else
        {
            place.SetInteger(value.IsReal ? Truncate(value.Real) : value.Integer);
        }
    }

    protected static long Truncate(double value) => double.IsNaN(value) ? 0 : value >= long.MaxValue ? long.MaxValue : value <= long.MinValue ? long.MinValue : (long)value;
}

/// <summary>A contact that passes power for one scan when its variable changes, if the wire to its left has power.</summary>
public sealed class EdgeContact(bool rising) : MicroInstruction(rising ? "P_CONTACT" : "N_CONTACT",
    rising ? "Pulse Rising Edge Contact" : "Pulse Falling Edge Contact", "", ("", OperandKind.Bit))
{
    private sealed class Memory
    {
        public bool Last;
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var memory = context.State<Memory>(element);
        bool now = context.GetBool(element.Operands[0]);
        bool edge = rising ? now && !memory.Last : !now && memory.Last;
        memory.Last = now;
        return rungIn && edge;
    }
}

/// <summary>A coil that stores the opposite of the wire's state. The wire's own state goes on past it.</summary>
public sealed class ReverseCoil() : MicroInstruction("REV_COIL", "Reverse Coil", "", ("", OperandKind.Bit))
{
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        context.Resolve(element.Operands[0]).SetBool(!rungIn);
        return rungIn;
    }
}

/// <summary>A coil that is on for one scan when the wire's state changes.</summary>
public sealed class EdgeCoil(bool rising) : MicroInstruction(rising ? "P_COIL" : "N_COIL",
    rising ? "Pulse Rising Edge Coil" : "Pulse Falling Edge Coil", "", ("", OperandKind.Bit))
{
    private sealed class Memory
    {
        public bool Last;
    }

    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var memory = context.State<Memory>(element);
        context.Resolve(element.Operands[0]).SetBool(rising ? rungIn && !memory.Last : !rungIn && memory.Last);
        memory.Last = rungIn;
        return rungIn;
    }
}

/// <summary>
/// TON, TOF, and TP. The rung is IN, and Q goes on along it. The time runs on the controller's clock from the edge that
/// started it, not by adding up scans, so a timer that a jump skips is as far along as if it had not been skipped
/// (2080-RM001, TON).
/// </summary>
public sealed class MicroTimer(StructType type, string title) : MicroInstruction(type.Name, title, type.Name, ("Instance", OperandKind.Structure), ("PT", OperandKind.Source))
{
    public override StructType StructureType => type;
    public override (string Label, string Member)[] ShownMembers => [("ET", "ET")];
    public override DataType VariableType(int operand) => 0 == operand ? type : AtomicType.Time;

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[1], AtomicType.Time, resolve);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var timer = context.Resolve(element.Operands[0]);
        DataRef M(string name) => timer.Member(name)!.Value;
        long preset = context.GetNumber(element.Operands[1]).Integer;
        bool was = M("IN").GetBool();
        bool timing = M("Timing").GetBool();
        bool q = M("Q").GetBool();
        long elapsed = M("ET").GetInteger();
        M("IN").SetBool(rungIn);
        M("PT").SetInteger(preset);

        bool starts = ReferenceEquals(type, MicroTypes.Tof) ? was && !rungIn : rungIn && !was;
        bool resets = ReferenceEquals(type, MicroTypes.Tof) ? rungIn : ReferenceEquals(type, MicroTypes.Ton) ? !rungIn : !rungIn && !timing;
        if (starts && !(ReferenceEquals(type, MicroTypes.Tp) && timing))
        {
            M("Start").SetInteger(context.Now);
            timing = true;
            elapsed = 0;
        }
        else if (resets)
        {
            timing = false;
            elapsed = 0;
        }
        if (timing)
        {
            elapsed = Math.Clamp((context.Now - M("Start").GetInteger()) / 1000, 0, preset);
            timing = elapsed < preset;
            if (!timing && ReferenceEquals(type, MicroTypes.Tp) && !rungIn)
            {
                elapsed = 0;
            }
        }
        q = ReferenceEquals(type, MicroTypes.Ton) ? rungIn && !timing : ReferenceEquals(type, MicroTypes.Tof) ? rungIn || timing : timing;
        M("Timing").SetBool(timing);
        M("ET").SetInteger(elapsed);
        M("Q").SetBool(q);
        return q;
    }
}

/// <summary>CTU: counts up when the rung (CU) turns on, to PV. RESET, which wins over a count, sets CV to 0. Q, on when CV
/// is PV or more, goes on along the rung. That CV stops at PV is a reading of the manual (GAPS.md).</summary>
public sealed class MicroCountUp() : MicroInstruction("CTU", "Count Up", "CTU",
    ("Instance", OperandKind.Structure), ("RESET", OperandKind.BitSource), ("PV", OperandKind.Source))
{
    public override StructType StructureType => MicroTypes.Ctu;
    public override (string Label, string Member)[] ShownMembers => [("CV", "CV")];

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[2], AtomicType.Dint, resolve);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var counter = context.Resolve(element.Operands[0]);
        DataRef M(string name) => counter.Member(name)!.Value;
        long preset = context.GetNumber(element.Operands[2]).Integer;
        bool reset = IsTrue(context, element.Operands[1]);
        long count = M("CV").GetInteger();
        count = reset ? 0 : rungIn && !M("CU").GetBool() && count < preset ? count + 1 : count;
        M("CU").SetBool(rungIn);
        M("RESET").SetBool(reset);
        M("PV").SetInteger(preset);
        M("CV").SetInteger(count);
        M("Q").SetBool(count >= preset);
        return count >= preset;
    }
}

/// <summary>CTD: counts down when the rung (CD) turns on, to 0. LOAD, which wins over a count, sets CV to PV. Q, on when CV
/// is 0 or less, goes on along the rung.</summary>
public sealed class MicroCountDown() : MicroInstruction("CTD", "Count Down", "CTD",
    ("Instance", OperandKind.Structure), ("LOAD", OperandKind.BitSource), ("PV", OperandKind.Source))
{
    public override StructType StructureType => MicroTypes.Ctd;
    public override (string Label, string Member)[] ShownMembers => [("CV", "CV")];

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[2], AtomicType.Dint, resolve);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var counter = context.Resolve(element.Operands[0]);
        DataRef M(string name) => counter.Member(name)!.Value;
        long preset = context.GetNumber(element.Operands[2]).Integer;
        bool load = IsTrue(context, element.Operands[1]);
        long count = M("CV").GetInteger();
        count = load ? preset : rungIn && !M("CD").GetBool() && count > 0 ? count - 1 : count;
        M("CD").SetBool(rungIn);
        M("LOAD").SetBool(load);
        M("PV").SetInteger(preset);
        M("CV").SetInteger(count);
        M("Q").SetBool(count <= 0);
        return count <= 0;
    }
}

/// <summary>CTUD: the rung (CU) counts up to PV, and CD counts down to 0. RESET wins over LOAD, and both over counting. QU,
/// on when CV is PV or more, goes on along the rung; QD is on when CV is 0 or less.</summary>
public sealed class MicroCountUpDown() : MicroInstruction("CTUD", "Count Up and Down", "CTUD", ("Instance", OperandKind.Structure),
    ("CD", OperandKind.BitSource), ("RESET", OperandKind.BitSource), ("LOAD", OperandKind.BitSource), ("PV", OperandKind.Source))
{
    public override StructType StructureType => MicroTypes.Ctud;
    public override (string Label, string Member)[] ShownMembers => [("QD", "QD"), ("CV", "CV")];

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[4], AtomicType.Dint, resolve);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var counter = context.Resolve(element.Operands[0]);
        DataRef M(string name) => counter.Member(name)!.Value;
        bool down = IsTrue(context, element.Operands[1]);
        bool reset = IsTrue(context, element.Operands[2]);
        bool load = IsTrue(context, element.Operands[3]);
        long preset = context.GetNumber(element.Operands[4]).Integer;
        long count = M("CV").GetInteger();
        if (reset || load)
        {
            count = reset ? 0 : preset;
        }
        else
        {
            count += rungIn && !M("CU").GetBool() && count < preset ? 1 : 0;
            count -= down && !M("CD").GetBool() && count > 0 ? 1 : 0;
        }
        M("CU").SetBool(rungIn);
        M("CD").SetBool(down);
        M("RESET").SetBool(reset);
        M("LOAD").SetBool(load);
        M("PV").SetInteger(preset);
        M("CV").SetInteger(count);
        M("QU").SetBool(count >= preset);
        M("QD").SetBool(count <= 0);
        return count >= preset;
    }
}

/// <summary>R_TRIG and F_TRIG: Q is on for one scan when the rung (CLK) turns on, or off.</summary>
public sealed class MicroTrigger(bool rising) : MicroInstruction(rising ? "R_TRIG" : "F_TRIG", rising ? "Rising Edge Detector" : "Falling Edge Detector",
    rising ? "R_TRIG" : "F_TRIG", ("Instance", OperandKind.Structure))
{
    public override StructType StructureType => rising ? MicroTypes.RTrig : MicroTypes.FTrig;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var block = context.Resolve(element.Operands[0]);
        var clock = block.Member("CLK")!.Value;
        bool edge = rising ? rungIn && !clock.GetBool() : !rungIn && clock.GetBool();
        clock.SetBool(rungIn);
        block.Member("Q")!.Value.SetBool(edge);
        return edge;
    }
}

/// <summary>SR and RS: a memory the rung sets and the other input resets. With both on, SR is set and RS is reset.</summary>
public sealed class MicroLatch(bool setWins) : MicroInstruction(setWins ? "SR" : "RS", setWins ? "Set Dominant Latch" : "Reset Dominant Latch", setWins ? "SR" : "RS",
    ("Instance", OperandKind.Structure), (setWins ? "RESET" : "RESET1", OperandKind.BitSource))
{
    public override StructType StructureType => setWins ? MicroTypes.Sr : MicroTypes.Rs;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var block = context.Resolve(element.Operands[0]);
        var memory = block.Member("Q1")!.Value;
        bool reset = IsTrue(context, element.Operands[1]);
        bool on = setWins ? rungIn || (!reset && memory.GetBool()) : !reset && (rungIn || memory.GetBool());
        block.Member(setWins ? "SET1" : "SET")!.Value.SetBool(rungIn);
        block.Member(setWins ? "RESET" : "RESET1")!.Value.SetBool(reset);
        memory.SetBool(on);
        return on;
    }
}

/// <summary>SCALER: maps a REAL from one range to another in a straight line. The result is the instance's Output.</summary>
public sealed class MicroScaler() : MicroInstruction("SCALER", "Scale a Value", "SCALER", ("Instance", OperandKind.Structure), ("Input", OperandKind.Source),
    ("InputMin", OperandKind.Source), ("InputMax", OperandKind.Source), ("OutputMin", OperandKind.Source), ("OutputMax", OperandKind.Source))
{
    public override StructType StructureType => MicroTypes.Scaler;
    public override (string Label, string Member)[] ShownMembers => [("Output", "Output")];
    public override DataType VariableType(int operand) => 0 == operand ? StructureType : AtomicType.Real;

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        operands.Skip(1).Select(operand => Mismatch(operand, AtomicType.Real, resolve)).FirstOrDefault(problem => null != problem);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var block = context.Resolve(element.Operands[0]);
        double[] v = [.. element.Operands.Skip(1).Select(operand => context.GetNumber(operand).AsReal)];
        for (int i = 0; i < v.Length; ++i)
        {
            block.Member(OperandLabels[i + 1])!.Value.SetReal((float)v[i]);
        }
        if (v[1] == v[2])
        {
            throw context.Major(0, 0, "SCALER's InputMin and InputMax are equal, so there is no scale. What a Micro800 does then is not documented; PLCSim stops.");
        }
        block.Member("Output")!.Value.SetReal((float)(v[3] + (v[0] - v[1]) * (v[4] - v[3]) / (v[2] - v[1])));
        return true;
    }
}

/// <summary>
/// An operator or function with an added EN and ENO: with the rung on, it works out its output from its inputs. All of them
/// have one data type, which is fixed for some (REAL for SQRT, DINT for MOD).
/// </summary>
public sealed class MicroFunction : MicroInstruction
{
    private readonly DataType? only;
    private readonly DataType[] allowed;
    private readonly Func<Number[], ScanContext, Number> compute;

    public MicroFunction(string mnemonic, string title, string box, string[] labels, DataType? only, DataType[] allowed, Func<Number[], ScanContext, Number> compute)
        : base(mnemonic, title, box, [.. labels.Select((label, i) => (label, labels.Length - 1 == i ? OperandKind.Destination : OperandKind.Source))])
    {
        this.only = only;
        this.allowed = allowed;
        this.compute = compute;
    }

    public override DataType VariableType(int operand) => only ?? AtomicType.Dint;

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        var type = only ?? SharedType(operands, resolve)!;
        return null == only && !allowed.Contains(type) ? $"{BoxTitle} does not take a {type.Name}"
            : operands.Select(operand => Mismatch(operand, type, resolve)).FirstOrDefault(problem => null != problem);
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            var inputs = element.Operands.SkipLast(1).Select(context.GetNumber).ToArray();
            Store(context, element.Operands[^1], compute(inputs, context));
        }
        return rungIn;
    }
}

/// <summary>A comparison with an added EN: with the rung on, its result goes on along the rung. With the rung off there is no
/// comparison, and PLCSim passes no power (GAPS.md).</summary>
public sealed class MicroCompare(string mnemonic, string title, string box, Func<double, double, bool> test)
    : MicroInstruction(mnemonic, title, box, ("i1", OperandKind.Source), ("i2", OperandKind.Source))
{
    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        var type = SharedType(operands, resolve);
        return null == type ? $"{BoxTitle} compares two numbers that never change; one of them must be a variable"
            : operands.Select(operand => Mismatch(operand, type, resolve)).FirstOrDefault(problem => null != problem);
    }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var a = context.GetNumber(element.Operands[0]);
        var b = context.GetNumber(element.Operands[1]);
        // A REAL number in the program is held in single precision, as the variable it is compared with is.
        return a.IsReal || b.IsReal ? test((float)a.AsReal, (float)b.AsReal) : test(a.Integer.CompareTo(b.Integer), 0);
    }
}

/// <summary>ANY_TO_DINT and the others: convert a value of another type. A TIME converts as milliseconds. A REAL loses its
/// fraction, which the manual says of ANY_TO_TIME only (GAPS.md).</summary>
public sealed class MicroConvert(AtomicType to) : MicroInstruction($"ANY_TO_{to.Name}", $"Convert to {to.Name}", $"ANY_TO_{to.Name}",
    ("i1", OperandKind.Source), ("o1", ReferenceEquals(to, AtomicType.Bool) ? OperandKind.Bit : OperandKind.Destination))
{
    public override DataType VariableType(int operand) => 1 == operand ? to : ReferenceEquals(to, AtomicType.Real) ? AtomicType.Uint : AtomicType.Real;

    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        null == Mismatch(operands[0], to, resolve) && !operands[0].IsConstant ? $"{operands[0].Text} is a {to.Name} already" : Mismatch(operands[1], to, resolve);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            var value = context.GetNumber(element.Operands[0]);
            if (ReferenceEquals(to, AtomicType.Bool))
            {
                context.Resolve(element.Operands[1]).SetBool(0 != value.AsReal);
            }
            else
            {
                Store(context, element.Operands[1], value);
            }
        }
        return rungIn;
    }
}

/// <summary>The Micro800 instructions PLCSim simulates, by the names its rung text uses. Contacts, coils, and operators have
/// symbols and not names in 2080-RM001; the names here for them are PLCSim's.</summary>
public static class MicroInstructionSet
{
    private static readonly DataType[] Numbers = [AtomicType.Sint, AtomicType.Usint, AtomicType.Int, AtomicType.Uint, AtomicType.Dint, AtomicType.Udint, AtomicType.Lint, AtomicType.Real];
    private static readonly DataType[] NumbersAndTime = [.. Numbers, AtomicType.Time];
    private static readonly DataType[] Signed = [AtomicType.Sint, AtomicType.Int, AtomicType.Dint, AtomicType.Lint, AtomicType.Real];
    private static readonly string[] Two = ["i1", "i2", "o1"];

    private static MicroFunction Arithmetic(string mnemonic, string title, string box, DataType[] types, Func<long, long, long> integers, Func<double, double, double> reals) =>
        new(mnemonic, title, box, Two, null, types, (v, context) =>
        {
            if ("DIV" == mnemonic && 0 == v[1].AsReal)
            {
                throw context.Major(0, 0, "Division by zero. What a Micro800 does then is not documented; PLCSim stops.");
            }
            return v[0].IsReal || v[1].IsReal ? Number.FromReal(reals((float)v[0].AsReal, (float)v[1].AsReal)) : Number.FromInteger(unchecked(integers(v[0].Integer, v[1].Integer)));
        });

    private static MicroFunction OfReal(string mnemonic, string title, Func<double, double> compute) =>
        new(mnemonic, title, mnemonic, ["IN", mnemonic], AtomicType.Real, [], (v, _) => Number.FromReal(compute(v[0].AsReal)));

    private static MicroFunction OfIntegers(string mnemonic, string title, string[] labels, Func<long[], long> compute) =>
        new(mnemonic, title, mnemonic, [.. labels, mnemonic], AtomicType.Dint, [], (v, _) => Number.FromInteger(compute([.. v.Select(n => n.Integer)])));

    private static readonly Dictionary<string, Instruction> all = new Instruction[]
    {
        new Xic(), new Xio(), new EdgeContact(rising: true), new EdgeContact(rising: false),
        new Ote(), new ReverseCoil(), new Otl(), new Otu(), new EdgeCoil(rising: true), new EdgeCoil(rising: false), new Jmp(), new Lbl(),
        new MicroTimer(MicroTypes.Ton, "On-Delay Timer"), new MicroTimer(MicroTypes.Tof, "Off-Delay Timer"), new MicroTimer(MicroTypes.Tp, "Pulse Timer"),
        new MicroCountUp(), new MicroCountDown(), new MicroCountUpDown(), new MicroTrigger(rising: true), new MicroTrigger(rising: false),
        new MicroLatch(setWins: true), new MicroLatch(setWins: false), new MicroScaler(),
        new MicroCompare("EQ", "Equal", "=", (a, b) => a == b), new MicroCompare("NE", "Not Equal", "<>", (a, b) => a != b),
        new MicroCompare("LT", "Less Than", "<", (a, b) => a < b), new MicroCompare("LE", "Less Than or Equal", "<=", (a, b) => a <= b),
        new MicroCompare("GT", "Greater Than", ">", (a, b) => a > b), new MicroCompare("GE", "Greater Than or Equal", ">=", (a, b) => a >= b),
        Arithmetic("ADD", "Addition", "+", NumbersAndTime, (a, b) => a + b, (a, b) => a + b),
        Arithmetic("SUB", "Subtraction", "-", NumbersAndTime, (a, b) => a - b, (a, b) => a - b),
        Arithmetic("MUL", "Multiplication", "*", Numbers, (a, b) => a * b, (a, b) => a * b),
        Arithmetic("DIV", "Division", "/", Numbers, (a, b) => -1 == b ? -a : a / b, (a, b) => a / b),
        new MicroFunction("NEG", "Negate", "Neg", ["i1", "o1"], null, Signed, (v, _) => v[0].IsReal ? Number.FromReal(-v[0].Real) : Number.FromInteger(-v[0].Integer)),
        new MicroFunction("MOVE", "Move", "MOV", ["i1", "o1"], null, [AtomicType.Bool, .. NumbersAndTime], (v, _) => v[0]),
        OfReal("ABS", "Absolute Value", Math.Abs), OfReal("SQRT", "Square Root", v => v < 0 ? 0 : Math.Sqrt(v)),
        OfIntegers("MOD", "Remainder", ["IN", "Base"], v => v[1] <= 0 ? -1 : v[0] % v[1]),
        OfIntegers("LIMIT", "Limit", ["MIN", "IN", "MAX"], v => v[1] < v[0] ? v[0] : v[1] > v[2] ? v[2] : v[1]),
        OfIntegers("MIN", "Minimum", ["IN1", "IN2"], v => Math.Min(v[0], v[1])), OfIntegers("MAX", "Maximum", ["IN1", "IN2"], v => Math.Max(v[0], v[1])),
        new MicroConvert(AtomicType.Bool), new MicroConvert(AtomicType.Sint), new MicroConvert(AtomicType.Usint), new MicroConvert(AtomicType.Int),
        new MicroConvert(AtomicType.Uint), new MicroConvert(AtomicType.Dint), new MicroConvert(AtomicType.Udint), new MicroConvert(AtomicType.Lint),
        new MicroConvert(AtomicType.Real), new MicroConvert(AtomicType.Time),
    }.ToDictionary(instruction => instruction.Mnemonic, StringComparer.OrdinalIgnoreCase);

    public static Instruction? Find(string mnemonic) => all.GetValueOrDefault(mnemonic);

    public static IEnumerable<Instruction> All => all.Values;
}
