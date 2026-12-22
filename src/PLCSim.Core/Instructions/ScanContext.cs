// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>A fault: a major fault stops the controller; a minor fault is recorded and the program goes on.</summary>
public sealed record Fault(int Type, int Code, string Message, string Where, long TimeMicroseconds);

/// <summary>Raised to stop the scan with a major fault.</summary>
public sealed class MajorFaultException(Fault fault) : Exception(fault.Message)
{
    public Fault Fault { get; } = fault;

    /// <summary>True once the fault routines have had the chance to clear the fault.</summary>
    internal bool Offered { get; set; }
}

/// <summary>What an instruction can see while it runs: the tags in scope, the time, and the fault status.</summary>
public sealed class ScanContext
{
    internal ScanContext(Controller controller)
    {
        Controller = controller;
    }

    public Controller Controller { get; }

    /// <summary>The program whose routine is running, for program-scoped tags.</summary>
    public Program? Program { get; internal set; }

    /// <summary>The task that is running.</summary>
    internal ControllerTask? Task { get; set; }

    /// <summary>Where the running instruction is, for fault messages ("MainProgram/MainRoutine rung 3").</summary>
    public string Where { get; internal set; } = "";

    /// <summary>The controller's clock in microseconds.</summary>
    public long Now => Controller.Now;

    /// <summary>True while the controller prescans (going to Run): JMP does not jump and RET does not return.</summary>
    public bool Prescanning { get; internal set; }

    /// <summary>The label a true JMP named; the routine goes on at the rung with that label after this rung.</summary>
    internal string? PendingJump { get; set; }

    /// <summary>Set by a true RET: the subroutine ends after this rung.</summary>
    internal bool Returning { get; set; }

    /// <summary>Set by a Micro800's TND: the rest of the cycle's programs do not run.</summary>
    internal bool EndingCycle { get; set; }

    /// <summary>Set by a true BRK: every routine up to the innermost FOR ends after its rung.</summary>
    internal bool Breaking { get; set; }

    /// <summary>How many Add-On Instructions are running, one inside another.</summary>
    internal int AddOnDepth { get; set; }

    /// <summary>The tag of the Add-On Instruction that is running. Its logic is shared by all its uses, so what an
    /// instruction in it keeps between scans is kept for each tag.</summary>
    internal (byte[] Buffer, int Offset)? Instance { get; set; }

    /// <summary>How many FOR instructions are running, one inside another.</summary>
    internal int ForDepth { get; set; }

    /// <summary>The routines prescanned so far on this change to Run, which a FOR does not prescan again.</summary>
    internal HashSet<Routine> Prescanned { get; } = [];

    /// <summary>The program's MCR override: while it is on, each rung runs as if its rung-condition-in were false
    /// (1756-RM018, MCR).</summary>
    internal bool McrOverride { get; set; }

    /// <summary>The values a RET returned, for the JSR that called the subroutine (null when no RET ran).</summary>
    internal List<PassedValue>? ReturnValues { get; set; }

    /// <summary>The input parameters of the JSR that called the running subroutine, for its SBR (null in a routine
    /// that no JSR called).</summary>
    internal List<PassedValue>? CallInputs { get; set; }

    /// <summary>The routine whose rungs are running.</summary>
    internal Routine? Routine { get; set; }

    /// <summary>How many subroutine calls deep the scan is (0 in a main routine).</summary>
    internal int CallDepth { get; set; }

    /// <summary>The routines being prescanned, outermost first, so a recursive call is prescanned only once.</summary>
    internal List<Routine> PrescanStack { get; } = [];

    /// <summary>The value of a parameter operand (JSR input, RET return): an immediate value, a BOOL or number, or the
    /// bytes of a structure.</summary>
    internal PassedValue Pass(Operand operand)
    {
        if (operand.IsConstant)
        {
            return new PassedValue(GetNumber(operand), null);
        }
        var place = Resolve(operand);
        if (place.Type is AtomicType || place.IsBoolean)
        {
            return new PassedValue(GetNumber(operand), null);
        }
        return new PassedValue(default, place.Buffer.AsSpan(place.Offset, place.Type.Size).ToArray(), place.Type);
    }

    /// <summary>Copies a passed value into a parameter tag (SBR input, JSR return). A number is stored as an
    /// instruction stores a result, so the arithmetic status flags follow it; a structure is copied when the tag has
    /// the same type. Rockwell does not say what parameters of different types give, so
    /// PLCSim copies nothing between a number and a structure or between structures of different types (GAPS.md).</summary>
    internal void Receive(Operand operand, PassedValue value)
    {
        var place = Resolve(operand);
        bool numeric = place.Type is AtomicType || place.IsBoolean;
        if (null == value.Bytes)
        {
            if (numeric)
            {
                Store(operand, value.Number);
            }
            return;
        }
        if (ReferenceEquals(place.Type, value.Type))
        {
            value.Bytes.CopyTo(place.Buffer.AsSpan(place.Offset));
        }
    }

    public DataRef Resolve(Operand operand) => Resolve(operand, out _);

    internal DataRef Resolve(Operand operand, out IReadOnlyList<int> dimensions)
    {
        try
        {
            return operand.Resolve(Program?.Tags, Controller.Tags, out dimensions);
        }
        catch (OperandException exception) when (exception.FaultType != 0)
        {
            throw Major(exception.FaultType, exception.FaultCode, exception.Message);
        }
    }

    /// <summary>
    /// The elements an instruction with a Dimension to Vary works on: from the array operand's element, stepping along
    /// one dimension. The steps go through the array as a block of memory, so a length past the end of the dimension
    /// goes on into other rows (1756-RM018, AVE, warns against it). <paramref name="available"/> is how
    /// many steps stay inside the array.
    /// </summary>
    internal Func<long, DataRef> Along(Operand array, Operand dimension, out long available)
    {
        DataRef first;
        IReadOnlyList<int> dimensions;
        try
        {
            first = array.Resolve(Program?.Tags, Controller.Tags, out dimensions);
        }
        catch (OperandException exception) when (exception.FaultType != 0)
        {
            throw Major(exception.FaultType, exception.FaultCode, exception.Message);
        }
        int stride = first.Type.Size * dimensions.Skip((int)dimension.Constant!.Value + 1).Aggregate(1, (total, d) => total * d);
        available = (first.End - first.Offset + stride - first.Type.Size) / stride;
        return i => first with { Offset = first.Offset + (int)i * stride };
    }

    public bool GetBool(Operand operand) => Resolve(operand).GetBool();

    /// <summary>The value of a source operand: an immediate value or a numeric tag.</summary>
    public Number GetNumber(Operand operand)
    {
        if (operand.IsConstant)
        {
            return operand.IsRealConstant ? Number.FromReal(operand.Constant!.Value) : Number.FromInteger((long)operand.Constant!.Value);
        }
        var place = Resolve(operand);
        return place.IsReal ? Number.FromReal(place.GetReal()) : Number.FromInteger(place.GetInteger());
    }

    /// <summary>
    /// The value of an integer operand as 32 bits, converted by zero-fill as MEQ converts SINT and INT tags (a SINT
    /// holding -1 gives 16#0000_00FF). Immediate values are 32 bits.
    /// </summary>
    public long GetZeroFilled(Operand operand)
    {
        if (operand.IsConstant)
        {
            return (long)operand.Constant!.Value & 0xFFFF_FFFF;
        }
        var place = Resolve(operand);
        long value = place.GetInteger();
        if (place.IsBoolean)
        {
            return value;
        }
        return ((AtomicType)place.Type).Kind switch
        {
            AtomicKind.Sint => value & 0xFF,
            AtomicKind.Int => value & 0xFFFF,
            _ => value & 0xFFFF_FFFF,
        };
    }

    /// <summary>The value of an integer operand as 32 bits, converted by sign extension as SQI, SQO, and SQL convert
    /// SINT and INT tags. Immediate values are 32 bits (16#FFFF_FFFF is -1).</summary>
    public long GetSignExtended(Operand operand) =>
        operand.IsConstant ? unchecked((int)(long)operand.Constant!.Value) : Resolve(operand).GetInteger();

    /// <summary>
    /// An integer operand widened to a DINT by zero extension, as SQI widens a SINT or INT Mask (1756-RM018, SQI): a
    /// SINT of -1 gives 16#0000_00FF. An immediate value is a DINT already.
    /// </summary>
    public long GetZeroExtended(Operand operand)
    {
        if (operand.IsConstant)
        {
            return unchecked((int)(long)operand.Constant!.Value);
        }
        var value = Resolve(operand);
        long bits = value.GetInteger();
        return 4 <= value.Type.Size ? bits : bits & ((1L << (8 * value.Type.Size)) - 1);
    }

    /// <summary>
    /// Stores a bit pattern in an integer destination, as the logical, masked move, and BCD instructions do: the low
    /// bits that fit are kept without an overflow, and S:N and S:Z follow the value stored (GAPS.md).
    /// </summary>
    public void StoreBits(Operand operand, long bits)
    {
        var place = Resolve(operand);
        place.SetInteger(bits);
        long stored = place.GetInteger();
        SetArithmeticFlags(stored < 0, 0 == stored);
    }

    /// <summary>
    /// Element <paramref name="index"/> counted from <paramref name="first"/> in the same tag (Array[.POS] for a
    /// sequencer whose Array operand is Steps[0]). An element past the end of the tag, or before its start, is major
    /// fault type 4, code 20, as an array subscript out of range is.
    /// </summary>
    public DataRef Element(DataRef first, long index)
    {
        long offset = first.Offset + index * first.Type.Size;
        if (offset < 0 || offset + first.Type.Size > first.End)
        {
            throw Major(4, 20, $"Element {index} counted from the Array operand is outside the array.");
        }
        return first with { Offset = (int)offset };
    }

    /// <summary>
    /// Stores a result in a destination tag. A value outside the destination's range keeps only the bits that fit
    /// and sets the overflow status (S:V) with minor fault type 4, code 4. A REAL result stored in an integer is
    /// rounded to the nearest integer, ties to the even integer. A REAL result too large for a REAL tag, or with no
    /// value, also sets the overflow status.
    /// </summary>
    public void Store(Operand operand, Number value)
    {
        var place = Resolve(operand);
        if (place.IsReal)
        {
            float single = (float)value.AsReal;
            place.SetReal(single);
            SetArithmeticFlags(single < 0, 0 == single);
            if (!float.IsFinite(single))
            {
                Overflow($"{operand.Text} cannot hold {value}");
            }
            return;
        }
        long integer;
        if (value.IsReal && !double.IsFinite(value.AsReal))
        {
            // As DIV documents for a REAL division by zero into an integer: -1 for a positive result, 0 otherwise.
            integer = double.IsPositiveInfinity(value.AsReal) ? -1 : 0;
            place.SetInteger(integer);
            SetArithmeticFlags(integer < 0, 0 == integer);
            Overflow($"{operand.Text} cannot hold {value}");
            return;
        }
        if (value.IsReal)
        {
            double rounded = Math.Round(value.AsReal, MidpointRounding.ToEven);
            integer = rounded is >= long.MinValue and <= long.MaxValue ? (long)rounded : 0;
        }
        else
        {
            integer = value.Integer;
        }
        var (min, max) = Range(place);
        place.SetInteger(integer);
        long stored = place.GetInteger();
        SetArithmeticFlags(stored < 0, 0 == stored);
        if (integer < min || integer > max)
        {
            Overflow($"{operand.Text} cannot hold {integer}");
        }
    }

    private static (long Min, long Max) Range(DataRef place) => place.IsBoolean
        ? (0, 1)
        : ((AtomicType)place.Type).Kind switch
        {
            AtomicKind.Sint => (sbyte.MinValue, sbyte.MaxValue),
            AtomicKind.Int => (short.MinValue, short.MaxValue),
            AtomicKind.Dint => (int.MinValue, int.MaxValue),
            _ => (long.MinValue, long.MaxValue),
        };

    /// <summary>Sets S:N and S:Z for the result just stored; S:V and S:C are cleared, and set again by an overflow.</summary>
    public void SetArithmeticFlags(bool negative, bool zero)
    {
        Controller.Status.N = negative;
        Controller.Status.Z = zero;
        Controller.Status.V = false;
        Controller.Status.C = false;
    }

    /// <summary>An arithmetic overflow: S:V set and minor fault type 4, code 4 recorded.</summary>
    public void Overflow(string message)
    {
        Controller.Status.V = true;
        Controller.Status.MinorFault = true;
        Controller.AddMinorFault(new Fault(4, 4, $"Arithmetic overflow: {message}.", Where, Now));
    }

    /// <summary>Records a minor fault (S:MINOR set) without stopping the scan.</summary>
    public void Minor(int type, int code, string message)
    {
        Controller.Status.MinorFault = true;
        Controller.AddMinorFault(new Fault(type, code, message, Where, Now));
    }

    public MajorFaultException Major(int type, int code, string message) =>
        new(new Fault(type, code, message, Where, Now));

    /// <summary>State an instruction keeps between scans that is not in its tag (a timer's time of its last scan).</summary>
    public T State<T>(InstructionElement element) where T : class, new()
    {
        if (Instance is not { } instance)
        {
            return Controller.InstructionState(element) as T ?? (T)Controller.SetInstructionState(element, new T());
        }
        var states = Controller.InstructionState(element) as Dictionary<(byte[], int), T>
            ?? (Dictionary<(byte[], int), T>)Controller.SetInstructionState(element, new Dictionary<(byte[], int), T>());
        return states.TryGetValue(instance, out var state) ? state : states[instance] = new T();
    }
}

/// <summary>A value passed between a JSR and its subroutine: a number (a BOOL passes 0 or 1), or the bytes of a
/// structure and its type.</summary>
internal readonly record struct PassedValue(Number Number, byte[]? Bytes, DataType? Type = null);

/// <summary>A number as the controller computes with it: a 64-bit integer, or a REAL (kept as a double while
/// computing, rounded to single precision when stored).</summary>
public readonly record struct Number(long Integer, double Real, bool IsReal)
{
    public static Number FromInteger(long value) => new(value, value, false);

    public static Number FromReal(double value) => new(0, value, true);

    public double AsReal => IsReal ? Real : Integer;

    public override string ToString() => IsReal ? Real.ToString(System.Globalization.CultureInfo.InvariantCulture) : Integer.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
