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

    /// <summary>Where the running instruction is, for fault messages ("MainProgram/MainRoutine rung 3").</summary>
    public string Where { get; internal set; } = "";

    /// <summary>The controller's clock in microseconds.</summary>
    public long Now => Controller.Now;

    public DataRef Resolve(Operand operand)
    {
        try
        {
            return operand.Resolve(Program?.Tags, Controller.Tags);
        }
        catch (OperandException exception) when (exception.FaultType != 0)
        {
            throw Major(exception.FaultType, exception.FaultCode, exception.Message);
        }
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

    public MajorFaultException Major(int type, int code, string message) =>
        new(new Fault(type, code, message, Where, Now));

    /// <summary>State an instruction keeps between scans that is not in its tag (a timer's time of its last scan).</summary>
    public T State<T>(InstructionElement element) where T : class, new() =>
        Controller.InstructionState(element) as T ?? (T)Controller.SetInstructionState(element, new T());
}

/// <summary>A number as the controller computes with it: a 64-bit integer, or a REAL (kept as a double while
/// computing, rounded to single precision when stored).</summary>
public readonly record struct Number(long Integer, double Real, bool IsReal)
{
    public static Number FromInteger(long value) => new(value, value, false);

    public static Number FromReal(double value) => new(0, value, true);

    public double AsReal => IsReal ? Real : Integer;

    public override string ToString() => IsReal ? Real.ToString(System.Globalization.CultureInfo.InvariantCulture) : Integer.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
