// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Buffers.Binary;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>An attribute of a system object: its name, its size in bytes, and how GSV reads and SSV sets it (null for
/// one SSV cannot set). The bytes are little-endian, as in a tag.</summary>
public sealed record SystemAttribute(string Name, int Size, Func<Controller, string, byte[]> Get, Action<Controller, string, byte[]>? Set = null);

/// <summary>
/// The system objects GSV and SSV reach, with the attributes PLCSim simulates (1756-RM018, GSV/SSV Objects): the wall
/// clock, the coordinated system time, the fault log, the programs, and the task. The others are listed in GAPS.md.
/// </summary>
public static class SystemObjects
{
    /// <summary>The name that stands for the program or task the instruction is in.</summary>
    public const string This = "THIS";

    private static readonly Dictionary<string, SystemAttribute[]> Classes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CST"] = [new("CurrentValue", 8, (c, _) => Long(c.Now))],
        ["FaultLog"] =
        [
            new("MajorEvents", 2, (c, _) => Short(c.MajorEvents), (c, _, b) => c.MajorEvents = ToShort(b)),
            new("MajorFaultBits", 4, (c, _) => Int(c.MajorFaultBits), (c, _, b) => c.MajorFaultBits = ToInt(b)),
            new("MinorEvents", 2, (c, _) => Short(c.MinorEvents), (c, _, b) => c.MinorEvents = ToShort(b)),
            new("MinorFaultBits", 4, (c, _) => Int(c.MinorFaultBits), (c, _, b) => c.MinorFaultBits = ToInt(b)),
        ],
        ["Program"] =
        [
            new("DisableFlag", 1, (c, i) => [Find(c, i).Disabled ? (byte)1 : (byte)0], (c, i, b) => Find(c, i).Disabled = 0 != b[0]),
            new("LastScanTime", 4, (c, i) => Int(Find(c, i).LastScanMicroseconds), (c, i, b) => Find(c, i).LastScanMicroseconds = ToInt(b)),
            new("MaxScanTime", 4, (c, i) => Int(Find(c, i).MaxScanMicroseconds), (c, i, b) => Find(c, i).MaxScanMicroseconds = ToInt(b)),
            new("MajorFaultRecord", 44, (c, _) => Record(c, c.HandledFault), (c, _, b) => SetMajorFault(c, b)),
            new("MinorFaultRecord", 44, (c, i) => Record(c, c.MinorFaults.LastOrDefault(f => f.Where.StartsWith(i + "/", StringComparison.OrdinalIgnoreCase)))),
            new("Name", StructType.String.Size, (c, i) => Name(Find(c, i).Name)),
        ],
        ["Task"] =
        [
            new("EnableTimeOut", 4, (c, i) => Int(FindTask(c, i).HasTimeout ? 1 : 0), (c, i, b) => FindTask(c, i).HasTimeout = 0 != ToInt(b)),
            new("InhibitTask", 4, (c, i) => Int(FindTask(c, i).Inhibited ? 1 : 0), (c, i, b) => FindTask(c, i).Inhibited = 0 != ToInt(b)),
            new("LastScanTime", 4, (c, i) => Int(FindTask(c, i).LastScanMicroseconds), (c, i, b) => FindTask(c, i).LastScanMicroseconds = ToInt(b)),
            new("MaxScanTime", 4, (c, i) => Int(FindTask(c, i).MaxScanMicroseconds), (c, i, b) => FindTask(c, i).MaxScanMicroseconds = ToInt(b)),
            new("Name", StructType.String.Size, (c, i) => Name(FindTask(c, i).Name)),
            new("OverlapCount", 4, (c, i) => Int(FindTask(c, i).OverlapCount), (c, i, b) => FindTask(c, i).OverlapCount = ToInt(b)),
            new("Priority", 2, (c, i) => Short(FindTask(c, i).Priority),
                (c, i, b) => FindTask(c, i).Priority = Within(ToShort(b), ControllerTask.FirstPriority, ControllerTask.LastPriority)),
            new("Rate", 4, (c, i) => Int(FindTask(c, i) is { Kind: not TaskKind.Continuous } task ? task.PeriodMicroseconds : 0),
                (c, i, b) => FindTask(c, i).PeriodMicroseconds = Within(ToInt(b), 100, 2_000_000_000)),
            new("StartTime", 8, (c, i) => Long(c.WallClockOffset + FindTask(c, i).ScanStart)),
            new("Status", 4, (c, i) => Int(FindTask(c, i).Status), (c, i, b) => FindTask(c, i).Status = ToInt(b)),
            new("Watchdog", 4, (c, i) => Int(FindTask(c, i).WatchdogMicroseconds), (c, i, b) => FindTask(c, i).WatchdogMicroseconds = ToInt(b)),
        ],
        ["WallClockTime"] =
        [
            new("ApplyDST", 1, (c, _) => [c.ApplyDst], (c, _, b) => c.ApplyDst = b[0]),
            new("CSTOffset", 8, (c, _) => Long(c.WallClockOffset), (c, _, b) => c.WallClockOffset = ToLong(b)),
            new("CurrentValue", 8, (c, _) => Long(c.WallClock), (c, _, b) => c.WallClock = ToLong(b)),
            new("DateTime", 28, (c, _) => Date(c.WallClock), (c, _, b) => c.WallClock = FromDate(b)),
            new("DSTAdjustment", 2, (c, _) => Short(c.DstAdjustmentMinutes), (c, _, b) => c.DstAdjustmentMinutes = ToShort(b)),
            new("LocalDateTime", 28, (c, _) => Date(c.WallClock + c.LocalOffset), (c, _, b) => c.WallClock = FromDate(b) - c.LocalOffset),
        ],
    };

    /// <summary>The object classes, in alphabetical order.</summary>
    public static IEnumerable<string> ClassNames => Classes.Keys;

    /// <summary>The attributes of a class (those SSV can set, for SSV), or none for a class PLCSim does not have.</summary>
    public static IReadOnlyList<SystemAttribute> Attributes(string className, bool settable) =>
        Classes.TryGetValue(className.Trim(), out var attributes) ? [.. attributes.Where(a => !settable || null != a.Set)] : [];

    /// <summary>The instance names of a class, or null for a class with one object, whose Instance Name is left
    /// empty.</summary>
    public static IReadOnlyList<string>? Instances(string className, Controller controller) => className.Trim().ToUpperInvariant() switch
    {
        "PROGRAM" => [This, .. controller.Programs.Select(program => program.Name)],
        "TASK" => [This, .. controller.Tasks.Select(task => task.Name)],
        _ => null,
    };

    /// <summary>True for a class with one object.</summary>
    public static bool HasNoInstance(string className) =>
        Classes.ContainsKey(className.Trim()) && className.Trim().ToUpperInvariant() is not ("PROGRAM" or "TASK");

    /// <summary>Why a GSV's or SSV's class, instance, and attribute names are not valid, or null.</summary>
    public static string? Check(IReadOnlyList<string> texts, Controller controller, bool settable)
    {
        string mnemonic = settable ? "SSV" : "GSV";
        string className = texts[0].Trim();
        if (!Classes.ContainsKey(className))
        {
            return $"{mnemonic} class name ({className}): PLCSim has {string.Join(", ", ClassNames)}.";
        }
        string instance = texts[1].Trim();
        var instances = Instances(className, controller);
        if (null == instances ? instance is not ("" or "?") : !instances.Contains(instance, StringComparer.OrdinalIgnoreCase))
        {
            return null == instances
                ? $"{mnemonic} instance name ({instance}): {className} has no instance name; leave it empty."
                : $"{mnemonic} instance name ({instance}): must be {string.Join(" or ", instances)}.";
        }
        var attributes = Attributes(className, settable);
        return attributes.Any(a => string.Equals(a.Name, texts[2].Trim(), StringComparison.OrdinalIgnoreCase))
            ? null
            : 0 == attributes.Count
                ? $"SSV cannot set any attribute of {className} in PLCSim."
                : $"{mnemonic} attribute name ({texts[2].Trim()}): for {className}, PLCSim has {string.Join(", ", attributes.Select(a => a.Name))}.";
    }

    private static Program Find(Controller controller, string name) =>
        controller.Programs.First(program => string.Equals(program.Name, name, StringComparison.OrdinalIgnoreCase));

    private static ControllerTask FindTask(Controller controller, string name) =>
        controller.Tasks.First(task => string.Equals(task.Name, name, StringComparison.OrdinalIgnoreCase));

    private static int Within(int value, int first, int last) =>
        value >= first && value <= last ? value : throw new ArgumentOutOfRangeException(nameof(value));

    /// <summary>Writes the major fault a fault routine is handling: a type and code of 0 clear it, and others replace
    /// its own (1756-PM014). At any other time there is no fault to change.</summary>
    private static void SetMajorFault(Controller controller, byte[] record)
    {
        if (controller.HandledFault is { } fault)
        {
            int type = ToShort(record[8..]);
            int code = ToShort(record[10..]);
            controller.HandledFault = 0 == type && 0 == code ? null : fault with { Type = type, Code = code };
        }
    }

    private static byte[] Short(long value) => BitConverter.GetBytes((short)value);

    private static byte[] Int(long value) => BitConverter.GetBytes((int)value);

    private static byte[] Long(long value) => BitConverter.GetBytes(value);

    private static short ToShort(byte[] bytes) => BinaryPrimitives.ReadInt16LittleEndian(bytes);

    private static int ToInt(byte[] bytes) => BinaryPrimitives.ReadInt32LittleEndian(bytes);

    private static long ToLong(byte[] bytes) => BinaryPrimitives.ReadInt64LittleEndian(bytes);

    private static byte[] Name(string name)
    {
        var text = new DataRef(new byte[StructType.String.Size], 0, StructType.String);
        text.SetText(name);
        return text.Buffer;
    }

    /// <summary>A clock value as DINT[7]: year, month, day, hour, minute, second, microsecond.</summary>
    private static byte[] Date(long microseconds)
    {
        var date = DateTime.UnixEpoch.AddTicks(microseconds * TimeSpan.TicksPerMicrosecond);
        int[] parts = [date.Year, date.Month, date.Day, date.Hour, date.Minute, date.Second, (int)(date.Ticks % TimeSpan.TicksPerSecond / TimeSpan.TicksPerMicrosecond)];
        return [.. parts.SelectMany(BitConverter.GetBytes)];
    }

    /// <summary>The clock value of a DINT[7]; an ArgumentOutOfRangeException when it is not a date and time.</summary>
    private static long FromDate(byte[] bytes)
    {
        int Part(int i) => BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(4 * i));
        ArgumentOutOfRangeException.ThrowIfNegative(Part(6));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Part(6), 999_999);
        var date = new DateTime(Part(0), Part(1), Part(2), Part(3), Part(4), Part(5), DateTimeKind.Utc);
        return (date - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond + Part(6);
    }

    /// <summary>A fault as the DINT[11] of a fault record: the time (a LINT), the type and code (INTs), and eight DINTs
    /// of information, which PLCSim leaves 0. No fault is all zeros.</summary>
    private static byte[] Record(Controller controller, Fault? fault) => null == fault
        ? new byte[44]
        : [.. Long(controller.WallClockOffset + fault.TimeMicroseconds), .. Short(fault.Type), .. Short(fault.Code), .. new byte[32]];
}

/// <summary>
/// GSV and SSV (Class Name, Instance Name, Attribute Name, Dest or Source): with rung-condition-in true, GSV copies an
/// attribute of a system object into Dest, and SSV sets one from Source. The attribute's bytes are copied as they are:
/// an attribute smaller than Dest changes only Dest's low bytes, and one larger goes on into the tag's next members or
/// elements. When the tag has too few bytes after the place named, nothing is copied and a minor fault is recorded:
/// type 4, code 7 for GSV, and code 6 for SSV. Arithmetic status flags are not affected (1756-RM018, GSV/SSV).
/// </summary>
public sealed class SystemValue(bool set) : Instruction
{
    public override string Mnemonic => set ? "SSV" : "GSV";
    public override string Title => set ? "Set System Value" : "Get System Value";
    public override OperandKind[] Operands =>
        [OperandKind.SystemName, OperandKind.SystemName, OperandKind.SystemName, OperandKind.AnyTag];
    public override bool IsOutput => true;

    /// <summary>The names an operand may be, given the ones before it.</summary>
    public IReadOnlyList<string> Names(int operand, IReadOnlyList<string> texts, Controller controller) => operand switch
    {
        0 => [.. SystemObjects.ClassNames.Where(name => SystemObjects.Attributes(name, set).Count > 0)],
        1 => SystemObjects.Instances(texts[0], controller) ?? [],
        _ => [.. SystemObjects.Attributes(texts[0], set).Select(attribute => attribute.Name)],
    };

    /// <summary>Why the names are not valid, or null.</summary>
    public string? CheckNames(IReadOnlyList<string> texts, Controller controller) => SystemObjects.Check(texts, controller, set);

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (!rungIn)
        {
            return false;
        }
        var texts = element.OperandTexts;
        string name = texts[2].Trim();
        var attribute = SystemObjects.Attributes(texts[0], set).First(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        string instance = texts[1].Trim();
        if (string.Equals(SystemObjects.This, instance, StringComparison.OrdinalIgnoreCase))
        {
            instance = "TASK" == texts[0].Trim().ToUpperInvariant() ? context.Task!.Name : context.Program!.Name;
        }
        var place = context.Resolve(element.Operands[3]);
        if (place.Buffer.Length - place.Offset < attribute.Size)
        {
            context.Minor(4, set ? 6 : 7, $"{element.Operands[3].Text} is too small for {texts[0]} {attribute.Name} ({attribute.Size} bytes).");
            return true;
        }
        var bytes = place.Buffer.AsSpan(place.Offset, attribute.Size);
        if (!set)
        {
            attribute.Get(context.Controller, instance).CopyTo(bytes);
            return true;
        }
        try
        {
            attribute.Set!(context.Controller, instance, bytes.ToArray());
        }
        catch (ArgumentOutOfRangeException)
        {
            context.Minor(4, 6, $"{element.Operands[3].Text} does not hold a value {texts[0]} {attribute.Name} can have.");
        }
        return true;
    }
}

/// <summary>
/// IOT (Update Tag): with rung-condition-in true, sends a module's output tag to the module at once, without waiting for
/// its RPI. Arithmetic status flags are not affected; rung-condition-out follows rung-condition-in (1756-RM018, IOT).
/// </summary>
public sealed class ImmediateOutput : Instruction
{
    public override string Mnemonic => "IOT";
    public override string Title => "Immediate Output";
    public override OperandKind[] Operands => [OperandKind.OutputTag];
    public override bool IsOutput => true;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        if (rungIn)
        {
            context.Controller.Modules.First(module => module.OutputTag is { } tag
                && string.Equals(tag.Name, element.OperandTexts[0].Trim(), StringComparison.OrdinalIgnoreCase)).SendOutputs(context.Controller);
        }
        return rungIn;
    }
}
