// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Runtime.CompilerServices;
using PLCSim.Core.Data;
using PLCSim.Core.Instructions;
using PLCSim.Core.IO;
using PLCSim.Core.Ladder;

namespace PLCSim.Core;

/// <summary>The language a routine is written in.</summary>
public enum RoutineLanguage
{
    Ladder,
    StructuredText,

    /// <summary>A function block diagram of a Micro800 program (PLCSim does not run Logix's).</summary>
    FunctionBlockDiagram,
}

/// <summary>A routine: a name, and its ladder rungs or its structured text.</summary>
public sealed class Routine(string name, RoutineLanguage language = RoutineLanguage.Ladder)
{
    public string Name { get; set; } = name;

    public RoutineLanguage Language { get; } = language;

    /// <summary>The text of a structured text routine.</summary>
    public string Text { get; set; } = "";

    /// <summary>The diagram of a function block diagram program.</summary>
    public Micro800.MicroDiagram Diagram { get; init; } = new();

    /// <summary>The structured text ready to run, once it verifies. A diagram runs as text too.</summary>
    internal StructuredText.ICompiledText? Compiled { get; set; }

    public List<Rung> Rungs { get; } = [];

    /// <summary>True for a copy that holds online edits, which the controller does not run.</summary>
    internal bool IsPending { get; init; }
}

/// <summary>A program: its own tags, its routines, and the routine the task runs (the main routine).</summary>
public sealed class Program
{
    public Program(string name)
        : this(name, new TagScope(), [])
    {
    }

    private Program(string name, TagScope tags, List<Routine> routines)
    {
        Name = name;
        Tags = tags;
        Routines = routines;
    }

    public string Name { get; set; }

    public TagScope Tags { get; }

    public List<Routine> Routines { get; }

    /// <summary>The Add-On Instruction whose routines and tags these are, or null for a program.</summary>
    public AddOnDefinition? AddOn { get; internal init; }

    /// <summary>The same routines with other tags, for one use of an Add-On Instruction.</summary>
    internal Program WithTags(TagScope tags) => new(Name, tags, Routines) { MainRoutineName = MainRoutineName, AddOn = AddOn, Block = Block };

    /// <summary>The user-defined function or function block of a Micro800 project whose body this is, or null for a
    /// program.</summary>
    public Micro800.MicroBlockDefinition? Block { get; internal init; }

    public string MainRoutineName { get; set; } = "MainRoutine";

    /// <summary>Whether a task runs the program. A program that no task schedules is kept but does not run.</summary>
    public bool Scheduled { get; set; } = true;

    /// <summary>The task that runs the program, or null for the continuous task.</summary>
    public ControllerTask? Task { get; set; }

    /// <summary>The routine that runs when an instruction of the program causes a major fault, or null for none. It can
    /// clear the fault, and the scan then goes on (1756-PM014).</summary>
    public string? FaultRoutineName { get; set; }

    public Routine? FaultRoutine => null == FaultRoutineName ? null
        : Routines.FirstOrDefault(routine => string.Equals(routine.Name, FaultRoutineName, StringComparison.OrdinalIgnoreCase));

    /// <summary>True once the program has run since the controller went to Run; S:FS is set until then.</summary>
    internal bool HasRun { get; set; }

    /// <summary>Set by an SSV of the program's DisableFlag: the task skips the program while it is on.</summary>
    public bool Disabled { get; internal set; }

    /// <summary>The time the program's last run took, in microseconds.</summary>
    public long LastScanMicroseconds { get; internal set; }

    /// <summary>The longest run of the program, in microseconds.</summary>
    public long MaxScanMicroseconds { get; internal set; }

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
        UserTypes = new UserTypes { IsMicro800 = ControllerFamily.Micro800 == model.Family };
        if (ControllerFamily.Micro800 == model.Family)
        {
            Micro820 = new Micro800.Micro820Io(Tags);
        }
        foreach (var module in model.CreateModules())
        {
            AddModule(module);
        }
    }

    public ControllerModel Model { get; private set; }

    /// <summary>Changes the catalog number of a project to another controller of the same family, as the programming software
    /// can. The program and the variables stay.</summary>
    public void ChangeModel(ControllerModel model) => Model = model.Family == Model.Family ? model
        : throw new ArgumentException($"A project for a {Model.Catalog} cannot run on a {model.Catalog}.");

    /// <summary>The embedded I/O and system variables of a Micro820, or null for a Logix controller.</summary>
    public Micro800.Micro820Io? Micro820 { get; }

    public string Name { get; set; } = "Controller";

    public TagScope Tags { get; } = new();

    public StatusFlags Status { get; }

    public List<Program> Programs { get; } = [];

    public List<IoModule> Modules { get; } = [];

    public ControllerMode Mode { get; private set; } = ControllerMode.Program;

    /// <summary>False while the controller has no power: it does not scan, and its outputs are off.</summary>
    public bool IsPowered { get; private set; } = true;

    private bool runAtPowerUp;
    private bool powerUpScan = true;

    /// <summary>The major fault that stopped the controller, if any.</summary>
    public Fault? MajorFault { get; private set; }

    public IReadOnlyList<Fault> MinorFaults => minorFaults;

    /// <summary>The clock, in microseconds since power-up.</summary>
    public long Now { get; private set; }

    /// <summary>The L5X file the project came from, whose parts that PLCSim does not hold are kept when it is
    /// saved.</summary>
    internal L5X.SourceFile? Source { get; set; }

    /// <summary>The project's user-defined data types and Add-On Instructions.</summary>
    public UserTypes UserTypes { get; }

    /// <summary>The project's tasks. A new project has a continuous one, MainTask.</summary>
    public List<ControllerTask> Tasks { get; } = [new ControllerTask("MainTask", TaskKind.Continuous)];

    public ControllerTask? ContinuousTask => Tasks.FirstOrDefault(task => TaskKind.Continuous == task.Kind);

    /// <summary>The task that runs a program, or null when none does.</summary>
    public ControllerTask? TaskOf(Program program) => !program.Scheduled ? null : program.Task ?? ContinuousTask;

    /// <summary>The name of the program that runs for a major fault no program's fault routine clears (Studio 5000's
    /// Controller Fault Handler), or null for none.</summary>
    public string? FaultHandlerName { get; set; }

    /// <summary>The name of the program that runs when the controller powers up in Run (Studio 5000's Power-Up Handler),
    /// or null for none.</summary>
    public string? PowerUpHandlerName { get; set; }

    /// <summary>The major fault a fault routine is handling: the Program object's MajorFaultRecord. A fault routine
    /// clears it by setting its type and code to 0.</summary>
    internal Fault? HandledFault { get; set; }

    /// <summary>What the wall clock is ahead of <see cref="Now"/>, in microseconds: the WallClockTime object's
    /// CSTOffset.</summary>
    internal long WallClockOffset { get; set; }

    /// <summary>The wall clock: microseconds since 1 January 1970, in Coordinated Universal Time.</summary>
    public long WallClock { get => WallClockOffset + Now; internal set => WallClockOffset = value - Now; }

    /// <summary>The local time zone's difference from Coordinated Universal Time, without daylight saving time.</summary>
    public int TimeZoneMinutes { get; set; }

    internal byte ApplyDst { get; set; }

    internal short DstAdjustmentMinutes { get; set; }

    /// <summary>What local time is ahead of the wall clock, in microseconds.</summary>
    internal long LocalOffset => (TimeZoneMinutes + (0 != ApplyDst ? DstAdjustmentMinutes : 0)) * 60_000_000L;

    /// <summary>Sets the wall clock and the time zone from a computer's, as Set Date, Time, and Zone from Workstation
    /// does in Studio 5000's Controller Properties.</summary>
    public void SetClock(DateTimeOffset now, TimeZoneInfo zone)
    {
        WallClock = (now - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond;
        TimeZoneMinutes = (int)zone.BaseUtcOffset.TotalMinutes;
        var adjustment = zone.GetUtcOffset(now) - zone.BaseUtcOffset;
        ApplyDst = adjustment > TimeSpan.Zero ? (byte)1 : (byte)0;
        DstAdjustmentMinutes = (short)adjustment.TotalMinutes;
    }

    /// <summary>The FaultLog object's counts of faults, and bits for their types (bit 4 for type 4).</summary>
    internal int MajorEvents { get; set; }

    internal int MajorFaultBits { get; set; }

    internal int MinorEvents { get; set; }

    internal int MinorFaultBits { get; set; }

    /// <summary>The time one scan of the continuous task takes (see GAPS.md: not yet measured on a controller).</summary>
    public long ScanMicroseconds { get; set; } = 1000;

    /// <summary>The number of scans of the continuous task since the controller went to Run.</summary>
    public long ScanCount => ContinuousTask?.ScanCount ?? 0;

    /// <summary>The time the last scan of the continuous task took, in microseconds. PLCSim takes every run of a task to
    /// last <see cref="ScanMicroseconds"/>.</summary>
    public long LastScanMicroseconds => ContinuousTask?.LastScanMicroseconds ?? 0;

    /// <summary>The longest scan of the continuous task since power-up or the last reset, in microseconds.</summary>
    public long MaxScanMicroseconds => ContinuousTask?.MaxScanMicroseconds ?? 0;

    /// <summary>Clears the continuous task's maximum scan time.</summary>
    public void ResetMaxScanTime() => ContinuousTask?.ResetMaxScanTime();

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

    /// <summary>Takes a module off the controller, with its tags.</summary>
    internal void RemoveModule(IoModule module)
    {
        if (Modules.Remove(module))
        {
            Tags.RemoveModuleTag(module.InputTag);
            if (null != module.OutputTag)
            {
                Tags.RemoveModuleTag(module.OutputTag);
            }
        }
    }

    internal void AddMinorFault(Fault fault)
    {
        minorFaults.Add(fault);
        ++MinorEvents;
        MinorFaultBits |= 1 << fault.Type;
        if (minorFaults.Count > 100)
        {
            minorFaults.RemoveAt(0);
        }
    }

    /// <summary>An instruction by mnemonic: one that comes with the controller, or an Add-On Instruction of the
    /// project.</summary>
    public Instruction? FindInstruction(string mnemonic) => null != Micro820 ? Micro800.MicroInstructionSet.Find(mnemonic) ?? UserTypes.FindBlock(mnemonic)?.Instruction
        : InstructionSet.Find(mnemonic) ?? UserTypes.FindAddOn(mnemonic)?.Instruction;

    private TagScope? statusTags;

    /// <summary>The controller tags a program's routines can use: all of them, or in an Add-On Instruction only the status
    /// flags (S:FS and the others).</summary>
    public TagScope VisibleTo(Program program)
    {
        if (null == program.AddOn)
        {
            return Tags;
        }
        if (null == statusTags)
        {
            statusTags = new TagScope();
            foreach (var tag in Tags.Tags.Where(tag => tag.Name.StartsWith("S:", StringComparison.Ordinal)))
            {
                statusTags.AddModuleTag(tag);
            }
        }
        return statusTags;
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
        foreach (var program in UserTypes.AddOns.Select(addOn => addOn.Body).Concat(UserTypes.Blocks.Select(block => block.Body)).Concat(Programs))
        {
            foreach (var routine in program.Routines)
            {
                errors.AddRange(VerifyText(program, routine).Select(error => $"{program.Name}/{routine.Name} {(RoutineLanguage.FunctionBlockDiagram == routine.Language ? "number" : "line")} {error.Line}: {error.Message}"));
                for (int i = 0; i < routine.Rungs.Count; ++i)
                {
                    string where = $"{program.Name}/{routine.Name} rung {i}";
                    if (routine.Rungs[i].Problem is { } problem)
                    {
                        errors.Add($"{where}: {problem}");
                    }
                    foreach (var element in routine.Rungs[i].Instructions)
                    {
                        string? error = Verifier.Check(element, program, this);
                        if (null != error)
                        {
                            errors.Add($"{where}: {error}");
                        }
                    }
                    errors.AddRange(Verifier.CheckPlacement(routine, i).Select(error => $"{where}: {error}"));
                    if (null != Micro820)
                    {
                        errors.AddRange(Verifier.CheckCoils(routine.Rungs[i]).Select(error => $"{where}: {error}"));
                    }
                }
                errors.AddRange(Verifier.CheckLabels(routine).Select(error => $"{program.Name}/{routine.Name}: {error}"));
            }
        }
        if (null != Micro820)
        {
            errors.AddRange(UserTypes.CheckBlocks());
            int retained = RetainedBytes;
            if (retained > RetainedLimit)
            {
                errors.Add($"The retained variables take {retained} bytes, and a Micro820 keeps at most {RetainedLimit}.");
            }
        }
        return errors;
    }

    /// <summary>The errors of a structured text routine by line, or none. Without errors the routine is ready to
    /// run.</summary>
    public List<(int Line, string Message)> VerifyText(Program program, Routine routine)
    {
        var errors = new List<(int, string)>();
        if (RoutineLanguage.FunctionBlockDiagram == routine.Language)
        {
            if (ControllerMode.Run != Mode || null == routine.Compiled || routine.IsPending)
            {
                routine.Compiled = routine.Diagram.Compile(program, this, errors, out string source);
                routine.Text = source;
            }
            return errors;
        }
        // In Run, unchanged text is not made ready again: its instructions would lose what they keep between scans.
        if (RoutineLanguage.StructuredText == routine.Language && !(ControllerMode.Run == Mode && routine.Compiled?.Source == routine.Text))
        {
            routine.Compiled = null != Micro820 ? Micro800.MicroText.Compile(routine.Text, program, this, errors)
                : StructuredText.CompiledText.Compile(routine.Text, program, this, errors);
        }
        return errors;
    }

    /// <summary>The verification errors of one rung (empty when it verifies), as Studio 5000 marks rungs with errors.</summary>
    /// <param name="program">The program the rung is in.</param>
    /// <param name="rung">The rung.</param>
    /// <param name="pending">The routine that has the rung when it is a pending edit, not yet in the program.</param>
    public List<string> VerifyRung(Program program, Rung rung, Routine? pending = null)
    {
        var errors = new List<string>();
        if (null != rung.Problem)
        {
            errors.Add(rung.Problem);
        }
        foreach (var element in rung.Instructions)
        {
            string? error = Verifier.Check(element, program, this);
            if (null != error)
            {
                errors.Add(error);
            }
        }
        if (null != Micro820)
        {
            errors.AddRange(Verifier.CheckCoils(rung));
        }
        var routine = pending ?? program.Routines.FirstOrDefault(r => r.Rungs.Contains(rung));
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

    /// <summary>The same after one operand is entered in the editor, in a rung that may not be done yet
    /// (<see cref="Verifier.ApplyEntered"/>).</summary>
    public void ApplyEntered(Program program, InstructionElement element, int index, string before) => Verifier.ApplyEntered(this, program, element, index, before);

    /// <summary>Goes to Run: verifies, prescans every routine, and starts scanning with S:FS set for the first scan.
    /// Returns the verification errors (the mode does not change when there are any).</summary>
    public List<string> GoToRun()
    {
        if (ControllerMode.Run == Mode)
        {
            return [];
        }
        if (!IsPowered)
        {
            return [null == Micro820 ? "The controller has no power: turn on the station's On/Off rocker switch."
                : "The controller has no power: wire the supply's +V to +DC24 and its -V to -DC24, and turn the supply on."];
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
            if (null == Micro820)
            {
                Prescan();
            }
        }
        catch (MajorFaultException exception)
        {
            Fault(exception.Fault);
            return [];
        }
        Micro820?.Start();
        Mode = ControllerMode.Run;
        Status.FirstScan = true;
        Suspension = null;
        foreach (var task in Tasks)
        {
            task.Restart();
            task.ScanCount = 0;
            task.NextRun = Now + Math.Max(1, task.PeriodMicroseconds);
        }
        foreach (var program in Programs)
        {
            program.HasRun = false;
        }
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
        MajorFaultBits = 0;
        MinorFaultBits = 0;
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
        ++MajorEvents;
        MajorFaultBits |= 1 << fault.Type;
        Mode = ControllerMode.Faulted;
        SetOutputsForMode();
        Changed?.Invoke();
    }

    private void SetOutputsForMode()
    {
        Micro820?.OutputsOff();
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
            Context.Prescanned.Clear();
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
        Context.Prescanned.Add(routine);
        string where = Context.Where;
        try
        {
            routine.Compiled?.Prescan(Context);
            for (int i = 0; i < routine.Rungs.Count; ++i)
            {
                Context.Where = $"{program.Name}/{routine.Name} rung {i}";
                foreach (var element in routine.Rungs[i].Instructions)
                {
                    try
                    {
                        element.Definition!.Prescan(Context, element);
                    }
                    catch (MajorFaultException exception) when (exception.Fault is { Type: 4, Code: 20 or 83 })
                    {
                        // The controller clears array faults during prescan (1756-PM014, Fault handling during prescan).
                    }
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
        if (!IsPowered)
        {
            Now = end;
            return;
        }
        while (true)
        {
            long next = end;
            foreach (var module in Modules)
            {
                next = Math.Min(next, module.NextUpdate);
            }
            if (ControllerMode.Run == Mode)
            {
                next = null == ContinuousTask ? next : Math.Min(next, nextScan);
                foreach (var task in Tasks.Where(IsTimed))
                {
                    next = Math.Min(next, task.NextRun);
                }
            }
            Now = next;
            foreach (var module in Modules)
            {
                if (module.NextUpdate <= Now)
                {
                    module.Update(this, ControllerMode.Run == Mode);
                }
            }
            foreach (var task in Tasks.Where(task => IsTimed(task) && task.NextRun <= Now).OrderBy(task => task.Priority).ToList())
            {
                task.NextRun = Now + task.Interval;
                if (TaskKind.Event == task.Kind)
                {
                    task.Status |= 2;
                }
                Scan(task);
            }
            if (ControllerMode.Run == Mode && null != ContinuousTask && nextScan <= Now)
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

    /// <summary>True for a periodic task, and for an event task that also runs when nothing has triggered it for a
    /// time.</summary>
    private static bool IsTimed(ControllerTask task) => (TaskKind.Periodic == task.Kind && !task.IsStopped) || (TaskKind.Event == task.Kind && task.HasTimeout);

    /// <summary>The number of the SUS that suspended a Micro800, which then stays in Run and does nothing; or null.</summary>
    public long? Suspension { get; private set; }

    internal void Suspend(long id) => Suspension = id;

    /// <summary>Whether a Micro800's clock is running (RTC_SET).</summary>
    public bool IsClockEnabled { get; internal set; } = true;

    /// <summary>True once the clock has been set.</summary>
    public bool HasClock => 0 != WallClockOffset;

    /// <summary>The timed interrupt a Micro800 program runs in, or null for one that runs each cycle or on a fault.</summary>
    public static ControllerTask? InterruptOf(Program program) => program.Task is { Kind: TaskKind.Periodic } task ? task : null;

    private static string InterruptName(int index) => $"STI{index}";

    /// <summary>A Micro800's timed interrupt, or null when no program is assigned to it.</summary>
    public ControllerTask? TimedInterrupt(int index) => Tasks.FirstOrDefault(task => task.Name == InterruptName(index));

    /// <summary>
    /// Sets when a Micro800 program runs: each cycle, in a timed interrupt once each period, or once just before the controller
    /// faults (the user fault routine). An interrupt has one program (2080-UM005, Execution).
    /// </summary>
    public void Assign(Program program, int? interrupt, long milliseconds = 0, bool onFault = false)
    {
        if (interrupt is { } taken && Programs.FirstOrDefault(p => p != program && null != p.Task && p.Task == TimedInterrupt(taken)) is { } other)
        {
            throw new ArgumentException($"{InterruptName(taken)} runs {other.Name} already.");
        }
        if (null != interrupt && milliseconds is < 1 or > 65_535)
        {
            throw new ArgumentException("A timed interrupt runs every 1 to 65535 ms.");
        }
        if (onFault && null != FaultHandlerName && FaultHandlerName != program.Name)
        {
            throw new ArgumentException($"{FaultHandlerName} is the user fault routine already.");
        }
        FaultHandlerName = onFault ? program.Name : FaultHandlerName == program.Name ? null : FaultHandlerName;
        program.Scheduled = !onFault;
        program.Task = null;
        if (interrupt is { } index)
        {
            if (TimedInterrupt(index) is not { } task)
            {
                task = new ControllerTask(InterruptName(index), TaskKind.Periodic) { Priority = ControllerTask.FirstPriority + index };
                Tasks.Add(task);
            }
            task.PeriodMicroseconds = milliseconds * 1000;
            program.Task = task;
        }
        Tasks.RemoveAll(t => TaskKind.Periodic == t.Kind && Programs.All(p => p.Task != t));
    }

    /// <summary>Runs one scan of the continuous task now: each program's main routine, in order.</summary>
    public void Scan()
    {
        if (ContinuousTask is { } task)
        {
            Scan(task);
        }
    }

    /// <summary>Runs a task's programs once now, and then any event tasks they triggered.</summary>
    public void Scan(ControllerTask task)
    {
        if (ControllerMode.Run != Mode || task.Inhibited || task.IsMasked || null != Suspension)
        {
            return;
        }
        try
        {
            RunTask(task);
            while (Tasks.Where(t => t.IsTriggered).OrderBy(t => t.Priority).FirstOrDefault() is { } triggered)
            {
                RunTask(triggered);
            }
        }
        catch (MajorFaultException exception)
        {
            if (null != Micro820)
            {
                Clears(exception); // runs the user fault routine, which cannot clear the fault
            }
            Fault(exception.Fault);
            return;
        }
        finally
        {
            foreach (var t in Tasks)
            {
                t.IsRunning = false;
            }
        }
        Changed?.Invoke();
    }

    private void RunTask(ControllerTask task)
    {
        task.IsTriggered = false;
        if (task.Inhibited)
        {
            return;
        }
        task.IsRunning = true;
        rungsThisScan = 0;
        Context.PendingJump = null;
        Context.Returning = false;
        Context.CallDepth = 0;
        Context.CallInputs = null;
        Context.ForDepth = 0;
        Context.AddOnDepth = 0;
        Context.Instance = null;
        Context.McrOverride = false;
        Context.Breaking = false;
        Context.Task = task;
        task.ScanStart = Now;
        // S:MINOR stays set until the end of the scan it was set in (1756-PM014, Minor Faults), so it can be read after it.
        Status.MinorFault = false;
        // A Micro800's timed interrupt runs its programs only; reading inputs and writing outputs belong to the cycle.
        var cycle = TaskKind.Continuous == task.Kind ? Micro820 : null;
        Context.EndingCycle = false;
        cycle?.ReadInputs();
        cycle?.BeginCycle(0 == task.ScanCount, powerUpScan);
        powerUpScan &= null == cycle;
        var running = Programs.Where(program => !program.Disabled && ReferenceEquals(task, TaskOf(program))).ToList();
        foreach (var program in running)
        {
            Context.Program = program;
            Context.Returning = false;
            if (program.MainRoutine is { } routine)
            {
                Status.FirstScan = !program.HasRun;
                RunRoutine(program, routine);
                program.HasRun = true;
                program.LastScanMicroseconds = ScanMicroseconds / running.Count;
                program.MaxScanMicroseconds = Math.Max(program.MaxScanMicroseconds, program.LastScanMicroseconds);
            }
            if (Context.EndingCycle)
            {
                break;
            }
        }
        ++task.ScanCount;
        cycle?.WriteOutputs();
        cycle?.EndCycle(ScanMicroseconds);
        task.LastScanMicroseconds = ScanMicroseconds;
        task.MaxScanMicroseconds = Math.Max(task.MaxScanMicroseconds, task.LastScanMicroseconds);
        Status.FirstScan = false;
        task.IsRunning = false;
    }

    /// <summary>
    /// Triggers an event task, as an EVENT instruction does. A task with a higher priority (a lower number) than the one
    /// running runs at once, in the middle of it, and then the first goes on; another waits until the first ends. A task
    /// already running or waiting counts an overlap (1756-RM018, EVENT).
    /// </summary>
    internal void Trigger(ControllerTask task, bool byTimeout = false)
    {
        if (TaskKind.Event != task.Kind)
        {
            return;
        }
        task.Status |= byTimeout ? 2 : 1;
        task.NextRun = Now + Math.Max(1, task.PeriodMicroseconds);
        if (task.IsRunning || task.IsTriggered)
        {
            ++task.OverlapCount;
            task.Status |= 4;
            return;
        }
        if (task.Inhibited)
        {
            return;
        }
        if (Context.Task is not { IsRunning: true } interrupted || (TaskKind.Continuous != interrupted.Kind && interrupted.Priority <= task.Priority)
            || null != HandledFault || Context.Prescanning)
        {
            task.IsTriggered = true;
            return;
        }
        var c = Context;
        var state = (c.Program, c.Routine, c.Where, c.PendingJump, c.Returning, c.Breaking, c.McrOverride);
        var calls = (c.CallDepth, c.CallInputs, c.ReturnValues, c.ForDepth, c.AddOnDepth, c.Instance, rungsThisScan);
        var flags = (Status.N, Status.Z, Status.V, Status.C, Status.MinorFault, Status.FirstScan);
        try
        {
            RunTask(task);
        }
        finally
        {
            c.Task = interrupted;
            (c.Program, c.Routine, c.Where, c.PendingJump, c.Returning, c.Breaking, c.McrOverride) = state;
            (c.CallDepth, c.CallInputs, c.ReturnValues, c.ForDepth, c.AddOnDepth, c.Instance, rungsThisScan) = calls;
            (Status.N, Status.Z, Status.V, Status.C, Status.MinorFault, Status.FirstScan) = flags;
        }
    }

    // Major faults ------------------------------------------------------------------------------------------------

    /// <summary>
    /// Offers a major fault to the fault routines, once. A fault in an Add-On Instruction's logic is not offered there: the
    /// whole instruction ends, and the rung or statement that has it gets the fault (1756-PM014).
    /// </summary>
    internal bool Clears(MajorFaultException exception)
    {
        if (exception.Offered || Context.AddOnDepth > 0)
        {
            return false;
        }
        exception.Offered = true;
        return TryClear(exception.Fault);
    }

    /// <summary>
    /// Gives the program's fault routine, and then the controller's fault handler, the chance to clear a major fault
    /// (1756-PM014). Returns true when one did: the instruction that faulted is skipped, and the scan goes on with the
    /// next one. A watchdog fault is not offered to them, since PLCSim's stands for a loop that would go on forever
    /// (GAPS.md), and neither is a fault inside a fault routine.
    /// </summary>
    private bool TryClear(Fault fault)
    {
        if (null != HandledFault || 6 == fault.Type || Context.Program is not { } program)
        {
            return false;
        }
        var handler = Programs.FirstOrDefault(p => string.Equals(p.Name, FaultHandlerName, StringComparison.OrdinalIgnoreCase));
        return RunFaultRoutine(fault, program, program.FaultRoutine) || RunFaultRoutine(fault, handler, handler?.MainRoutine);
    }

    /// <summary>Runs a fault routine with a fault as its MajorFaultRecord. Returns true when it cleared the fault.</summary>
    private bool RunFaultRoutine(Fault fault, Program? program, Routine? routine)
    {
        if (null == program || null == routine)
        {
            return false;
        }
        var (scanned, jump, returning, breaking, loops, values) =
            (Context.Program, Context.PendingJump, Context.Returning, Context.Breaking, Context.ForDepth, Context.ReturnValues);
        Context.Program = program;
        Context.PendingJump = null;
        Context.Returning = false;
        Context.Breaking = false;
        Context.ForDepth = 0;
        HandledFault = fault;
        try
        {
            RunSubroutine(program, routine, []);
            if (null != HandledFault)
            {
                return false;
            }
            ++MajorEvents;
            return true;
        }
        catch (MajorFaultException)
        {
            return false; // a fault in the fault routine: the first one stands
        }
        finally
        {
            HandledFault = null;
            (Context.Program, Context.PendingJump, Context.Returning, Context.Breaking, Context.ForDepth, Context.ReturnValues) =
                (scanned, jump, returning, breaking, loops, values);
        }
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

    /// <summary>Counts a rung (or one pass of a FOR, an array loop, or a bit comparison) toward the most a scan may run.</summary>
    internal void CountRung()
    {
        if (++rungsThisScan > RungLimitPerScan)
        {
            throw Watchdog($"the scan ran more than {RungLimitPerScan:N0} rungs or steps of a loop (a JMP, JSR, FOR, or FAL that goes on too long?)");
        }
    }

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
        if (RoutineLanguage.Ladder != routine.Language)
        {
            CountRung();
            routine.Compiled!.Run(Context, $"{program.Name}/{routine.Name}");
            return;
        }
        for (int i = 0; i < routine.Rungs.Count; ++i)
        {
            CountRung();
            Context.Where = $"{program.Name}/{routine.Name} rung {i}";
            RunSeries(routine.Rungs[i].Elements, !Context.McrOverride);
            if (Context.Returning || Context.Breaking || Context.EndingCycle)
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
                    var missing = Context.Major(4, 42, $"JMP({label}): there is no LBL({label}) in {routine.Name}.");
                    if (!Clears(missing))
                    {
                        throw missing;
                    }
                    continue;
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
        int addOns = Context.AddOnDepth;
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
                    try
                    {
                        condition = instruction.Definition!.Execute(Context, instruction, condition);
                    }
                    catch (MajorFaultException exception) when (0 == addOns && !exception.Offered)
                    {
                        // The filter picks the one place a fault is offered, so that a fault under many nested calls is
                        // caught once and not at every level. It uses this rung's own depth: a filter runs before the
                        // finally blocks that put the context back.
                        if (!Clears(exception))
                        {
                            throw;
                        }
                        // Cleared: the instruction is skipped, and the rung goes on with the condition it had.
                    }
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

    /// <summary>Sets whether the controller has power as a bench is set up, before it has run.</summary>
    internal void StartWithPower(bool power) => IsPowered = power;

    /// <summary>The bytes of variables a Micro820 keeps without power (2080-UM005, Variable Retention).</summary>
    public const int RetainedLimit = 400;

    public int RetainedBytes => Programs.Select(program => program.Tags).Prepend(Tags).SelectMany(scope => scope.Tags).Where(tag => tag.IsRetained).Sum(tag => tag.Data.Length);

    /// <summary>What a Micro820 does as the power comes back: function block instances are cleared, retained variables keep
    /// their values, and the others get their initial values, or 0 (2080-UM005, Variable Retention).</summary>
    private void LoseVariables()
    {
        foreach (var scope in Programs.Select(program => program.Tags).Prepend(Tags))
        {
            foreach (var tag in scope.Tags.Where(tag => !scope.IsSystem(tag) && (!tag.IsRetained || Micro800.MicroTypes.IsInstance(tag.Type))))
            {
                tag.Initialize();
            }
        }
    }

    /// <summary>Starts a downloaded project's function blocks from nothing: their times belong to an earlier clock.</summary>
    internal void ResetInstances()
    {
        foreach (var tag in Programs.Select(program => program.Tags).Prepend(Tags).SelectMany(scope => scope.Tags).Where(tag => Micro800.MicroTypes.IsInstance(tag.Type)))
        {
            tag.Initialize();
        }
    }

    /// <summary>Removes the power: scanning stops, the outputs turn off, and tag values are kept.</summary>
    public void PowerOff()
    {
        if (!IsPowered)
        {
            return;
        }
        runAtPowerUp = ControllerMode.Run == Mode;
        IsPowered = false;
        Mode = ControllerMode.Program;
        SetOutputsForMode();
        if (null != Micro820)
        {
            Micro820.LosePower();
            LoseVariables();
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Restores the power. A controller that was in Run goes back to Run, with a prescan and S:FS set, as one with no
    /// power-up handler is taken to do: 1756-PM014 describes the handler as the way to prevent that. Otherwise the
    /// controller comes back in Program mode. The faults are cleared, and the time to start up is not modeled
    /// (GAPS.md).
    /// </summary>
    public void PowerOn()
    {
        if (IsPowered)
        {
            return;
        }
        IsPowered = true;
        powerUpScan = true;
        MajorFault = null;
        minorFaults.Clear();
        Status.MinorFault = false;
        if (runAtPowerUp)
        {
            GoToRun();
            // A power-up handler finds major fault type 1, code 1 and must clear it for the controller to run (1756-PM014).
            var handler = Programs.FirstOrDefault(p => string.Equals(p.Name, PowerUpHandlerName, StringComparison.OrdinalIgnoreCase));
            var fault = new Fault(1, 1, "The controller powered on in Run mode.", PowerUpHandlerName ?? "", Now);
            if (ControllerMode.Run == Mode && null != handler && !RunFaultRoutine(fault, handler, handler.MainRoutine))
            {
                Fault(fault);
            }
        }
        Changed?.Invoke();
    }
}

internal static class TagExtensions
{
    /// <summary>Makes a tag with a name that is not a valid user tag name (S:FS, Local:1:I).</summary>
    public static Tag Renamed(this Tag tag, string name) => new(tag.Type, tag.Length, name);
}
