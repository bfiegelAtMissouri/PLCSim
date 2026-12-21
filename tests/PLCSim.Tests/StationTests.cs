// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Ladder;
using PLCSim.Core.IO;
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
        var (controller, station) = Make("XIC(Local:1:I.Data.0)OTE(Local:1:O.Data.0);");
        Assert.Empty(controller.GoToRun());
        ((Switch)station.Part("DI0")).Actuated = true;
        Run(controller, station, 45_000);
        Assert.True(((Light)station.Part("DO0")).Lit);
        ((Switch)station.Part("DI0")).Actuated = false;
        Run(controller, station, 45_000);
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
        var button = (Switch)station.Part("LV1_PB1");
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
        var (controller, station) = Make("OTE(Local:1:O.Data.0);");
        controller.GoToRun();
        Run(controller, station, 45_000);
        Assert.True(((Light)station.Part("DO0")).Lit);
        controller.GoToProgram();
        station.Solve();
        Assert.False(((Light)station.Part("DO0")).Lit);
    }

    private static long Tag(Controller controller, string operand) =>
        Core.Data.Operand.Parse(operand).Resolve(null, controller.Tags).GetInteger();

    [Fact]
    public void TheAnalogKnobReachesTheInputChannelWithTheDefaultScaling()
    {
        var (controller, station) = Make("NOP();");
        var panel = (AnalogPanel)station.Part("ANALOG");
        panel.On = true;
        panel.Knob = 0.5;
        Run(controller, station, 250_000);
        Assert.Equal(5000, Tag(controller, "Local:2:I.Ch0Data"));
        Assert.Equal(0, Tag(controller, "Local:2:I.Ch0Status"));
    }

    [Fact]
    public void TheRockerTurnsOffTheSupplyAndTheControllerAndTheControllerRunsAgainWhenPowerReturns()
    {
        var (controller, station) = Make("OTE(Local:1:O.Data.0)ADD(Count,1,Count);", "XIC(S:FS)ADD(Starts,1,Starts);");
        controller.Tags.Add(new Core.Data.Tag("Count", Core.Data.AtomicType.Dint));
        controller.Tags.Add(new Core.Data.Tag("Starts", Core.Data.AtomicType.Dint));
        var rocker = (AnalogPanel)station.Part("ANALOG");
        var light = (Light)station.Part("DO0");
        Assert.Empty(controller.GoToRun());
        Run(controller, station, 45_000);
        Assert.True(light.Lit);

        rocker.On = false;
        station.Solve();
        Assert.False(controller.IsPowered);
        Assert.False(light.Lit);
        Assert.NotEmpty(controller.GoToRun());
        long count = Tag(controller, "Count");
        Run(controller, station, 100_000);
        Assert.Equal(count, Tag(controller, "Count"));

        rocker.On = true;
        Run(controller, station, 45_000);
        Assert.Equal(ControllerMode.Run, controller.Mode);
        Assert.True(light.Lit);
        Assert.True(Tag(controller, "Count") > count);
        Assert.Equal(2, Tag(controller, "Starts"));
    }

    [Fact]
    public void AControllerInProgramModeComesBackInProgramMode()
    {
        var (controller, station) = Make("NOP();");
        var rocker = (AnalogPanel)station.Part("ANALOG");
        rocker.On = false;
        station.Solve();
        rocker.On = true;
        station.Solve();
        Assert.True(controller.IsPowered);
        Assert.Equal(ControllerMode.Program, controller.Mode);
    }

    [Fact]
    public void PatchLeadsAreSavedWithTheProject()
    {
        var (controller, station) = Make("NOP();");
        var box = station.Part("TB");
        station.Patch(box.Terminal("24V"), station.Part("LV1_L1").Terminal("+"));
        station.Patch(station.Part("LV1_L1").Terminal("-"), box.Terminal("0V"));
        string l5x = Core.L5X.L5xFile.Save(controller, station);

        var reopened = LabStation.Create(Core.L5X.L5xFile.Load(l5x));
        Assert.All(Core.L5X.L5xFile.LoadPatchLeads(l5x), lead => Assert.True(reopened.TryPatch(lead.From, lead.To)));
        Assert.Equal(station.PatchLeads, reopened.PatchLeads);
        reopened.Solve();
        Assert.True(((Light)reopened.Part("LV1_L1")).Lit);
        Assert.False(reopened.TryPatch("TB.24V", "NOPE.1"));
        Assert.DoesNotContain("PLCSim-lead", Core.L5X.L5xFile.Save(controller));
    }

    [Fact]
    public void TheAnalogInputReadsItsChannelsOnlyEveryRealTimeSample()
    {
        var (controller, station) = Make("NOP();");
        var panel = (AnalogPanel)station.Part("ANALOG");
        panel.On = true;
        panel.Knob = 0.5;
        Run(controller, station, 250_000);
        panel.Knob = 0.6;
        Run(controller, station, 20_000);
        Assert.Equal(5000, Tag(controller, "Local:2:I.Ch0Data"));
        Run(controller, station, 150_000);
        Assert.Equal(6000, Tag(controller, "Local:2:I.Ch0Data"));
    }

    [Fact]
    public void AnInputBelowTheLowAlarmLimitsSetsTheAlarmAndChannelFaultBits()
    {
        Assert.Equal(AnalogLayout.LowAlarmBit | AnalogLayout.LowLowAlarmBit | AnalogLayout.ChannelFault, AnalogLayout.InputStatus(0));
        Assert.Equal(AnalogLayout.LowAlarmBit | AnalogLayout.ChannelFault, AnalogLayout.InputStatus(0.3));
        Assert.Equal(0, AnalogLayout.InputStatus(5));
        Assert.Equal(AnalogLayout.HighAlarmBit | AnalogLayout.ChannelFault, AnalogLayout.InputStatus(9.6));
        Assert.Equal(AnalogLayout.HighAlarmBit | AnalogLayout.HighHighAlarmBit | AnalogLayout.Overrange | AnalogLayout.ChannelFault,
            AnalogLayout.InputStatus(12));
    }

    [Fact]
    public void TheAnalogInputStopsAtItsRangeLimitsAndConvertsIn320MicrovoltSteps()
    {
        Assert.Equal(10_250, AnalogLayout.InputCounts(12));
        Assert.Equal(-250, AnalogLayout.InputCounts(-3));
        Assert.Equal(1, AnalogLayout.InputCounts(0.00064));
        Assert.Equal(0, AnalogLayout.InputCounts(0.00015));
    }

    [Fact]
    public void TheAnalogOutputStaysBetweenZeroAndTenVoltsInSteps()
    {
        Assert.Equal(10.0, AnalogLayout.OutputVolts(20_000), 2);
        Assert.Equal(0.0, AnalogLayout.OutputVolts(-500));
        Assert.Equal(0.00128, AnalogLayout.OutputVolts(1), 9);
    }

    [Fact]
    public void TheMeterFollowsTheOutputChannelInRunAndRestsAtZeroInProgram()
    {
        var (controller, station) = Make("MOVE(7500,Local:3:O.Ch0Data);");
        var panel = (AnalogPanel)station.Part("ANALOG");
        Assert.Empty(controller.GoToRun());
        Run(controller, station, 100_000);
        Assert.Equal(7.5, panel.MeterVolts, 0.0013);
        controller.GoToProgram();
        Run(controller, station, 100_000);
        Assert.Equal(0, panel.MeterVolts);
    }

    [Fact]
    public void TheOutputStatusReportsTheDefaultHighClamp()
    {
        var (controller, station) = Make("MOVE(32767,Local:3:O.Ch0Data);");
        Assert.Empty(controller.GoToRun());
        Run(controller, station, 100_000);
        Assert.Equal(AnalogLayout.HighClamp, Tag(controller, "Local:3:I.Ch0Status"));
    }

    [Fact]
    public void ARungCanCarryTheKnobToTheMeter()
    {
        var (controller, station) = Make("CPT(Local:3:O.Ch0Data,Local:2:I.Ch0Data / 2);");
        var panel = (AnalogPanel)station.Part("ANALOG");
        panel.On = true;
        panel.Knob = 0.8;
        Assert.Empty(controller.GoToRun());
        Run(controller, station, 300_000);
        Assert.Equal(4.0, panel.MeterVolts, 6);
    }

    [Fact]
    public void TheStationAddsItsAnalogModulesToTheExpansionIoOnce()
    {
        var (controller, _) = Make("NOP();");
        LabStation.Create(controller);
        Assert.Equal(2, controller.Modules.Count(m => m.IsExpansion));
    }
}
