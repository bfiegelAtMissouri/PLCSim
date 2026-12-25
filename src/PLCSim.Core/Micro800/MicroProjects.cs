// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.Data;
using PLCSim.Core.Ladder;
using PLCSim.Core.Station;

namespace PLCSim.Core.Micro800;

/// <summary>Programs to start a Micro820 with, and a bench with one wired.</summary>
public static class MicroProjects
{
    /// <summary>A Micro820 with one empty ladder program.</summary>
    public static Controller Create(string name)
    {
        var controller = new Controller(ControllerModel.Micro820) { Name = name };
        AddProgram(controller, "Prog1", RoutineLanguage.Ladder);
        return controller;
    }

    /// <summary>An empty body for a program, function, or function block.</summary>
    public static Routine NewRoutine(RoutineLanguage language) => language switch
    {
        RoutineLanguage.StructuredText => new Routine("Text", language),
        RoutineLanguage.FunctionBlockDiagram => new Routine("Diagram", language),
        _ => new Routine("Ladder") { Rungs = { new Rung([]) } },
    };

    /// <summary>Adds a program, which runs after the others in each cycle.</summary>
    public static Program AddProgram(Controller controller, string name, RoutineLanguage language)
    {
        var routine = NewRoutine(language);
        var program = new Program(name) { MainRoutineName = routine.Name, Routines = { routine } };
        controller.Programs.Add(program);
        return program;
    }

    /// <summary>A start/stop circuit with a timer. The stop button is a normally closed one, so its contact in the program is
    /// a direct one: a broken wire stops the motor as the button does.</summary>
    public static Controller CreateExample(string name)
    {
        var controller = Create(name);
        foreach (var (alias, target) in new[] { ("Start", "_IO_EM_DI_04"), ("Stop", "_IO_EM_DI_05"), ("MotorLight", "_IO_EM_DO_00"), ("TimeLight", "_IO_EM_DO_01") })
        {
            controller.Tags.AddAlias(alias, target);
        }
        controller.Tags.Add(new Tag("Motor", AtomicType.Bool) { Description = "Motor running (sealed in)" });
        controller.Tags.Add(new Tag("RunTimer", MicroTypes.Ton) { Description = "Time the motor has run" });
        var rungs = controller.Programs[0].Routines[0].Rungs;
        rungs.Clear();
        foreach (var (text, comment) in new[]
        {
            ("[XIC(Start),XIC(Motor)]XIC(Stop)OTE(Motor);",
                "Start/stop: input 4 (Start) starts the motor, and input 5 (Stop) stops it. The stop button is normally closed, so its input is on until it is pressed."),
            ("XIC(Motor)OTE(MotorLight);", "Output 0 (MotorLight) shows the motor running."),
            ("XIC(Motor)TON(RunTimer,T#3s)OTE(TimeLight);", "Output 1 (TimeLight) turns on after the motor has run 3 seconds."),
        })
        {
            rungs.Add(Rung.Parse(text, comment));
        }
        return controller;
    }

    /// <summary>Sorts parts on the conveyor: the belt runs while the switch is on, metal parts go to the slide, and every part
    /// is counted.</summary>
    public static Controller CreateSorting(string name)
    {
        var controller = Create(name);
        foreach (var (alias, target) in new[] { ("RunSwitch", "_IO_EM_DI_04"), ("PartSeen", "_IO_EM_DI_05"), ("MetalSeen", "_IO_EM_DI_06"),
            ("BeltForward", "_IO_EM_DO_00"), ("Diverter", "_IO_EM_DO_01") })
        {
            controller.Tags.AddAlias(alias, target);
        }
        controller.Tags.Add(new Tag("DivertTime", MicroTypes.Tof) { Description = "Holds the diverter until the metal part has reached it" });
        controller.Tags.Add(new Tag("Parts", MicroTypes.Ctu) { Description = "Parts counted since the belt was started" });
        controller.Tags.Add(new Tag("BatchDone", AtomicType.Bool) { Description = "100 parts have gone by" });
        var rungs = controller.Programs[0].Routines[0].Rungs;
        rungs.Clear();
        rungs.AddRange([
            Rung.Parse("XIC(RunSwitch)OTE(BeltForward);", "The belt runs while the selector switch is on."),
            Rung.Parse("XIC(MetalSeen)TOF(DivertTime,T#1500ms)OTE(Diverter);", "A metal part turns the diverter on, and the timer holds it on until the part gets there."),
            Rung.Parse("XIC(PartSeen)CTU(Parts,_SYSVA_FIRST_SCAN,100)OTE(BatchDone);", "Count every part that passes the optical sensor."),
        ]);
        return controller;
    }

    /// <summary>A bench with a Micro820, a selector switch, and the sorting conveyor, wired and programmed.</summary>
    public static Station.Station CreateSortingBench()
    {
        var station = Bench.Create();
        var micro = (Micro820Terminals)station.AddPart(PartKind.Micro820, 130, 10).Part;
        micro.Load(CreateSorting(micro.Id));
        station.AddPart(PartKind.All.First(k => "Selector" == k.Key), 20, 212);
        station.AddPart(PartKind.All.First(k => "Conveyor" == k.Key), 650, 10);
        Wire(station, ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PLC1.-DC24(3)", "PLC1.COM0"), ("PLC1.+DC24", "PLC1.CM0"), ("PLC1.CM0", "PLC1.CM1"),
            ("PS.+V", "SS1.A"), ("SS1.B", "PLC1.I-04"), ("PLC1.CM1", "CV1.24V"), ("PLC1.-DC24(3)", "CV1.0V"), ("PLC1.O-00", "CV1.FWD"), ("PLC1.O-01", "CV1.DIV"),
            ("CV1.OPT", "PLC1.I-05"), ("CV1.IND", "PLC1.I-06"));
        return station;
    }

    /// <summary>
    /// Moves a slide with a stepper motor. The home button sends it home, the encoder sets how far to go, and the go button
    /// sends it there in counted steps of 50 ms on and 50 ms off. A servo's arm shows the place, from the analog output.
    /// </summary>
    public static Controller CreateMotion(string name)
    {
        var controller = Create(name);
        foreach (var (alias, target) in new[] { ("HomeButton", "_IO_EM_DI_04"), ("GoButton", "_IO_EM_DI_05"), ("AtHome", "_IO_EM_DI_06"), ("EncoderA", "_IO_EM_DI_07"),
            ("EncoderB", "_IO_EM_DI_08"), ("StepOut", "_IO_EM_DO_00"), ("AwayFromHome", "_IO_EM_DO_01") })
        {
            controller.Tags.AddAlias(alias, target);
        }
        foreach (var (tag, type, description) in new (string, DataType, string)[]
        {
            ("Homing", AtomicType.Bool, "The slide is on its way home"), ("Homed", AtomicType.Bool, "Home has been found, so Position is right"),
            ("Moving", AtomicType.Bool, "The slide is on its way to Target"), ("Position", AtomicType.Dint, "Steps from home"),
            ("Target", AtomicType.Dint, "Where to go, set with the encoder"), ("StepOn", MicroTypes.Ton, "Time before each step"),
            ("StepOff", MicroTypes.Ton, "Time the step's output stays on"), ("ArmCommand", AtomicType.Dint, "The servo's command, 0 to 4095"),
        })
        {
            controller.Tags.Add(new Tag(tag, type) { Description = description });
        }
        var rungs = controller.Programs[0].Routines[0].Rungs;
        rungs.Clear();
        rungs.AddRange([
            Rung.Parse("P_CONTACT(EncoderA)XIO(EncoderB)LT(Target,100)ADD(Target,1,Target);", "Forward: A of the encoder comes on while B is off. Each cycle moves the target 1 step away from home."),
            Rung.Parse("P_CONTACT(EncoderA)XIC(EncoderB)GT(Target,0)SUB(Target,1,Target);", "Reverse: A comes on while B is on."),
            Rung.Parse("[XIC(HomeButton),XIC(Homing)]XIC(AtHome)MOVE(0,Position)OTL(Homed);", "At home: the count starts from 0."),
            Rung.Parse("[XIC(HomeButton),XIC(Homing)]XIO(AtHome)XIO(Moving)OTE(Homing);", "The home button sends the slide home, until its home sensor comes on."),
            Rung.Parse("[XIC(GoButton),XIC(Moving)]XIC(Homed)XIO(Homing)LT(Position,Target)OTE(Moving);", "The go button sends it away from home until the count reaches the target."),
            Rung.Parse("XIC(Moving)OTE(AwayFromHome);", "The direction is set before the first step."),
            Rung.Parse("[XIC(Homing),XIC(Moving)]XIO(StepOff.Q)TON(StepOn,T#50ms)OTE(StepOut);", "Two timers make the steps: 50 ms off, and then 50 ms on."),
            Rung.Parse("XIC(StepOn.Q)TON(StepOff,T#50ms);", "When the step has been on for 50 ms, both timers start again."),
            Rung.Parse("P_CONTACT(StepOut)XIC(Moving)ADD(Position,1,Position);", "Count each step."),
            Rung.Parse("MUL(Position,40,ArmCommand);", "The servo's arm follows the count: 100 steps are 4000 of the 4095 that make 10 V."),
            Rung.Parse("ANY_TO_UINT(ArmCommand,_IO_EM_AO_00);", "The analog output is a UINT."),
        ]);
        return controller;
    }

    /// <summary>A bench with a Micro820, a stepper motor, an encoder, a servo, and two buttons, wired and programmed.</summary>
    public static Station.Station CreateMotionBench()
    {
        var station = Bench.Create();
        var micro = (Micro820Terminals)station.AddPart(PartKind.Micro820, 130, 10).Part;
        micro.Load(CreateMotion(micro.Id));
        foreach (var (kind, x, y) in new[] { ("ButtonOpen", 130, 214), ("ButtonOpen", 232, 214), ("Encoder", 334, 214), ("Servo", 524, 214), ("Stepper", 670, 10) })
        {
            station.AddPart(PartKind.All.First(k => k.Key == kind), x, y);
        }
        Wire(station, ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PLC1.-DC24(3)", "PLC1.COM0"), ("PLC1.+DC24", "PLC1.CM0"), ("PLC1.CM0", "PLC1.CM1"),
            ("PS.+V", "PB1.A"), ("PB1.B", "PLC1.I-04"), ("PB1.A", "PB2.A"), ("PB2.B", "PLC1.I-05"),
            ("PLC1.CM1", "SM1.24V"), ("PLC1.-DC24(3)", "SM1.0V"), ("PLC1.O-00", "SM1.PUL"), ("PLC1.O-01", "SM1.DIR"), ("SM1.HOME", "PLC1.I-06"),
            ("PB2.A", "EN1.24V"), ("PS.-V", "EN1.0V"), ("EN1.A", "PLC1.I-07"), ("EN1.B", "PLC1.I-08"),
            ("EN1.24V", "SV1.24V"), ("EN1.0V", "SV1.0V"), ("SV1.24V", "SV1.ENA"), ("PLC1.VO-0", "SV1.CMD"));
        return station;
    }

    private static void Wire(Station.Station station, params (string From, string To)[] leads)
    {
        foreach (var (from, to) in leads)
        {
            if (!station.TryPatch(from, to))
            {
                throw new InvalidOperationException($"The example bench has no place for a lead from {from} to {to}.");
            }
        }
    }

    /// <summary>A bench with a Micro820 that has the start/stop program, two buttons, and two lights, all wired.</summary>
    public static Station.Station CreateExampleBench()
    {
        var station = Bench.Create();
        var micro = (Micro820Terminals)station.AddPart(PartKind.Micro820, 130, 10).Part;
        micro.Load(CreateExample(micro.Id));
        double x = 130;
        foreach (string kind in new[] { "ButtonOpen", "ButtonClosed", "LightGreen", "LightAmber" })
        {
            station.AddPart(PartKind.All.First(k => k.Key == kind), x, 212);
            x += 130;
        }
        Wire(station, ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PLC1.-DC24(3)", "PLC1.COM0"), ("PS.+V", "PB1.A"), ("PB1.B", "PLC1.I-04"),
            ("PB1.A", "PB2.A"), ("PB2.B", "PLC1.I-05"), ("PLC1.+DC24", "PLC1.CM0"), ("PLC1.CM0", "PLC1.CM1"), ("PLC1.O-00", "LT1.+"),
            ("PLC1.O-01", "LT2.+"), ("PS.-V", "LT1.-"), ("LT1.-", "LT2.-"));
        return station;
    }
}
