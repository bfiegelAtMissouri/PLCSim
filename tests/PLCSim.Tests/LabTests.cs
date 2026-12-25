// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text.RegularExpressions;
using PLCSim.Core;
using PLCSim.Core.IO;
using PLCSim.Core.L5X;
using PLCSim.Core.Station;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The labs of docs/LABS.md: each starter file opens, and each answer key does what its lab asks.</summary>
public sealed class LabTests
{
    private readonly Station station;
    private readonly List<Controller> controllers;

    public LabTests() => (station, controllers) = (Bench.Create(), []);

    private LabTests(string file)
    {
        string xml = File.ReadAllText(Path.Combine(Folder, file));
        if (L5xFile.IsBench(xml))
        {
            station = Bench.Create();
            Assert.Empty(L5xFile.RestoreStation(xml, station));
            controllers = [.. station.Micro820s.Select(micro => micro.Controller)];
        }
        else
        {
            controllers = [L5xFile.Load(xml, out var warnings)];
            Assert.Empty(warnings);
            station = LabStation.Create(controllers[0]);
            Assert.Empty(L5xFile.RestoreStation(xml, station));
        }
        station.Solve();
    }

    private static string Folder
    {
        get
        {
            string? folder = AppContext.BaseDirectory;
            while (null != folder && !File.Exists(Path.Combine(folder, "PLCSim.sln")))
            {
                folder = Path.GetDirectoryName(folder);
            }
            return Path.Combine(folder!, "docs", "labs");
        }
    }

    /// <summary>A key in Run.</summary>
    private static LabTests Key(string name)
    {
        var lab = new LabTests(name);
        Assert.Empty(lab.controllers.Single().GoToRun());
        lab.Go(0.2);
        return lab;
    }

    private void Go(double seconds)
    {
        for (int i = 0; i < (int)Math.Round(seconds * 50); ++i)
        {
            station.Run(controllers, 20_000);
        }
    }

    private void Tap(string id)
    {
        Turn(id, true);
        Turn(id, false);
    }

    private void Turn(string id, bool on)
    {
        ((Switch)station.Part(id)).Actuated = on;
        Go(0.2);
    }

    private bool Lit(string id) => ((Light)station.Part(id)).Lit;

    public static TheoryData<string> Files => [.. Directory.GetFiles(Folder).Select(file => Path.GetFileName(file)!)];

    [Fact]
    public void EveryLabHasAStarterAKeyAndItsPlaceOnThePage()
    {
        string page = File.ReadAllText(Path.Combine(Folder, "..", "LABS.md"));
        Assert.Equal(16, Files.Count);
        foreach (string file in Directory.GetFiles(Folder).Select(file => Path.GetFileName(file)!))
        {
            Assert.Contains($"(labs/{file})", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheAnswersOnThePageAreTheRungsOfTheKeys()
    {
        string page = File.ReadAllText(Path.Combine(Folder, "..", "LABS.md")).ReplaceLineEndings("\n");
        var keys = Directory.GetFiles(Folder, "*-key.*").Select(file => new LabTests(Path.GetFileName(file)).controllers.Single()).SelectMany(controller =>
        {
            var rungs = controller.Programs.Single().Routines.Single().Rungs;
            return null == controller.Micro820 ? rungs.Select(rung => rung.Text) : rungs.Select(rung => Core.Micro800.MicroRungText.Format([rung], controller).Trim());
        }).ToHashSet();
        var answers = Regex.Matches(page, "```(?:logix|micro)\n(.*?)```", RegexOptions.Singleline).SelectMany(block => block.Groups[1].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.Equal(24, answers.Count);
        Assert.All(answers, answer => Assert.Contains(answer, keys));
    }

    [Theory]
    [MemberData(nameof(Files))]
    public void EveryFileOpensAndSavesAsItWas(string file)
    {
        var lab = new LabTests(file);
        string text = file.EndsWith(".L5X", StringComparison.Ordinal) ? L5xFile.Save(lab.controllers[0], lab.station) : L5xFile.SaveBench(lab.station);
        Assert.Equal(File.ReadAllText(Path.Combine(Folder, file)).ReplaceLineEndings("\n"), text.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void ForwardAndReverseAreNeverOnTogether()
    {
        var lab = Key("1-forward-reverse-key.L5X");
        lab.Tap("DI2");
        Assert.Equal((true, false), (lab.Lit("DO0"), lab.Lit("DO1")));
        lab.Tap("DI3");
        Assert.Equal((true, false), (lab.Lit("DO0"), lab.Lit("DO1")));
        lab.Tap("DI4");
        Assert.Equal((false, false), (lab.Lit("DO0"), lab.Lit("DO1")));
        lab.Tap("DI3");
        Assert.Equal((false, true), (lab.Lit("DO0"), lab.Lit("DO1")));
        lab.Tap("DI2");
        Assert.Equal((false, true), (lab.Lit("DO0"), lab.Lit("DO1")));
    }

    [Fact]
    public void AFlashingWarningComesBeforeTheStart()
    {
        var lab = Key("2-start-warning-key.L5X");
        lab.Tap("DI2");
        int changes = 0;
        bool last = lab.Lit("DO5");
        for (int i = 0; i < 48; ++i)
        {
            lab.Go(0.1);
            if (i < 44)
            {
                Assert.False(lab.Lit("DO0"));
            }
            changes += last != lab.Lit("DO5") ? 1 : 0;
            last = lab.Lit("DO5");
        }
        Assert.InRange(changes, 8, 11);
        lab.Go(0.3);
        Assert.Equal((true, false), (lab.Lit("DO0"), lab.Lit("DO5")));
        lab.Tap("DI3");
        Assert.False(lab.Lit("DO0"));
        lab.Tap("DI2");
        lab.Go(2);
        lab.Tap("DI3"); // during the warning
        lab.Go(6);
        Assert.Equal((false, false), (lab.Lit("DO0"), lab.Lit("DO5")));
    }

    [Fact]
    public void TheGateOpensAfterFivePartsForTwoSeconds()
    {
        var lab = Key("3-count-a-batch-key.L5X");
        for (int batch = 0; batch < 2; ++batch)
        {
            for (int part = 0; part < 4; ++part)
            {
                lab.Tap("DI4");
            }
            Assert.False(lab.Lit("DO2"));
            lab.Tap("DI4");
            Assert.True(lab.Lit("DO2"));
            lab.Go(1.4);
            Assert.True(lab.Lit("DO2"));
            lab.Go(0.5);
            Assert.False(lab.Lit("DO2"));
        }
        lab.Tap("DI4");
        lab.Tap("DI5");
        for (int part = 0; part < 4; ++part)
        {
            lab.Tap("DI4");
        }
        Assert.False(lab.Lit("DO2")); // the reset took the first part away
    }

    [Fact]
    public void TheHighAlarmHasADeadband()
    {
        var lab = Key("4-level-alarm-key.L5X");
        foreach (var (level, high, low) in new[] { (0.5, false, false), (0.78, false, false), (0.82, true, false), (0.77, true, false), (0.73, false, false), (0.05, false, true) })
        {
            ((AnalogPanel)lab.station.Part("ANALOG")).Knob = level;
            lab.Go(0.5);
            Assert.Equal((level, high, low), (level, lab.Lit("DO5"), lab.Lit("DO6")));
            Assert.Equal(10 * level, ((AnalogPanel)lab.station.Part("ANALOG")).MeterVolts, 0.05);
        }
    }

    [Fact]
    public void TheMotorStopsAfterTenTurns()
    {
        var lab = Key("5-turn-by-count-key.L5X");
        for (int again = 0; again < 2; ++again)
        {
            lab.Tap("DI2");
            lab.Go(6);
            Assert.Equal(0, ((EncoderMotor)lab.station.Part("ME1")).Direction);
            Assert.InRange(((CounterTerminals)lab.station.Part("CT4")).Module.Present, 9_850, 10_150);
        }
        lab.Tap("DI2");
        lab.Tap("DI3");
        lab.Go(3);
        Assert.InRange(((CounterTerminals)lab.station.Part("CT4")).Module.Present, 100, 5000);
    }

    [Fact]
    public void TheWiredStartStopWorks()
    {
        var lab = Key("6-wire-a-start-stop-key.plcsim");
        lab.Tap("PB1");
        Assert.Equal((true, false), (lab.Lit("LT1"), lab.Lit("LT2")));
        lab.Go(3);
        Assert.True(lab.Lit("LT2"));
        lab.Tap("PB2");
        Assert.Equal((false, false), (lab.Lit("LT1"), lab.Lit("LT2")));
    }

    [Fact]
    public void TheTankFillsFromLowToHighAndTellsOfALeak()
    {
        var lab = Key("7-keep-a-level-key.plcsim");
        var tank = (Tank)lab.station.Part("TK1");
        lab.Turn("SS1", true);
        lab.Go(10);
        Assert.InRange(tank.Level, 0.84, 0.88);
        Assert.False(lab.Lit("LT1"));
        lab.Turn("PB1", true);
        lab.Go(5);
        lab.Turn("PB1", false);
        Assert.False(tank.Filling); // between the sensors it waits
        lab.Turn("PB1", true);
        lab.Go(20);
        Assert.True(tank.Filling);
        Assert.True(lab.Lit("LT1")); // with the drain open, filling takes too long
        Assert.False(tank.RunsOver);
    }

    [Fact]
    public void TheMotorKeepsItsSpeedWithTheKeyAndNotWithTheStarter()
    {
        foreach (var (file, loaded) in new[] { ("8-hold-a-speed-key.plcsim", 0.51), ("8-hold-a-speed-start.plcsim", 0.7 * 0.512) })
        {
            var lab = Key(file);
            var motor = (EncoderMotor)lab.station.Part("ME1");
            lab.Turn("SS1", true);
            lab.Go(6);
            Assert.Equal(0.51, motor.Speed, 0.02);
            motor.Loaded = true;
            lab.Go(6);
            Assert.Equal(loaded, motor.Speed, 0.02);
        }
    }
}
