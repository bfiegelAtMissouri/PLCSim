// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

namespace PLCSim.Core;

/// <summary>How a task is started.</summary>
public enum TaskKind
{
    /// <summary>Runs again as soon as it ends, whenever no other task needs to run.</summary>
    Continuous,

    /// <summary>Runs once each period.</summary>
    Periodic,

    /// <summary>Runs when an event triggers it. In PLCSim an EVENT instruction or a timeout does; the triggers of I/O
    /// modules, consumed tags, and motion do not happen (GAPS.md).</summary>
    Event,
}

/// <summary>
/// A task: when its programs run, and in what order. A project has one continuous task at most. A periodic task runs its
/// programs once each period, before any scan of the continuous task due at the same time; when two are due together,
/// the one with the lower Priority number runs first. PLCSim does not stop one task in the middle for another, and takes
/// a periodic task to add no time to the continuous one (GAPS.md).
/// </summary>
public sealed class ControllerTask(string name, TaskKind kind)
{
    /// <summary>The highest and lowest Priority of a periodic or event task.</summary>
    public const int FirstPriority = 1, LastPriority = 15;

    public string Name { get; set; } = name;

    public TaskKind Kind { get; } = kind;

    /// <summary>A periodic task's period, or the time after which an event task with a timeout runs, in
    /// microseconds.</summary>
    public long PeriodMicroseconds { get; set; } = 10_000;

    public int Priority { get; set; } = 10;

    /// <summary>The longest the task may take, in microseconds. PLCSim does not time tasks, so it does not use this
    /// (GAPS.md).</summary>
    public long WatchdogMicroseconds { get; set; } = 500_000;

    /// <summary>Set to keep the task from running (the Task object's InhibitTask).</summary>
    public bool Inhibited { get; set; }

    /// <summary>What triggers an event task, as an L5X file names it.</summary>
    public string Trigger { get; set; } = InstructionTrigger;

    /// <summary>The trigger of an event task that only EVENT instructions run.</summary>
    public const string InstructionTrigger = "EVENT Instruction Only";

    /// <summary>Whether an event task also runs when nothing has triggered it for its period (the Task object's
    /// EnableTimeOut).</summary>
    public bool HasTimeout { get; set; }

    /// <summary>The Task object's Status: bit 0 for an EVENT instruction, bit 1 for a timeout, and bit 2 for an overlap. The
    /// program clears it.</summary>
    public int Status { get; internal set; }

    /// <summary>How many times the task was triggered while it was running or waiting to.</summary>
    public int OverlapCount { get; internal set; }

    internal bool IsRunning { get; set; }

    internal bool IsTriggered { get; set; }

    /// <summary>The time the last run took, in microseconds, as the Monitor tab of the task's properties shows it.</summary>
    public long LastScanMicroseconds { get; internal set; }

    /// <summary>The longest run, in microseconds.</summary>
    public long MaxScanMicroseconds { get; internal set; }

    /// <summary>How many times the task has run since the controller went to Run.</summary>
    public long ScanCount { get; internal set; }

    /// <summary>The controller's clock when the last run started.</summary>
    internal long ScanStart { get; set; }

    /// <summary>When a periodic task runs next.</summary>
    internal long NextRun { get; set; }

    /// <summary>For a Micro800 timed interrupt, true after UID until UIE.</summary>
    internal bool IsMasked { get; set; }

    /// <summary>For a Micro800 timed interrupt, the period STIS gave it, 0 when STIS stopped it, or null.</summary>
    private long? setPoint;

    internal bool IsStopped => 0 == setPoint;

    /// <summary>The time from one run to the next.</summary>
    internal long Interval => Math.Max(1, setPoint ?? PeriodMicroseconds);

    internal void StartEvery(long microseconds, long now)
    {
        setPoint = microseconds;
        NextRun = now + Interval;
    }

    /// <summary>Puts a timed interrupt back to how the project sets it.</summary>
    internal void Restart() => (IsMasked, setPoint) = (false, null);

    /// <summary>Clears the maximum scan time, as the Reset button in Studio 5000's task properties does.</summary>
    public void ResetMaxScanTime() => MaxScanMicroseconds = 0;
}
