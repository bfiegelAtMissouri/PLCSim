// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using PLCSim.Core;
using PLCSim.Core.Data;
using PLCSim.Core.L5X;

namespace PLCSim.Tests;

/// <summary>
/// The lab check program (tools/LabChecks) gives the values a lab 1769-L16ER-BB1B gave, as its README lists them.
/// When a check is added or a controller answers differently, change PLCSim, this test, the README, and GAPS.md
/// together.
/// </summary>
public class LabCheckTests
{
    private static Controller RunLabChecks()
    {
        string folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "PLCSim.sln")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new DirectoryNotFoundException("PLCSim.sln was not found.");
        }
        var controller = L5xFile.Load(File.ReadAllText(Path.Combine(folder, "tools", "LabChecks", "PLCSim-lab-checks.L5X")));
        Assert.Empty(controller.GoToRun());
        for (int i = 0; i < 5; ++i)
        {
            controller.Advance(1000);
        }
        return controller;
    }

    private static double Value(Controller controller, string operand)
    {
        var place = Operand.Parse(operand).Resolve(null, controller.Tags);
        return place.IsReal ? place.GetReal() : place.GetInteger();
    }

    [Fact]
    public void TheLabCheckProgramGivesTheValuesALabControllerGave()
    {
        var controller = RunLabChecks();
        (string Operand, double Expected)[] expected =
        [
            ("T01_Cpt7Div2", 3), ("T01_CmpIsThree", 1),
            ("T02_AddDint", 0), ("T02_AddCarry", 1),
            ("T03_SubDint", -7), ("T03_SubBorrow", 1),
            ("T04_AddSint", -56), ("T04_Overflow", 1), ("T04_Carry", 0),
            ("T05_BcdSint", 0x50), ("T05_BcdOverflow", 1),
            ("T06_OrSint", -1), ("T06_OrOverflow", 0), ("T06_OrNegative", 1),
            ("T07_PidOut", 10), ("T07_PidCV", 10),
            ("T10_AfterJump", 0), ("T10_Skipped", 0),
            ("T11_Count.ACC", 0),
            ("T12_Round2p5", 2), ("T12_Round3p5", 4), ("T12_RoundNeg2p5", -2),
            ("T13_MulReal", 1.0e10), ("T14_CptDivZero", 5), ("T15_ExptNeg", 0),
            ("T16_Ln0", double.NegativeInfinity), ("T17_SinBig", double.PositiveInfinity),
        ];
        foreach (var (operand, value) in expected)
        {
            Assert.True(value == Value(controller, operand), $"{operand} is {Value(controller, operand)}, not {value}");
        }
    }
}
