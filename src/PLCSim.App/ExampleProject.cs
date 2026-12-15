// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;
using PLCSim.Core.Station;

namespace PLCSim.App;

/// <summary>The project PLCSim opens with: a start/stop motor circuit, a timer, and a counter on the embedded I/O,
/// and the analog panel's knob scaled to its meter, with the I/O points named by alias tags.</summary>
public static class ExampleProject
{
    public static Controller Create()
    {
        var controller = new Controller(ControllerModel.L16ER) { Name = "Example" };
        LabStation.AddAnalogModules(controller);
        controller.Tags.Add(new Tag("Motor", AtomicType.Bool) { Description = "Motor running (sealed in)" });
        controller.Tags.Add(new Tag("RunTimer", StructType.Timer) { Description = "Time the motor has run" });
        controller.Tags.Add(new Tag("Parts", StructType.Counter) { Description = "Parts counted" });
        controller.Tags.Add(new Tag("PartOneShot", AtomicType.Bool) { Description = "Storage bit for the part one-shot" });
        // Alias tags name the I/O points, as lab projects do (Studio 5000 shows the point under each name).
        (string Name, string Target)[] aliases =
        [
            ("Start", "Local:1:I.Data.2"), ("Stop", "Local:1:I.Data.3"), ("PartSensor", "Local:1:I.Data.4"),
            ("ResetCount", "Local:1:I.Data.5"), ("RunLight", "Local:1:O.Data.0"), ("TimeLight", "Local:1:O.Data.1"),
            ("CountLight", "Local:1:O.Data.5"), ("AnalogIn", $"Local:{LabStation.AnalogInputSlot}:I.Ch0Data"),
            ("AnalogOut", $"Local:{LabStation.AnalogOutputSlot}:O.Ch0Data"),
        ];
        foreach (var (name, target) in aliases)
        {
            controller.Tags.AddAlias(name, target);
        }
        var program = new Program("MainProgram");
        var routine = new Routine("MainRoutine");
        (string Text, string Comment)[] rungs =
        [
            ("[XIC(Start),XIC(Motor)]XIO(Stop)OTE(Motor);",
                "Start/stop: DI 2 (Start, input 2) starts the motor, DI 3 (Stop, input 3) stops it. The Motor branch seals the circuit in."),
            ("XIC(Motor)OTE(RunLight);", "DO 0 (RunLight, output 0) shows the motor running."),
            ("XIC(Motor)TON(RunTimer,3000,0);", "Time the motor's run."),
            ("XIC(RunTimer.DN)OTE(TimeLight);", "DO 1 (TimeLight, output 1) turns on after the motor has run 3 seconds."),
            ("XIC(PartSensor)ONS(PartOneShot)CTU(Parts,5,0);", "Each press of DI 4 (PartSensor, input 4) counts a part."),
            ("XIC(Parts.DN)OTE(CountLight);", "DO 5 (CountLight, output 5) turns on after 5 parts."),
            ("XIC(ResetCount)RES(Parts);", "DI 5 (ResetCount, input 5) resets the part count."),
            ("SCP(AnalogIn,0,10000,0,10000,AnalogOut);",
                "Turn on the analog panel: the Analog Out meter follows the Analog In knob. SCP scales the input channel (0 to 10,000 for 0 to 10 V) to the output channel."),
        ];
        foreach (var (text, comment) in rungs)
        {
            routine.Rungs.Add(Rung.Parse(text, comment));
        }
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        controller.Verify();
        foreach (var rung in routine.Rungs)
        {
            controller.ApplyRungValues(program, rung);
        }
        return controller;
    }
}
