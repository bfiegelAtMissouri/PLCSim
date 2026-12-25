// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using PLCSim.Core.Station;

namespace PLCSim.Tests;

/// <summary>Encoders, the stepper motor, and the servo, with programs that count and make their pulses.</summary>
public class MotionTests
{
    private const long Frame = 16_667;

    private static void Go(Station station, double seconds, params Controller[] controllers)
    {
        for (double t = 0; t < seconds; t += Frame / 1e6)
        {
            station.Run(controllers, Frame);
            Assert.False(station.Unstable);
        }
    }

    private static T Add<T>(Station station, string key) where T : Part => (T)station.AddPart(PartKind.All.Single(k => key == k.Key), 0, 0).Part;

    private static void Wire(Station station, params string[] leads)
    {
        foreach (string lead in leads)
        {
            string[] ends = lead.Split('>');
            Assert.True(station.TryPatch(ends[0], ends[1]), lead);
        }
        station.Solve();
    }

    private static long Value(Controller controller, string tag) => controller.Tags.Find(tag)!.Ref.GetInteger();

    [Fact]
    public void AnEncodersAComesOnBeforeBForwardAndAfterItInReverse()
    {
        var station = Bench.Create();
        var encoder = Add<HandEncoder>(station, "Encoder");
        Wire(station, "PS.+V>EN1.24V", "PS.-V>EN1.0V");
        string Turned(int cycles)
        {
            var seen = new List<string>();
            encoder.Turn(cycles);
            for (int i = 0; i < 1000; ++i)
            {
                station.Run([], 1000);
                string now = string.Concat(new[] { "A", "B" }.Where(name => Potential.Plus24 == station.PotentialOf(encoder.Terminal(name))));
                if (0 == seen.Count || now != seen[^1])
                {
                    seen.Add(now);
                }
            }
            return string.Join(",", seen);
        }
        Assert.Equal(",A,AB,B,,A,AB,B,", Turned(2));
        Assert.Equal(",B,AB,A,", Turned(-1));
        Assert.Equal(18.0, encoder.Angle, 1e-6);
    }

    [Fact]
    public void AMicro820CountsAnEncoderBothWays()
    {
        var station = MicroProjects.CreateMotionBench();
        var c = station.Micro820s.Single().Controller;
        station.Solve();
        Assert.Empty(c.Verify());
        Assert.Empty(c.GoToRun());
        var encoder = (HandEncoder)station.Part("EN1");
        encoder.Turn(30);
        Go(station, 7, c);
        Assert.Equal(30, Value(c, "Target"));
        encoder.Turn(-12);
        Go(station, 3, c);
        Assert.Equal(18, Value(c, "Target"));
    }

    [Theory]
    [InlineData("T#50ms")]
    [InlineData("T#20ms")] // the guide suggests it
    public void TheMotionBenchFindsHomeAndMovesTheStepsItCounts(string stepTime)
    {
        var station = MicroProjects.CreateMotionBench();
        var c = station.Micro820s.Single().Controller;
        var rungs = c.Programs[0].Routines[0].Rungs;
        for (int i = 0; i < rungs.Count; ++i)
        {
            rungs[i] = Rung.Parse(rungs[i].Text.Replace("T#50ms", stepTime, StringComparison.Ordinal));
        }
        var slide = (StepperSlide)station.Part("SM1");
        station.Solve();
        Assert.Empty(c.GoToRun());
        void Press(string button)
        {
            ((Switch)station.Part(button)).Actuated = true;
            Go(station, 0.1, c);
            ((Switch)station.Part(button)).Actuated = false;
        }
        ((HandEncoder)station.Part("EN1")).Turn(40);
        Go(station, 9, c);
        Press("PB2");
        Go(station, 1, c);
        Assert.Equal(25, slide.Position); // it does not go before it has been home
        Press("PB1");
        Go(station, 3, c);
        Assert.Equal((0, 0L), (slide.Position, Value(c, "Position")));
        Press("PB2");
        Go(station, 5, c);
        Assert.Equal((40, 40L, 0), (slide.Position, Value(c, "Position"), slide.LostSteps));
        Go(station, 1, c);
        Assert.Equal(40 * 40 / 4095.0 * 180, ((ServoArm)station.Part("SV1")).Angle, 0.2);
        Press("PB1");
        Go(station, 5, c);
        Assert.Equal((0, 0), (slide.Position, slide.LostSteps));
    }

    [Fact]
    public void ACompactLogixCountsAMotorsEncoderAtItsRequestedPacketInterval()
    {
        var c = new Controller(ControllerModel.L16ER);
        var station = LabStation.Create(c);
        var motor = Add<EncoderMotor>(station, "EncoderMotor");
        // The terminal strip's jacks 1 and 2 go to inputs 8 and 9.
        Wire(station, "TB.24V>ME1.24V", "TB.0V>ME1.0V", "ME1.A>TB.1", "ME1.B>TB.2", "TB.0V>ME1.M-");
        c.Tags.Add(new Tag("Count", AtomicType.Dint));
        c.Tags.Add(new Tag("Edge", AtomicType.Bool));
        var program = new Program("MainProgram");
        program.Routines.Add(new Routine(program.MainRoutineName)
        {
            Rungs = { Rung.Parse("XIC(Local:1:I.Data.8)ONS(Edge)[XIO(Local:1:I.Data.9)ADD(Count,1,Count),XIC(Local:1:I.Data.9)SUB(Count,1,Count)];") },
        });
        c.Programs.Add(program);
        Assert.Empty(c.GoToRun());
        Go(station, 0.2, c);
        long start = Value(c, "Count");
        Wire(station, "TB.24V>ME1.M+");
        Go(station, 5, c);
        Assert.InRange(Value(c, "Count") - start, 39, 41); // 8 cycles in each of 5 turns
        Assert.Equal(1, motor.Direction);
    }

    [Fact]
    public void AStepAgainstAnEndIsLost()
    {
        var station = Bench.Create();
        var slide = Add<StepperSlide>(station, "Stepper");
        var button = Add<Switch>(station, "ButtonOpen");
        Wire(station, "PS.+V>SM1.24V", "PS.-V>SM1.0V", "PS.+V>PB1.A", "PB1.B>SM1.PUL");
        for (int i = 0; i < 27; ++i)
        {
            button.Actuated = true;
            Go(station, 0.03);
            button.Actuated = false;
            Go(station, 0.03);
        }
        Assert.Equal((0, 2), (slide.Position, slide.LostSteps));
        Assert.Equal(Potential.Plus24, station.PotentialOf(slide.Terminal("HOME")));
    }

    [Fact]
    public void AServoMovesOnlyWhileEnabledAndStopsAtItsCommandWithoutGoingPast()
    {
        var station = Bench.Create();
        var servo = Add<ServoArm>(station, "Servo");
        servo.Knob = 0.5;
        Wire(station, "PS.+V>SV1.24V", "PS.-V>SV1.0V");
        Go(station, 1);
        Assert.Equal(0, servo.Angle);
        Wire(station, "PS.+V>SV1.ENA");
        double highest = 0;
        for (int i = 0; i < 120; ++i)
        {
            station.Run([], Frame);
            Assert.True(servo.Angle >= highest - 1e-9);
            highest = servo.Angle;
        }
        Assert.Equal(90, servo.Angle, 1e-6);
        Assert.True(servo.InPosition);
        Assert.Equal(5, station.VoltsAt(servo.Terminal("FB"))!.Value, 1e-6);
        servo.Knob = 0.1;
        Go(station, 0.05);
        Assert.False(servo.InPosition);
        Go(station, 2);
        Assert.Equal(18, servo.Angle, 1e-6);
    }

    [Fact]
    public void PulsePartsRunInSmallStepsAndOthersInOne()
    {
        var station = Bench.Create();
        Assert.Equal(1, station.Run([], Frame));
        Add<HandEncoder>(station, "Encoder");
        Assert.Equal(17, station.Run([], Frame));
        Assert.Equal(5, station.Run([], Frame, mostSteps: 5));
        var c = new Controller(ControllerModel.L16ER);
        long before = c.Now;
        station.Run([c], Frame, mostSteps: 7);
        Assert.Equal(Frame, c.Now - before);
    }
}
