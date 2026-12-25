// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core.L5X;
using PLCSim.Core.Station;

namespace PLCSim.Tests;

/// <summary>The parts a student adds to a station, each wired as a student would wire it.</summary>
public class AddedPartTests
{
    private readonly Station station = Bench.Create();

    private T Add<T>(string key) where T : Part => (T)station.AddPart(PartKind.All.Single(k => key == k.Key), 0, 0).Part;

    /// <summary>Adds leads ("PS.+V>M1.M+") and solves the circuit.</summary>
    private void Wire(params string[] leads)
    {
        foreach (string lead in leads)
        {
            string[] ends = lead.Split('>');
            Assert.True(station.TryPatch(ends[0], ends[1]), lead);
        }
        station.Solve();
    }

    private void Unwire(string jack)
    {
        Assert.NotEqual(0, station.Wires.RemoveAll(wire => jack == wire.From.ToString() || jack == wire.To.ToString()));
        station.Solve();
    }

    private void Go(double seconds)
    {
        for (double t = 0; t < seconds; t += 0.016)
        {
            station.Advance(0.016);
            station.Solve();
            Assert.False(station.Unstable);
        }
    }

    private bool IsOn(string jack)
    {
        string[] words = jack.Split('.');
        return Potential.Plus24 == station.PotentialOf(station.Part(words[0]).Terminal(words[1]));
    }

    [Fact]
    public void EveryPartIsAddedTwiceSavedRestoredAndRemoved()
    {
        Assert.Equal(PartKind.All.Count, PartKind.All.Select(kind => kind.Key).Distinct().Count());
        foreach (var kind in PartKind.All.Concat(PartKind.All))
        {
            station.AddPart(kind, 10, 20);
        }
        Wire("BL1_PB1.B>BL2_L3.+", "BX1.DI0>TS1.1A", "RP1_K.COM1>DB1.1");
        string xml = L5xFile.SaveBench(station);
        var again = Bench.Create();
        Assert.Empty(L5xFile.RestoreStation(xml, again));
        Assert.Equal(xml, L5xFile.SaveBench(again));
        foreach (var part in again.Added.ToList())
        {
            again.RemovePart(part);
        }
        Assert.Equal("PS", Assert.Single(again.Parts).Id);
        Assert.Empty(again.Wires);
    }

    [Fact]
    public void ADamagedFileCannotGiveTwoPartsOneName()
    {
        station.AddPart(PartKind.All.Single(k => "ButtonOpen" == k.Key), 0, 0, "BL1_PB1");
        station.AddPart(PartKind.All.Single(k => "ButtonsAndLights" == k.Key), 0, 0, "X");
        string xml = L5xFile.SaveBench(station).Replace(" X ", " BL1 ", StringComparison.Ordinal);
        Assert.Single(L5xFile.RestoreStation(xml, Bench.Create()));
    }

    [Fact]
    public void AnEmergencyStopStaysOpenOncePushed()
    {
        var stop = Add<Switch>("EmergencyStop");
        Wire("PS.+V>ES1.A");
        Assert.True(IsOn("ES1.B"));
        stop.Actuated = true;
        station.Solve();
        Assert.False(IsOn("ES1.B"));
    }

    [Fact]
    public void AThreePositionSwitchJoinsOneSideOrNeither()
    {
        var hand = Add<ThreePositionSwitch>("Selector3");
        Wire("PS.+V>SS1.COM");
        (bool, bool) Sides()
        {
            station.Solve();
            return (IsOn("SS1.L"), IsOn("SS1.R"));
        }
        Assert.Equal((false, false), Sides());
        hand.Turn(-1);
        hand.Turn(-1);
        Assert.Equal((true, false), Sides());
        hand.Turn(1);
        Assert.Equal((false, false), Sides());
        hand.Turn(1);
        Assert.Equal((false, true), Sides());
    }

    [Fact]
    public void ALimitSwitchChangesOver()
    {
        var limit = Add<ChangeoverSwitch>("LimitSwitch");
        Wire("PS.+V>LS1.COM");
        Assert.Equal((true, false), (IsOn("LS1.NC"), IsOn("LS1.NO")));
        limit.Actuated = true;
        station.Solve();
        Assert.Equal((false, true), (IsOn("LS1.NC"), IsOn("LS1.NO")));
    }

    [Fact]
    public void AStackLightAndABuzzerNeedTheirCommon()
    {
        var stack = Add<StackLight>("StackLight");
        var buzzer = Add<Buzzer>("Buzzer");
        Wire("PS.+V>SL1.AMB", "PS.+V>BZ1.+");
        Assert.DoesNotContain(true, stack.Lit);
        Assert.False(buzzer.Sounding);
        Wire("PS.-V>SL1.0V", "PS.-V>BZ1.-");
        Assert.Equal([false, true, false], stack.Lit);
        Assert.True(buzzer.Sounding);
    }

    [Fact]
    public void AStripJoinsPairsAndABlockJoinsEveryJack()
    {
        Add<JoinedJacks>("Strip");
        Add<JoinedJacks>("Block");
        Wire("PS.+V>TS1.3A", "TS1.3B>DB1.6");
        Assert.True(IsOn("DB1.1") && IsOn("DB1.4"));
        Assert.False(IsOn("TS1.2B") || IsOn("TS1.4A"));
    }

    [Fact]
    public void ASensorIsOnWithATargetAndPower()
    {
        var sensor = Add<ProximitySensor>("Sensor");
        sensor.HasTarget = true;
        Wire("PS.+V>PX1.24V");
        Assert.False(IsOn("PX1.OUT"));
        Wire("PS.-V>PX1.0V");
        Assert.True(IsOn("PX1.OUT"));
        sensor.HasTarget = false;
        station.Solve();
        Assert.False(IsOn("PX1.OUT"));
    }

    [Fact]
    public void TwoRelaysReverseAMotor()
    {
        var motor = Add<DcMotor>("Motor");
        Add<Relay>("Relay");
        Add<Relay>("Relay");
        foreach (int i in new[] { 1, 2 })
        {
            Wire($"PS.+V>CR{i}.NO1", $"PS.-V>CR{i}.NC1", $"PS.-V>CR{i}.A2");
        }
        Wire("CR1.COM1>M1.M+", "CR2.COM1>M1.M-");
        Assert.Equal(0, motor.Direction);
        Wire("PS.+V>CR1.A1");
        Assert.Equal(1, motor.Direction);
        Go(0.25);
        Assert.True(motor.Angle > 0);
        Wire("PS.+V>CR2.A1");
        Assert.Equal(0, motor.Direction); // both ends at +24 V
        Unwire("CR1.A1");
        Assert.Equal(-1, motor.Direction);
        Assert.False(station.HasShort);
    }

    [Fact]
    public void AMotorWithSpeedControlFollowsItsKnobOrItsSpeedInput()
    {
        var drive = Add<MotorDrive>("MotorDrive");
        var meter = Add<Voltmeter>("PanelMeter");
        Wire("PS.+V>MD1.24V", "PS.-V>MD1.0V", "MD1.TACH>PM1.+", "PS.-V>PM1.-");
        Go(1);
        Assert.Equal(0, meter.Reading);
        Wire("PS.+V>MD1.FWD");
        drive.Knob = 0.4;
        Go(6);
        Assert.Equal(4, meter.Reading!.Value, 0.01);
        drive.Loaded = true;
        Go(6);
        Assert.Equal(2.8, meter.Reading!.Value, 0.01);
        drive.Loaded = false;
        var knob = Add<Potentiometer>("Potentiometer");
        knob.Knob = 0.25;
        Wire("PS.+V>POT1.+", "PS.-V>POT1.-", "POT1.W>MD1.SPD");
        Go(6);
        Assert.Equal(6, meter.Reading!.Value, 0.01); // a quarter of 24 V
        Unwire("MD1.FWD");
        Wire("PS.+V>MD1.REV");
        Go(6);
        Assert.Equal((-0.6, 6.0), (Math.Round(drive.Speed, 2), Math.Round(meter.Reading!.Value, 2)));
        Unwire("MD1.24V");
        Go(6);
        Assert.Equal(0, drive.Speed);
        Assert.Null(meter.Reading);
    }

    [Fact]
    public void ACylinderMovesOutAndSpringsBack()
    {
        var cylinder = Add<AirCylinder>("Cylinder");
        Wire("PS.+V>CY1.24V", "PS.-V>CY1.0V");
        Assert.Equal((true, false), (IsOn("CY1.RET"), IsOn("CY1.EXT")));
        Wire("PS.+V>CY1.SOL");
        Go(0.4);
        Assert.Equal((false, false), (IsOn("CY1.RET"), IsOn("CY1.EXT")));
        Go(0.6);
        Assert.Equal((false, true), (IsOn("CY1.RET"), IsOn("CY1.EXT")));
        Unwire("CY1.SOL");
        Go(1);
        Assert.Equal(0, cylinder.Position);
        Assert.True(IsOn("CY1.RET"));
    }

    [Fact]
    public void ATankFillsAndDrainsPastItsSensors()
    {
        var tank = Add<Tank>("Tank");
        var meter = Add<Voltmeter>("Voltmeter");
        Wire("PS.+V>TK1.24V", "PS.-V>TK1.0V", "TK1.LVL>VM1.+", "PS.-V>VM1.-", "PS.+V>TK1.FILL");
        Go(5);
        Assert.Equal((true, false), (IsOn("TK1.LOW"), IsOn("TK1.HIGH")));
        Assert.Equal(5, meter.Reading!.Value, 0.05);
        Go(6);
        Assert.True(IsOn("TK1.HIGH") && tank.RunsOver);
        Assert.Equal(1, tank.Level);
        Unwire("TK1.FILL");
        Wire("PS.+V>TK1.DRAIN");
        Go(15);
        Assert.Equal((0.0, false), (tank.Level, IsOn("TK1.LOW")));
    }

    [Fact]
    public void ASwitchBoxIsWiredInsideToItsCommonJacks()
    {
        var box = Add<DeviceModule>("SwitchBox");
        Wire("PS.+V>BX1.24V", "PS.-V>BX1.0V", "BX1.DI2>BX1.DO8");
        Assert.False(box.Device<Light>("DO8").Lit);
        box.Device<Switch>("DI2").Actuated = true;
        station.Solve();
        Assert.True(box.Device<Light>("DO8").Lit);
        Assert.False(box.Device<Light>("DO7").Lit);
        Assert.False(station.HasShort);
    }

    [Fact]
    public void TheRigsModulesWorkOnABench()
    {
        var module = Add<DeviceModule>("ButtonsAndLights");
        var panel = Add<DeviceModule>("RelayPanel");
        Wire("PS.+V>BL1_PB3.A", "BL1_PB3.B>RP1_K.A1", "PS.-V>RP1_K.A2", "PS.+V>RP1_K.COM2", "RP1_K.NO2>RP1_LED.+", "PS.-V>RP1_LED.-");
        Assert.True(panel.Device<Light>("LED").Lit); // button 3 is normally closed
        module.Device<Switch>("PB3").Actuated = true;
        station.Solve();
        Assert.False(panel.Device<Light>("LED").Lit);
    }
}
