// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.IO;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;

namespace PLCSim.Tests;

public class ControllerTests
{
    /// <summary>A controller with the given controller tags and one routine of rungs.</summary>
    private static Controller Make(string[] rungs, params (string Name, DataType Type)[] tags)
    {
        var controller = new Controller(ControllerModel.L16ER);
        foreach (var (name, type) in tags)
        {
            controller.Tags.Add(new Tag(name, type));
        }
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        Assert.Empty(controller.Verify());
        foreach (var rung in routine.Rungs)
        {
            controller.ApplyRungValues(program, rung);
        }
        return controller;
    }

    private static bool Bool(Controller controller, string operand) =>
        Operand.Parse(operand).Resolve(null, controller.Tags).GetBool();

    private static long Int(Controller controller, string operand) =>
        Operand.Parse(operand).Resolve(null, controller.Tags).GetInteger();

    private static void Set(Controller controller, string operand, bool value) =>
        Operand.Parse(operand).Resolve(null, controller.Tags).SetBool(value);

    [Theory]
    [InlineData("XIC(Start)OTE(Motor);")]
    [InlineData("[XIC(Start),XIC(Motor)]XIO(Stop)OTE(Motor);")]
    [InlineData("XIC(A)[XIC(B)[XIC(C),XIO(D)],XIO(E)]TON(T1,1000,0);")]
    [InlineData("MOVE(16#FF,Value)ADD(Value,2.5,Result);")]
    [InlineData("CPT(Result,(A + B) * SQRT(C))CMP(A > 2 AND B <> 0);")]
    public void RungTextRoundTrips(string text) => Assert.Equal(text, Rung.Parse(text).Text);

    [Fact]
    public void RungTextAcceptsSpacesAndAMissingSemicolon() =>
        Assert.Equal("XIC(Start)OTE(Motor);", Rung.Parse(" XIC( Start ) OTE(Motor) ").Text);

    [Fact]
    public void SealInCircuitLatchesAndStops()
    {
        var c = Make(["[XIC(Start),XIC(Motor)]XIO(Stop)OTE(Motor);"],
            ("Start", AtomicType.Bool), ("Stop", AtomicType.Bool), ("Motor", AtomicType.Bool));
        Assert.Empty(c.GoToRun());
        c.Scan();
        Assert.False(Bool(c, "Motor"));
        Set(c, "Start", true);
        c.Scan();
        Assert.True(Bool(c, "Motor"));
        Set(c, "Start", false);
        c.Scan();
        Assert.True(Bool(c, "Motor"));
        Set(c, "Stop", true);
        c.Scan();
        Assert.False(Bool(c, "Motor"));
    }

    [Fact]
    public void OutputsOnAFalseRungAreWrittenFalse()
    {
        // OTE writes the rung condition every scan, so an OTE after a false condition turns its bit off.
        var c = Make(["XIC(A)OTE(B);"], ("A", AtomicType.Bool), ("B", AtomicType.Bool));
        c.GoToRun();
        Set(c, "B", true);
        c.Scan();
        Assert.False(Bool(c, "B"));
    }

    [Fact]
    public void PrescanClearsOteBits()
    {
        var c = Make(["XIC(A)OTE(B);", "XIC(A)OTL(L);"], ("A", AtomicType.Bool), ("B", AtomicType.Bool), ("L", AtomicType.Bool));
        Set(c, "B", true);
        Set(c, "L", true);
        c.GoToRun();
        Assert.False(Bool(c, "B"));
        Assert.True(Bool(c, "L"));
    }

    [Fact]
    public void FirstScanBitIsSetForTheFirstScanOnly()
    {
        var c = Make(["XIC(S:FS)OTL(Seen);"], ("Seen", AtomicType.Bool));
        c.GoToRun();
        Assert.True(c.Status.FirstScan);
        c.Scan();
        Assert.True(Bool(c, "Seen"));
        Assert.False(c.Status.FirstScan);
    }

    [Fact]
    public void TonTimesOnTheSimulatedClock()
    {
        var c = Make(["XIC(Go)TON(T1,1000,0);"], ("Go", AtomicType.Bool), ("T1", StructType.Timer));
        Assert.Equal(1000, Int(c, "T1.PRE"));
        c.ScanMicroseconds = 1000;
        c.GoToRun();
        Set(c, "Go", true);
        c.Advance(500_000);
        Assert.True(Bool(c, "T1.EN"));
        Assert.True(Bool(c, "T1.TT"));
        Assert.False(Bool(c, "T1.DN"));
        Assert.InRange(Int(c, "T1.ACC"), 498, 500);
        c.Advance(600_000);
        Assert.True(Bool(c, "T1.DN"));
        Assert.False(Bool(c, "T1.TT"));
        Set(c, "Go", false);
        c.Advance(2_000);
        Assert.False(Bool(c, "T1.DN"));
        Assert.Equal(0, Int(c, "T1.ACC"));
    }

    [Fact]
    public void TimersKeepFractionsOfAMillisecond()
    {
        // With a 0.3 ms scan, 1000 ms of timing must still take 1000 ms, not longer.
        var c = Make(["TON(T1,1000,0);"], ("T1", StructType.Timer));
        c.ScanMicroseconds = 300;
        c.GoToRun();
        c.Advance(999_000);
        Assert.False(Bool(c, "T1.DN"));
        c.Advance(1_500);
        Assert.True(Bool(c, "T1.DN"));
    }

    [Fact]
    public void TofHoldsDoneAfterTheRungGoesFalse()
    {
        var c = Make(["XIC(Go)TOF(T1,200,0);"], ("Go", AtomicType.Bool), ("T1", StructType.Timer));
        c.GoToRun();
        Set(c, "Go", true);
        c.Advance(5_000);
        Assert.True(Bool(c, "T1.DN"));
        Set(c, "Go", false);
        c.Advance(100_000);
        Assert.True(Bool(c, "T1.DN"));
        Assert.True(Bool(c, "T1.TT"));
        c.Advance(150_000);
        Assert.False(Bool(c, "T1.DN"));
    }

    [Fact]
    public void RtoKeepsItsTimeWhenTheRungGoesFalse()
    {
        var c = Make(["XIC(Go)RTO(T1,1000,0);", "XIC(Reset)RES(T1);"],
            ("Go", AtomicType.Bool), ("Reset", AtomicType.Bool), ("T1", StructType.Timer));
        c.GoToRun();
        Set(c, "Go", true);
        c.Advance(400_000);
        Set(c, "Go", false);
        c.Advance(400_000);
        long kept = Int(c, "T1.ACC");
        Assert.InRange(kept, 398, 400);
        Set(c, "Go", true);
        c.Advance(700_000);
        Assert.True(Bool(c, "T1.DN"));
        Set(c, "Reset", true);
        c.Advance(2_000);
        Assert.InRange(Int(c, "T1.ACC"), 0, 2);
    }

    private static void SetInt(Controller controller, string operand, long value) =>
        Operand.Parse(operand).Resolve(null, controller.Tags).SetInteger(value);

    [Fact]
    public void ANegativeTimerPresetFaultsOnlyWhenTheTimerTimes()
    {
        var c = Make(["XIC(Go)TON(T1,1000,0);"], ("Go", AtomicType.Bool), ("T1", StructType.Timer));
        c.GoToRun();
        SetInt(c, "T1.PRE", -5);
        c.Scan();
        Assert.Equal(ControllerMode.Run, c.Mode); // a false rung resets a TON without checking .PRE
        Set(c, "Go", true);
        c.Scan();
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal(4, c.MajorFault!.Type);
        Assert.Equal(34, c.MajorFault.Code);
    }

    [Fact]
    public void TofChecksItsPresetOnlyOnAFalseRung()
    {
        var c = Make(["XIC(Go)TOF(T1,1000,0);"], ("Go", AtomicType.Bool), ("T1", StructType.Timer));
        Set(c, "Go", true);
        c.GoToRun();
        SetInt(c, "T1.PRE", -5);
        c.Scan();
        Assert.Equal(ControllerMode.Run, c.Mode);
        Set(c, "Go", false);
        c.Scan();
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal(34, c.MajorFault!.Code);
    }

    [Fact]
    public void ATimerWithAZeroPresetIsDoneOnTheSecondTrueScan()
    {
        // The first true scan only starts timing; .DN is set after time is accumulated (1756-RM018 TON flow chart).
        var c = Make(["XIC(Go)TON(T1,0,0);"], ("Go", AtomicType.Bool), ("T1", StructType.Timer));
        c.GoToRun();
        c.Scan();
        Set(c, "Go", true);
        c.Scan();
        Assert.True(Bool(c, "T1.TT"));
        Assert.False(Bool(c, "T1.DN"));
        c.Scan();
        Assert.True(Bool(c, "T1.DN"));
        Assert.False(Bool(c, "T1.TT"));
    }

    [Fact]
    public void CounterDoneIsHeldWhileOverflowIsSet()
    {
        var c = Make(["XIC(Pulse)CTU(C1,10,2147483647);"], ("Pulse", AtomicType.Bool), ("C1", StructType.Counter));
        c.GoToRun();
        c.Scan();
        Assert.True(Bool(c, "C1.DN"));
        Set(c, "Pulse", true);
        c.Scan();
        Assert.True(Bool(c, "C1.OV"));
        Assert.True(Bool(c, "C1.DN")); // .ACC is now below .PRE, but .DN keeps its value while .OV is set
    }

    [Fact]
    public void CtuCountsRisingEdgesButNotTheFirstScan()
    {
        var c = Make(["XIC(Pulse)CTU(C1,3,0);"], ("Pulse", AtomicType.Bool), ("C1", StructType.Counter));
        Set(c, "Pulse", true);
        c.GoToRun();
        c.Scan();
        Assert.Equal(0, Int(c, "C1.ACC")); // prescan set .CU, so the rung that was already true does not count
        for (int i = 0; i < 3; ++i)
        {
            Set(c, "Pulse", false);
            c.Scan();
            Set(c, "Pulse", true);
            c.Scan();
        }
        Assert.Equal(3, Int(c, "C1.ACC"));
        Assert.True(Bool(c, "C1.DN"));
    }

    [Fact]
    public void CtuOverflowWrapsAndSetsOv()
    {
        var c = Make(["XIC(Pulse)CTU(C1,10,2147483647);"], ("Pulse", AtomicType.Bool), ("C1", StructType.Counter));
        c.GoToRun();
        c.Scan();
        Set(c, "Pulse", true);
        c.Scan();
        Assert.Equal(int.MinValue, Int(c, "C1.ACC"));
        Assert.True(Bool(c, "C1.OV"));
    }

    [Fact]
    public void OnsFiresOnceForEachRisingEdge()
    {
        var c = Make(["XIC(In)ONS(Store)CTU(C1,100,0);", "XIC(In)ONS(Store2)ADD(N,1,N);"],
            ("In", AtomicType.Bool), ("Store", AtomicType.Bool), ("Store2", AtomicType.Bool),
            ("C1", StructType.Counter), ("N", AtomicType.Dint));
        c.GoToRun();
        c.Scan();
        Set(c, "In", true);
        c.Scan();
        c.Scan();
        c.Scan();
        Assert.Equal(1, Int(c, "N"));
    }

    [Fact]
    public void DintAdditionOverflowWrapsWithAMinorFault()
    {
        var c = Make(["ADD(2147483647,1,N);"], ("N", AtomicType.Dint));
        c.GoToRun();
        c.Scan();
        Assert.Equal(int.MinValue, Int(c, "N"));
        Assert.True(c.Status.V);
        Assert.True(c.Status.MinorFault);
        Assert.Equal(ControllerMode.Run, c.Mode);
    }

    [Fact]
    public void ScanTimesAreKeptUntilTheMaximumIsReset()
    {
        var c = Make(["XIC(A)OTE(B);"], ("A", AtomicType.Bool), ("B", AtomicType.Bool));
        Assert.Equal(0, c.LastScanMicroseconds);
        c.GoToRun();
        c.Advance(5000);
        Assert.Equal(c.ScanMicroseconds, c.LastScanMicroseconds);
        Assert.Equal(c.ScanMicroseconds, c.MaxScanMicroseconds);
        c.ResetMaxScanTime();
        Assert.Equal(0, c.MaxScanMicroseconds);
        Assert.Equal(c.ScanMicroseconds, c.LastScanMicroseconds);
    }

    [Fact]
    public void RealToIntegerRoundsHalfToEven()
    {
        var c = Make(["MOVE(2.5,A)MOVE(3.5,B)MOVE(-2.5,D);"], ("A", AtomicType.Dint), ("B", AtomicType.Dint), ("D", AtomicType.Dint));
        c.GoToRun();
        c.Scan();
        Assert.Equal(2, Int(c, "A"));
        Assert.Equal(4, Int(c, "B"));
        Assert.Equal(-2, Int(c, "D"));
    }

    [Fact]
    public void BitsOfIntegersCanBeAddressed()
    {
        var c = Make(["XIC(Word.3)OTE(Word.31);"], ("Word", AtomicType.Dint));
        Operand.Parse("Word").Resolve(null, c.Tags).SetInteger(8);
        c.GoToRun();
        c.Scan();
        Assert.Equal(unchecked((int)0x80000008), Int(c, "Word"));
    }

    [Theory]
    [InlineData("SINT", "-128", null, -128)]
    [InlineData("SINT", "128", "SINT values are -128 to 127.", 0)]
    [InlineData("SINT", "16#FF", null, -1)]
    [InlineData("INT", "16#1_0000", "INT values are -32768 to 32767.", 0)]
    [InlineData("DINT", "2.5", "DINT values are whole numbers.", 0)]
    [InlineData("DINT", "abc", "\"abc\" is not a number.", 0)]
    [InlineData("BOOL", "1", null, 1)]
    [InlineData("BOOL", "2", "A BOOL is 0 or 1.", 0)]
    public void TagValuesAreTypedAsStudio5000TakesThem(string type, string text, string? problem, long stored)
    {
        var tag = new Tag("T", StructType.Predefined(type)!);
        Assert.Equal(problem, tag.Ref.SetFromText(text));
        Assert.Equal(stored, tag.Ref.IsBoolean ? (tag.Ref.GetBool() ? 1 : 0) : tag.Ref.GetInteger());
    }

    [Fact]
    public void ARealTagTakesAnyNumberAndAPidMemberCanBeSet()
    {
        var pid = new Tag("Loop", StructType.Pid);
        var kp = pid.Ref.Member("KP")!.Value;
        Assert.Null(kp.SetFromText("1.5e1"));
        Assert.Equal("15", kp.Format());
        Assert.NotNull(pid.Ref.SetFromText("1"));
    }

    [Fact]
    public void RemovingAnAliasTagLeavesItsTarget()
    {
        var scope = new TagScope();
        scope.Add(new Tag("Motor", AtomicType.Bool));
        scope.AddAlias("Pump", "Motor");
        Assert.True(scope.Remove("Pump"));
        Assert.Null(scope.FindAlias("Pump"));
        Assert.NotNull(scope.Find("Motor"));
        Assert.False(scope.Remove("Pump"));
    }

    [Fact]
    public void ArrayIndexOutOfRangeIsAMajorFault()
    {
        var c = new Controller(ControllerModel.L16ER);
        c.Tags.Add(new Tag("Values", AtomicType.Dint, 4));
        c.Tags.Add(new Tag("I", AtomicType.Dint));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse("MOVE(1,Values[I]);"));
        program.Routines.Add(routine);
        c.Programs.Add(program);
        c.GoToRun();
        Operand.Parse("I").Resolve(null, c.Tags).SetInteger(4);
        c.Scan();
        Assert.Equal(ControllerMode.Faulted, c.Mode);
        Assert.Equal(4, c.MajorFault!.Type);
        Assert.Equal(20, c.MajorFault.Code);
    }

    [Fact]
    public void VerifyReportsWrongOperands()
    {
        var c = new Controller(ControllerModel.L16ER);
        c.Tags.Add(new Tag("N", AtomicType.Dint));
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.Add(Rung.Parse("XIC(N)OTE(Missing)FOO(1);"));
        program.Routines.Add(routine);
        c.Programs.Add(program);
        var errors = c.Verify();
        Assert.Equal(3, errors.Count);
        Assert.NotEmpty(c.GoToRun());
        Assert.Equal(ControllerMode.Program, c.Mode);
    }

    [Fact]
    public void EmbeddedIoIsOneModuleInSlotOneWithInputAndOutputTags()
    {
        var c = new Controller(ControllerModel.L16ER);
        var module = Assert.Single(c.Modules);
        Assert.Equal("Embedded Discrete_IO", module.Name);
        Assert.Equal(1, module.Slot);
        Assert.Equal("Local:1:I", module.InputTag.Name);
        Assert.Equal("Local:1:O", module.OutputTag!.Name);
        var discrete = (DiscreteModule)module;
        Assert.Equal(16, discrete.FieldInputs.Length);
        Assert.Equal(16, discrete.FieldOutputs.Length);
    }

    [Fact]
    public void InputsArriveAtTheRpiAndOutputsOnlyInRun()
    {
        var c = Make(["XIC(Local:1:I.Data.0)OTE(Local:1:O.Data.5);"]);
        var inputs = (DiscreteModule)c.Modules[0];
        var outputs = (DiscreteModule)c.Modules[0];
        c.GoToRun();
        inputs.FieldInputs[0] = true;
        c.Advance(45_000); // two 20 ms RPIs: the input arrives, then the output goes out
        Assert.True(outputs.FieldOutputs[5]);
        c.GoToProgram();
        Assert.False(outputs.FieldOutputs[5]);
    }

    [Fact]
    public void L5xRoundTrips()
    {
        var c = Make(["XIC(Go)TON(T1,1500,0);", "XIC(T1.DN)OTE(Done);"],
            ("Go", AtomicType.Bool), ("T1", StructType.Timer), ("Done", AtomicType.Bool));
        c.Programs[0].Routines[0].Rungs[0].Comment = "Start the timer";
        string xml = L5xFile.Save(c);
        var back = L5xFile.Load(xml);
        Assert.Empty(back.Verify());
        Assert.Equal(1500, Int(back, "T1.PRE"));
        Assert.Equal("XIC(T1.DN)OTE(Done);", back.Programs[0].Routines[0].Rungs[1].Text);
        Assert.Equal("Start the timer", back.Programs[0].Routines[0].Rungs[0].Comment);
    }
}
