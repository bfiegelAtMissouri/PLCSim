// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Core.Instructions;

/// <summary>
/// PID (PID, Process Variable, Tieback, Control Variable, PID Master Loop, Inhold Bit, Inhold Value): the positional
/// PID equation of 1756-RM018 and 1756-RM003, run on every scan while the rung is true, with .UPD as the time between
/// runs whatever the real time is (so a PID in the continuous task is normally conditioned by a timer's .DN, as the
/// reference shows).
/// <list type="bullet">
/// <item>The PV is scaled from .MINI–.MAXI to engineering units .MINS–.MAXS (.PV). The error (.ERR) is SP − PV, or
/// PV − SP with .CA set. The equation works in percent of the PV span, so the output (.OUT) is a percent, limited to
/// .MINO–.MAXO (.OLL, .OLH), and the CV is .OUT scaled to .MINCV–.MAXCV.</item>
/// <item>Independent gains: CV = KP·E + KI·∫E dt + KD·dE/dt + BIAS. Dependent gains (.PE): KC = .KP, the reset time
/// Ti = .KI in minutes per repeat and the rate time Td = .KD in minutes, so the integral gain is KC/(60·Ti) and the
/// derivative gain KC·Td·60. The derivative is of the error with .DOE set, otherwise of the PV (with the sign that
/// matches the error).</item>
/// <item>The integral accumulates only until the output reaches .MAXO or .MINO, and resumes once the output comes off
/// the limit (anti-reset windup).</item>
/// <item>Software manual (.SWM) uses .SO as the output; manual (.MO, which overrides .SWM) uses the Tieback scaled from
/// .MINTIE–.MAXTIE. Both back-calculate the integral (or with no integral gain, the bias unless .NOBC is set) so
/// that returning to automatic is bumpless. With .PVT set, the setpoint tracks the PV in either manual mode.</item>
/// <item>Within the deadband (.DB) the output holds and .EWD is set; with zero crossing (.NOZC clear) the error is
/// used until it changes sign.</item>
/// <item>A cascade slave (.CL set, .CT clear) takes its setpoint from the master loop's output percent, scaled to its
/// own .MINS–.MAXS. A true Inhold Bit moves the Inhold Value into the CV and restarts from it.</item>
/// <item>A setpoint outside .MINS–.MAXS sets .SPOR and records minor fault type 4, code 36, and the last valid
/// setpoint is used; a .UPD of 0 or less records minor fault type 4, code 35 and computes nothing. Equal .MAXO and
/// .MINO are reset to 100 and 0. Equal .MAXTIE and .MINTIE are set to 4095 and 0 before the .UPD check, as a lab
/// 1769-L16ER does with a new PID tag (GAPS.md). Arithmetic status flags are not affected.</item>
/// </list>
/// Prescan clears .EN and .INI, so the first run starts its derivative from the present PV. Not modeled: the
/// derivative smoothing filter (.NDF), whose formula the reference does not give (GAPS.md).
/// </summary>
public sealed class Pid : Instruction
{
    public override string Mnemonic => "PID";
    public override string Title => "PID";
    public override OperandKind[] Operands =>
    [
        OperandKind.Structure, OperandKind.Source, OperandKind.Source, OperandKind.Destination, OperandKind.Parameter,
        OperandKind.Parameter, OperandKind.Source,
    ];
    public override StructType StructureType => StructType.Pid;
    public override bool IsOutput => true;

    // The .DATA elements PLCSim uses: the integral accumulation, the previous PV and error (in percent), and the last
    // valid setpoint, as the reference names them.
    private const int Integral = 0, PreviousPv = 2, PreviousError = 3, ValidSetpoint = 4, PreviousCv = 14;

    public override bool Execute(ScanContext context, InstructionElement element, bool rungIn)
    {
        var pid = context.Resolve(element.Operands[0]);
        if (!rungIn)
        {
            Bit(pid, "EN", false);
            return false;
        }
        Bit(pid, "EN", true);
        if (Real(pid, "MAXTIE") == Real(pid, "MINTIE"))
        {
            SetReal(pid, "MAXTIE", 4095);
            SetReal(pid, "MINTIE", 0);
        }
        double dt = Real(pid, "UPD");
        if (dt <= 0)
        {
            context.Minor(4, 35, $"PID {element.Operands[0].Text}: the loop update time (.UPD) is {dt}; it must be more than 0.");
            return true;
        }
        if (Real(pid, "MAXO") == Real(pid, "MINO"))
        {
            SetReal(pid, "MAXO", 100);
            SetReal(pid, "MINO", 0);
        }
        double maxo = Real(pid, "MAXO"), mino = Real(pid, "MINO");
        double mins = Real(pid, "MINS"), maxs = Real(pid, "MAXS");
        double span = maxs - mins;
        double percent = 0 == span ? 1 : 100 / span;

        double pv = Scale(context.GetNumber(element.Operands[1]).AsReal, Real(pid, "MINI"), Real(pid, "MAXI"), mins, maxs);
        SetReal(pid, "PV", pv);

        bool manual = GetBit(pid, "MO");
        bool softwareManual = GetBit(pid, "SWM") && !manual;
        if (GetBit(pid, "CL") && !GetBit(pid, "CT") && Master(context, element) is { } master)
        {
            SetReal(pid, "SP", mins + Real(master, "OUT") / 100 * span);
        }
        if (GetBit(pid, "PVT") && (manual || softwareManual))
        {
            SetReal(pid, "SP", pv);
        }
        double sp = Real(pid, "SP");
        if (sp < Math.Min(mins, maxs) || sp > Math.Max(mins, maxs))
        {
            Bit(pid, "SPOR", true);
            context.Minor(4, 36, $"PID {element.Operands[0].Text}: the setpoint {sp} is outside .MINS to .MAXS.");
            sp = Data(pid, ValidSetpoint);
        }
        else
        {
            Bit(pid, "SPOR", false);
            SetData(pid, ValidSetpoint, sp);
        }

        double error = GetBit(pid, "CA") ? pv - sp : sp - pv;
        SetReal(pid, "ERR", error);
        double errorPercent = error * percent;
        double pvPercent = (pv - mins) * percent;
        if (!GetBit(pid, "INI"))
        {
            SetData(pid, PreviousPv, pvPercent);
            SetData(pid, PreviousError, errorPercent);
            Bit(pid, "INI", true);
        }

        double kp = Real(pid, "KP"), ki, kd;
        if (GetBit(pid, "PE"))
        {
            double resetMinutes = Real(pid, "KI");
            ki = 0 == resetMinutes ? 0 : kp / (60 * resetMinutes);
            kd = kp * Real(pid, "KD") * 60;
        }
        else
        {
            ki = Real(pid, "KI");
            kd = Real(pid, "KD");
        }
        double proportional = kp * errorPercent;
        double derivative = GetBit(pid, "DOE")
            ? kd * (errorPercent - Data(pid, PreviousError)) / dt
            : kd * (GetBit(pid, "CA") ? 1 : -1) * (pvPercent - Data(pid, PreviousPv)) / dt;
        double bias = Real(pid, "BIAS");

        bool inDeadband = UpdateDeadband(pid, error, Data(pid, PreviousError));
        double inholdValue = 0;
        bool inhold = Inhold(context, element, out inholdValue);

        double output;
        double requested = double.NaN;
        bool tracking = true;
        if (inhold)
        {
            output = Unscale(inholdValue, Real(pid, "MINCV"), Real(pid, "MAXCV"));
        }
        else if (manual)
        {
            double tieback = context.GetNumber(element.Operands[2]).AsReal;
            SetReal(pid, "TIE", tieback);
            output = Unscale(tieback, Real(pid, "MINTIE"), Real(pid, "MAXTIE"));
        }
        else if (softwareManual)
        {
            output = Real(pid, "SO");
        }
        else if (inDeadband)
        {
            output = Real(pid, "OUT");
            tracking = false;
        }
        else
        {
            tracking = false;
            double integral = Data(pid, Integral);
            double step = ki * errorPercent * dt;
            double rest = proportional + derivative + bias;
            double accumulated = integral + step;
            requested = rest + accumulated;
            if (rest + accumulated > maxo && step > 0)
            {
                // Accumulate only until the output reaches its upper limit.
                accumulated = Math.Clamp(maxo - rest, integral, accumulated);
            }
            else if (rest + accumulated < mino && step < 0)
            {
                accumulated = Math.Clamp(mino - rest, accumulated, integral);
            }
            SetData(pid, Integral, accumulated);
            output = rest + accumulated;
        }

        // The limit bits report an output the equation asked for beyond a limit (in automatic, before the integral
        // was held back).
        double asked = double.IsNaN(requested) ? output : requested;
        Bit(pid, "OLH", asked > maxo);
        Bit(pid, "OLL", asked < mino);
        output = Math.Clamp(output, Math.Min(mino, maxo), Math.Max(mino, maxo));
        if (tracking)
        {
            // Bumpless transfer back to automatic: make the equation give this output with the present error.
            if (0 != ki)
            {
                SetData(pid, Integral, output - proportional - derivative - bias);
            }
            else if (!GetBit(pid, "NOBC"))
            {
                SetReal(pid, "BIAS", output - proportional - derivative);
                SetData(pid, Integral, 0);
            }
        }
        else
        {
            SetReal(pid, "SO", output);
        }
        SetReal(pid, "OUT", output);

        double cv = inhold ? inholdValue : Rescale(output, Real(pid, "MINCV"), Real(pid, "MAXCV"));
        var cvPlace = context.Resolve(element.Operands[3]);
        if (cvPlace.IsReal)
        {
            cvPlace.SetReal((float)cv);
        }
        else
        {
            cvPlace.SetInteger((long)Math.Round(cv, MidpointRounding.ToEven));
        }
        SetData(pid, PreviousCv, cv);
        SetData(pid, PreviousPv, pvPercent);
        SetData(pid, PreviousError, errorPercent);
        UpdateAlarms(pid, pv, pv - sp);
        return true;
    }

    public override void Prescan(ScanContext context, InstructionElement element)
    {
        var pid = context.Resolve(element.Operands[0]);
        Bit(pid, "EN", false);
        Bit(pid, "INI", false);
    }

    /// <summary>The PID Master Loop must be 0 or a PID tag; the Inhold Bit 0 or a BOOL.</summary>
    public override string? CheckOperands(IReadOnlyList<Operand> operands, Func<Operand, DataRef> resolve)
    {
        if (operands.Count < 7)
        {
            return null;
        }
        if (!IsZero(operands[4]) && !Is(resolve, operands[4], place => place.Type == StructType.Pid))
        {
            return $"PID Master Loop {operands[4].Text} must be 0 or a PID tag";
        }
        if (!IsZero(operands[5]) && !Is(resolve, operands[5], place => place.IsBoolean))
        {
            return $"Inhold Bit {operands[5].Text} must be 0 or a BOOL";
        }
        return null;
    }

    private static bool IsZero(Operand operand) => operand.IsConstant && 0 == operand.Constant!.Value;

    private static bool Is(Func<Operand, DataRef> resolve, Operand operand, Func<DataRef, bool> test)
    {
        if (operand.IsConstant)
        {
            return false;
        }
        try
        {
            return test(resolve(operand));
        }
        catch (OperandException)
        {
            return true;
        }
    }

    private static DataRef? Master(ScanContext context, InstructionElement element) =>
        IsZero(element.Operands[4]) ? null : context.Resolve(element.Operands[4]);

    private static bool Inhold(ScanContext context, InstructionElement element, out double value)
    {
        value = 0;
        if (IsZero(element.Operands[5]) || !context.Resolve(element.Operands[5]).GetBool())
        {
            return false;
        }
        value = context.GetNumber(element.Operands[6]).AsReal;
        return true;
    }

    /// <summary>
    /// The deadband: .EWD is set while the error is within .DB of the setpoint; with zero crossing, only once the
    /// error has reached 0 or changed sign since entering it. Returns whether the output holds.
    /// </summary>
    private static bool UpdateDeadband(DataRef pid, double error, double previousError)
    {
        double deadband = Real(pid, "DB");
        bool within = deadband > 0 && Math.Abs(error) <= deadband;
        bool holding = within && (GetBit(pid, "NOZC") || GetBit(pid, "EWD") || 0 == error
            || Math.Sign(error) != Math.Sign(previousError));
        Bit(pid, "EWD", holding);
        return holding;
    }

    /// <summary>The PV alarms (.PVHA above .PVH, .PVLA below .PVL) and the deviation alarms (.DVPA above .DVP,
    /// .DVNA below .DVN, the deviation being PV − SP), each cleared only once back past its limit by its deadband.</summary>
    private static void UpdateAlarms(DataRef pid, double pv, double deviation)
    {
        Alarm(pid, "PVHA", pv, Real(pid, "PVH"), Real(pid, "PVDB"), high: true);
        Alarm(pid, "PVLA", pv, Real(pid, "PVL"), Real(pid, "PVDB"), high: false);
        Alarm(pid, "DVPA", deviation, Real(pid, "DVP"), Real(pid, "DVDB"), high: true);
        Alarm(pid, "DVNA", deviation, Real(pid, "DVN"), Real(pid, "DVDB"), high: false);
    }

    private static void Alarm(DataRef pid, string bit, double value, double limit, double deadband, bool high)
    {
        if (high ? value > limit : value < limit)
        {
            Bit(pid, bit, true);
        }
        else if (high ? value < limit - deadband : value > limit + deadband)
        {
            Bit(pid, bit, false);
        }
    }

    /// <summary>A value scaled from one range to another (unchanged when the first range is empty).</summary>
    private static double Scale(double value, double fromMin, double fromMax, double toMin, double toMax) =>
        fromMax == fromMin ? value : (value - fromMin) * (toMax - toMin) / (fromMax - fromMin) + toMin;

    /// <summary>A value in a range as a percent of it.</summary>
    private static double Unscale(double value, double min, double max) => Scale(value, min, max, 0, 100);

    /// <summary>A percent as a value in a range.</summary>
    private static double Rescale(double percent, double min, double max) => max == min ? percent : Scale(percent, 0, 100, min, max);

    private static double Real(DataRef pid, string member) => pid.Member(member)!.Value.GetReal();

    private static void SetReal(DataRef pid, string member, double value) => pid.Member(member)!.Value.SetReal((float)value);

    private static double Data(DataRef pid, int index) => pid.Member($"DATA{index}")!.Value.GetReal();

    private static void SetData(DataRef pid, int index, double value) => pid.Member($"DATA{index}")!.Value.SetReal((float)value);

    private static bool GetBit(DataRef pid, string member) => pid.Member(member)!.Value.GetBool();

    private static void Bit(DataRef pid, string member, bool value) => pid.Member(member)!.Value.SetBool(value);
}
