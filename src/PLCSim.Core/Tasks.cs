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

    /// <summary>Runs when an event happens. PLCSim keeps such a task but does not run it.</summary>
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

    /// <summary>A periodic task's period, in microseconds.</summary>
    public long PeriodMicroseconds { get; set; } = 10_000;

    public int Priority { get; set; } = 10;

    /// <summary>The longest the task may take, in microseconds. PLCSim does not time tasks, so it does not use this
    /// (GAPS.md).</summary>
    public long WatchdogMicroseconds { get; set; } = 500_000;

    /// <summary>Set to keep the task from running (the Task object's InhibitTask).</summary>
    public bool Inhibited { get; set; }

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

    /// <summary>Clears the maximum scan time, as the Reset button in Studio 5000's task properties does.</summary>
    public void ResetMaxScanTime() => MaxScanMicroseconds = 0;
}
