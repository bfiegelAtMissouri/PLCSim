// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// The shared parts of TON, TOF, and RTO. The rung shows the timer's preset and accumulated values as operands, but
/// they are pseudo-operands: the instruction uses the tag's .PRE and .ACC. Time accumulates as the controller's clock
/// advances between executions; the time since the last execution is kept in microseconds, so fractions of a
/// millisecond are not lost from scan to scan (see GAPS.md).
/// </summary>
public abstract class TimerInstruction : Instruction
{
    public override OperandKind[] Operands => [OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    public override StructType StructureType => StructType.Timer;
    public override bool IsOutput => true;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (0, [(1, "PRE"), (2, "ACC")]);

    protected sealed class TimerState
    {
        public long LastTime;
        public long Remainder;
    }

    protected readonly record struct TimerView(DataRef En, DataRef Tt, DataRef Dn, DataRef Pre, DataRef Acc);

    protected static TimerView View(ScanContext context, InstructionElement element)
    {
        var timer = context.Resolve(element.Operands[0]);
        return new TimerView(timer.Member("EN")!.Value, timer.Member("TT")!.Value, timer.Member("DN")!.Value,
            timer.Member("PRE")!.Value, timer.Member("ACC")!.Value);
    }

    /// <summary>A negative .PRE or .ACC is major fault type 4, code 34.</summary>
    protected static void Check(ScanContext context, TimerView t)
    {
        if (t.Pre.GetInteger() < 0 || t.Acc.GetInteger() < 0)
        {
            throw context.Major(4, 34, "A timer's .PRE or .ACC is negative.");
        }
    }

    /// <summary>
    /// The true-rung flow chart TON and RTO share (1756-RM018): a negative .PRE or .ACC faults; .TT is set; a done
    /// timer (or one paused by a program setting .DN) clears .TT and restarts its time; a timer not yet enabled starts
    /// timing; otherwise the time since the last execution is added to .ACC, and once .ACC reaches .PRE, .TT is cleared
    /// and .DN set. .EN is set in every case.
    /// </summary>
    protected static void Time(ScanContext context, InstructionElement element, TimerView t)
    {
        Check(context, t);
        t.Tt.SetBool(true);
        if (t.Dn.GetBool())
        {
            t.Tt.SetBool(false);
            Start(context, element);
        }
        else if (!t.En.GetBool())
        {
            Start(context, element);
        }
        else
        {
            Accumulate(context, element, t);
            if (t.Acc.GetInteger() >= t.Pre.GetInteger())
            {
                t.Tt.SetBool(false);
                t.Dn.SetBool(true);
            }
        }
        t.En.SetBool(true);
    }

    /// <summary>Starts timing from now.</summary>
    protected static void Start(ScanContext context, InstructionElement element)
    {
        var state = context.State<TimerState>(element);
        state.LastTime = context.Now;
        state.Remainder = 0;
    }

    /// <summary>Adds the whole milliseconds since the last execution to .ACC, limited to the largest DINT.</summary>
    protected static void Accumulate(ScanContext context, InstructionElement element, TimerView t)
    {
        var state = context.State<TimerState>(element);
        long elapsed = context.Now - state.LastTime + state.Remainder;
        state.LastTime = context.Now;
        state.Remainder = elapsed % 1000;
        long acc = t.Acc.GetInteger() + elapsed / 1000;
        t.Acc.SetInteger(Math.Min(acc, int.MaxValue));
    }
}

/// <summary>TON: times while the rung is true; .DN sets when .ACC reaches .PRE. A false rung resets the timer.</summary>
public sealed class Ton : TimerInstruction
{
    public override string Mnemonic => "TON";
    public override string Title => "Timer On Delay";

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var t = View(context, element);
        if (!rungIn)
        {
            t.En.SetBool(false);
            t.Tt.SetBool(false);
            t.Dn.SetBool(false);
            t.Acc.SetInteger(0);
            return false;
        }
        Time(context, element, t);
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var t = View(context, element);
        t.En.SetBool(false);
        t.Tt.SetBool(false);
        t.Dn.SetBool(false);
        t.Acc.SetInteger(0);
    }
}

/// <summary>TOF: .DN follows a true rung at once; when the rung goes false, .DN stays set until .ACC reaches .PRE.</summary>
public sealed class Tof : TimerInstruction
{
    public override string Mnemonic => "TOF";
    public override string Title => "Timer Off Delay";

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var t = View(context, element);
        if (rungIn)
        {
            t.En.SetBool(true);
            t.Tt.SetBool(false);
            t.Dn.SetBool(true);
            t.Acc.SetInteger(0);
            return true;
        }
        // The false-rung flow chart (1756-RM018): time only while .DN is still set, starting on the first false scan.
        Check(context, t);
        t.Tt.SetBool(true);
        if (!t.Dn.GetBool())
        {
            t.Tt.SetBool(false);
            Start(context, element);
        }
        else if (t.En.GetBool())
        {
            Start(context, element);
        }
        else
        {
            Accumulate(context, element, t);
            if (t.Acc.GetInteger() >= t.Pre.GetInteger())
            {
                t.Tt.SetBool(false);
                t.Dn.SetBool(false);
            }
        }
        t.En.SetBool(false);
        return false;
    }

    /// <summary>Prescan leaves the timer done timing: .EN, .TT, and .DN cleared and .ACC set to .PRE.</summary>
    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var t = View(context, element);
        t.En.SetBool(false);
        t.Tt.SetBool(false);
        t.Dn.SetBool(false);
        t.Acc.SetInteger(t.Pre.GetInteger());
    }
}

/// <summary>RTO: like TON, but a false rung keeps .ACC and .DN; only RES resets it.</summary>
public sealed class Rto : TimerInstruction
{
    public override string Mnemonic => "RTO";
    public override string Title => "Retentive Timer On";

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var t = View(context, element);
        if (!rungIn)
        {
            t.En.SetBool(false);
            t.Tt.SetBool(false);
            return false;
        }
        Time(context, element, t);
        return true;
    }

    /// <summary>Prescan clears .EN and .TT; .DN and .ACC are kept.</summary>
    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var t = View(context, element);
        t.En.SetBool(false);
        t.Tt.SetBool(false);
    }
}

/// <summary>The shared parts of CTU and CTD.</summary>
public abstract class CounterInstruction : Instruction
{
    public override OperandKind[] Operands => [OperandKind.Structure, OperandKind.Immediate, OperandKind.Immediate];
    public override StructType StructureType => StructType.Counter;
    public override (int Structure, (int Operand, string Member)[] Members) PseudoOperands => (0, [(1, "PRE"), (2, "ACC")]);
    public override bool IsOutput => true;

    protected abstract string EdgeBit { get; }

    protected abstract int Step { get; }

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var counter = context.Resolve(element.Operands[0]);
        var edge = counter.Member(EdgeBit)!.Value;
        var acc = counter.Member("ACC")!.Value;
        if (rungIn && !edge.GetBool())
        {
            long next = acc.GetInteger() + Step;
            if (next > int.MaxValue)
            {
                // Counting up past the largest DINT wraps to the smallest and sets .OV; a count down that wraps
                // back clears it (and the same for .UN the other way).
                next = int.MinValue;
                Toggle(counter, "OV", "UN");
            }
            else if (next < int.MinValue)
            {
                next = int.MaxValue;
                Toggle(counter, "UN", "OV");
            }
            acc.SetInteger(next);
        }
        edge.SetBool(rungIn);
        // .DN follows .ACC only while neither .OV nor .UN is set (1756-RM018, CTU and CTD flow charts).
        if (!counter.Member("OV")!.Value.GetBool() && !counter.Member("UN")!.Value.GetBool())
        {
            counter.Member("DN")!.Value.SetBool(acc.GetInteger() >= counter.Member("PRE")!.Value.GetInteger());
        }
        return rungIn;
    }

    private static void Toggle(DataRef counter, string set, string other)
    {
        var otherBit = counter.Member(other)!.Value;
        if (otherBit.GetBool())
        {
            otherBit.SetBool(false);
        }
        else
        {
            counter.Member(set)!.Value.SetBool(true);
        }
    }

    /// <summary>Prescan sets the edge bit, so a rung that is true when the controller goes to Run does not count.</summary>
    public override void Prescan(ScanContext context, InstructionElement element) =>
        context.Resolve(element.Operands[0]).Member(EdgeBit)!.Value.SetBool(true);
}

/// <summary>CTU: adds 1 to .ACC on each false-to-true transition of the rung.</summary>
public sealed class Ctu : CounterInstruction
{
    public override string Mnemonic => "CTU";
    public override string Title => "Count Up";
    protected override string EdgeBit => "CU";
    protected override int Step => 1;
}

/// <summary>CTD: subtracts 1 from .ACC on each false-to-true transition of the rung.</summary>
public sealed class Ctd : CounterInstruction
{
    public override string Mnemonic => "CTD";
    public override string Title => "Count Down";
    protected override string EdgeBit => "CD";
    protected override int Step => -1;
}

/// <summary>RES: when the rung is true, resets a TIMER or COUNTER (.ACC and status bits) or a CONTROL (.POS and status
/// bits).</summary>
public sealed class Res : Instruction
{
    /// <summary>The structures RES resets: TIMER and COUNTER (.ACC and the status bits) and CONTROL (.POS and the
    /// status bits), as 1756-RM003 lists them.</summary>
    public static bool Resets(DataType type) => type == StructType.Timer || type == StructType.Counter || type == StructType.Control;

    public override string Mnemonic => "RES";
    public override string Title => "Reset";
    public override OperandKind[] Operands => [OperandKind.Structure];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            var target = context.Resolve(element.Operands[0]);
            if (!Resets(target.Type))
            {
                throw new OperandException($"RES needs a TIMER, COUNTER, or CONTROL, not a {target.Type}.");
            }
            // The status bits share the first DINT; .PRE and .LEN are kept.
            target.Member(((StructType)target.Type).Members[0]).SetInteger(0);
            target.Member(target.Type == StructType.Control ? "POS" : "ACC")!.Value.SetInteger(0);
        }
        return rungIn;
    }
}
