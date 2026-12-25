// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.IO;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using PLCSim.Core.Station;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The 1734-IK (1734-UM006), the 2080-MOT-HSC (2080-UM004), and the 2080-LC20-20QBB with PWM (2080-RM001).</summary>
public sealed class CounterModuleTests
{
    private static T Add<T>(Station station, string key) where T : Part => (T)station.AddPart(PartKind.All.Single(k => key == k.Key), 0, 0).Part;

    private static void Wire(Station station, params string[] leads)
    {
        foreach (string lead in leads)
        {
            string[] ends = lead.Split('>');
            Assert.True(station.TryPatch(ends[0], ends[1]), lead);
        }
    }

    private static void Go(Station station, double seconds, params Controller[] controllers)
    {
        for (int i = 0; i < (int)Math.Round(seconds * 50); ++i)
        {
            station.Run(controllers, 20_000);
        }
    }

    private static long Value(Controller c, string tag) => Operand.Parse(tag).Resolve(null, c.Tags).GetInteger();

    /// <summary>The lab station with a 1734-IK and a fast encoder motor wired to it.</summary>
    private static (Station Station, Controller Controller, CounterModule Module) Lab(CounterSettings settings, bool isFast = true)
    {
        var c = new Controller(ControllerModel.L16ER);
        var station = LabStation.Create(c);
        var counter = Add<CounterTerminals>(station, "Counter1734");
        counter.Module.Settings = settings;
        Add<EncoderMotor>(station, isFast ? "FastEncoderMotor" : "EncoderMotor");
        Wire(station, "TB.24V>ME1.24V", "TB.0V>ME1.0V", "ME1.A>CT4.A", "ME1.B>CT4.B", "ME1.Z>CT4.Z", "TB.0V>CT4.Aret", "CT4.Aret>CT4.Bret", "CT4.Bret>CT4.Zret");
        return (station, c, counter.Module);
    }

    [Fact]
    public void APulseTrainHasEveryEdgeOnceWhereverTheStepsEnd()
    {
        foreach (double by in new[] { 0.01, 0.13, 0.25, 0.5, 1.7, -0.01, -0.25, -0.5, -1.7 })
        {
            double place = 0.875;
            bool on = new PulseTrain(place, place, 0.25, 0.5).IsOnAt(place);
            int edges = 0;
            for (int i = 0; i < 400; ++i)
            {
                var train = new PulseTrain(place, place + by, 0.25, 0.5);
                foreach (var (at, now) in train.Edges())
                {
                    Assert.InRange(at, 0, 1);
                    Assert.NotEqual(on, now);
                    on = now;
                    ++edges;
                }
                place += by;
                Assert.Equal(new PulseTrain(place, place, 0.25, 0.5).IsOnAt(place), on);
            }
            Assert.InRange(edges, 2 * Math.Abs(400 * by) - 2, 2 * Math.Abs(400 * by) + 2);
        }
    }

    [Theory]
    [InlineData(CounterKind.EncoderX1, 1)]
    [InlineData(CounterKind.EncoderX2, 2)]
    [InlineData(CounterKind.EncoderX4, 4)]
    public void The1734CountsAFastEncoderBothWays(CounterKind kind, int perCycle)
    {
        var (station, c, module) = Lab(new CounterSettings(kind, FilterHertz: 5000));
        Wire(station, "TB.24V>ME1.M+", "TB.0V>ME1.M-");
        Go(station, 3, c);
        var motor = (EncoderMotor)station.Part("ME1");
        Assert.Equal(1000, motor.Hertz, 1.0);
        // The motor nears its speed with a time constant, so it is that much behind.
        Assert.Equal((3 - EncoderMotor.TimeConstant) * 1000 * perCycle, module.Present, 5.0 * perCycle);
        Assert.InRange(module.Present - Value(c, "Local:4:I.PresentData"), 0, 80 * perCycle); // the tag is an RPI old at most
        station.Wires.RemoveAll(wire => wire.To.Name.StartsWith("M", StringComparison.Ordinal));
        Go(station, 3, c);
        long top = module.Present;
        Wire(station, "TB.0V>ME1.M+", "TB.24V>ME1.M-");
        Go(station, 1, c);
        Assert.InRange(module.Present, top - 1000 * perCycle, top - 500 * perCycle);
    }

    [Fact]
    public void TheDefault50HertzFilterStopsAFastEncoder()
    {
        var (station, c, module) = Lab(new CounterSettings(CounterKind.EncoderX1));
        Wire(station, "TB.24V>ME1.M+", "TB.0V>ME1.M-");
        Go(station, 1, c);
        long early = module.Present; // some cycles pass while the motor is still slow
        Go(station, 2, c);
        Assert.Equal(early, module.Present);
        Assert.InRange(early, 0, 30);
    }

    [Fact]
    public void TheDefaultFilterLetsASlowEncoderThrough()
    {
        var (station, c, module) = Lab(new CounterSettings(CounterKind.EncoderX4), isFast: false);
        Wire(station, "TB.24V>ME1.M+", "TB.0V>ME1.M-");
        Go(station, 5, c);
        Assert.InRange(module.Present, 4 * 8 * 5 - 2, 4 * 8 * 5 + 2);
    }

    [Fact]
    public void ItsCountRollsOverAndTheControlBitsClearAndPresetIt()
    {
        var (station, c, module) = Lab(new CounterSettings(CounterKind.EncoderX1, 5000, Rollover: 100, Preset: 60), isFast: false);
        Wire(station, "TB.0V>ME1.M+", "TB.24V>ME1.M-");
        Go(station, 1, c);
        Assert.InRange(module.Present, 91, 93); // back from 0 to 99
        var program = new Program("MainProgram");
        program.Routines.Add(new Routine(program.MainRoutineName) { Rungs = { Rung.Parse("MOVE(Bits,Local:4:O.Control);") } });
        c.Programs.Add(program);
        c.Tags.Add(new Tag("Bits", AtomicType.Dint));
        Operand.Parse("Bits").Resolve(null, c.Tags).SetInteger(2);
        Assert.Empty(c.GoToRun());
        Go(station, 0.5, c);
        Assert.Equal(60, module.Present);
        Operand.Parse("Bits").Resolve(null, c.Tags).SetInteger(1);
        Go(station, 0.5, c);
        Assert.Equal((0, 0), (module.Present, Value(c, "Local:4:I.PresentData")));
        c.GoToProgram();
        Go(station, 1, c);
        Assert.InRange(module.Present, 91, 93); // the bits are off outside Run, and the module goes on counting
    }

    [Theory]
    [InlineData(1, 8)]
    [InlineData(4, 8)]
    public void ZStoresTheCountOnceEachTurn(int storeMode, int perTurn)
    {
        var (station, c, module) = Lab(new CounterSettings(CounterKind.EncoderX1, 5000, storeMode), isFast: false);
        Wire(station, "TB.24V>ME1.M+", "TB.0V>ME1.M-");
        Go(station, 1.5, c);
        long first = module.Stored;
        Go(station, 1, c);
        Assert.Equal(1 == storeMode ? first + perTurn : perTurn, module.Stored);
        Go(station, 0.1, c);
        Assert.Equal(1 == storeMode ? 21 : 5, module.Present, 1.0);
        Assert.NotEqual(0, Value(c, "Local:4:I.Status") & (3 * CounterModule.StoredCount));
    }

    [Fact]
    public void RateMeasurementGivesTheFrequency()
    {
        var (station, c, module) = Lab(new CounterSettings(CounterKind.RateMeasurement, 5000, SampleMilliseconds: 500));
        Go(station, 1, c);
        Assert.Equal(CounterModule.ZeroFrequency, Value(c, "Local:4:I.Status") & CounterModule.ZeroFrequency);
        Wire(station, "TB.24V>ME1.M+", "TB.0V>ME1.M-");
        Go(station, 4, c);
        Assert.Equal((1000.0, 500.0), (module.Present, module.Stored));
        ((EncoderMotor)station.Part("ME1")).Loaded = true;
        Go(station, 4, c);
        Assert.Equal(700, module.Present, 2.0);
        Assert.Equal(0, Value(c, "Local:4:I.Status") & CounterModule.ZeroFrequency);
    }

    [Fact]
    public void InCounterModeBSetsTheDirection()
    {
        var (station, c, module) = Lab(new CounterSettings(), isFast: false);
        station.Wires.RemoveAll(wire => "CT4.B" == wire.To.ToString());
        Wire(station, "TB.24V>ME1.M+", "TB.0V>ME1.M-");
        Go(station, 2, c);
        long up = module.Present;
        Assert.InRange(up, 15, 17);
        Wire(station, "TB.24V>CT4.B");
        Go(station, 1, c);
        Assert.InRange(module.Present, up - 9, up - 7);
        ((Fixture)station.Part("ANALOG")).On = false; // the station's own switch
        Go(station, 0.1, c);
        Assert.Equal(0, module.Present);
    }

    [Fact]
    public void ACounterModuleIsSavedWithItsSettingsAndTakesItsTagsWithIt()
    {
        var settings = new CounterSettings(CounterKind.EncoderX4, 0, 3, true, 5000, 12, 250, 10);
        var (station, c, _) = Lab(settings);
        Add<CounterTerminals>(station, "Counter1734").Module.Settings = settings with { Preset = 7 };
        string xml = L5xFile.Save(c, station);
        var loaded = L5xFile.Load(xml);
        var again = LabStation.Create(loaded);
        Assert.Empty(L5xFile.RestoreStation(xml, again));
        Assert.Equal(settings, ((CounterTerminals)again.Part("CT4")).Module.Settings);
        Assert.Equal(7, ((CounterTerminals)again.Part("CT5")).Module.Settings.Preset);
        Assert.Equal(xml, L5xFile.Save(loaded, again));
        Assert.NotNull(loaded.Tags.Find("Local:5:I"));
        again.RemovePart(again.Added.Single(added => "CT5" == added.Part.Id));
        Assert.Null(loaded.Tags.Find("Local:5:I"));
        Assert.Null(loaded.Tags.Find("Local:5:O"));
        Assert.Equal("CT5", Add<CounterTerminals>(again, "Counter1734").Id);
    }

    [Fact]
    public void TheControllerTakesSixModulesAndABenchNone()
    {
        var (station, _, _) = Lab(new CounterSettings());
        var kind = PartKind.All.Single(k => "Counter1734" == k.Key);
        for (int slot = 5; slot <= LabStation.LastSlot; ++slot)
        {
            Assert.Equal($"CT{slot}", station.AddPart(kind, 0, 0).Part.Id);
        }
        Assert.NotNull(kind.WhyNot(station));
        Assert.Throws<InvalidOperationException>(() => station.AddPart(kind, 0, 0));
        Assert.NotNull(kind.WhyNot(Bench.Create()));
    }

    [Theory]
    [InlineData("7,50,0,0,100,0,1000,80", true)]
    [InlineData("3,50,0,0,100,0,1000,80", false)]
    [InlineData("1,60,0,0,100,0,1000,80", false)]
    [InlineData("1,50,5,0,100,0,1000,80", false)]
    [InlineData("1,50,0,0,0,0,1000,80", false)]
    [InlineData("1,50,0,0,100,0,1005,80", false)]
    [InlineData("1,50,0,0,99999999999999,0,1000,80", false)]
    [InlineData("1,50,0,0,100,0,1000,1", false)]
    [InlineData("1,50", false)]
    [InlineData("", false)]
    public void SettingsFromAFileAreChecked(string word, bool valid) => Assert.Equal(valid, null != CounterSettings.FromWord(word));

    // The Micro820 ------------------------------------------------------------------------------------------------------

    private static (Station Station, Controller Controller) MicroBench(string partKey, string[] variables, string[] rungs, params string[] leads)
    {
        var station = Bench.Create();
        var micro = Add<Micro820Terminals>(station, partKey);
        var c = micro.Controller;
        foreach (string variable in variables)
        {
            string[] words = variable.Split(':');
            c.Tags.Add(new Tag(words[0], MicroTypes.Find(words[1])!));
        }
        var into = c.Programs[0].Routines[0].Rungs;
        into.Clear();
        into.AddRange(rungs.Select(rung => Rung.Parse(rung)));
        Wire(station, "PS.+V>PLC1.+DC24", "PS.-V>PLC1.-DC24(2)");
        if ("Micro820QBB" == partKey)
        {
            Wire(station, "PS.+V>PLC1.+CM0", "PS.-V>PLC1.-CM0", "PLC1.+CM0>PLC1.+CM1", "PLC1.-CM0>PLC1.-CM1");
        }
        return (station, c);
    }

    private static readonly string[] CountRungs =
        ["XIC(Go)RA_HSCPlugIn(Fast,1,1,Mode,Begin,Hold,Found,Ready,Count,Rate);"];

    private static (Station Station, Controller Controller) PlugIn(int mode)
    {
        var (station, c) = MicroBench("Micro820", ["Fast:RA_HSCPlugIn", "Go:BOOL", "Begin:BOOL", "Hold:BOOL", "Found:BOOL", "Ready:BOOL", "Count:LINT", "Rate:REAL", "Mode:USINT"], CountRungs);
        Operand.Parse("Mode").Resolve(null, c.Tags).SetInteger(mode);
        Assert.Equal("PLC1-1", Add<HighSpeedCounterTerminals>(station, "CounterPlugIn").Id);
        Add<EncoderMotor>(station, "FastEncoderMotor");
        Wire(station, "PS.+V>ME1.24V", "PS.-V>ME1.0V", "ME1.A>PLC1-1.A+", "ME1.B>PLC1-1.B+", "ME1.Z>PLC1-1.Z+", "PS.-V>PLC1-1.A-", "PLC1-1.A->PLC1-1.B-", "PLC1-1.B->PLC1-1.Z-",
            "PS.+V>ME1.M+", "PS.-V>ME1.M-");
        station.Solve();
        Assert.Empty(c.GoToRun());
        return (station, c);
    }

    private static void Set(Controller c, string name, bool on) => Operand.Parse(name).Resolve(null, c.Tags).SetBool(on);

    [Theory]
    [InlineData(0, 1)]
    [InlineData(2, null)] // the encoder's B is off as A comes on, so it also counts up
    [InlineData(6, 1)]
    [InlineData(8, 4)]
    [InlineData(10, 2)]
    [InlineData(12, -1)]
    public void ThePlugInCountsAFastEncoderInEachMode(int mode, int? perCycle)
    {
        var (station, c) = PlugIn(mode);
        Go(station, 2, c);
        Set(c, "Go", true);
        Go(station, 0.1, c);
        Assert.Equal((1, 1, 0), (Value(c, "Found"), Value(c, "Ready"), Value(c, "Count"))); // set up, but not started
        Set(c, "Begin", true);
        Go(station, 1, c);
        int each = perCycle ?? 1;
        Assert.InRange(Value(c, "Count") * Math.Sign(each), 960 * Math.Abs(each), 1002 * Math.Abs(each));
        Assert.Equal(1000.0 * each, Operand.Parse("Rate").Resolve(null, c.Tags).GetReal(), 110.0 * Math.Abs(each));
        Set(c, "Hold", true);
        Go(station, 0.1, c);
        long held = Value(c, "Count");
        Go(station, 0.5, c);
        Assert.Equal(held, Value(c, "Count"));
        Set(c, "Begin", false);
        Go(station, 0.1, c);
        Set(c, "Begin", true);
        Go(station, 0.5, c);
        Assert.True(Math.Abs(Value(c, "Count")) > Math.Abs(held)); // it goes on from the count it held
        Set(c, "Go", false);
        Go(station, 0.1, c);
        Assert.Equal((0, 0, 0), (Value(c, "Found"), Value(c, "Ready"), Value(c, "Count")));
    }

    [Fact]
    public void AModeOrSlotThatIsNotThereIsNotSetUp()
    {
        var (station, c) = PlugIn(7);
        Set(c, "Go", true);
        Go(station, 0.1, c);
        Assert.Equal((1, 0), (Value(c, "Found"), Value(c, "Ready")));
        Operand.Parse("Mode").Resolve(null, c.Tags).SetInteger(6);
        station.RemovePart(station.Added.Single(added => added.Part is HighSpeedCounterTerminals));
        Go(station, 0.1, c);
        Assert.Equal((0, 0), (Value(c, "Found"), Value(c, "Ready")));
    }

    [Fact]
    public void PlugInsGoWithTheirControllerAndAreSavedWithIt()
    {
        var station = Bench.Create();
        var kind = PartKind.All.Single(k => "CounterPlugIn" == k.Key);
        Assert.NotNull(kind.WhyNot(station));
        station.AddPart(PartKind.Micro820, 0, 0);
        station.AddPart(kind, 0, 0);
        station.AddPart(kind, 0, 0);
        Assert.NotNull(kind.WhyNot(station));
        station.AddPart(PartKind.Micro820Transistor, 0, 0);
        Assert.Equal("PLC2-1", station.AddPart(kind, 0, 0).Part.Id);
        string xml = L5xFile.SaveBench(station);
        var again = Bench.Create();
        Assert.Empty(L5xFile.RestoreStation(xml, again));
        Assert.Equal(xml, L5xFile.SaveBench(again));
        Assert.Equal("2080-LC20-20QBB", again.Micro820s.Last().Controller.Model.Catalog);
        again.RemovePart(again.Added[0]);
        Assert.Equal(["PLC2", "PLC2-1"], again.Added.Select(added => added.Part.Id));
        Assert.Single(L5xFile.RestoreStation(xml.Replace("CounterPlugIn PLC2-1", "CounterPlugIn PLC9-1", StringComparison.Ordinal), Bench.Create()));
    }

    [Fact]
    public void ATransistorOutputNeedsPowerOnItsGroupAndGives24Volts()
    {
        var (station, c) = MicroBench("Micro820QBB", [], ["XIO(_SYSVA_FIRST_SCAN)[OTE(_IO_EM_DO_00),OTE(_IO_EM_DO_04)];"]);
        var first = Add<Light>(station, "LightGreen");
        var second = Add<Light>(station, "LightRed");
        Wire(station, "PLC1.O-00>LT1.+", "PLC1.O-04>LT2.+", "PS.-V>LT1.-", "PS.-V>LT2.-");
        station.Solve();
        Assert.Empty(c.GoToRun());
        Go(station, 0.1, c);
        Assert.Equal((true, true), (first.Lit, second.Lit));
        station.Wires.RemoveAll(wire => "PLC1.+CM1" == wire.To.ToString());
        station.Solve();
        Assert.Equal((true, false), (first.Lit, second.Lit));
    }

    [Theory]
    [InlineData("Micro820QBB", 100, 250, 0, 0, 0, 1)]
    [InlineData("Micro820QBB", 5000, 1000, 0, 0, 0, 1)]
    [InlineData("Micro820QBB", 100, 1001, 0, 0, 0, 2)]
    [InlineData("Micro820QBB", 0, 250, 0, 0, 0, 3)]
    [InlineData("Micro820QBB", 5001, 250, 0, 0, 0, 3)]
    [InlineData("Micro820QBB", 100, 250, 1, 0, 0, 4)]
    [InlineData("Micro820QBB", 100, 250, 0, 1, 0, 5)]
    [InlineData("Micro820QBB", 100, 250, 0, 0, 1, 6)]
    [InlineData("Micro820", 100, 250, 0, 0, 0, 7)]
    public void PwmReportsItsStatus(string part, int frequency, int duty, int type, int slot, int number, int status)
    {
        var (station, c) = MicroBench(part, ["Pulses:PWM", "Sts:UINT"], [$"PWM(Pulses,TRUE,{frequency},{duty},{type},{slot},{number},Sts);"]);
        station.Solve();
        Assert.Empty(c.GoToRun());
        Go(station, 0.1, c);
        Assert.Equal(status, Value(c, "Sts"));
        Assert.Equal(1 == status, null != c.Micro820!.Pulsing);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(5000)]
    public void PwmSetsAMotorsSpeedAtAnyFrequency(int frequency)
    {
        var (station, c) = MicroBench("Micro820QBB", ["Pulses:PWM", "On:BOOL"], [$"PWM(Pulses,On,{frequency},250,0,0,0);"]);
        var motor = Add<EncoderMotor>(station, "FastEncoderMotor");
        var meter = Add<Voltmeter>(station, "Voltmeter");
        Wire(station, "PS.+V>ME1.24V", "PS.-V>ME1.0V", "PLC1.O-06>ME1.M+", "PS.-V>ME1.M-", "PLC1.O-06>VM1.+", "PS.-V>VM1.-");
        Set(c, "On", true);
        station.Solve();
        Assert.Empty(c.GoToRun());
        Go(station, 3, c);
        Assert.Equal(0.25, motor.Speed, 0.01);
        Assert.Equal(6, meter.Reading!.Value, 0.01);
        Set(c, "On", false);
        Go(station, 3, c);
        Assert.Equal(0, motor.Speed);
        Set(c, "On", true);
        Go(station, 1, c);
        c.GoToProgram();
        Go(station, 3, c);
        Assert.Equal(0, motor.Speed); // the outputs are off outside Run
    }

    [Fact]
    public void ThePlugInCountsThePulsesOfPwm()
    {
        var (station, c) = MicroBench("Micro820QBB", ["Pulses:PWM", "Fast:RA_HSCPlugIn", "Count:LINT"],
            ["PWM(Pulses,TRUE,4000,500,0,0,0);", "RA_HSCPlugIn(Fast,1,0,0,Fast.Initialized,FALSE,?,?,Count);"]);
        Add<HighSpeedCounterTerminals>(station, "CounterPlugIn");
        Wire(station, "PLC1.O-06>PLC1-1.A+", "PS.-V>PLC1-1.A-");
        station.Solve();
        Assert.Empty(c.GoToRun());
        Go(station, 1, c);
        Assert.InRange(Value(c, "Count"), 3800, 4000);
    }

    [Fact]
    public void AProgramMovesBetweenTheTwoMicro820s()
    {
        var station = Bench.Create();
        var micro = Add<Micro820Terminals>(station, "Micro820QBB");
        micro.Load(MicroProjects.CreateExample("X"));
        Assert.Equal("2080-LC20-20QBB", micro.Controller.Model.Catalog);
        Assert.Equal("2080-LC20-20QBB", L5xFile.Load(L5xFile.Save(micro.Controller)).Model.Catalog);
        Assert.Throws<ArgumentException>(() => micro.Controller.ChangeModel(ControllerModel.L16ER));
    }

    [Fact]
    public void TheSpeedBenchHoldsTheMotorsSpeedWhenALoadComesOn()
    {
        var station = MicroProjects.CreateSpeedBench();
        var c = station.Micro820s.Single().Controller;
        var motor = (EncoderMotor)station.Part("ME1");
        station.Solve();
        Assert.Empty(c.GoToRun());
        Go(station, 1, c);
        Assert.Equal(0, motor.Speed);
        ((Switch)station.Part("SS1")).Actuated = true;
        Go(station, 6, c);
        Assert.Equal(0.51, motor.Speed, 0.02); // the knob is halfway
        motor.Loaded = true;
        Go(station, 0.5, c);
        Assert.InRange(motor.Speed, 0.35, 0.49);
        Go(station, 6, c);
        Assert.Equal(0.51, motor.Speed, 0.02);
        ((Switch)station.Part("SS1")).Actuated = false;
        Go(station, 3, c);
        Assert.Equal(0, motor.Speed);
    }
}
