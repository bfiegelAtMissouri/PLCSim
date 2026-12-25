// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

// Writes the starter files and answer keys of docs/LABS.md. LabTests runs each key and checks that it does what its lab asks.
// Change a lab here, and run this again.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.IO;
using PLCSim.Core.L5X;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using PLCSim.Core.Station;

string folder = args.Length > 0 ? args[0] : "docs/labs";
Directory.CreateDirectory(folder);

void Write(string name, string text)
{
    File.WriteAllText(Path.Combine(folder, name), text);
    Console.WriteLine(name);
}

// The lab station -------------------------------------------------------------------------------------------------------

// A lab at the station: a starter with names for its inputs and outputs and one empty rung, and a key with the tags and rungs.
void Lab(string file, string name, (string Alias, string Point)[] points, (string Name, DataType Type, string Description)[] tags, (string Text, string Comment)[] rungs,
    Action<Station>? addParts = null)
{
    foreach (bool isKey in new[] { false, true })
    {
        var controller = new Controller(ControllerModel.L16ER) { Name = name };
        foreach (var (alias, point) in points)
        {
            controller.Tags.AddAlias(alias, point);
        }
        foreach (var (tag, type, description) in isKey ? tags : [])
        {
            controller.Tags.Add(new Tag(tag, type) { Description = description });
        }
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(isKey ? rungs.Select(rung => Rung.Parse(rung.Text, rung.Comment)) : [new Rung([])]);
        var program = new PLCSim.Core.Program("MainProgram");
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        var station = LabStation.Create(controller);
        addParts?.Invoke(station);
        controller.Verify();
        routine.Rungs.ForEach(rung => controller.ApplyRungValues(program, rung)); // presets are kept in the tags
        Write($"{file}-{(isKey ? "key" : "start")}.L5X", L5xFile.Save(controller, station));
    }
}

Lab("1-forward-reverse", "ForwardReverse",
    [("ForwardButton", "Local:1:I.Data.2"), ("ReverseButton", "Local:1:I.Data.3"), ("StopButton", "Local:1:I.Data.4"), ("Forward", "Local:1:O.Data.0"), ("Reverse", "Local:1:O.Data.1")],
    [],
    [
        ("[XIC(ForwardButton),XIC(Forward)]XIO(StopButton)XIO(Reverse)OTE(Forward);", "Forward seals itself in. It cannot start while Reverse is on."),
        ("[XIC(ReverseButton),XIC(Reverse)]XIO(StopButton)XIO(Forward)OTE(Reverse);", "Reverse, the same way."),
    ]);

Lab("2-start-warning", "StartWarning",
    [("StartButton", "Local:1:I.Data.2"), ("StopButton", "Local:1:I.Data.3"), ("Conveyor", "Local:1:O.Data.0"), ("WarningLight", "Local:1:O.Data.5")],
    [("Starting", AtomicType.Bool, "The warning is on"), ("Warning", StructType.Timer, "Time of the warning"), ("Flash", StructType.Timer, "One flash: half a second on, half a second off")],
    [
        ("[XIC(StartButton),XIC(Starting)]XIO(StopButton)XIO(Conveyor)OTE(Starting);", "The start button begins the warning, which ends when the conveyor runs."),
        ("XIC(Starting)TON(Warning,5000,0);", "The warning lasts 5 seconds."),
        ("[XIC(Warning.DN),XIC(Conveyor)]XIO(StopButton)OTE(Conveyor);", "Then the conveyor runs until the stop button is pressed."),
        ("XIC(Starting)XIO(Flash.DN)TON(Flash,1000,0);", "A timer that starts itself again each second."),
        ("XIC(Starting)LT(Flash.ACC,500)OTE(WarningLight);", "The light is on in the first half of each second."),
    ]);

Lab("3-count-a-batch", "CountABatch",
    [("PartSensor", "Local:1:I.Data.4"), ("ResetButton", "Local:1:I.Data.5"), ("Gate", "Local:1:O.Data.2")],
    [("Parts", StructType.Counter, "Parts in this batch"), ("GateTime", StructType.Timer, "Time the gate is open")],
    [
        ("XIC(PartSensor)CTU(Parts,5,0);", "Count each part once, as the sensor comes on."),
        ("XIC(Parts.DN)OTE(Gate);", "Five parts make a batch: open the gate."),
        ("XIC(Parts.DN)TON(GateTime,2000,0);", "Keep it open for 2 seconds."),
        ("[XIC(GateTime.DN),XIC(ResetButton)]RES(Parts);", "Then start the next batch from 0. The reset button does the same."),
    ]);

Lab("4-level-alarm", "LevelAlarm",
    [("LevelIn", "Local:2:I.Ch0Data"), ("MeterOut", "Local:3:O.Ch0Data"), ("HighAlarm", "Local:1:O.Data.5"), ("LowAlarm", "Local:1:O.Data.6")],
    [("Level", AtomicType.Real, "Level in percent")],
    [
        ("DIV(LevelIn,100.0,Level);", "The input gives 0 to 10,000 for 0 to 10 V, which is 0 to 100 percent."),
        ("[GT(Level,80.0),XIC(HighAlarm)]GE(Level,75.0)OTE(HighAlarm);", "On above 80 percent, and off again only below 75, so that it does not flicker near 80."),
        ("LT(Level,10.0)OTE(LowAlarm);", "On below 10 percent."),
        ("MOVE(LevelIn,MeterOut);", "The meter shows the level."),
    ]);

Lab("5-turn-by-count", "TurnByCount",
    [("StartButton", "Local:1:I.Data.2"), ("StopButton", "Local:1:I.Data.3"), ("Motor", "Local:1:O.Data.12"), ("Count", "Local:4:I.PresentData"), ("ClearCount", "Local:4:O.Control.0")],
    [("StopAt", AtomicType.Dint, "Count at which the motor is turned off"), ("Turns", AtomicType.Real, "Turns since the start")],
    [
        ("MOVE(8700,StopAt);", "Ten turns are 10,000 counts, but the motor coasts for about 1,300 after it is turned off."),
        ("XIC(StartButton)OTE(ClearCount);", "The start button sets the count to 0,"),
        ("[XIC(StartButton),XIC(Motor)LT(Count,StopAt)]XIO(StopButton)OTE(Motor);", "and starts the motor, which runs until the count is reached."),
        ("DIV(Count,1000.0,Turns);", "250 cycles in a turn, and four counts in a cycle."),
    ],
    station =>
    {
        ((CounterTerminals)station.AddPart(PartKind.All.First(kind => "Counter1734" == kind.Key), 1100, 295).Part).Module.Settings =
            new CounterSettings(CounterKind.EncoderX4, FilterHertz: 5000, RpiMilliseconds: 10);
        station.AddPart(PartKind.All.First(kind => "FastEncoderMotor" == kind.Key), 1300, 295);
        Wire(station, ("TB.24V", "ME1.24V"), ("TB.0V", "ME1.0V"), ("ME1.A", "CT4.A"), ("ME1.B", "CT4.B"), ("ME1.0V", "CT4.Aret"), ("CT4.Aret", "CT4.Bret"), ("TB.5", "ME1.M+"), ("ME1.0V", "ME1.M-"));
    });

// The bench ---------------------------------------------------------------------------------------------------------------

var wired = MicroProjects.CreateExampleBench();
Write("6-wire-a-start-stop-key.plcsim", L5xFile.SaveBench(wired));
var unwired = MicroProjects.CreateExampleBench();
unwired.Wires.RemoveAll(wire => wire.IsPatchLead);
unwired.Micro820s.Single().Load(MicroProjects.Create("PLC1"));
Write("6-wire-a-start-stop-start.plcsim", L5xFile.SaveBench(unwired));

foreach (bool isKey in new[] { false, true })
{
    var station = Bench.Create();
    var micro = (Micro820Terminals)station.AddPart(PartKind.Micro820, 130, 10).Part;
    var controller = micro.Controller;
    foreach (var (alias, point) in new[] { ("PumpSwitch", "_IO_EM_DI_04"), ("DrainButton", "_IO_EM_DI_05"), ("LowSensor", "_IO_EM_DI_06"), ("HighSensor", "_IO_EM_DI_07"),
        ("Fill", "_IO_EM_DO_00"), ("Drain", "_IO_EM_DO_01"), ("SlowLight", "_IO_EM_DO_02") })
    {
        controller.Tags.AddAlias(alias, point);
    }
    if (isKey)
    {
        controller.Tags.Add(new Tag("FillTime", MicroTypes.Ton) { Description = "How long the tank has been filling" });
        var rungs = controller.Programs[0].Routines[0].Rungs;
        rungs.Clear();
        rungs.AddRange([
            Rung.Parse("XIC(PumpSwitch)[XIO(LowSensor),XIC(Fill)]XIO(HighSensor)OTE(Fill);", "Begin to fill when the water is below the low sensor, and go on until it reaches the high one."),
            Rung.Parse("XIC(DrainButton)OTE(Drain);", "The button drains the tank."),
            Rung.Parse("XIC(Fill)TON(FillTime,T#12s)OTE(SlowLight);", "Filling takes 10 seconds at most. If it takes 12, water is going somewhere else."),
        ]);
    }
    foreach (var (kind, x, y) in new[] { ("Selector", 130, 214), ("ButtonOpen", 232, 214), ("LightAmber", 334, 214), ("Tank", 670, 10) })
    {
        station.AddPart(PartKind.All.First(k => kind == k.Key), x, y);
    }
    Wire(station, ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PLC1.-DC24(3)", "PLC1.COM0"), ("PLC1.+DC24", "PLC1.CM0"), ("PLC1.CM0", "PLC1.CM1"), ("PLC1.CM1", "PLC1.CM2"),
        ("PS.+V", "SS1.A"), ("SS1.B", "PLC1.I-04"), ("SS1.A", "PB1.A"), ("PB1.B", "PLC1.I-05"), ("PLC1.CM2", "TK1.24V"), ("PLC1.-DC24(3)", "TK1.0V"),
        ("TK1.LOW", "PLC1.I-06"), ("TK1.HIGH", "PLC1.I-07"), ("PLC1.O-00", "TK1.FILL"), ("PLC1.O-01", "TK1.DRAIN"), ("PLC1.O-02", "LT1.+"), ("PS.-V", "LT1.-"));
    Write($"7-keep-a-level-{(isKey ? "key" : "start")}.plcsim", L5xFile.SaveBench(station));
}

Write("8-hold-a-speed-key.plcsim", L5xFile.SaveBench(MicroProjects.CreateSpeedBench()));
var open = MicroProjects.CreateSpeedBench();
var openRungs = open.Micro820s.Single().Controller.Programs[0].Routines[0].Rungs;
var (count, pwm) = (openRungs[0], openRungs[^1]);
openRungs.Clear();
openRungs.AddRange([
    count,
    Rung.Parse("ANY_TO_REAL(Knob,Target);", "The knob gives 0 to 4095, and the motor makes 4000 counts each second at full speed."),
    Rung.Parse("DIV(Target,4.0,Duty);", "Replace this rung. It works out how long output 6 should be on from the knob alone."),
    Rung.Parse("GT(Duty,1000.0)MOVE(1000.0,Duty);", "Not more than all of the time."),
    Rung.Parse("ANY_TO_UINT(Duty,DutyCycle);"),
    pwm,
]);
Write("8-hold-a-speed-start.plcsim", L5xFile.SaveBench(open));

static void Wire(Station station, params (string From, string To)[] leads)
{
    foreach (var (from, to) in leads)
    {
        if (!station.TryPatch(from, to))
        {
            throw new InvalidOperationException($"There is no place for a lead from {from} to {to}.");
        }
    }
}
