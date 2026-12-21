// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Runtime.CompilerServices;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.IO;
using PLCSim.Core.Ladder;

namespace PLCSim.Core;

/// <summary>A ladder routine: a name and its rungs.</summary>
public sealed class Routine(string name)
{
    public string Name { get; set; } = name;

    public List<Rung> Rungs { get; } = [];
}

/// <summary>A program: its own tags, its routines, and the routine the task runs (the main routine).</summary>
public sealed class Program(string name)
{
    public string Name { get; set; } = name;

    public TagScope Tags { get; } = new();

    public List<Routine> Routines { get; } = [];

    public string MainRoutineName { get; set; } = "MainRoutine";

    /// <summary>Whether a task runs the program. A program that no task schedules is kept but does not run.</summary>
    public bool Scheduled { get; set; } = true;

    public Routine? MainRoutine =>
        Routines.FirstOrDefault(routine => string.Equals(routine.Name, MainRoutineName, StringComparison.OrdinalIgnoreCase));
}

/// <summary>The controller's operating mode, as its RUN/REM/PROG keyswitch and Studio 5000 set it.</summary>
public enum ControllerMode
{
    Program,
    Run,
    Faulted,
}

/// <summary>The arithmetic status flags (S:N, S:Z, S:V, S:C), the minor fault flag (S:MINOR), and the first scan flag (S:FS).</summary>
public sealed class StatusFlags
{
    internal StatusFlags(TagScope tags)
    {
        n = tags.AddModuleTag(new Tag("S_N", AtomicType.Bool).Renamed("S:N"));
        z = tags.AddModuleTag(new Tag("S_Z", AtomicType.Bool).Renamed("S:Z"));
        v = tags.AddModuleTag(new Tag("S_V", AtomicType.Bool).Renamed("S:V"));
        c = tags.AddModuleTag(new Tag("S_C", AtomicType.Bool).Renamed("S:C"));
        fs = tags.AddModuleTag(new Tag("S_FS", AtomicType.Bool).Renamed("S:FS"));
        minor = tags.AddModuleTag(new Tag("S_MINOR", AtomicType.Bool).Renamed("S:MINOR"));
    }

    private readonly Tag n, z, v, c, fs, minor;

    public bool N { get => n.Ref.GetBool(); set => n.Ref.SetBool(value); }
    public bool Z { get => z.Ref.GetBool(); set => z.Ref.SetBool(value); }
    public bool V { get => v.Ref.GetBool(); set => v.Ref.SetBool(value); }
    public bool C { get => c.Ref.GetBool(); set => c.Ref.SetBool(value); }
    public bool FirstScan { get => fs.Ref.GetBool(); set => fs.Ref.SetBool(value); }
    public bool MinorFault { get => minor.Ref.GetBool(); set => minor.Ref.SetBool(value); }
}

/// <summary>
/// A Logix controller: controller-scoped tags, programs run by the continuous task, I/O modules, the operating mode,
/// and a clock. Time is simulated: <see cref="Advance"/> moves the clock forward, running scans and updating I/O at
/// the times they fall due, so the same inputs always give the same result.
/// </summary>
public sealed class Controller
{
    private readonly ConditionalWeakTable<InstructionElement, object> instructionStates = new();
    private readonly List<Fault> minorFaults = [];
    private long nextScan;

    public Controller(ControllerModel model)
    {
        Model = model;
        Status = new StatusFlags(Tags);
        Context = new ScanContext(this);
        foreach (var module in model.CreateModules())
        {
            AddModule(module);
        }
    }

    public ControllerModel Model { get; }

    public string Name { get; set; } = "Controller";

    public TagScope Tags { get; } = new();

    public StatusFlags Status { get; }

    public List<Program> Programs { get; } = [];

    public List<IoModule> Modules { get; } = [];

    public ControllerMode Mode { get; private set; } = ControllerMode.Program;

    /// <summary>The major fault that stopped the controller, if any.</summary>
    public Fault? MajorFault { get; private set; }

    public IReadOnlyList<Fault> MinorFaults => minorFaults;

    /// <summary>The clock, in microseconds since power-up.</summary>
    public long Now { get; private set; }

    /// <summary>The time one scan of the continuous task takes (see GAPS.md: not yet measured on a controller).</summary>
    public long ScanMicroseconds { get; set; } = 1000;

    /// <summary>The number of scans since the controller went to Run.</summary>
    public long ScanCount { get; private set; }

    /// <summary>The time the last scan of the continuous task took, in microseconds, as Studio 5000 shows it in the
    /// task's properties (Monitor tab). PLCSim takes every scan to last <see cref="ScanMicroseconds"/>.</summary>
    public long LastScanMicroseconds { get; private set; }

    /// <summary>The longest scan since power-up or the last <see cref="ResetMaxScanTime"/>, in microseconds.</summary>
    public long MaxScanMicroseconds { get; private set; }

    /// <summary>Clears the maximum scan time, as the Reset button in Studio 5000's task properties does.</summary>
    public void ResetMaxScanTime() => MaxScanMicroseconds = 0;

    internal ScanContext Context { get; }

    /// <summary>Raised after each scan, and after each mode change, so a display can update.</summary>
    public event Action? Changed;

    public void AddModule(IoModule module)
    {
        Modules.Add(module);
        Tags.AddModuleTag(module.InputTag);
        if (null != module.OutputTag)
        {
            Tags.AddModuleTag(module.OutputTag);
        }
    }

    internal void AddMinorFault(Fault fault)
    {
        minorFaults.Add(fault);
        if (minorFaults.Count > 100)
        {
            minorFaults.RemoveAt(0);
        }
    }

    internal object? InstructionState(InstructionElement element) =>
        instructionStates.TryGetValue(element, out var state) ? state : null;

    internal object SetInstructionState(InstructionElement element, object state)
    {
        instructionStates.AddOrUpdate(element, state);
        return state;
    }

    /// <summary>
    /// Checks every rung as Studio 5000 verifies a routine before download: each instruction exists, has the right
    /// number of operands, and each operand names a tag of the right kind. Returns the errors (empty when the
    /// project verifies).
    /// </summary>
    public List<string> Verify()
    {
        var errors = new List<string>();
        foreach (var program in Programs)
        {
            foreach (var routine in program.Routines)
            {
                for (int i = 0; i < routine.Rungs.Count; ++i)
                {
                    string where = $"{program.Name}/{routine.Name} rung {i}";
                    foreach (var element in routine.Rungs[i].Instructions)
                    {
                        string? error = Verifier.Check(element, program, Tags);
                        if (null != error)
                        {
                            errors.Add($"{where}: {error}");
                        }
                    }
                    errors.AddRange(Verifier.CheckPlacement(routine, i).Select(error => $"{where}: {error}"));
                }
                errors.AddRange(Verifier.CheckLabels(routine).Select(error => $"{program.Name}/{routine.Name}: {error}"));
            }
        }
        return errors;
    }

    /// <summary>The verification errors of one rung (empty when it verifies), as Studio 5000 marks rungs with errors.</summary>
    public List<string> VerifyRung(Program program, Rung rung)
    {
        var errors = new List<string>();
        foreach (var element in rung.Instructions)
        {
            string? error = Verifier.Check(element, program, Tags);
            if (null != error)
            {
                errors.Add(error);
            }
        }
        var routine = program.Routines.FirstOrDefault(r => r.Rungs.Contains(rung));
        if (null != routine)
        {
            errors.AddRange(Verifier.CheckPlacement(routine, routine.Rungs.IndexOf(rung)));
            errors.AddRange(Verifier.CheckLabels(routine, rung));
        }
        return errors;
    }

    /// <summary>
    /// Copies the preset and accumulated values written in a rung's timer and counter instructions into their tags,
    /// as Studio 5000 does when those values are entered in the rung. Call it after entering or editing a rung, once
    /// the project verifies; the instructions themselves use the tag's .PRE and .ACC.
    /// </summary>
    public void ApplyRungValues(Program program, Rung rung) => Verifier.ApplyPseudoOperands(this, program, rung.Instructions);

    /// <summary>The same for one instruction, after its preset or accumulated value is entered in the rung.</summary>
    public void ApplyInstructionValues(Program program, InstructionElement element) =>
        Verifier.ApplyPseudoOperands(this, program, [element]);

    /// <summary>Goes to Run: verifies, prescans every routine, and starts scanning with S:FS set for the first scan.
    /// Returns the verification errors (the mode does not change when there are any).</summary>
    public List<string> GoToRun()
    {
        if (ControllerMode.Run == Mode)
        {
            return [];
        }
        var errors = Verify();
        if (errors.Count > 0)
        {
            return errors;
        }
        if (ControllerMode.Faulted == Mode)
        {
            return ["The controller is faulted: clear the major fault first."];
        }
        try
        {
            Prescan();
        }
        catch (MajorFaultException exception)
        {
            Fault(exception.Fault);
            return [];
        }
        Mode = ControllerMode.Run;
        Status.FirstScan = true;
        ScanCount = 0;
        nextScan = Now;
        Changed?.Invoke();
        return [];
    }

    public void GoToProgram()
    {
        if (ControllerMode.Run == Mode)
        {
            Mode = ControllerMode.Program;
            SetOutputsForMode();
            Changed?.Invoke();
        }
    }

    /// <summary>Clears the major fault and returns to Program mode, as clearing faults in Studio 5000 does.</summary>
    public void ClearFaults()
    {
        MajorFault = null;
        minorFaults.Clear();
        Status.MinorFault = false;
        if (ControllerMode.Faulted == Mode)
        {
            Mode = ControllerMode.Program;
        }
        Changed?.Invoke();
    }

    private void Fault(Fault fault)
    {
        MajorFault = fault;
        Mode = ControllerMode.Faulted;
        SetOutputsForMode();
        Changed?.Invoke();
    }

    private void SetOutputsForMode()
    {
        foreach (var module in Modules)
        {
            module.UpdateOutputs(this, ControllerMode.Run == Mode);
        }
    }

    /// <summary>Prescans each program's main routine, and through its JSR instructions every subroutine it calls
    /// (1756-RM003: prescan runs every subroutine regardless of rung condition).</summary>
    private void Prescan()
    {
        Context.Prescanning = true;
        try
        {
            foreach (var program in Programs)
            {
                Context.Program = program;
                if (program.MainRoutine is { } routine)
                {
                    PrescanSubroutine(program, routine);
                }
            }
        }
        finally
        {
            Context.Prescanning = false;
            Context.PrescanStack.Clear();
        }
    }

    /// <summary>Prescans a routine's instructions. A routine already being prescanned (a recursive call) is not
    /// prescanned again; separate calls to the same routine prescan it each time.</summary>
    internal void PrescanSubroutine(Program program, Routine routine)
    {
        if (Context.PrescanStack.Contains(routine))
        {
            return;
        }
        Context.PrescanStack.Add(routine);
        string where = Context.Where;
        try
        {
            for (int i = 0; i < routine.Rungs.Count; ++i)
            {
                Context.Where = $"{program.Name}/{routine.Name} rung {i}";
                foreach (var element in routine.Rungs[i].Instructions)
                {
                    element.Definition!.Prescan(Context, element);
                }
            }
        }
        finally
        {
            Context.PrescanStack.RemoveAt(Context.PrescanStack.Count - 1);
            Context.Where = where;
        }
    }

    /// <summary>Moves the clock forward, updating I/O and running scans as they fall due.</summary>
    public void Advance(long microseconds)
    {
        long end = Now + microseconds;
        while (true)
        {
            long next = end;
            foreach (var module in Modules)
            {
                next = Math.Min(next, module.NextUpdate);
            }
            if (ControllerMode.Run == Mode)
            {
                next = Math.Min(next, nextScan);
            }
            Now = next;
            foreach (var module in Modules)
            {
                if (module.NextUpdate <= Now)
                {
                    module.Update(this, ControllerMode.Run == Mode);
                }
            }
            if (ControllerMode.Run == Mode && nextScan <= Now)
            {
                Scan();
                nextScan = Now + Math.Max(1, ScanMicroseconds);
            }
            if (Now >= end)
            {
                break;
            }
        }
    }

    /// <summary>Runs one scan of the continuous task now: each program's main routine, in order.</summary>
    public void Scan()
    {
        if (ControllerMode.Run != Mode)
        {
            return;
        }
        rungsThisScan = 0;
        Context.PendingJump = null;
        Context.Returning = false;
        Context.CallDepth = 0;
        Context.CallInputs = null;
        try
        {
            foreach (var program in Programs)
            {
                Context.Program = program;
                Context.Returning = false;
                if (program.Scheduled && program.MainRoutine is { } routine)
                {
                    RunRoutine(program, routine);
                }
            }
        }
        catch (MajorFaultException exception)
        {
            Fault(exception.Fault);
            return;
        }
        ++ScanCount;
        LastScanMicroseconds = ScanMicroseconds;
        MaxScanMicroseconds = Math.Max(MaxScanMicroseconds, LastScanMicroseconds);
        Status.FirstScan = false;
        Changed?.Invoke();
    }

    /// <summary>
    /// The most rungs one scan may run before PLCSim stops it with a watchdog fault. A JMP back to an earlier rung, or
    /// a subroutine that calls itself, can keep a scan from ever ending; on a controller the task's watchdog (500 ms by
    /// default) then faults it. PLCSim does not time instructions, so it counts rungs instead (GAPS.md).
    /// </summary>
    public const int RungLimitPerScan = 1_000_000;

    /// <summary>The deepest nesting of subroutine calls PLCSim runs before it stops the scan with a watchdog fault
    /// (GAPS.md).</summary>
    public const int CallDepthLimit = 200;

    private int rungsThisScan;

    /// <summary>Runs a routine's rungs in order. A true JMP ends its rung at once and execution goes on at the rung
    /// that starts with its label; after a rung with a true RET or TND, the routine ends. The routine starts without
    /// the MCR override, and the caller's override is back when it ends (1756-RM018, MCR).</summary>
    private void RunRoutine(Program program, Routine routine)
    {
        Context.Routine = routine;
        bool callerOverride = Context.McrOverride;
        Context.McrOverride = false;
        try
        {
            RunRungs(program, routine);
        }
        finally
        {
            Context.McrOverride = callerOverride;
        }
    }

    private void RunRungs(Program program, Routine routine)
    {
        for (int i = 0; i < routine.Rungs.Count; ++i)
        {
            if (++rungsThisScan > RungLimitPerScan)
            {
                throw Watchdog($"the scan ran more than {RungLimitPerScan:N0} rungs (a JMP or JSR loop?)");
            }
            Context.Where = $"{program.Name}/{routine.Name} rung {i}";
            RunSeries(routine.Rungs[i].Elements, !Context.McrOverride);
            if (Context.Returning)
            {
                Context.PendingJump = null;
                return;
            }
            if (Context.PendingJump is { } label)
            {
                Context.PendingJump = null;
                int target = Verifier.FindLabel(routine, label);
                if (target < 0)
                {
                    throw Context.Major(4, 42, $"JMP({label}): there is no LBL({label}) in {routine.Name}.");
                }
                i = target - 1;
            }
        }
    }

    /// <summary>Runs a subroutine for a JSR with its input parameters; returns the values its RET returned, or null
    /// when it ended without a RET.</summary>
    internal List<PassedValue>? RunSubroutine(Program program, Routine routine, List<PassedValue> inputs)
    {
        if (Context.CallDepth >= CallDepthLimit)
        {
            throw Watchdog($"subroutines were called more than {CallDepthLimit} deep (a JSR that calls itself?)");
        }
        string where = Context.Where;
        var caller = Context.Routine;
        var callerInputs = Context.CallInputs;
        Context.CallInputs = inputs;
        Context.ReturnValues = null;
        ++Context.CallDepth;
        try
        {
            RunRoutine(program, routine);
            return Context.ReturnValues;
        }
        finally
        {
            --Context.CallDepth;
            Context.Returning = false;
            Context.ReturnValues = null;
            Context.CallInputs = callerInputs;
            Context.Routine = caller;
            Context.Where = where;
        }
    }

    /// <summary>Major fault type 6, code 1: the task watchdog expired.</summary>
    private MajorFaultException Watchdog(string why) =>
        Context.Major(6, 1, $"Task watchdog expired: {why}.");

    /// <summary>
    /// Runs elements in series. Every instruction executes, even after the rung condition goes false, so outputs
    /// on a false rung are written false and timers on a false rung reset. A branch gives each leg the condition
    /// at the branch's start, runs the legs top to bottom, and passes on the OR of their outputs. A true JMP ends the
    /// rung at once: the instructions after it, in its leg and the rest of the rung, do not run, as a lab 1769-L16ER
    /// shows (GAPS.md).
    /// </summary>
    private bool RunSeries(IReadOnlyList<RungElement> elements, bool condition)
    {
        foreach (var element in elements)
        {
            if (null != Context.PendingJump)
            {
                return condition;
            }
            element.LastIn = condition;
            switch (element)
            {
                case InstructionElement instruction:
                    condition = instruction.Definition!.Execute(Context, instruction, condition);
                    break;
                case BranchElement branch:
                    bool any = false;
                    foreach (var leg in branch.Legs)
                    {
                        any |= RunSeries(leg, condition);
                    }
                    condition = any;
                    break;
            }
            element.LastOut = condition;
        }
        return condition;
    }

    /// <summary>Turns the power off and on: a power-up in Program mode with tag values kept, as a Logix
    /// controller keeps its tag values through a power cycle.</summary>
    public void PowerCycle()
    {
        Mode = ControllerMode.Program;
        MajorFault = null;
        minorFaults.Clear();
        SetOutputsForMode();
        Changed?.Invoke();
    }
}

internal static class TagExtensions
{
    /// <summary>Makes a tag with a name that is not a valid user tag name (S:FS, Local:1:I).</summary>
    public static Tag Renamed(this Tag tag, string name) => new(tag.Type, tag.Length, name);
}
