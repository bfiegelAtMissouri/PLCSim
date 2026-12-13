// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Ladder;
using PLCSim.Core.Station;

namespace PLCSim.Tests;

public class StationTests
{
    private static (Controller Controller, Station Station) Make(params string[] rungs)
    {
        var controller = new Controller(ControllerModel.L16ER);
        var program = new Core.Program("MainProgram");
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(rungs.Select(text => Rung.Parse(text)));
        program.Routines.Add(routine);
        controller.Programs.Add(program);
        var station = LabStation.Create(controller);
        return (controller, station);
    }

    /// <summary>Runs the station and controller together for a time, as the window does.</summary>
    private static void Run(Controller controller, Station station, long microseconds)
    {
        for (long t = 0; t < microseconds; t += 1000)
        {
            station.Solve();
            controller.Advance(1000);
            station.Solve();
        }
    }

    [Fact]
    public void ASelectorSwitchTurnsALightOnThroughTheProgram()
    {
        var (controller, station) = Make("XIC(Local:1:I.Data.0)OTE(Local:2:O.Data.0);");
        Assert.Empty(controller.GoToRun());
        ((Switch)station.Part("DI0")).Actuated = true;
        Run(controller, station, 5000);
        Assert.True(((Light)station.Part("DO0")).Lit);
        ((Switch)station.Part("DI0")).Actuated = false;
        Run(controller, station, 5000);
        Assert.False(((Light)station.Part("DO0")).Lit);
    }

    [Fact]
    public void APatchedPushbuttonReachesAnInput()
    {
        var (controller, station) = Make();
        var box = station.Part("TB");
        var button = (Switch)station.Part("LV1_PB1");
        station.Patch(box.Terminal("24V"), button.A);
        station.Patch(button.B, box.Terminal("1"));
        button.Actuated = true;
        station.Solve();
        Assert.True(controller.Modules.OfType<Core.IO.DiscreteModule>().First().FieldInputs[8]);
    }

    [Fact]
    public void ANormallyClosedButtonOpensWhenPressed()
    {
        var (_, station) = Make();
        var box = station.Part("TB");
        var button = (Switch)station.Part("LV1_PB3");
        var light = (Light)station.Part("LV1_L1");
        station.Patch(box.Terminal("24V"), button.A);
        station.Patch(button.B, light.Plus);
        station.Patch(light.Minus, box.Terminal("0V"));
        station.Solve();
        Assert.True(light.Lit);
        button.Actuated = true;
        station.Solve();
        Assert.False(light.Lit);
    }

    [Fact]
    public void ARelayContactSwitchesALight()
    {
        var (_, station) = Make();
        var box = station.Part("TB");
        var relay = (Relay)station.Part("KR");
        var led = (Light)station.Part("KR_LED");
        var button = (Switch)station.Part("STAND");
        // The button drives the coil; the relay's normally open contact lights the LED.
        station.Patch(box.Terminal("24V"), button.A);
        station.Patch(button.B, relay.A1);
        station.Patch(relay.A2, box.Terminal("0V"));
        station.Patch(box.Terminal("24V"), relay.Terminal("COM1"));
        station.Patch(relay.Terminal("NO1"), led.Plus);
        station.Patch(led.Minus, box.Terminal("0V"));
        station.Solve();
        Assert.False(relay.Energized);
        Assert.False(led.Lit);
        button.Actuated = true;
        station.Solve();
        Assert.True(relay.Energized);
        Assert.True(led.Lit);
    }

    [Fact]
    public void ASealInRelayHoldsItself()
    {
        var (_, station) = Make();
        var box = station.Part("TB");
        var relay = (Relay)station.Part("KR");
        var start = (Switch)station.Part("LV1_PB1");
        var stop = (Switch)station.Part("LV1_PB3");
        // 24 V -> stop (NC) -> [start (NO) || relay NO contact] -> coil.
        station.Patch(box.Terminal("24V"), stop.A);
        station.Patch(stop.B, start.A);
        station.Patch(stop.B, relay.Terminal("COM1"));
        station.Patch(start.B, relay.A1);
        station.Patch(relay.Terminal("NO1"), relay.A1);
        station.Patch(relay.A2, box.Terminal("0V"));
        start.Actuated = true;
        station.Solve();
        start.Actuated = false;
        station.Solve();
        Assert.True(relay.Energized);
        stop.Actuated = true;
        station.Solve();
        Assert.False(relay.Energized);
    }

    [Fact]
    public void PatchingPlusToCommonIsAShort()
    {
        var (_, station) = Make();
        var box = station.Part("TB");
        station.Patch(box.Terminal("24V"), box.Terminal("0V"));
        station.Solve();
        Assert.True(station.HasShort);
    }

    [Fact]
    public void OutputsAreOffInProgramMode()
    {
        var (controller, station) = Make("OTE(Local:2:O.Data.0);");
        controller.GoToRun();
        Run(controller, station, 3000);
        Assert.True(((Light)station.Part("DO0")).Lit);
        controller.GoToProgram();
        station.Solve();
        Assert.False(((Light)station.Part("DO0")).Lit);
    }
}
