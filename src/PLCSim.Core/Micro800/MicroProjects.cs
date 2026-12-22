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
        var program = new Program("Prog1") { MainRoutineName = "Ladder" };
        program.Routines.Add(new Routine("Ladder") { Rungs = { new Rung([]) } });
        controller.Programs.Add(program);
        return controller;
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
        foreach (var (from, to) in new[]
        {
            ("PS.+V", "PLC1.+DC24"), ("PS.-V", "PLC1.-DC24(2)"), ("PLC1.-DC24(3)", "PLC1.COM0"), ("PS.+V", "PB1.A"), ("PB1.B", "PLC1.I-04"),
            ("PB1.A", "PB2.A"), ("PB2.B", "PLC1.I-05"), ("PLC1.+DC24", "PLC1.CM0"), ("PLC1.CM0", "PLC1.CM1"), ("PLC1.O-00", "LT1.+"),
            ("PLC1.O-01", "LT2.+"), ("PS.-V", "LT1.-"), ("LT1.-", "LT2.-"),
        })
        {
            if (!station.TryPatch(from, to))
            {
                throw new InvalidOperationException($"The example bench has no place for a lead from {from} to {to}.");
            }
        }
        return station;
    }
}
