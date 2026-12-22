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

    /// <summary>The operands: the block's inputs, and then any of its other outputs that have a variable to go to. An output
    /// without one is written "?", or left out at the end.</summary>
    public sealed override OperandKind[] OperandsFor(IReadOnlyList<string> texts) =>
        [.. Operands, .. ShownMembers.Take(Math.Max(0, texts.Count - Operands.Length)).Select(output => OutputType(output.Member) is var type
            && ReferenceEquals(type, AtomicType.Bool) ? OperandKind.Bit : OperandKind.Destination)];

    /// <summary>True when an operand takes several types, and must have the type of the others.</summary>
    public virtual bool TakesAnyType(int operand) => false;

    private DataType OutputType(string member) => StructureType!.Find(member)!.Type;

    public sealed override bool IsOptional(int operand) => operand >= Operands.Length;

    /// <summary>The type a new variable for an operand gets.</summary>
    public DataType TypeFor(int operand) => IsOptional(operand) ? OutputType(ShownMembers[operand - Operands.Length].Member) : VariableType(operand);

    /// <summary>The name of an operand, input or output.</summary>
    public string LabelFor(int operand) => IsOptional(operand) ? ShownMembers[operand - Operands.Length].Label : OperandLabels[operand];

    public sealed override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        CheckInputs([.. operands.Take(Operands.Length)], resolve)
            ?? operands.Skip(Operands.Length).Select((operand, i) => operand.IsConstant ? null : Mismatch(operand, TypeFor(Operands.Length + i), resolve))
                .FirstOrDefault(problem => null != problem);

    protected virtual string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => null;

    /// <summary>Runs the block, and then copies its outputs to the variables they go to.</summary>
    public sealed override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        bool rungOut = Run(context, element, rungIn);
        for (int i = Operands.Length; i < element.Operands.Length; ++i)
        {
            if (!element.Operands[i].IsConstant)
            {
                var value = context.Resolve(element.Operands[0]).Member(ShownMembers[i - Operands.Length].Member)!.Value;
                Store(context, element.Operands[i], value.IsReal ? Number.FromReal(value.GetReal()) : Number.FromInteger(value.GetInteger()));
            }
        }
        return rungOut;
    }

    protected abstract bool Run(ScanContext context, InstructionElement element, bool rungIn);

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
        if (MicroTypes.IsText(type) || null != operand.TextConstant)
        {
            return !MicroTypes.IsText(type) ? $"{operand.Text} is a STRING, and this input needs a {type.Name}"
                : null != operand.TextConstant ? null : $"{operand.Text} must be written as characters in single quotes, such as 'Ready'";
        }
        if (type is not AtomicType)
        {
            return $"{operand.Text} is a number, and this input needs a {type.Name} variable";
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
    protected static void Store(ScanContext context, Operand operand, Number value) => Put(context.Resolve(operand), value);

    internal static void Put(DataRef place, Number value)
    {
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

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[1], AtomicType.Time, resolve);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[2], AtomicType.Dint, resolve);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[2], AtomicType.Dint, resolve);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) => Mismatch(operands[4], AtomicType.Dint, resolve);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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
            // Both in one scan cancel, at the ends of the range too.
            bool up = rungIn && !M("CU").GetBool();
            bool less = down && !M("CD").GetBool();
            count += up && !less && count < preset ? 1 : less && !up && count > 0 ? -1 : 0;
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

/// <summary>RET, the ladder's Return element: with the rung on, the program or the user-defined block ends after this rung, and
/// the rungs below it do not run (2080-RM001, Return).</summary>
public sealed class MicroReturn() : MicroInstruction("RET", "Return", "RET")
{
    public override bool IsOutput => true;

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        context.Returning |= rungIn;
        return rungIn;
    }
}

/// <summary>R_TRIG and F_TRIG: Q is on for one scan when the rung (CLK) turns on, or off.</summary>
public sealed class MicroTrigger(bool rising) : MicroInstruction(rising ? "R_TRIG" : "F_TRIG", rising ? "Rising Edge Detector" : "Falling Edge Detector",
    rising ? "R_TRIG" : "F_TRIG", ("Instance", OperandKind.Structure))
{
    public override StructType StructureType => rising ? MicroTypes.RTrig : MicroTypes.FTrig;

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        operands.Skip(1).Select(operand => Mismatch(operand, AtomicType.Real, resolve)).FirstOrDefault(problem => null != problem);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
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
/// A function block whose inputs are all given each time and stored in its instance before it works: TONOFF, HYSTER,
/// LIM_ALRM, AVERAGE, DERIVATE, and INTEGRAL.
/// </summary>
/// <param name="type">The type of its instances, whose members have the names of the inputs.</param>
/// <param name="title">What it is called.</param>
/// <param name="inputs">The inputs besides the one the rung is.</param>
/// <param name="outputs">The outputs besides the one the rung goes on with.</param>
/// <param name="step">What it does, with the state of the rung before it; it returns the state after it.</param>
public sealed class MicroBlock(StructType type, string title, string[] inputs, string[] outputs, Func<DataRef, ScanContext, bool, bool> step)
    : MicroInstruction(type.Name, title, type.Name, [("Instance", OperandKind.Structure), .. inputs.Select(name =>
        (name, type.Find(name)!.Type is StructType ? OperandKind.AnyTag : ReferenceEquals(type.Find(name)!.Type, AtomicType.Bool) ? OperandKind.BitSource : OperandKind.Source))])
{
    public override StructType StructureType => type;
    public override (string Label, string Member)[] ShownMembers { get; } = [.. outputs.Select(name => (name, name))];
    public override DataType VariableType(int operand) => 0 == operand ? type : type.Find(inputs[operand - 1])!.Type;

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        operands.Skip(1).Select((operand, i) => OperandKind.BitSource == Operands[i + 1] ? null : Mismatch(operand, VariableType(i + 1), resolve))
            .FirstOrDefault(problem => null != problem);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        var block = context.Resolve(element.Operands[0]);
        for (int i = 0; i < inputs.Length; ++i)
        {
            var into = block.Member(inputs[i])!.Value;
            var value = MicroNamedFunction.Read(context, element.Operands[i + 1]);
            if (into.Type is StructType shape && !into.IsBoolean)
            {
                Array.Copy(value.Place.Buffer, value.Place.Offset, into.Buffer, into.Offset, shape.Size);
            }
            else
            {
                Put(into, value.Number);
            }
        }
        return step(block, context, rungIn);
    }
}

/// <summary>
/// IPIDCONTROLLER, by the block diagram in 2080-RM001. The error Process - SetPoint, with the filtered derivative of Process
/// added, is multiplied by the proportional gain and the acting direction; to that is added FeedBack after a first-order lag of
/// TimeIntegral. With the output fed back, that lag is the integral action, and it cannot wind up past what is fed back. With
/// Auto off, the output is FeedBack. When Initialize changes, the output does not jump. Times are taken as seconds, and
/// automatic tuning is not done (GAPS.md).
/// </summary>
public sealed class MicroPid() : MicroInstruction("IPIDCONTROLLER", "PID Controller", "IPIDCONTROLLER", ("Instance", OperandKind.Structure),
    ("Process", OperandKind.Source), ("SetPoint", OperandKind.Source), ("FeedBack", OperandKind.Source), ("Auto", OperandKind.BitSource),
    ("Initialize", OperandKind.BitSource), ("Gains", OperandKind.AnyTag), ("AutoTune", OperandKind.BitSource), ("ATParameters", OperandKind.AnyTag))
{
    public override StructType StructureType => MicroTypes.Pid;
    public override (string Label, string Member)[] ShownMembers => [("Output", "Output"), ("AbsoluteError", "AbsoluteError"), ("ATWarnings", "ATWarnings")];
    public override DataType VariableType(int operand) => 0 == operand ? StructureType : StructureType.Find(OperandLabels[operand])!.Type;

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        operands.Select((operand, i) => Operands[i] is OperandKind.Structure or OperandKind.BitSource ? null : Mismatch(operand, VariableType(i), resolve))
            .FirstOrDefault(problem => null != problem);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var block = context.Resolve(element.Operands[0]);
        DataRef M(string name) => block.Member(name)!.Value;
        for (int i = 1; i < Operands.Length; ++i)
        {
            var into = M(OperandLabels[i]);
            if (into.Type is StructType shape)
            {
                var from = context.Resolve(element.Operands[i]);
                Array.Copy(from.Buffer, from.Offset, into.Buffer, into.Offset, shape.Size);
            }
            else
            {
                Put(into, context.GetNumber(element.Operands[i]));
            }
        }
        var gains = M("Gains");
        double Gain(string name) => gains.Member(name)!.Value.GetReal();
        double process = M("Process").GetReal();
        double error = process - M("SetPoint").GetReal();
        double feedback = M("FeedBack").GetReal();
        double integral = Math.Max(0.0001, Gain("TimeIntegral"));
        double derivative = Math.Max(0, Gain("TimeDerivative"));
        double limit = 0 == derivative ? 1 : Math.Max(0.0001, Gain("DerivativeGain"));
        double gain = Math.Max(0.0001, Gain("ProportionalGain")) * (gains.Member("DirectActing")!.Value.GetBool() ? 1 : -1);
        bool started = M("Started").GetBool();
        double step = started ? Math.Max(0, (context.Now - M("Sampled").GetInteger()) / 1e6) : 0;
        double lagged = started ? M("Lagged").GetReal() : process;
        lagged += (process - lagged) * (step > 0 ? step / (derivative / limit + step) : 0);
        double change = 0 == derivative ? 0 : limit * (process - lagged);
        double proportional = gain * (error + change);
        double reset = started ? M("Reset").GetReal() : feedback;
        bool initialize = M("Initialize").GetBool();
        if (!M("Auto").GetBool())
        {
            reset = feedback - proportional;
        }
        else if (started && initialize != M("WasInitialize").GetBool())
        {
            reset = M("Output").GetReal() - proportional;
        }
        else
        {
            reset += (feedback - reset) * step / (integral + step);
        }
        M("Output").SetReal((float)(proportional + reset));
        M("AbsoluteError").SetReal((float)error);
        M("Lagged").SetReal((float)lagged);
        M("Reset").SetReal((float)reset);
        M("WasInitialize").SetBool(initialize);
        M("Sampled").SetInteger(context.Now);
        M("Started").SetBool(true);
        return true;
    }
}

/// <summary>
/// An operator or function with an added EN and ENO: with the rung on, it works out its output from its inputs. All of them
/// have one data type, which is fixed for some (REAL for SQRT, DINT for MOD), except for a function with types listed.
/// </summary>
public sealed class MicroFunction : MicroInstruction
{
    private readonly DataType? only;
    private readonly DataType[] allowed;
    private readonly Func<Number[], ScanContext, Number> compute;
    private readonly DataType[]? types;

    public MicroFunction(string mnemonic, string title, string box, string[] labels, DataType? only, DataType[] allowed, Func<Number[], ScanContext, Number> compute,
        DataType[]? types = null)
        : base(mnemonic, title, box, [.. labels.Select((label, i) => (label, labels.Length - 1 == i ? OperandKind.Destination : OperandKind.Source))])
    {
        this.only = only;
        this.allowed = allowed;
        this.compute = compute;
        this.types = types;
    }

    /// <summary>True when structured text calls it by name, as LIMIT(0, Speed, 100). It writes the others as + and :=.</summary>
    public bool HasName => BoxTitle == Mnemonic;

    public override DataType VariableType(int operand) => types?[operand] ?? only ?? AtomicType.Dint;

    public override bool TakesAnyType(int operand) => null == only && null == types;

    /// <summary>The result for these inputs.</summary>
    internal Number Compute(Number[] inputs, ScanContext context) => compute(inputs, context);

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        var type = only ?? (null != types ? null : SharedType(operands, resolve)!);
        return null != type && null == only && !allowed.Contains(type) ? $"{BoxTitle} does not take a {type.Name}"
            : operands.Select((operand, i) => Mismatch(operand, type ?? types![i], resolve)).FirstOrDefault(problem => null != problem);
    }

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            var into = context.Resolve(element.Operands[^1]);
            if (into.IsString)
            {
                // MOV copies characters, and + joins them.
                into.SetText(string.Concat(element.Operands.SkipLast(1).Select(operand => MicroNamedFunction.Read(context, operand).Text)));
                return rungIn;
            }
            Put(into, compute(element.Operands.SkipLast(1).Select(context.GetNumber).ToArray(), context));
        }
        return rungIn;
    }
}

/// <summary>A comparison with an added EN: with the rung on, its result goes on along the rung. With the rung off there is no
/// comparison, and PLCSim passes no power (GAPS.md).</summary>
public sealed class MicroCompare(string mnemonic, string title, string box, Func<double, double, bool> test)
    : MicroInstruction(mnemonic, title, box, ("i1", OperandKind.Source), ("i2", OperandKind.Source))
{
    public override bool TakesAnyType(int operand) => true;

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        var type = SharedType(operands, resolve);
        return null == type ? $"{BoxTitle} compares two numbers that never change; one of them must be a variable"
            : ReferenceEquals(type, AtomicType.Bool) && !TakesBool(BoxTitle) ? $"{BoxTitle} does not compare BOOL values; only = and <> do"
            : operands.Select(operand => Mismatch(operand, type, resolve)).FirstOrDefault(problem => null != problem);
    }

    /// <summary>Whether a comparison takes BOOL values: only = and &lt;&gt; do (2080-RM001, Compare instructions).</summary>
    internal static bool TakesBool(string symbol) => symbol is "=" or "<>";

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var (first, second) = (MicroNamedFunction.Read(context, element.Operands[0]), MicroNamedFunction.Read(context, element.Operands[1]));
        if (null != first.Text && null != second.Text)
        {
            return test(string.CompareOrdinal(first.Text, second.Text), 0);
        }
        var (a, b) = (first.Number, second.Number);
        // A REAL number in the program is held in single precision, as the variable it is compared with is.
        return a.IsReal || b.IsReal ? test((float)a.AsReal, (float)b.AsReal) : test(a.Integer.CompareTo(b.Integer), 0);
    }
}

/// <summary>ANY_TO_DINT and the others: convert a value of another type. A TIME converts as milliseconds. A REAL loses its
/// fraction, which the manual says of ANY_TO_TIME only (GAPS.md). A number that cannot be a time becomes the time that marks
/// an invalid one.</summary>
public sealed class MicroConvert(DataType to) : MicroInstruction($"ANY_TO_{to.Name}", $"Convert to {to.Name}", $"ANY_TO_{to.Name}",
    ("i1", OperandKind.Source), ("o1", ReferenceEquals(to, AtomicType.Bool) ? OperandKind.Bit : OperandKind.Destination))
{
    public DataType To => to;

    /// <summary>The value converted. An integer too large keeps the bits that fit.</summary>
    internal MicroValue Convert(MicroValue value, DataType from)
    {
        if (MicroTypes.IsText(to))
        {
            return MicroFunctions.ToText(value.Number, from);
        }
        var number = null != value.Text ? MicroFunctions.FromText(value.Text) : value.Number;
        if (ReferenceEquals(to, AtomicType.Time) && !(number.AsReal > -1 && number.AsReal < TimeText.Longest + 1d))
        {
            return TimeText.Invalid;
        }
        return ReferenceEquals(to, AtomicType.Bool) ? 0 != number.AsReal : new MicroValue(number);
    }

    public override DataType VariableType(int operand) => 1 == operand ? to : ReferenceEquals(to, AtomicType.Real) ? AtomicType.Uint : AtomicType.Real;

    protected override string? CheckInputs(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve) =>
        null == Mismatch(operands[0], to, resolve) && !operands[0].IsConstant ? $"{operands[0].Text} is a {to.Name} already" : Mismatch(operands[1], to, resolve);

    protected override bool Run(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            var source = element.Operands[0];
            var place = source.IsConstant ? default : context.Resolve(source);
            var from = source.IsConstant ? source.IsTimeConstant ? AtomicType.Time : AtomicType.Dint : place.IsBoolean ? AtomicType.Bool : place.Type;
            MicroNamedFunction.Write(context.Resolve(element.Operands[1]), Convert(MicroNamedFunction.Read(context, source), from));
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

    /// <summary>A function of a REAL and a REAL or DINT exponent.</summary>
    private static MicroFunction Real2(string mnemonic, string title, DataType second, string label, Func<double, double, double> compute) =>
        new(mnemonic, title, mnemonic, ["IN", label, mnemonic], null, [], (v, _) => Number.FromReal(compute(v[0].AsReal, v[1].AsReal)), [AtomicType.Real, second, AtomicType.Real]);

    /// <summary>POW with the results its description lists for 0 and for negative numbers.</summary>
    private static double Power(double value, double exponent) => 0 == value && exponent <= 0 ? 0
        : value < 0 && exponent != Math.Truncate(exponent) ? 0 : Math.Pow(value, exponent);

    /// <summary>TAN, which is 1E+38 at an odd multiple of a quarter turn (PI/2). A REAL cannot hold those angles exactly; the
    /// nearest REAL to each is taken as the angle (GAPS.md).</summary>
    private static double Tangent(double angle)
    {
        double nearest = (Math.Floor(angle / Math.PI) + 0.5) * Math.PI;
        return Math.Abs(angle) < 1000 && (float)nearest == (float)angle ? 1e38 : Math.Tan(angle);
    }

    /// <summary>TONOFF: Q turns on after the rung has been on for PT, and off after it has then been off for PTOF. ET stays at
    /// the end of the last delay until the next one starts.</summary>
    private static bool OnOff(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        bool was = M("IN").GetBool();
        bool q = M("Q").GetBool();
        bool timing = M("Timing").GetBool();
        M("IN").SetBool(rungIn);
        if (rungIn != was)
        {
            // The rung going back before a delay is over ends that delay.
            timing = rungIn != q;
            M("Start").SetInteger(context.Now);
            M("ET").SetInteger(0);
        }
        if (timing)
        {
            long delay = M(q ? "PTOF" : "PT").GetInteger();
            long elapsed = Math.Clamp((context.Now - M("Start").GetInteger()) / 1000, 0, delay);
            M("ET").SetInteger(elapsed);
            if (elapsed >= delay)
            {
                timing = false;
                q = !q;
            }
        }
        M("Timing").SetBool(timing);
        M("Q").SetBool(q);
        return q;
    }

    private static bool Hysteresis(DataRef block, ScanContext context, bool rungIn)
    {
        var q = block.Member("Q")!.Value;
        if (rungIn)
        {
            float value = block.Member("XIN1")!.Value.GetReal();
            float limit = block.Member("XIN2")!.Value.GetReal();
            float band = block.Member("EPS")!.Value.GetReal();
            q.SetBool(value > limit + band || (q.GetBool() && value >= limit - band));
        }
        return q.GetBool();
    }

    /// <summary>LIM_ALRM: an alarm turns on past its limit, and off when the value is back by half of EPS.</summary>
    private static bool LimitAlarm(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        if (rungIn)
        {
            float value = M("X").GetReal();
            float half = M("EPS").GetReal() / 2;
            bool high = value > M("H").GetReal() || (M("QH").GetBool() && value >= M("H").GetReal() - half);
            bool low = value < M("L").GetReal() || (M("QL").GetBool() && value <= M("L").GetReal() + half);
            M("QH").SetBool(high);
            M("QL").SetBool(low);
            M("Q").SetBool(high || low);
        }
        return M("QH").GetBool();
    }

    /// <summary>AVERAGE: stores XIN at each scan while the rung (RUN) is on, and gives the average of the last N. With the rung
    /// off it starts over, and XOUT is XIN. A new N counts only from then on (2080-RM001, AVERAGE).</summary>
    private static bool Average(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        var samples = block.Offset + ((StructType)block.Type).Find("Samples")!.Offset;
        DataRef Sample(long i) => new(block.Buffer, samples + 4 * (int)i, AtomicType.Real);
        M("RUN").SetBool(rungIn);
        float value = M("XIN").GetReal();
        if (!rungIn)
        {
            M("Next").SetInteger(0);
            M("Stored").SetInteger(0);
            M("XOUT").SetReal(value);
            return false;
        }
        if (0 == M("Stored").GetInteger())
        {
            M("Size").SetInteger(Math.Clamp(M("N").GetInteger(), 1, MicroTypes.AverageSamples));
        }
        long size = Math.Max(1, M("Size").GetInteger());
        long next = M("Next").GetInteger() % size;
        Sample(next).SetReal(value);
        long stored = Math.Min(size, M("Stored").GetInteger() + 1);
        M("Next").SetInteger(next + 1);
        M("Stored").SetInteger(stored);
        double total = 0;
        for (long i = 0; i < stored; ++i)
        {
            total += Sample(i).GetReal();
        }
        M("XOUT").SetReal((float)(total / stored));
        return true;
    }

    /// <summary>DERIVATE: the change of XIN for each millisecond, worked out once in each CYCLE while the rung (RUN) is
    /// on.</summary>
    private static bool Derivate(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        M("RUN").SetBool(rungIn);
        float value = M("XIN").GetReal();
        double elapsed = (context.Now - M("Sampled").GetInteger()) / 1000.0;
        bool started = M("Started").GetBool();
        if (!rungIn || !started)
        {
            M("XOUT").SetReal(0);
        }
        else if (elapsed <= 0 || elapsed < M("CYCLE").GetInteger())
        {
            return rungIn;
        }
        else
        {
            M("XOUT").SetReal((float)((value - M("Last").GetReal()) / elapsed));
        }
        M("Last").SetReal(value);
        M("Sampled").SetInteger(context.Now);
        M("Started").SetBool(rungIn);
        return rungIn;
    }

    /// <summary>INTEGRAL: adds XIN times the milliseconds that passed, once in each CYCLE while the rung (RUN) is on. R1 sets
    /// XOUT to X0. Q is on while R1 is off.</summary>
    private static bool Integral(DataRef block, ScanContext context, bool rungIn)
    {
        DataRef M(string name) => block.Member(name)!.Value;
        M("RUN").SetBool(rungIn);
        bool reset = M("R1").GetBool();
        double elapsed = (context.Now - M("Sampled").GetInteger()) / 1000.0;
        if (reset)
        {
            M("XOUT").SetReal(M("X0").GetReal());
        }
        else if (rungIn && M("Started").GetBool())
        {
            if (elapsed < M("CYCLE").GetInteger())
            {
                M("Q").SetBool(true);
                return true;
            }
            M("XOUT").SetReal((float)(M("XOUT").GetReal() + M("XIN").GetReal() * elapsed));
        }
        M("Sampled").SetInteger(context.Now);
        M("Started").SetBool(rungIn && !reset);
        M("Q").SetBool(!reset);
        return !reset;
    }

    private static readonly Dictionary<string, Instruction> all = new Instruction[]
    {
        new Xic(), new Xio(), new EdgeContact(rising: true), new EdgeContact(rising: false),
        new Ote(), new ReverseCoil(), new Otl(), new Otu(), new EdgeCoil(rising: true), new EdgeCoil(rising: false), new Jmp(), new Lbl(), new MicroReturn(),
        new MicroTimer(MicroTypes.Ton, "On-Delay Timer"), new MicroTimer(MicroTypes.Tof, "Off-Delay Timer"), new MicroTimer(MicroTypes.Tp, "Pulse Timer"),
        new MicroCountUp(), new MicroCountDown(), new MicroCountUpDown(), new MicroTrigger(rising: true), new MicroTrigger(rising: false),
        new MicroLatch(setWins: true), new MicroLatch(setWins: false), new MicroScaler(),
        new MicroCompare("EQ", "Equal", "=", (a, b) => a == b), new MicroCompare("NE", "Not Equal", "<>", (a, b) => a != b),
        new MicroCompare("LT", "Less Than", "<", (a, b) => a < b), new MicroCompare("LE", "Less Than or Equal", "<=", (a, b) => a <= b),
        new MicroCompare("GT", "Greater Than", ">", (a, b) => a > b), new MicroCompare("GE", "Greater Than or Equal", ">=", (a, b) => a >= b),
        Arithmetic("ADD", "Addition", "+", [.. NumbersAndTime, MicroTypes.String], (a, b) => a + b, (a, b) => a + b),
        Arithmetic("SUB", "Subtraction", "-", NumbersAndTime, (a, b) => a - b, (a, b) => a - b),
        Arithmetic("MUL", "Multiplication", "*", Numbers, (a, b) => a * b, (a, b) => a * b),
        Arithmetic("DIV", "Division", "/", Numbers, (a, b) => -1 == b ? -a : a / b, (a, b) => a / b),
        new MicroFunction("NEG", "Negate", "Neg", ["i1", "o1"], null, Signed, (v, _) => v[0].IsReal ? Number.FromReal(-v[0].Real) : Number.FromInteger(-v[0].Integer)),
        new MicroFunction("MOVE", "Move", "MOV", ["i1", "o1"], null, [AtomicType.Bool, .. NumbersAndTime, MicroTypes.String], (v, _) => v[0]),
        OfReal("ABS", "Absolute Value", Math.Abs), OfReal("SQRT", "Square Root", v => v < 0 ? 0 : Math.Sqrt(v)),
        OfIntegers("MOD", "Remainder", ["IN", "Base"], v => v[1] <= 0 ? -1 : v[0] % v[1]),
        OfIntegers("LIMIT", "Limit", ["MIN", "IN", "MAX"], v => v[1] < v[0] ? v[0] : v[1] > v[2] ? v[2] : v[1]),
        OfIntegers("MIN", "Minimum", ["IN1", "IN2"], v => Math.Min(v[0], v[1])), OfIntegers("MAX", "Maximum", ["IN1", "IN2"], v => Math.Max(v[0], v[1])),
        Real2("POW", "Power", AtomicType.Real, "EXP", Power), Real2("EXPT", "Integer Power", AtomicType.Dint, "EXP", Power),
        OfReal("LOG", "Logarithm, Base 10", v => v <= 0 ? -3.4e38 : Math.Log10(v)), OfReal("TRUNC", "Truncate", Math.Truncate),
        OfReal("SIN", "Sine", Math.Sin), OfReal("COS", "Cosine", Math.Cos), OfReal("TAN", "Tangent", Tangent),
        OfReal("ASIN", "Arc Sine", v => Math.Abs(v) <= 1 ? Math.Asin(v) : 0), OfReal("ACOS", "Arc Cosine", v => Math.Abs(v) <= 1 ? Math.Acos(v) : 0), OfReal("ATAN", "Arc Tangent", Math.Atan),
        OfIntegers("RAND", "Random Number", ["base"], v => v[0] <= 0 ? 0 : Random.Shared.NextInt64(v[0])),
        OfIntegers("AND_MASK", "AND, Bit by Bit", ["IN", "MSK"], v => v[0] & v[1]), OfIntegers("OR_MASK", "OR, Bit by Bit", ["IN", "MSK"], v => v[0] | v[1]),
        OfIntegers("XOR_MASK", "Exclusive OR, Bit by Bit", ["IN", "MSK"], v => v[0] ^ v[1]), OfIntegers("NOT_MASK", "NOT, Bit by Bit", ["IN"], v => ~v[0]),
        OfIntegers("SHL", "Shift Left", ["IN", "NbS"], v => v[1] <= 0 ? v[0] : v[1] > 31 ? 0 : (int)((uint)v[0] << (int)v[1])),
        OfIntegers("SHR", "Shift Right", ["IN", "NbS"], v => v[1] <= 0 ? v[0] : v[1] > 31 ? 0 : (int)((uint)v[0] >> (int)v[1])),
        OfIntegers("ROL", "Rotate Left", ["IN", "NbR"], v => v[1] <= 0 ? v[0] : (int)uint.RotateLeft((uint)v[0], (int)(v[1] % 32))),
        OfIntegers("ROR", "Rotate Right", ["IN", "NbR"], v => v[1] <= 0 ? v[0] : (int)uint.RotateRight((uint)v[0], (int)(v[1] % 32))),
        new MicroBlock(MicroTypes.Tonoff, "On-Delay and Off-Delay Timer", ["PT", "PTOF"], ["ET"], OnOff),
        new MicroBlock(MicroTypes.Hyster, "Hysteresis", ["XIN1", "XIN2", "EPS"], [], Hysteresis),
        new MicroBlock(MicroTypes.LimitAlarm, "Limit Alarm", ["H", "X", "L", "EPS"], ["Q", "QL"], LimitAlarm),
        new MicroBlock(MicroTypes.Average, "Running Average", ["XIN", "N"], ["XOUT"], Average),
        new MicroBlock(MicroTypes.Derivate, "Rate of Change", ["XIN", "CYCLE"], ["XOUT"], Derivate),
        new MicroBlock(MicroTypes.Integral, "Integral over Time", ["R1", "XIN", "X0", "CYCLE"], ["XOUT"], Integral),
        new MicroCopy(), new MicroPid(), new MicroConvert(AtomicType.Bool), new MicroConvert(AtomicType.Sint), new MicroConvert(AtomicType.Usint), new MicroConvert(AtomicType.Int),
        new MicroConvert(AtomicType.Uint), new MicroConvert(AtomicType.Dint), new MicroConvert(AtomicType.Udint), new MicroConvert(AtomicType.Lint),
        new MicroConvert(AtomicType.Real), new MicroConvert(AtomicType.Time), new MicroConvert(MicroTypes.String),
    }.Concat(MicroFunctions.All()).ToDictionary(instruction => instruction.Mnemonic, StringComparer.OrdinalIgnoreCase);

    public static Instruction? Find(string mnemonic) => all.GetValueOrDefault(mnemonic);

    public static IEnumerable<Instruction> All => all.Values;
}
