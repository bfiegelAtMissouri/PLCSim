// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;

namespace PLCSim.App;

/// <summary>The project PLCSim opens with: a start/stop motor circuit, a timer, and a counter on the embedded I/O.</summary>
public static class ExampleProject
{
    public static Controller Create()
    {
        var controller = new Controller(ControllerModel.L16ER) { Name = "Example" };
        controller.Tags.Add(new Tag("Motor", AtomicType.Bool) { Description = "Motor running (sealed in)" });
        controller.Tags.Add(new Tag("RunTimer", StructType.Timer) { Description = "Time the motor has run" });
        controller.Tags.Add(new Tag("Parts", StructType.Counter) { Description = "Parts counted" });
        controller.Tags.Add(new Tag("PartOneShot", AtomicType.Bool) { Description = "Storage bit for the part one-shot" });
        var program = new Program("MainProgram");
        var routine = new Routine("MainRoutine");
        (string Text, string Comment)[] rungs =
        [
            ("[XIC(Local:1:I.Data.2),XIC(Motor)]XIO(Local:1:I.Data.3)OTE(Motor);",
                "Start/stop: DI 2 (input 2) starts the motor, DI 3 (input 3) stops it. The Motor branch seals the circuit in."),
            ("XIC(Motor)OTE(Local:2:O.Data.0);", "DO 0 (output 0) shows the motor running."),
            ("XIC(Motor)TON(RunTimer,3000,0);", "Time the motor's run."),
            ("XIC(RunTimer.DN)OTE(Local:2:O.Data.1);", "DO 1 (output 1) turns on after the motor has run 3 seconds."),
            ("XIC(Local:1:I.Data.4)ONS(PartOneShot)CTU(Parts,5,0);", "Each press of DI 4 (input 4) counts a part."),
            ("XIC(Parts.DN)OTE(Local:2:O.Data.5);", "DO 5 (output 5) turns on after 5 parts."),
            ("XIC(Local:1:I.Data.5)RES(Parts);", "DI 5 (input 5) resets the part count."),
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
