// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using PLCSim.Core.Station;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The Micro820: its instructions (2080-RM001), its scan and I/O (2080-UM005), and its wiring.</summary>
public sealed class Micro820Tests
{
    /// <summary>A controller with power and no station, running rungs with variables given as "Name TYPE".</summary>
    private static Controller Make(string variables, params string[] rungs)
    {
        var c = MicroProjects.Create("Test");
        foreach (string[] v in variables.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim().Split(' ')))
        {
            c.Tags.Add(new Tag(v[0], c.UserTypes.Find(v[1])!));
        }
        c.Programs[0].Routines[0].Rungs.Clear();
        c.Programs[0].Routines[0].Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        return c;
    }

    private static Controller Run(string variables, params string[] rungs)
    {
        var c = Make(variables, rungs);
        Assert.Empty(c.GoToRun());
        return c;
    }

    private static DataRef At(Controller c, string name) => Operand.Parse(name).Resolve(c.Programs[0].Tags, c.Tags);

    private static bool On(Controller c, string name) => At(c, name).GetBool();

    private static long Value(Controller c, string name) => At(c, name).GetInteger();

    private static void Set(Controller c, string name, bool value)
    {
        At(c, name).SetBool(value);
        c.Advance(1000);
    }

    private static string Problem(string variables, string rung) => string.Join("|", Make(variables, rung).Verify());

    [Theory]
    [InlineData("T#3s", 3000)]
    [InlineData("t#1m30s", 90_000)]
    [InlineData("T#250ms", 250)]
    [InlineData("TIME#1h2m3s4ms", 3_723_004)]
    [InlineData("T#1.5s", 1500)]
    public void TimesAreReadAndWritten(string text, long milliseconds)
    {
        Assert.True(TimeText.TryParse(text, out long value));
        Assert.Equal(milliseconds, value);
        Assert.True(TimeText.TryParse(TimeText.Format(value), out long again));
        Assert.Equal(milliseconds, again);
    }

    [Theory]
    [InlineData("T#")]
    [InlineData("T#3")]
    [InlineData("3s")]
    [InlineData("T#1194h")]
    public void WhatIsNotATimeIsRefused(string text) => Assert.False(TimeText.TryParse(text, out _));

    [Fact]
    public void TonPassesQAlongTheRungAfterItsTime()
    {
        var c = Run("Go BOOL, T TON, Done BOOL", "XIC(Go)TON(T,T#100ms)OTE(Done);");
        Set(c, "Go", true);
        c.Advance(90_000);
        Assert.False(On(c, "Done"));
        Assert.InRange(Value(c, "T.ET"), 85, 95);
        c.Advance(20_000);
        Assert.True(On(c, "Done"));
        Assert.Equal(100, Value(c, "T.ET"));
        Set(c, "Go", false);
        Assert.False(On(c, "Done"));
        Assert.Equal(0, Value(c, "T.ET"));
    }

    [Fact]
    public void TofHoldsQForItsTimeAfterTheRungTurnsOff()
    {
        var c = Run("Go BOOL, T TOF, Done BOOL", "XIC(Go)TOF(T,T#100ms)OTE(Done);");
        c.Advance(5000);
        Assert.False(On(c, "Done"));
        Set(c, "Go", true);
        Assert.True(On(c, "Done"));
        Set(c, "Go", false);
        c.Advance(80_000);
        Assert.True(On(c, "Done"));
        c.Advance(30_000);
        Assert.False(On(c, "Done"));
    }

    [Fact]
    public void TpGivesOnePulseWhateverTheRungDoesMeanwhile()
    {
        var c = Run("Go BOOL, T TP, Done BOOL", "XIC(Go)TP(T,T#100ms)OTE(Done);");
        Set(c, "Go", true);
        Set(c, "Go", false);
        Set(c, "Go", true);
        c.Advance(80_000);
        Assert.True(On(c, "Done"));
        c.Advance(30_000);
        Assert.False(On(c, "Done"));
        Assert.Equal(100, Value(c, "T.ET"));
        Set(c, "Go", false);
        Assert.Equal(0, Value(c, "T.ET"));
    }

    [Fact]
    public void ATimerAJumpSkipsKeepsItsTime()
    {
        var c = Run("Go BOOL, Skip BOOL, T TON, Done BOOL", "XIC(Skip)JMP(Past);", "XIC(Go)TON(T,T#100ms)OTE(Done);", "LBL(Past)XIC(Go);");
        Set(c, "Go", true);
        Set(c, "Skip", true);
        c.Advance(300_000);
        Assert.False(On(c, "Done"));
        Set(c, "Skip", false);
        Assert.True(On(c, "Done"));
    }

    [Fact]
    public void CountersCountRisingEdgesAndResetWins()
    {
        var c = Run("Go BOOL, Clear BOOL, C CTU, Full BOOL", "XIC(Go)CTU(C,Clear,3)OTE(Full);");
        for (int i = 0; i < 4; ++i)
        {
            Assert.Equal(i >= 3, On(c, "Full"));
            Set(c, "Go", true);
            c.Advance(5000);
            Set(c, "Go", false);
        }
        Assert.Equal(3, Value(c, "C.CV"));
        Set(c, "Clear", true);
        Set(c, "Go", true);
        Assert.Equal(0, Value(c, "C.CV"));
        Assert.False(On(c, "Full"));

        c = Run("Go BOOL, Load BOOL, C CTD, Empty BOOL", "XIC(Go)CTD(C,Load,2)OTE(Empty);");
        Set(c, "Load", true);
        Set(c, "Load", false);
        Assert.False(On(c, "Empty"));
        for (int i = 0; i < 2; ++i)
        {
            Set(c, "Go", true);
            Set(c, "Go", false);
        }
        Assert.True(On(c, "Empty"));
    }

    [Fact]
    public void CountingUpAndDownInOneScanCancelsAtTheEndsToo()
    {
        var c = Run("Up BOOL, Down BOOL, Clear BOOL, Load BOOL, C CTUD, Full BOOL", "XIC(Up)CTUD(C,Down,Clear,Load,3)OTE(Full);");
        void Both()
        {
            At(c, "Up").SetBool(true);
            Set(c, "Down", true);
            At(c, "Up").SetBool(false);
            Set(c, "Down", false);
        }
        Both();
        Assert.Equal(0, Value(c, "C.CV"));
        Set(c, "Load", true);
        Set(c, "Load", false);
        Both();
        Assert.Equal(3, Value(c, "C.CV"));
        At(c, "Clear").SetBool(true);
        Set(c, "Load", true);
        Assert.Equal(0, Value(c, "C.CV")); // RESET wins over LOAD
    }

    [Fact]
    public void TofStartsAgainWhenTheRungComesBackAndHoldsEtAtTheEnd()
    {
        var c = Run("Go BOOL, T TOF, Done BOOL", "XIC(Go)TOF(T,T#100ms)OTE(Done);");
        Set(c, "Go", true);
        Set(c, "Go", false);
        c.Advance(60_000);
        Set(c, "Go", true);
        Assert.Equal(0, Value(c, "T.ET"));
        Set(c, "Go", false);
        c.Advance(60_000);
        Assert.True(On(c, "Done"));
        c.Advance(60_000);
        Assert.False(On(c, "Done"));
        Assert.Equal(100, Value(c, "T.ET"));
    }

    [Fact]
    public void AReturnEndsTheProgramAfterItsRung()
    {
        var c = Run("Stop BOOL, A BOOL, B BOOL, D BOOL", "[XIC(Stop)RET(),OTE(A)];", "OTE(B);");
        Assert.Empty(c.Verify());
        c.Advance(2000);
        Assert.True(On(c, "A") && On(c, "B"));
        At(c, "A").SetBool(false);
        At(c, "B").SetBool(false);
        Set(c, "Stop", true);
        Assert.True(On(c, "A"));
        Assert.False(On(c, "B"));
        Assert.Null(c.MajorFault);
        Assert.Contains("must be the last thing", Problem("A BOOL, B BOOL", "XIC(A)RET()OTE(B);"));
    }

    [Fact]
    public void LatchesDifferWhenBothInputsAreOn()
    {
        var c = Run("S BOOL, R BOOL, A SR, B RS, X BOOL, Y BOOL", "XIC(S)SR(A,R)OTE(X);", "XIC(S)RS(B,R)OTE(Y);");
        Set(c, "S", true);
        Set(c, "S", false);
        Assert.True(On(c, "X") && On(c, "Y"));
        Set(c, "S", true);
        Set(c, "R", true);
        Assert.True(On(c, "X"));
        Assert.False(On(c, "Y"));
    }

    [Fact]
    public void EdgeContactsCoilsAndTriggersLastOneScan()
    {
        var c = Run("Go BOOL, A DINT, B DINT, D DINT, E BOOL, T R_TRIG, N BOOL",
            "P_CONTACT(Go)ADD(A,1,A);", "XIC(Go)R_TRIG(T)ADD(B,1,B);", "XIC(Go)N_COIL(E);", "XIC(E)ADD(D,1,D);", "XIC(Go)REV_COIL(N);");
        Set(c, "Go", true);
        c.Advance(10_000);
        Assert.Equal((1, 1, 0), (Value(c, "A"), Value(c, "B"), Value(c, "D")));
        Assert.False(On(c, "N"));
        Set(c, "Go", false);
        c.Advance(10_000);
        Assert.Equal(1, Value(c, "D"));
        Assert.True(On(c, "N"));
    }

    [Fact]
    public void ABlockWithItsEnableOffDoesNothing()
    {
        var c = Run("Go BOOL, A DINT, Q BOOL", "XIC(Go)MOVE(5,A)OTE(Q);");
        c.Advance(2000);
        Assert.Equal(0, Value(c, "A"));
        Assert.False(On(c, "Q"));
        Set(c, "Go", true);
        Assert.Equal(5, Value(c, "A"));
        Assert.True(On(c, "Q"));
    }

    [Fact]
    public void FunctionsFollowTheirDescriptions()
    {
        var c = Run("A DINT, B DINT, L DINT, R REAL, S REAL, U UINT, T TIME, X BOOL, Sc SCALER",
            "MOD(7,0,A);", "MOD(-7,3,B);", "LIMIT(0,12,10,L);", "SQRT(-4.0,R);", "ANY_TO_REAL(A,S);", "ANY_TO_UINT(1256.9,U);",
            "ANY_TO_TIME(1256.3,T);", "ANY_TO_BOOL(10,X);", "SCALER(Sc,2048.0,0.0,4096.0,0.0,150.0);");
        c.Advance(1000);
        Assert.Equal((-1, -1, 10, 1256, 1256), (Value(c, "A"), Value(c, "B"), Value(c, "L"), Value(c, "U"), Value(c, "T")));
        Assert.Equal(0, At(c, "R").GetReal());
        Assert.Equal(-1, At(c, "S").GetReal());
        Assert.Equal(75, At(c, "Sc.Output").GetReal());
        Assert.True(On(c, "X"));
    }

    [Theory]
    [InlineData("A DINT, R REAL", "ADD(A,R,A);", "ANY_TO")]
    [InlineData("R REAL", "ADD(R,1,R);", "decimal point")]
    [InlineData("T TON", "TON(T,3000);", "T#3s")]
    [InlineData("U USINT", "MOVE(300,U);", "range")]
    [InlineData("A DINT", "XIC(Local:1:I.Data.0);", "does not exist")]
    [InlineData("A DINT", "OTE(_IO_EM_DI_00);", "cannot write")]
    [InlineData("A DINT", "OTE(_SYSVA_FIRST_SCAN);", "cannot write")]
    [InlineData("A DINT", "ONS(A.0);", "not an instruction")]
    [InlineData("T TIMER", "XIC(A);", "")]
    public void TheVerifierExplainsWhatAMicro820CannotDo(string variables, string rung, string expected)
    {
        if (0 == expected.Length)
        {
            Assert.Null(MicroProjects.Create("X").UserTypes.Find("TIMER"));
            return;
        }
        Assert.Contains(expected, Problem(variables, rung), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ASIN(X,Y)", 1.5, 0)]
    [InlineData("ACOS(X,Y)", -1.5, 0)]
    [InlineData("ACOS(X,Y)", 1, 0)]
    [InlineData("ASIN(X,Y)", 1, 1.5707964)]
    [InlineData("TAN(X,Y)", 1.5707964, 1e38)]
    [InlineData("TAN(X,Y)", -1.5707964, 1e38)]
    [InlineData("TAN(X,Y)", 4.712389, 1e38)]
    [InlineData("TAN(X,Y)", 0.7853982, 1)]
    [InlineData("TAN(X,Y)", 1.57, 1255.7656)]
    public void FunctionsGiveTheirStatedResultsForInputsTheyCannotTake(string rung, double input, double expected)
    {
        var c = Run("X REAL, Y REAL", rung + ";");
        At(c, "X").SetReal((float)input);
        c.Advance(1000);
        Assert.Equal(expected, At(c, "Y").GetReal(), Math.Max(1e-5, Math.Abs(expected) * 1e-3));
    }

    [Theory]
    [InlineData("DINT", 1256, 1256)]
    [InlineData("REAL", 1256.3, 1256)]
    [InlineData("DINT", -5, 4_294_967_295)]
    [InlineData("REAL", 1e12, 4_294_967_295)]
    public void ANumberThatCannotBeATimeConvertsToTheInvalidTime(string type, double input, long expected)
    {
        var c = Run($"X {type}, T TIME", "ANY_TO_TIME(X,T);");
        if ("REAL" == type)
        {
            At(c, "X").SetReal((float)input);
        }
        else
        {
            At(c, "X").SetInteger((long)input);
        }
        c.Advance(1000);
        Assert.Equal(expected, Value(c, "T"));
    }

    [Theory]
    [InlineData("LT")]
    [InlineData("LE")]
    [InlineData("GT")]
    [InlineData("GE")]
    public void OnlyEqualAndNotEqualCompareBools(string mnemonic)
    {
        Assert.Contains("does not compare BOOL", Problem("A BOOL, B BOOL, Q BOOL", $"{mnemonic}(A,B)OTE(Q);"));
        Assert.Empty(Problem("A BOOL, B BOOL, Q BOOL", "EQ(A,B)OTE(Q);"));
        Assert.Empty(Problem("A BOOL, B BOOL, Q BOOL", "NE(A,B)OTE(Q);"));
    }

    [Fact]
    public void ALogixControllerDoesNotTakeMicro800Values()
    {
        var c = new Controller(ControllerModel.L16ER);
        c.Tags.Add(new Tag("A", AtomicType.Dint));
        var program = new Program("P");
        program.Routines.Add(new Routine("MainRoutine") { Rungs = { Rung.Parse("MOVE(T#3s,A);"), Rung.Parse("P_CONTACT(A.0);") } });
        c.Programs.Add(program);
        Assert.Equal(2, c.Verify().Count);
        Assert.Null(c.UserTypes.Find("TIME"));
    }

    [Fact]
    public void InputsAreReadBeforeTheProgramsAndOutputsWrittenAfterThem()
    {
        var c = Run("", "XIC(_IO_EM_DI_04)OTE(_IO_EM_DO_02);", "MOVE(_IO_EM_AI_00,_IO_EM_AO_00);");
        c.Micro820!.FieldInputs[4] = true;
        c.Micro820.FieldVolts[0] = 5;
        c.Scan();
        Assert.True(c.Micro820.FieldOutputs[2]);
        Assert.Equal(2048, Value(c, "_IO_EM_AI_00"));
        Assert.Equal(5, c.Micro820.OutputVolts, 0.01);
        c.GoToProgram();
        Assert.False(c.Micro820.FieldOutputs[2]);
        Assert.Equal(5, c.Micro820.OutputVolts, 0.01);
        c.Micro820.FieldInputs[4] = false;
        c.Advance(50_000);
        Assert.True(On(c, "_IO_EM_DI_04")); // held in Program mode
    }

    [Fact]
    public void TheFirstScanBitIsOnForOneScan()
    {
        var c = Run("N DINT", "XIC(_SYSVA_FIRST_SCAN)ADD(N,1,N);");
        c.Advance(20_000);
        Assert.Equal(1, Value(c, "N"));
        c.GoToProgram();
        Assert.Empty(c.GoToRun());
        c.Advance(20_000);
        Assert.Equal(2, Value(c, "N"));
    }

    // Wiring ------------------------------------------------------------------------------------------------------

    private static void Step(Station station, long microseconds)
    {
        for (long t = 0; t < microseconds; t += 10_000)
        {
            station.Solve();
            foreach (var micro in station.Micro820s)
            {
                micro.Controller.Advance(10_000);
            }
        }
        station.Solve();
    }

    [Fact]
    public void TheWiredExampleStartsTimesAndStops()
    {
        var station = MicroProjects.CreateExampleBench();
        station.Solve();
        var c = station.Micro820s.Single().Controller;
        Assert.True(c.IsPowered);
        Assert.False(station.HasShort);
        Assert.Empty(c.GoToRun());
        var start = (Switch)station.Part("PB1");
        var stop = (Switch)station.Part("PB2");
        var motor = (Light)station.Part("LT1");
        var time = (Light)station.Part("LT2");
        Step(station, 50_000);
        Assert.False(motor.Lit);
        start.Actuated = true;
        Step(station, 50_000);
        start.Actuated = false;
        Step(station, 50_000);
        Assert.True(motor.Lit);
        Assert.False(time.Lit);
        Step(station, 3_100_000);
        Assert.True(time.Lit);
        stop.Actuated = true;
        Step(station, 50_000);
        Assert.False(motor.Lit || time.Lit);
    }

    [Fact]
    public void ARelayOutputNeedsItsCommonWired()
    {
        var station = MicroProjects.CreateExampleBench();
        station.Wires.RemoveAll(wire => "PLC1.CM0" == wire.To.ToString() || "PLC1.CM0" == wire.From.ToString());
        station.Solve();
        Assert.Empty(station.Micro820s.Single().Controller.GoToRun());
        ((Switch)station.Part("PB1")).Actuated = true;
        Step(station, 50_000);
        Assert.True(station.Micro820s.Single().Io.FieldOutputs[0]);
        Assert.False(((Light)station.Part("LT1")).Lit);
    }

    [Fact]
    public void Inputs4To11WorkEitherWayRoundAndInputs0To3OnlyAt24Volts()
    {
        var station = Bench.Create();
        station.AddPart(PartKind.Micro820, 0, 0);
        var io = station.Micro820s.Single().Io;
        Assert.True(station.TryPatch("PS.+V", "PLC1.+DC24") && station.TryPatch("PS.-V", "PLC1.-DC24(2)"));
        Assert.True(station.TryPatch("PS.+V", "PLC1.COM0") && station.TryPatch("PS.-V", "PLC1.I-04") && station.TryPatch("PS.-V", "PLC1.I-00"));
        station.Solve();
        Assert.True(io.FieldInputs[4]);
        Assert.False(io.FieldInputs[0]);
        station.Wires.RemoveAll(wire => "PLC1.I-00" == wire.To.ToString());
        station.TryPatch("PS.+V", "PLC1.I-00");
        station.Solve();
        Assert.True(io.FieldInputs[0]);
    }

    [Fact]
    public void APotentiometerSetsAnAnalogInputAndAVoltmeterReadsTheOutput()
    {
        var station = Bench.Create();
        station.AddPart(PartKind.Micro820, 0, 0);
        var knob = (Potentiometer)station.AddPart(PartKind.All.Single(k => "Potentiometer" == k.Key), 0, 0).Part;
        var meter = (Voltmeter)station.AddPart(PartKind.All.Single(k => "Voltmeter" == k.Key), 0, 0).Part;
        foreach (var (a, b) in new[] { ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PLC1.+DC10", "POT1.+"), ("PLC1.-DC24", "POT1.-"), ("POT1.W", "PLC1.I-02"),
            ("PLC1.VO-0", "VM1.+"), ("PS.-V", "VM1.-") })
        {
            Assert.True(station.TryPatch(a, b), a);
        }
        var c = station.Micro820s.Single().Controller;
        c.Programs[0].Routines[0].Rungs[0] = Rung.Parse("MOVE(_IO_EM_AI_02,_IO_EM_AO_00);");
        station.Solve();
        Assert.Empty(c.GoToRun());
        knob.Knob = 0.25;
        Step(station, 30_000);
        Assert.Equal(2.5, meter.Reading!.Value, 0.01);
    }

    [Fact]
    public void WithoutPowerItStopsAndLosesItsVariablesAndThenRunsAgain()
    {
        var station = MicroProjects.CreateExampleBench();
        station.Solve();
        var c = station.Micro820s.Single().Controller;
        c.Tags.Add(new Tag("Kept", AtomicType.Dint));
        Assert.Empty(c.GoToRun());
        ((Switch)station.Part("PB1")).Actuated = true;
        Step(station, 50_000);
        ((Switch)station.Part("PB1")).Actuated = false;
        At(c, "Kept").SetInteger(7);
        ((Supply24)station.Part("PS")).On = false;
        Step(station, 50_000);
        Assert.False(c.IsPowered);
        Assert.NotEmpty(c.GoToRun());
        ((Supply24)station.Part("PS")).On = true;
        Step(station, 50_000);
        Assert.Equal(ControllerMode.Run, c.Mode);
        Assert.False(On(c, "Motor"));
        Assert.Equal(0, Value(c, "Kept"));
    }

    [Fact]
    public void ABenchIsSavedWithItsPartsProgramsAndLeads()
    {
        var station = MicroProjects.CreateExampleBench();
        station.AddPart(PartKind.Micro820, 130, 420);
        var c = station.Micro820s.First().Controller;
        c.Tags.Add(new Tag("Limit", AtomicType.Uint));
        c.Tags.Add(new Tag("Wait", AtomicType.Time));
        At(c, "Limit").SetInteger(50_000);
        At(c, "Wait").SetInteger(2500);
        string xml = L5xFile.SaveBench(station);
        Assert.True(L5xFile.IsBench(xml));
        var again = Bench.Create();
        Assert.Empty(L5xFile.RestoreStation(xml, again));
        Assert.Equal(xml, L5xFile.SaveBench(again));
        var loaded = again.Micro820s.First().Controller;
        Assert.Equal((50_000, 2500), (Value(loaded, "Limit"), Value(loaded, "Wait")));
        again.Solve();
        Assert.Empty(loaded.GoToRun());
        Assert.Equal(50_000, Value(loaded, "Limit")); // the first power-up of a bench clears nothing
        Assert.Equal(3, L5xFile.LoadMicroProgram(xml, out _).Programs[0].Routines[0].Rungs.Count);
    }

    [Fact]
    public void TheSortingBenchSendsMetalPartsToTheSlide()
    {
        var station = MicroProjects.CreateSortingBench();
        station.Solve();
        var c = station.Micro820s.Single().Controller;
        Assert.Empty(c.GoToRun());
        var conveyor = (Conveyor)station.Part("CV1");
        void Go(double seconds)
        {
            for (double t = 0; t < seconds; t += 0.016)
            {
                station.Solve();
                c.Advance(16_000);
                station.Advance(0.016);
                station.Solve();
            }
        }
        Assert.True(conveyor.Place(isMetal: true));
        Assert.False(conveyor.Place(isMetal: false));
        Go(1);
        Assert.Equal(0, conveyor.Items[0].Position); // the switch is off
        ((Switch)station.Part("SS1")).Actuated = true;
        foreach (bool metal in new[] { false, true, false })
        {
            Go(2.5);
            Assert.True(conveyor.Place(metal));
        }
        Go(8);
        Assert.Equal(((2, 0), (0, 2)), (conveyor.OnSlide, conveyor.OffEnd));
        Assert.Equal(4, Value(c, "Parts.CV"));
    }

    [Fact]
    public void AMicro820CanStandAtTheLabStationToo()
    {
        var lab = new Controller(ControllerModel.L16ER);
        var station = LabStation.Create(lab);
        station.AddPart(PartKind.Micro820, 1510, 10);
        station.AddPart(PartKind.All.Single(k => "ButtonOpen" == k.Key), 1100, 300);
        station.Micro820s.Single().Load(MicroProjects.CreateExample("X"));
        // Its power comes from the terminal strip.
        Assert.True(station.TryPatch("TB.24V", "PLC1.+DC24") && station.TryPatch("TB.0V", "PLC1.-DC24(2)"));
        string xml = L5xFile.Save(lab, station);
        var restored = LabStation.Create(L5xFile.Load(xml, out var warnings));
        Assert.Empty(L5xFile.RestoreStation(xml, restored));
        restored.Solve();
        Assert.True(restored.Micro820s.Single().Controller.IsPowered);
        Assert.Equal(3, restored.Micro820s.Single().Controller.Programs[0].Routines[0].Rungs.Count);
        Assert.Throws<FormatException>(() => L5xFile.LoadMicroProgram(L5xFile.Save(lab), out _));
        restored.RemovePart(restored.Added[0]);
        Assert.Empty(restored.PatchLeads);
    }
}
