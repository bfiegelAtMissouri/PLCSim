// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

/// <summary>The PID instruction, as 1756-RM018 and 1756-RM003 describe it.</summary>
public class PidTests
{
    /// <summary>A controller with one rung, PID(P,In,Tie,Out,0,0,0) behind XIC(Go), in Run with Go on.</summary>
    private static Controller Make(Action<Controller>? configure = null, string rung = "XIC(Go)PID(P,In,Tie,Out,0,0,0);")
    {
        var c = new Controller(ControllerModel.L16ER);
        c.Tags.Add(new Tag("Go", AtomicType.Bool));
        c.Tags.Add(new Tag("P", StructType.Pid));
        c.Tags.Add(new Tag("In", AtomicType.Real));
        c.Tags.Add(new Tag("Tie", AtomicType.Real));
        c.Tags.Add(new Tag("Out", AtomicType.Real));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse(rung));
        program.Routines.Add(routine);
        c.Programs.Add(program);
        SetUp(c, "P");
        configure?.Invoke(c);
        Assert.Empty(c.Verify());
        Assert.Empty(c.GoToRun());
        At(c, "Go").SetBool(true);
        return c;
    }

    /// <summary>The setup a program gives a new PID tag, whose members all start at 0: scaling ranges and output
    /// limits 0 to 100, a 1 second loop update time, and alarm limits that do not trip in that range.</summary>
    private static void SetUp(Controller c, string pid)
    {
        foreach (var (member, value) in new (string, double)[]
        {
            ("MAXS", 100), ("MAXO", 100), ("UPD", 1), ("PVH", 100), ("DVP", 100), ("DVN", -100), ("MAXI", 100),
            ("MAXCV", 100), ("MAXTIE", 100),
        })
        {
            Set(c, $"{pid}.{member}", value);
        }
    }

    private static DataRef At(Controller c, string operand) => Operand.Parse(operand).Resolve(null, c.Tags);

    private static void Set(Controller c, string operand, double value) => At(c, operand).SetReal((float)value);

    private static double Get(Controller c, string operand) => At(c, operand).GetReal();

    [Fact]
    public void ANewPidTagStartsWithEveryMemberZero()
    {
        var p = new Tag("P", StructType.Pid);
        Assert.All(p.Data, b => Assert.Equal(0, b));
    }

    [Fact]
    public void APidWithAZeroUpdateTimeComputesNothingButSetsTheTiebackRange()
    {
        var c = Make(c => Set(c, "P.UPD", 0));
        Set(c, "P.MAXTIE", 0);
        Set(c, "P.KP", 1);
        Set(c, "P.SP", 50);
        c.Scan();
        Assert.Equal(0, Get(c, "P.OUT"));
        Assert.Equal(4095, Get(c, "P.MAXTIE"));
        Assert.True(c.Status.MinorFault);
    }

    [Fact]
    public void ProportionalGainActsOnTheErrorInPercentOfThePvSpan()
    {
        var c = Make(c =>
        {
            Set(c, "P.KP", 2);
            Set(c, "P.SP", 50);
            Set(c, "In", 4000);
            Set(c, "P.MAXI", 10000);
        });
        c.Scan();
        Assert.Equal(40, Get(c, "P.PV"), 3);
        Assert.Equal(10, Get(c, "P.ERR"), 3);
        Assert.Equal(20, Get(c, "P.OUT"), 3);
        Assert.Equal(20, Get(c, "Out"), 3);
        Assert.True(At(c, "P.EN").GetBool());
    }

    [Fact]
    public void TheIntegralAddsKiTimesTheErrorTimesTheUpdateTimeOnEachRun()
    {
        var c = Make(c =>
        {
            Set(c, "P.KI", 1);
            Set(c, "P.UPD", 0.5);
            Set(c, "P.SP", 50);
            Set(c, "In", 40);
        });
        c.Scan();
        Assert.Equal(5, Get(c, "P.OUT"), 3);
        c.Scan();
        Assert.Equal(10, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void TheIntegralStopsAccumulatingAtTheOutputLimit()
    {
        var c = Make(c =>
        {
            Set(c, "P.KI", 10);
            Set(c, "P.SP", 60);
            Set(c, "In", 10);
            Set(c, "P.MAXO", 80);
        });
        for (int i = 0; i < 5; ++i)
        {
            c.Scan();
        }
        Assert.Equal(80, Get(c, "P.OUT"), 3);
        Assert.True(At(c, "P.OLH").GetBool());
        Set(c, "In", 70);
        c.Scan();
        // The integral stopped at 80, so an error of -10 brings the output off the limit at once.
        Assert.True(Get(c, "P.OUT") < 80);
        Assert.False(At(c, "P.OLH").GetBool());
    }

    [Fact]
    public void DirectActionUsesPvMinusSp()
    {
        var c = Make(c =>
        {
            At(c, "P.CA").SetBool(true);
            Set(c, "P.KP", 1);
            Set(c, "P.SP", 20);
            Set(c, "In", 50);
        });
        c.Scan();
        Assert.Equal(30, Get(c, "P.ERR"), 3);
        Assert.Equal(30, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void DependentGainsUseResetAndRateTimesInMinutes()
    {
        var c = Make(c =>
        {
            At(c, "P.PE").SetBool(true);
            Set(c, "P.KP", 2);
            Set(c, "P.KI", 0.5);
            Set(c, "P.SP", 50);
            Set(c, "In", 40);
        });
        c.Scan();
        // KC x E + KC / (60 Ti) x E x dt = 20 + 2 / 30 x 10.
        Assert.Equal(20 + 2.0 / 30 * 10, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void TheDerivativeOfThePvOpposesAChangeInThePv()
    {
        var c = Make(c =>
        {
            Set(c, "P.KD", 1);
            Set(c, "P.BIAS", 50);
            Set(c, "P.SP", 50);
            Set(c, "In", 40);
        });
        c.Scan();
        Assert.Equal(50, Get(c, "P.OUT"), 3);
        Set(c, "In", 45);
        c.Scan();
        Assert.Equal(45, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void SoftwareManualUsesTheSetOutputAndReturnsToAutoWithoutABump()
    {
        var c = Make(c =>
        {
            At(c, "P.SWM").SetBool(true);
            Set(c, "P.SO", 30);
            Set(c, "P.KP", 1);
            Set(c, "P.KI", 0.1);
            Set(c, "P.SP", 50);
            Set(c, "In", 50);
        });
        c.Scan();
        Assert.Equal(30, Get(c, "P.OUT"), 3);
        Assert.Equal(30, Get(c, "Out"), 3);
        At(c, "P.SWM").SetBool(false);
        c.Scan();
        Assert.Equal(30, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void ManualModeFollowsTheTiebackAndOverridesSoftwareManual()
    {
        var c = Make(c =>
        {
            At(c, "P.MO").SetBool(true);
            At(c, "P.SWM").SetBool(true);
            Set(c, "P.SO", 30);
            Set(c, "Tie", 75);
        });
        c.Scan();
        Assert.Equal(75, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void ASetpointOutsideTheScaledRangeSetsSporAndMinorFault4Code36()
    {
        var c = Make(c => Set(c, "P.SP", 150));
        c.Scan();
        Assert.True(At(c, "P.SPOR").GetBool());
        Assert.Contains(c.MinorFaults, f => (4, 36) == (f.Type, f.Code));
    }

    [Fact]
    public void AnUpdateTimeOfZeroIsMinorFault4Code35()
    {
        var c = Make(c => Set(c, "P.UPD", 0));
        c.Scan();
        Assert.Contains(c.MinorFaults, f => (4, 35) == (f.Type, f.Code));
    }

    [Fact]
    public void TheOutputHoldsWithinTheDeadbandWithoutZeroCrossing()
    {
        var c = Make(c =>
        {
            At(c, "P.NOZC").SetBool(true);
            Set(c, "P.KP", 1);
            Set(c, "P.DB", 5);
            Set(c, "P.SP", 50);
            Set(c, "In", 40);
        });
        c.Scan();
        Assert.Equal(10, Get(c, "P.OUT"), 3);
        Set(c, "In", 47);
        c.Scan();
        Assert.True(At(c, "P.EWD").GetBool());
        Assert.Equal(10, Get(c, "P.OUT"), 3);
    }

    [Fact]
    public void AFalseRungClearsEnAndLeavesTheCv()
    {
        var c = Make(c =>
        {
            Set(c, "P.KP", 1);
            Set(c, "P.SP", 50);
            Set(c, "In", 40);
        });
        c.Scan();
        At(c, "Go").SetBool(false);
        Set(c, "In", 0);
        c.Scan();
        Assert.False(At(c, "P.EN").GetBool());
        Assert.Equal(10, Get(c, "Out"), 3);
    }

    [Fact]
    public void TheCvIsScaledToItsRangeAndRoundedIntoAnInteger()
    {
        var c = new Controller(ControllerModel.L16ER);
        c.Tags.Add(new Tag("P", StructType.Pid));
        c.Tags.Add(new Tag("Cv", AtomicType.Int));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse("PID(P,40,0,Cv,0,0,0);"));
        program.Routines.Add(routine);
        c.Programs.Add(program);
        SetUp(c, "P");
        At(c, "P.KP").SetReal(1);
        At(c, "P.SP").SetReal(50);
        At(c, "P.MAXCV").SetReal(10000);
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.Equal(1000, At(c, "Cv").GetInteger());
    }

    [Fact]
    public void ThePidMasterLoopMustBeZeroOrAPidTag()
    {
        var c = new Controller(ControllerModel.L16ER);
        c.Tags.Add(new Tag("P", StructType.Pid));
        c.Tags.Add(new Tag("N", AtomicType.Dint));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse("PID(P,40,0,N,N,0,0);"));
        program.Routines.Add(routine);
        c.Programs.Add(program);
        Assert.NotEmpty(c.Verify());
    }
}
