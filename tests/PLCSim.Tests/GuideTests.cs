// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Text.RegularExpressions;
using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.Ladder;
using PLCSim.Core.Micro800;
using PLCSim.Core.Station;
using Xunit;

namespace PLCSim.Tests;

/// <summary>The rungs and the wiring that docs/GUIDE.md gives students do what it says.</summary>
public sealed class GuideTests
{
    private static string Guide()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "PLCSim.sln")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("PLCSim.sln was not found.");
        }
        return File.ReadAllText(Path.Combine(folder, "docs", "GUIDE.md")).ReplaceLineEndings("\n");
    }

    private static string[] Rungs(string language) => [.. Regex.Matches(Guide(), $"```{language}\n(.*?)```", RegexOptions.Singleline)
        .SelectMany(block => block.Groups[1].Value.Split('\n', StringSplitOptions.RemoveEmptyEntries))];

    private static void Run(Station station, Controller controller, int milliseconds)
    {
        for (int i = 0; i < milliseconds; i += 10)
        {
            station.Solve();
            controller.Advance(10_000);
            station.Solve();
        }
    }

    [Fact]
    public void TheCompactLogixRungsWorkTheLabStationsLights()
    {
        var controller = new Controller(ControllerModel.L16ER);
        LabStation.AddAnalogModules(controller);
        controller.Tags.Add(new Tag("Flash", StructType.Timer));
        var routine = new Routine("MainRoutine");
        routine.Rungs.AddRange(Rungs("logix").Select(text => Rung.Parse(text)));
        Assert.Equal(6, routine.Rungs.Count);
        controller.Programs.Add(new Program("MainProgram") { Routines = { routine } });
        Assert.Empty(controller.Verify());
        routine.Rungs.ForEach(rung => controller.ApplyRungValues(controller.Programs[0], rung));
        var station = LabStation.Create(controller);
        bool Lit(int light) => ((Light)station.Part($"DO{light}")).Lit;
        void Set(int input, bool on)
        {
            ((Switch)station.Part($"DI{input}")).Actuated = on;
            Run(station, controller, 100);
        }
        Run(station, controller, 100);
        Assert.Empty(controller.GoToRun());
        Run(station, controller, 100);

        Assert.False(Lit(0));
        Set(2, true);
        Assert.True(Lit(0));
        Set(2, false);
        Assert.False(Lit(0));

        int changes = 0;
        for (int i = 0; i < 50; ++i)
        {
            bool before = Lit(1);
            Run(station, controller, 100);
            changes += before != Lit(1) ? 1 : 0;
        }
        Assert.InRange(changes, 9, 11); // twice a second for 5 seconds

        Set(0, true);
        Assert.True(!Lit(2) && Lit(3));
        Set(1, true);
        Assert.True(Lit(2) && Lit(3));
        Set(4, true);
        Set(4, false);
        Assert.True(Lit(4));
        Set(5, true);
        Set(5, false);
        Assert.False(Lit(4));
    }

    [Fact]
    public void TheMicro820WiringAndRungLightTheLight()
    {
        var station = Bench.Create();
        var micro = (Micro820Terminals)station.AddPart(PartKind.Micro820, 130, 10).Part;
        micro.Load(MicroProjects.Create(micro.Id));
        var button = (Switch)station.AddPart(PartKind.All.First(k => "Pushbutton, normally open" == k.Name), 20, 212).Part;
        var light = (Light)station.AddPart(PartKind.All.First(k => "Light, green" == k.Name), 130, 212).Part;
        var jacks = new Dictionary<string, string>
        {
            ["Supply +24 V"] = "PS.+V", ["Supply 0 V"] = "PS.-V", ["+DC24"] = "PLC1.+DC24", ["-DC24, lower row"] = "PLC1.-DC24(2)", ["COM0"] = "PLC1.COM0", ["CM0"] = "PLC1.CM0",
            ["I-04"] = "PLC1.I-04", ["O-00"] = "PLC1.O-00", ["PB1, left jack"] = "PB1.A", ["PB1, right jack"] = "PB1.B", ["LT1, red jack"] = "LT1.+", ["LT1, black jack"] = "LT1.-",
        };
        string table = Guide().Split("| From | To | Why |\n")[1].Split("\n\n")[0];
        var rows = table.Split('\n').Skip(1).Select(row => row.Split('|').Select(cell => cell.Trim()).ToArray()).ToList();
        Assert.Equal(8, rows.Count);
        Assert.All(rows, row => Assert.True(station.TryPatch(jacks[row[1]], jacks[row[2]])));

        var controller = micro.Controller!;
        var rungs = controller.Programs[0].Routines[0].Rungs;
        rungs.Clear();
        rungs.AddRange(MicroRungText.Parse(Rungs("micro")[0]));
        Run(station, controller, 50);
        Assert.Empty(controller.GoToRun());
        Run(station, controller, 100);
        Assert.False(light.Lit);
        button.Actuated = true;
        Run(station, controller, 100);
        Assert.True(light.Lit);
    }

    [Fact]
    public void TheReturnAndCopyRungsDoWhatTheGuideSays()
    {
        var station = MicroProjects.CreateExampleBench();
        var controller = station.Micro820s.First().Controller!;
        controller.Tags.Add(new Tag("Copy1", MicroTypes.Copy));
        controller.Tags.Add(new Tag("Speed", AtomicType.Real));
        controller.Tags.Add(new Tag("Words", AtomicType.Uint, 2));
        string[] texts = Rungs("micro");
        Assert.Equal(3, texts.Length);
        var rungs = controller.Programs[0].Routines[0].Rungs;
        rungs.Insert(1, MicroRungText.Parse(texts[1])[0]);
        rungs.Add(MicroRungText.Parse(texts[2])[0]);
        bool Lit() => ((Light)station.Part("LT1")).Lit;
        bool Motor() => controller.Tags.Find("Motor")!.Ref.GetBool();
        void Press(string button, bool on)
        {
            ((Switch)station.Part(button)).Actuated = on;
            Run(station, controller, 100);
        }
        Run(station, controller, 50);
        Assert.Empty(controller.GoToRun());
        controller.Tags.Find("Speed")!.Ref.SetReal(1.5f);
        Press("PB1", true);
        Press("PB1", false);
        Assert.True(Motor() && Lit());
        Assert.Equal((0, 16320), (Operand.Parse("Words[0]").Resolve(null, controller.Tags).GetInteger(), Operand.Parse("Words[1]").Resolve(null, controller.Tags).GetInteger()));
        Press("PB2", true);
        Assert.True(!Motor() && Lit());
        Press("PB2", false);
        Assert.False(Lit());
    }
}
